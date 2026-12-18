using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace NautaReconnect {
    internal sealed class Traffic {
        internal long Down,Up;
        internal void Add(Traffic other){Down+=other.Down;Up+=other.Up;}
    }

    // ETW system logger. SDK evntrace.h / evntcons.h x64, EVENT_RECORD mode.
    internal sealed class TrafficTrace : IDisposable {
#if NETWORK_PROBE
        const string Name="AutoNauta.Probe.900de137";
        static readonly Guid SessionId=new Guid("900de137-2ad5-4ff1-a613-b6306da8fe29");
#else
        const string Name="AutoNauta.Network.318857b5";
        static readonly Guid SessionId=new Guid("318857b5-efaa-4015-b00c-e327b17f147a");
#endif
        [StructLayout(LayoutKind.Explicit,Size=2168)]
        struct Properties {
            [FieldOffset(0)] public int size;
            [FieldOffset(24)] public Guid guid;
            [FieldOffset(40)] public int clock;
            [FieldOffset(44)] public int flags;
            [FieldOffset(64)] public int mode;
            [FieldOffset(68)] public int flush;
            [FieldOffset(72)] public int enable;
            [FieldOffset(88)] public uint lost;
            [FieldOffset(100)] public uint buffersLost;
            [FieldOffset(116)] public int nameOffset;
        }
        [StructLayout(LayoutKind.Explicit,Size=448)]
        struct Logfile {
            [FieldOffset(8)] public IntPtr logger;
            [FieldOffset(28)] public int mode;
            [FieldOffset(424)] public IntPtr callback;
        }
        [StructLayout(LayoutKind.Explicit,Size=112)]
        struct Record {
            [FieldOffset(24)] public Guid provider;
            [FieldOffset(42)] public byte version;
            [FieldOffset(45)] public byte opcode;
            [FieldOffset(86)] public ushort length;
            [FieldOffset(96)] public IntPtr data;
        }
        delegate void Callback(ref Record record);
        const string Dll="advapi32.dll";
        [DllImport(Dll,CharSet=CharSet.Unicode)] static extern uint StartTrace(out ulong handle,string name,ref Properties p);
        [DllImport(Dll,CharSet=CharSet.Unicode)] static extern uint ControlTrace(ulong handle,string name,ref Properties p,uint code);
        [DllImport(Dll,CharSet=CharSet.Unicode,SetLastError=true)] static extern ulong OpenTrace(ref Logfile file);
        [DllImport(Dll)] static extern uint ProcessTrace(ref ulong handle,uint count,IntPtr start,IntPtr end);
        [DllImport(Dll)] static extern uint CloseTrace(ulong handle);
        static readonly Guid Tcp=new Guid("9a280ac0-c8e0-11d1-84e2-00c04fb998a2"),Udp=new Guid("bf3a50c5-a9c9-4988-a005-2df0b7c80f80");
        readonly object gate=new object();
        Dictionary<int,Traffic> pending=new Dictionary<int,Traffic>();
        ulong session,reader=ulong.MaxValue;
        Callback callback;
        IntPtr logger;
        internal volatile string Error;
        internal bool Lost;
        static Properties Settings(){
            return new Properties{size=2168,guid=SessionId,clock=1,flags=0x20000,mode=0x02000100,flush=1,enable=0x10000,nameOffset=120};
        }
        internal void Start(){
            var p=Settings();
            ulong handle;
            uint error=StartTrace(out handle,Name,ref p);
            if(error==183){
                // A crashed controller may leave its own logger behind. Verify both name and GUID.
                var old=Settings();old.guid=Guid.Empty;
                if(ControlTrace(0,Name,ref old,0)==0 && old.guid==SessionId){
                    ControlTrace(0,Name,ref old,1);p=Settings();error=StartTrace(out handle,Name,ref p);
                }
            }
            if(error!=0){Error="ETW · error "+error;return;}
            session=handle;
            callback=Receive;
            logger=Marshal.StringToHGlobalUni(Name);
            var file=new Logfile{logger=logger,mode=0x10000100,callback=Marshal.GetFunctionPointerForDelegate(callback)};
            reader=OpenTrace(ref file);
            if(reader==ulong.MaxValue){Error="ETW · error "+Marshal.GetLastWin32Error();Dispose();return;}
            ulong stream=reader;
            new Thread(new ThreadStart(delegate{
                uint result=ProcessTrace(ref stream,1,IntPtr.Zero,IntPtr.Zero);
                Error="Captura finalizada · "+result;
                GC.KeepAlive(callback);
            })){IsBackground=true}.Start();
        }
        void Receive(ref Record record){
            if(record.length<8 || record.data==IntPtr.Zero || record.version<1 ||
                (record.provider!=Tcp && record.provider!=Udp))return;
            // Kernel network event payload starts with PID, size. Header PID can be the system worker.
            Count(record.opcode,Marshal.ReadInt32(record.data),unchecked((uint)Marshal.ReadInt32(record.data,4)));
        }
        internal void Count(int opcode,int pid,uint bytes){
            if(opcode!=10 && opcode!=11 && opcode!=26 && opcode!=27)return;
            lock(gate){
                Traffic item;
                if(!pending.TryGetValue(pid,out item))pending.Add(pid,item=new Traffic());
                if(opcode==10 || opcode==26)item.Up+=bytes;else item.Down+=bytes;
            }
        }
        internal Dictionary<int,Traffic> Read(){
            if(session!=0){
                var p=Settings();
                if(ControlTrace(session,null,ref p,0)==0)Lost=p.lost!=0 || p.buffersLost!=0;
            }
            lock(gate){var batch=pending;pending=new Dictionary<int,Traffic>();return batch;}
        }
        public void Dispose(){
            if(session!=0){var p=Settings();ControlTrace(session,null,ref p,1);session=0;}
            if(reader!=ulong.MaxValue){CloseTrace(reader);reader=ulong.MaxValue;}
            if(logger!=IntPtr.Zero){Marshal.FreeHGlobal(logger);logger=IntPtr.Zero;}
        }
    }
}
