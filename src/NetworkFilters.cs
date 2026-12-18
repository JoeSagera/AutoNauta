using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace NautaReconnect {
    // Windows SDK fwpmtypes.h, x64. Only objects from this dynamic session are removed.
    internal sealed class NetworkFilters : IDisposable {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Session { public Guid key; public string name,description; public uint flags,timeout,pid; public IntPtr sid,user; public int kernel; }
        [StructLayout(LayoutKind.Sequential)]
        struct Blob { public int length; public IntPtr data; }
        [StructLayout(LayoutKind.Sequential)]
        struct Value { public int type; public IntPtr data; }
        [StructLayout(LayoutKind.Sequential)]
        struct Condition { public Guid field; public int match; public Value value; }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Sublayer { public Guid key; public string name,description; public uint flags; public IntPtr provider; public Blob data; public ushort weight; }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Filter {
            public Guid key; public string name,description; public uint flags; public IntPtr provider; public Blob data;
            public Guid layer,sublayer; public Value weight; public int count; public IntPtr conditions;
            public uint action; public Guid actionKey; public long contextLow,contextHigh;
            public IntPtr reserved; public ulong id; public Value effective;
        }
        const string Dll="fwpuclnt.dll";
        [DllImport(Dll)] static extern uint FwpmEngineOpen0(IntPtr server,uint auth,IntPtr identity,ref Session session,out IntPtr engine);
        [DllImport(Dll)] static extern uint FwpmEngineClose0(IntPtr engine);
        [DllImport(Dll)] static extern uint FwpmSubLayerAdd0(IntPtr engine,ref Sublayer layer,IntPtr sd);
        [DllImport(Dll)] static extern uint FwpmTransactionBegin0(IntPtr engine,uint flags);
        [DllImport(Dll)] static extern uint FwpmTransactionCommit0(IntPtr engine);
        [DllImport(Dll)] static extern uint FwpmTransactionAbort0(IntPtr engine);
        [DllImport(Dll)] static extern uint FwpmFilterAdd0(IntPtr engine,ref Filter filter,IntPtr sd,out ulong id);
        [DllImport(Dll)] static extern uint FwpmFilterDeleteById0(IntPtr engine,ulong id);
        [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint FwpmGetAppIdFromFileName0(string path,out IntPtr blob);
        [DllImport(Dll)] static extern void FwpmFreeMemory0(ref IntPtr blob);
        static readonly Guid[] Layers={new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82"),new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4")};
        static readonly Guid Package=new Guid("71bc78fa-f17c-4997-a602-6abb261f351c");
        static readonly Guid App=new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971"), User=new Guid("af043a0a-b34d-4f86-979c-c90371af6e66");
        readonly Guid key=Guid.NewGuid();
        IntPtr engine;
        List<ulong> ids=new List<ulong>();
        static void Check(uint error){if(error!=0)throw new InvalidOperationException("Windows Filtering Platform · 0x"+error.ToString("X8"));}
        internal static bool LayoutValid(){
            return Marshal.SizeOf(typeof(Filter))==200 && Marshal.SizeOf(typeof(Condition))==40 &&
                Marshal.OffsetOf(typeof(Filter),"conditions").ToInt32()==120 && Marshal.SizeOf(typeof(Session))==72;
        }
        static bool IsDrive(char c){return (c>='A' && c<='Z') || (c>='a' && c<='z');}
        // Never follow a mapped share or a junction supplied by a profile in the elevated worker.
        internal static bool LocalFile(string path){
            if(String.IsNullOrEmpty(path) || path.Length<4 || !IsDrive(path[0]) || path[1]!=':' || path[2]!='\\' ||
                path.IndexOf(':',2)>=0 || path.Contains("/") || path.Contains(@"\\") || path.IndexOfAny(Path.GetInvalidPathChars())>=0)return false;
            try{
                var root=path.Substring(0,3);
                if(new DriveInfo(root).DriveType!=DriveType.Fixed)return false;
                string current=root;
                foreach(var part in path.Substring(3).Split('\\')){
                    if(part.Length==0 || part.EndsWith(".") || part.EndsWith(" "))return false;
                    current=Path.Combine(current,part);
                    if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)return false;
                }
                return File.Exists(path);
            }catch(Exception){return false;}
        }
        internal static bool Safe(string target){
            if(String.IsNullOrWhiteSpace(target) || target.Length>2048 || target!=target.Trim())return false;
            if(target.StartsWith("pkg:S-1-15-2-")){
                try{
                    var sid=new SecurityIdentifier(target.Substring(4));
                    return sid.Value==target.Substring(4) && sid.BinaryLength==40;
                }catch(ArgumentException){return false;}
            }
            if(target.StartsWith("svc:")){
                string name=target.Substring(4);
                if(name.Length==0 || name.Length>256 || name!=name.Trim() || name.StartsWith("WireGuardTunnel$",StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(new[]{'\\','/', '*','\0'})>=0)return false;
                foreach(string critical in "Dhcp Dnscache NlaSvc BFE MpsSvc RpcSs NSI WlanSvc Netman Winmgmt iphlpsvc".Split(' '))
                    if(critical.Equals(name,StringComparison.OrdinalIgnoreCase))return false;
                return true;
            }
            if(target.Length<4 || !IsDrive(target[0]) || target.IndexOfAny(new[]{'*','?','|'})>=0 || target[1]!=':' || target[2]!='\\' || target.IndexOfAny(Path.GetInvalidPathChars())>=0 ||
                !target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || target.IndexOf(':',2)>=0 || target.Contains("/") || target.Contains(".."))return false;
            foreach(string part in target.Substring(3).Split('\\'))
                if(part.Length==0 || part.EndsWith(".") || part.EndsWith(" "))return false;
            string file=Path.GetFileName(target).ToLowerInvariant();
#if !NETWORK_PROBE
            if(target.Equals(System.Windows.Forms.Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))return false;
#endif
            return !file.StartsWith("autonaut") && file!="svchost.exe" && file!="lsass.exe" && file!="services.exe" && file!="wininit.exe";
        }
        internal static byte[] Descriptor(string service){
            if(!Safe("svc:"+service) || (int)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\"+service,"ServiceSidType",0)==0)
                throw new InvalidOperationException("Servicio sin SID habilitado o protegido.");
            var sid=(SecurityIdentifier)new NTAccount("NT SERVICE",service).Translate(typeof(SecurityIdentifier));
            if(!sid.Value.StartsWith("S-1-5-80-"))throw new InvalidOperationException("SID de servicio no válido.");
            var sd=new RawSecurityDescriptor("O:SYG:SYD:(A;;0x1;;;"+sid.Value+")");
            byte[] bytes=new byte[sd.BinaryLength];sd.GetBinaryForm(bytes,0);return bytes;
        }
        internal void Apply(IEnumerable<string> targets){
            if(!LayoutValid())throw new PlatformNotSupportedException();
            if(engine==IntPtr.Zero){
                var session=new Session{name="AutoNauta",flags=1,timeout=2000};
                Check(FwpmEngineOpen0(IntPtr.Zero,10,IntPtr.Zero,ref session,out engine));
                var layer=new Sublayer{key=key,name="AutoNauta · Perfiles",weight=32768};
                try{Check(FwpmSubLayerAdd0(engine,ref layer,IntPtr.Zero));}catch{Dispose();throw;}
            }
            var next=new List<ulong>();
            Check(FwpmTransactionBegin0(engine,0));
            try{
                foreach(ulong id in ids)Check(FwpmFilterDeleteById0(engine,id));
                foreach(string target in targets){
                    try{Add(target,next);}catch(Exception e){throw new InvalidOperationException(target+"\n"+e.Message);}
                }
                Check(FwpmTransactionCommit0(engine));ids=next;
            }catch{FwpmTransactionAbort0(engine);throw;}
        }
        void Add(string target,List<ulong> next){
            if(!Safe(target))throw new InvalidOperationException("Destino protegido o no válido.");
            bool service=target.StartsWith("svc:"),package=target.StartsWith("pkg:");
            IntPtr blob=IntPtr.Zero,condition=Marshal.AllocHGlobal(40);
            GCHandle pinned=new GCHandle();
            try{
                if(package){
                    var sid=new SecurityIdentifier(target.Substring(4));
                    var data=new byte[sid.BinaryLength];sid.GetBinaryForm(data,0);
                    pinned=GCHandle.Alloc(data,GCHandleType.Pinned);blob=pinned.AddrOfPinnedObject();
                }else if(service){
                    byte[] sd=Descriptor(target.Substring(4));pinned=GCHandle.Alloc(sd,GCHandleType.Pinned);
                    blob=Marshal.AllocHGlobal(16);
                    Marshal.StructureToPtr(new Blob{length=sd.Length,data=pinned.AddrOfPinnedObject()},blob,false);
                }else{
                    if(!LocalFile(target))throw new FileNotFoundException("Ejecutable no encontrado.");
                    Check(FwpmGetAppIdFromFileName0(target,out blob));
                }
                Marshal.StructureToPtr(new Condition{field=package?Package:service?User:App,value=new Value{type=package?13:service?14:12,data=blob}},condition,false);
                foreach(Guid layer in Layers){
                    var filter=new Filter{name="AutoNauta · "+Path.GetFileName(target),layer=layer,sublayer=key,count=1,conditions=condition,action=0x1001};
                    ulong id;Check(FwpmFilterAdd0(engine,ref filter,IntPtr.Zero,out id));next.Add(id);
                }
            }finally{
                Marshal.FreeHGlobal(condition);
                if(service)Marshal.FreeHGlobal(blob);else if(!package && blob!=IntPtr.Zero)FwpmFreeMemory0(ref blob);
                if(pinned.IsAllocated)pinned.Free();
            }
        }
        public void Dispose(){if(engine!=IntPtr.Zero)FwpmEngineClose0(engine);engine=IntPtr.Zero;ids.Clear();}
    }
}