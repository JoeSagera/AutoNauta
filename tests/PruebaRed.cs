using System;
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using NautaReconnect;

// Opt-in elevated integration test. The only filter target is this test executable.
class PruebaRed {
    static void Exchange(IPAddress address){
        var listener=new TcpListener(address,0);
        listener.Start();
        try{
            using(var client=new TcpClient(address.AddressFamily)){
                client.Connect(address,((IPEndPoint)listener.LocalEndpoint).Port);
                using(var server=listener.AcceptTcpClient()){
                    server.ReceiveTimeout=2000;
                    client.GetStream().Write(new byte[16384],0,16384);
                    if(server.GetStream().ReadByte()<0)throw new Exception("EOF");
                }
            }
        }finally{listener.Stop();}
    }
    static bool Denied(IPAddress address){
        try{Exchange(address);return false;}
        catch(SocketException e){if(e.SocketErrorCode==SocketError.AccessDenied)return true;throw;}
    }
    static int Main(){
        string log=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"PruebaRed.log");
        try{
            bool created;
            using(var mutex=new Mutex(false,@"Global\AutoNauta.Network.318857b5",out created)){
                if(!created)return 2;
                using(var trace=new TrafficTrace())using(var filters=new NetworkFilters()){
                    trace.Start();
                    File.WriteAllText(log,"ETW "+(trace.Error??"OK")+"\r\n");
                    var self=Process.GetCurrentProcess();
                    string path=self.MainModule.FileName;
                    Exchange(IPAddress.Loopback);Exchange(IPAddress.IPv6Loopback);
                    Thread.Sleep(2400);
                    Traffic t;
                    bool measured=trace.Read().TryGetValue(self.Id,out t) && t.Up>0 && t.Down>0;
                    File.AppendAllText(log,"Bytes "+(measured?t.Down+" / "+t.Up:"sin muestra")+"\r\n");
                    filters.Apply(new[]{path});
                    bool v4=Denied(IPAddress.Loopback),v6=Denied(IPAddress.IPv6Loopback);
                    File.AppendAllText(log,"Bloqueo IPv4 "+v4+" IPv6 "+v6+"\r\n");
                    try{filters.Apply(new[]{"invalid"});throw new Exception("Protección");}catch(InvalidOperationException){}
                    bool kept=Denied(IPAddress.Loopback);
                    filters.Apply(new string[0]);Exchange(IPAddress.Loopback);
                    filters.Apply(new[]{path});filters.Dispose();
                    Exchange(IPAddress.Loopback);Exchange(IPAddress.IPv6Loopback);
                    File.AppendAllText(log,"Reversión "+kept+" · Acceso restaurado OK\r\n");
                    return measured && v4 && v6 && kept?0:1;
                }
            }
        }catch(Exception e){File.AppendAllText(log,e.ToString());return 1;}
    }
}
