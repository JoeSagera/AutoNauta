using System;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace NautaReconnect {
    // Only this helper needs elevation. It has no UI, clipboard, credentials or
    // profile files. The pipe closing also closes the dynamic WFP session.
    internal sealed class NetworkWorker:IDisposable {
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out int id);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out int id);
        readonly object gate=new object();
        NamedPipeServerStream pipe;
        BinaryReader read;
        BinaryWriter write;
        internal string Error="Medición pendiente";
        internal bool Lost,PolicyLost;
        internal bool Connected {get{return pipe!=null && pipe.IsConnected;}}
        internal void Start(){lock(gate)Connect();}
        void Connect(){
            if(Connected)return;
            Dispose();
            string name="AutoNauta-"+Guid.NewGuid().ToString("N");
            int id=Process.GetCurrentProcess().Id;
            var access=new PipeSecurity();
            access.SetAccessRuleProtection(true,false);
            access.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,System.Security.AccessControl.AccessControlType.Allow));
            pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,8192,8192,access);
            try{
                var ready=pipe.BeginWaitForConnection(null,null);
                using(var child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--network-worker "+id+" "+name){
                    UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Environment.SystemDirectory
                })){
                    if(!ready.AsyncWaitHandle.WaitOne(10000))throw new IOException("No respondió el auxiliar de red.");
                    pipe.EndWaitForConnection(ready);
                    int pid;
                    if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out pid) || pid!=child.Id)throw new IOException("Identidad de proceso incorrecta.");
                }
                read=new BinaryReader(pipe,Encoding.UTF8,true);write=new BinaryWriter(pipe,Encoding.UTF8,true);
                string result=read.ReadString();
                if(result!="OK")throw new IOException(result);
                Error=null;PolicyLost=false;
            }catch{Dispose();throw;}
        }
        internal TunnelInfo[] Vpn(string name=null,bool enable=false,byte[] config=null){
            lock(gate){
                Connect();
                write.Write((byte)(config!=null?5:name==null?3:4));
                if(config!=null){write.Write(name);write.Write(config.Length);write.Write(config);}
                else if(name!=null){write.Write(name);write.Write(enable);}
                write.Flush();
                string error=read.ReadString();
                if(error!="")throw new InvalidOperationException(error);
                var tunnels=new TunnelInfo[Count(read)];
                for(int i=0;i<tunnels.Length;i++)tunnels[i]=new TunnelInfo{Name=read.ReadString(),Running=read.ReadBoolean(),
                    Managed=read.ReadBoolean(),Local=read.ReadBoolean(),Received=read.ReadInt64(),Sent=read.ReadInt64(),Handshake=read.ReadInt64()};
                return tunnels;
            }
        }
        internal Dictionary<int,Traffic> Read(){
            lock(gate){
                var result=new Dictionary<int,Traffic>();
                if(!Connected)return result;
                write.Write((byte)1);write.Flush();
                string error=read.ReadString();Error=error==""?null:error;
                Lost=read.ReadBoolean();PolicyLost=read.ReadBoolean();
                int count=read.ReadInt32();
                for(int i=0;i<count;i++)result.Add(read.ReadInt32(),new Traffic{Down=read.ReadInt64(),Up=read.ReadInt64()});
                return result;
            }
        }
        internal string Apply(string[] blocks,QosRule[] rules){
            lock(gate){
                if(!Connected)throw new IOException("Vuelve a activar el control de red.");
                write.Write((byte)2);write.Write(blocks.Length);
                foreach(string key in blocks)write.Write(key);
                write.Write(rules.Length);
                foreach(var item in rules){write.Write(item.Path);write.Write(item.Dscp);write.Write(item.Kbps);}
                write.Flush();
                bool success=read.ReadBoolean();string result=read.ReadString();
                if(!success)throw new InvalidOperationException(result);
                PolicyLost=false;
                return result;
            }
        }
        public void Dispose(){
            lock(gate){
                if(pipe!=null)pipe.Dispose();
                pipe=null;Error="Sin medición · pulsa Actualizar para activar";read=null;write=null;
            }
        }
        internal static int Run(string[] args){
            int parent;Guid nonce;
            if(args.Length!=3 || !Int32.TryParse(args[1],out parent) || !args[2].StartsWith("AutoNauta-") ||
                !Guid.TryParseExact(args[2].Substring(10),"N",out nonce) ||
                !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return 1;
            try{
                using(var client=new NamedPipeClientStream(".",args[2],PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)){
                    client.Connect(5000);
                    int pid;
                    if(!GetNamedPipeServerProcessId(client.SafePipeHandle,out pid) || pid!=parent)return 2;
                    using(var owner=Process.GetProcessById(parent))
                        if(!String.Equals(owner.MainModule.FileName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))return 2;
                    using(var input=new BinaryReader(client))
                    using(var output=new BinaryWriter(client)){
                        bool created;
#if NETWORK_PROBE
                        const string name=@"Local\AutoNauta.Test.Network";
#else
                        const string name=@"Global\AutoNauta.Network.318857b5";
#endif
                        using(var mutex=new Mutex(false,name,out created)){
                            if(!created){output.Write("Cierra el panel de red de la versión anterior y pulsa Actualizar para activar la medición.");return 3;}
                            Serve(input,output);
                        }
                    }
                }
            }catch(IOException){}catch(Exception){return 4;}
            return 0;
        }
        static int Count(BinaryReader reader){
            int n=reader.ReadInt32();if(n<0 || n>8192)throw new InvalidDataException();return n;
        }
        // BinaryWriter's UTF-8 length prefix, bounded before allocating the payload.
        internal static string ReadField(BinaryReader input,int maxBytes){
            int size=0;
            for(int shift=0;shift<=14;shift+=7){
                byte octet=input.ReadByte();
                size|=(octet&127)<<shift;
                if(size>maxBytes)throw new InvalidDataException();
                if((octet&128)!=0)continue;
                byte[] data=input.ReadBytes(size);
                if(data.Length!=size)throw new EndOfStreamException();
                return new UTF8Encoding(false,true).GetString(data);
            }
            throw new InvalidDataException();
        }
        static void Serve(BinaryReader input,BinaryWriter output){
            using(var trace=new TrafficTrace())
            using(var filters=new NetworkFilters()){
                var session=new NetworkQos();
                bool hasQos=false;
                try{
                    bool recording=false;
                    output.Write("OK");output.Flush();
                    while(true){
                        byte command=input.ReadByte();
                        if(command==1){
                            if(!recording){trace.Start();recording=true;}
                            var batch=trace.Read();output.Write(trace.Error??"");output.Write(trace.Lost);
                            output.Write(hasQos && !session.Alive);output.Write(batch.Count);
                            foreach(var entry in batch){output.Write(entry.Key);output.Write(entry.Value.Down);output.Write(entry.Value.Up);}
                        }else if(command==2){
                            var blocks=new string[Count(input)];
                            for(int i=0;i<blocks.Length;i++)blocks[i]=ReadField(input,8192);
                            var rules=new QosRule[Count(input)];
                            for(int i=0;i<rules.Length;i++)rules[i]=new QosRule{Path=ReadField(input,8192),Dscp=input.ReadInt32(),Kbps=input.ReadInt32()};
                            var candidate=new NetworkQos();
                            try{
                                candidate.Start(rules);
                                if(blocks.Length==0)filters.Dispose();else filters.Apply(blocks);
                            }catch(Exception e){
                                candidate.Dispose();output.Write(false);output.Write(e.Message);output.Flush();continue;
                            }
                            session.Dispose();
                            output.Write(true);
                            output.Write(session.Clean?"":"Windows no confirmó la retirada de todas las políticas QoS anteriores.");
                            session=candidate;hasQos=rules.Length>0;
                        }else if(command>=3 && command<=5){
                            try{
                                if(command==4)WireGuardVpn.Change(ReadField(input,32),input.ReadBoolean());
                                if(command==5){
                                    string name=ReadField(input,32);int size=input.ReadInt32();
                                    if(size<=0 || size>65536)return;
                                    byte[] config=input.ReadBytes(size);
                                    try{if(config.Length!=size)return;VpnVault.Import(name,config);}
                                    finally{Array.Clear(config,0,config.Length);}
                                }
                                var tunnels=command==5?new TunnelInfo[0]:WireGuardVpn.Read(true);
                                output.Write("");output.Write(tunnels.Length);
                                foreach(var t in tunnels){
                                    output.Write(t.Name);output.Write(t.Running);output.Write(t.Managed);output.Write(t.Local);
                                    output.Write(t.Received);output.Write(t.Sent);output.Write(t.Handshake);
                                }
                            }catch(Exception e){output.Write(command==5?"No se pudo importar. Comprueba si ya existe el túnel, el formato y el motor instalado.":e.Message);}
                        }else return;
                        output.Flush();
                    }
                }finally{session.Dispose();}
            }
        }
    }
}