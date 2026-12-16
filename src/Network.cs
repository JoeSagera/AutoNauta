using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Net.Security;
using System.Security.Authentication;
using System.Threading.Tasks;
namespace NautaReconnect {
    public sealed class PageResponse { public Uri Uri; public int Code; public string Body; public int? ConnectMs; }
    public sealed class NetworkFailure : Exception {
        public bool Blocked, Certificate;
        public NetworkFailure(string message,Exception inner):base(message,inner) {
            bool timeout=false;
            for(Exception e=inner;e!=null;e=e.InnerException) {
                if(e is RequestTimeoutException)timeout=true;
                var socket=e as SocketException; if(socket!=null && socket.SocketErrorCode==SocketError.AccessDenied) Blocked=true;
                var web=e as WebException; if(web!=null && (web.Status==WebExceptionStatus.TrustFailure||web.Status==WebExceptionStatus.SecureChannelFailure)) Certificate=true;
                if(e is AuthenticationException) Certificate=true;
            }
            if(timeout)Certificate=false;
        }
    }
    public static class Networks {
        public static readonly AddressCache Addresses=new AddressCache(ResolveFresh,RateMonitor.NowSeconds);
        public static bool PhysicalReady(){
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
                if(nic.OperationalStatus!=OperationalStatus.Up||!RateMonitor.IsPhysical(nic.NetworkInterfaceType,nic.Description))continue;
                try{
                    var ip=nic.GetIPProperties();
                    if(ip.UnicastAddresses.Any(x=>x.Address.AddressFamily==AddressFamily.InterNetwork&&!x.Address.Equals(IPAddress.Any)&&!x.Address.ToString().StartsWith("169.254."))&&
                       ip.GatewayAddresses.Any(x=>x.Address.AddressFamily==AddressFamily.InterNetwork&&!x.Address.Equals(IPAddress.Any)))return true;
                }catch(NetworkInformationException){/* An adapter can disappear while Windows reports a topology change. */}
            }
            return false;
        }
        static bool Tunnel(NetworkInterface nic) {
            string s=(nic.Name+" "+nic.Description).ToLowerInvariant();
            return s.Contains("wireguard")||s.Contains("wintun")||nic.NetworkInterfaceType==NetworkInterfaceType.Tunnel;
        }
        // Real Ethernet, then real Wi-Fi. The virtual adapter of a LAN-style VPN also
        // reports Ethernet and a gateway, so it is only a last resort.
        internal static int RouterRank(NetworkInterfaceType type,string description) {
            return (RateMonitor.IsPhysical(type,description)?0:2)+(type==NetworkInterfaceType.Ethernet?0:1);
        }
        public static NetworkLink Router() {
            var found=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up && !Tunnel(n) && n.NetworkInterfaceType!=NetworkInterfaceType.Loopback);
            foreach(var nic in found.OrderBy(n=>RouterRank(n.NetworkInterfaceType,n.Description))) {
                var ip=nic.GetIPProperties(); var local=ip.UnicastAddresses.Select(x=>x.Address).FirstOrDefault(x=>x.AddressFamily==AddressFamily.InterNetwork && !x.ToString().StartsWith("169.254."));
                var gateway=ip.GatewayAddresses.Select(x=>x.Address).FirstOrDefault(x=>x.AddressFamily==AddressFamily.InterNetwork&&!x.Equals(IPAddress.Any));
                if(local!=null&&gateway!=null) return new NetworkLink {Name=nic.Name,LocalIp=local,Gateway=gateway,Index=ip.GetIPv4Properties().Index};
            }
            throw new InvalidOperationException("No se encontró una conexión activa con el router. Comprueba Ethernet o Wi-Fi.");
        }
        public static NetworkLink Vpn() {
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&Tunnel(n))) {
                var ip=nic.GetIPProperties(); var local=ip.UnicastAddresses.Select(x=>x.Address).FirstOrDefault(x=>x.AddressFamily==AddressFamily.InterNetwork&&!x.ToString().StartsWith("169.254."));
                if(local!=null) return new NetworkLink {Name=nic.Name,LocalIp=local,Index=ip.GetIPv4Properties().Index};
            }
            return null;
        }
        public static NetworkLink InternetRoute(IPAddress address) {
            uint index=SocketPath.BestInterface(address);
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType!=NetworkInterfaceType.Loopback&&n.Supports(NetworkInterfaceComponent.IPv4))){
                var properties=nic.GetIPProperties();var ipv4=properties.GetIPv4Properties();
                if(ipv4==null||(uint)ipv4.Index!=index)continue;
                var local=properties.UnicastAddresses.Select(x=>x.Address).FirstOrDefault(x=>x.AddressFamily==AddressFamily.InterNetwork&&!x.ToString().StartsWith("169.254."));
                if(local!=null)return new NetworkLink{Name=nic.Name,LocalIp=local,Index=ipv4.Index};
            }
            return null;
        }
        public static IPAddress[] Resolve(string host,CancellationToken token) {
            return Addresses.Get(host,token);
        }
        static IPAddress[] ResolveFresh(string host,CancellationToken token){
            token.ThrowIfCancellationRequested();
            var task=Task<IPAddress[]>.Factory.FromAsync((callback,state)=>Dns.BeginGetHostAddresses(host,callback,state),Dns.EndGetHostAddresses,null);
            try{if(!task.Wait(3000,token))throw new IOException("La resolución DNS no respondió a tiempo.");return task.Result;}
            catch(AggregateException error){throw new IOException("No se pudo resolver el sitio.",error.GetBaseException());}
            finally{
                if(task.IsCompleted)task.Dispose();
                else task.ContinueWith(completed=>{var ignored=completed.Exception;completed.Dispose();},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
            }
        }
        static int Read16(byte[] b,int pos) { return (b[pos]<<8)|b[pos+1]; }
        static int SkipName(byte[] b,int pos) {
            while(pos<b.Length) { int len=b[pos++]; if(len==0)return pos; if((len&192)==192)return pos+1; if(len>63||pos+len>b.Length)throw new IOException("DNS inválido"); pos+=len; }
            throw new IOException("DNS incompleto");
        }
        public static IPAddress PortalAddress(NetworkLink link,string cached,CancellationToken token) {
            return RouterAddress(link,"secure.etecsa.net",cached,token);
        }
        public static IPAddress RouterAddress(NetworkLink link,string host,string cached,CancellationToken token) {
            token.ThrowIfCancellationRequested();
            try {
                ushort id=(ushort)new Random().Next(1,65535); var data=new MemoryStream();
                data.Write(new byte[]{(byte)(id>>8),(byte)id,1,0,0,1,0,0,0,0,0,0},0,12);
                foreach(string label in host.Split('.')) { byte[] bytes=Encoding.ASCII.GetBytes(label); data.WriteByte((byte)bytes.Length); data.Write(bytes,0,bytes.Length); }
                data.Write(new byte[]{0,0,1,0,1},0,5);
                using(var sock=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)) {
                    SocketPath.Select(sock,link);
                    sock.ReceiveTimeout=2000; sock.SendTimeout=2000; sock.Bind(new IPEndPoint(link.LocalIp,0));
                    using(token.Register(delegate{try{sock.Close();}catch{}})) {
                        sock.Connect(new IPEndPoint(link.Gateway,53)); sock.Send(data.ToArray()); byte[] answer=new byte[4096]; int length=sock.Receive(answer);
                        if(length<12||Read16(answer,0)!=id||(answer[3]&15)!=0)throw new IOException("DNS sin respuesta válida");
                        int p=12; int questions=Read16(answer,4),count=Read16(answer,6);
                        for(int i=0;i<questions;i++){p=SkipName(answer,p)+4;if(p>length)throw new IOException();}
                        for(int i=0;i<count;i++){p=SkipName(answer,p);if(p+10>length)throw new IOException();int type=Read16(answer,p),cls=Read16(answer,p+2),size=Read16(answer,p+8);p+=10;if(p+size>length)throw new IOException();if(type==1&&cls==1&&size==4)return new IPAddress(new byte[]{answer[p],answer[p+1],answer[p+2],answer[p+3]});p+=size;}
                    }
                }
            } catch { token.ThrowIfCancellationRequested(); }
            IPAddress fallback;
            if(IPAddress.TryParse(cached,out fallback)&&fallback.AddressFamily==AddressFamily.InterNetwork)return fallback;
            throw new IOException("No se pudo resolver el portal mediante el router.");
        }
    }
    internal interface IPortalClient {
        PageResponse Get(CancellationToken token);
        PageResponse Login(PortalPage page,string user,string password,CancellationToken token);
        PageResponse QueryAccount(PortalPage page,string user,string password,CancellationToken token);
        PageResponse GetLeftTime(NautaSession session,CancellationToken token);
        PageResponse Logout(NautaSession session,CancellationToken token);
    }
    public sealed class PortalClient : IPortalClient {
        readonly CookieContainer cookies=new CookieContainer();
        readonly NetworkLink router;
        readonly IPAddress portal;
        public static readonly Uri Home=new Uri("https://secure.etecsa.net:8443/");
        public static bool InformationEndpoint(Uri uri){return PortalParser.Trusted(uri)&&uri.AbsolutePath.Trim('/').Equals("EtecsaQueryServlet",StringComparison.Ordinal);}
        public static bool LogoutEndpoint(Uri uri){return PortalParser.Trusted(uri)&&uri.AbsolutePath.Trim('/').Equals("LogoutServlet",StringComparison.Ordinal);}
        enum Scope{Any,Information,Logout}
        public PortalClient(NetworkLink link,IPAddress target) { router=link; portal=target; }
        public PageResponse Get(CancellationToken token) { return Send(Home,null,token); }
        public PageResponse Login(PortalPage page,string user,string password,CancellationToken token) {
            if(!page.Login||!PortalParser.Trusted(page.Action)) throw new InvalidOperationException("Formulario no autorizado.");
            var fields=new System.Collections.Generic.Dictionary<string,string>(page.Fields); fields[page.UserField]=user; fields[page.PasswordField]=password;
            token.ThrowIfCancellationRequested();
            return Send(page.Action,PortalParser.Encode(fields),token);
        }
        public PageResponse QueryAccount(PortalPage page,string user,string password,CancellationToken token){
            if(!page.Login)throw new InvalidOperationException("No se reconoció el formulario para consultar la cuenta.");
            var fields=new System.Collections.Generic.Dictionary<string,string>(page.Fields);fields[page.UserField]=user;fields[page.PasswordField]=password;
            token.ThrowIfCancellationRequested();return Send(new Uri(Home,"/EtecsaQueryServlet"),PortalParser.Encode(fields),token,Scope.Information);
        }
        public PageResponse GetLeftTime(NautaSession session,CancellationToken token){
            if(session==null||!session.ValidFor(session.Username))throw new InvalidOperationException("No hay un contador de sesión disponible.");
            var fields=session.QueryFields();
            token.ThrowIfCancellationRequested();return Send(new Uri(Home,"/EtecsaQueryServlet"),PortalParser.Encode(fields),token,Scope.Information);
        }
        // Closes only the session AutoNauta knows. The request never follows a
        // redirect: the caller confirms the result by reading the portal again.
        public PageResponse Logout(NautaSession session,CancellationToken token){
            if(session==null||!session.ValidFor(session.Username))throw new InvalidOperationException("No hay una sesión Nauta conocida para cerrar.");
            var fields=session.LogoutFields();
            token.ThrowIfCancellationRequested();return Send(new Uri(Home,"/LogoutServlet"),PortalParser.Encode(fields),token,Scope.Logout);
        }
        PageResponse Send(Uri uri,string body,CancellationToken token,Scope scope=Scope.Any) {
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){
                deadline.CancelAfter(15000);
                try{return SendRedirects(uri,body,deadline.Token,scope);}
                catch(Exception error){token.ThrowIfCancellationRequested();if(deadline.IsCancellationRequested)throw new NetworkFailure("El portal no respondió a tiempo.",new RequestTimeoutException(error));throw;}
            }
        }
        PageResponse SendRedirects(Uri uri,string body,CancellationToken token,Scope scope){
            for(int redirects=0;redirects<6;redirects++) {
                token.ThrowIfCancellationRequested();
                if(!PortalParser.Trusted(uri))throw new InvalidOperationException("Se bloqueó una redirección externa del portal.");
                if(scope==Scope.Logout&&!LogoutEndpoint(uri))throw new InvalidOperationException("El cierre de sesión solo se envía a LogoutServlet.");
                if(scope!=Scope.Logout&&LogoutEndpoint(uri))throw new InvalidOperationException("Solo el cierre explícito puede llamar a LogoutServlet.");
                if(scope==Scope.Information&&!InformationEndpoint(uri))throw new InvalidOperationException("La consulta de tiempo no puede iniciar ni cerrar una sesión de navegación.");
                try {
                    string location; var response=PinnedHttp.Send(uri,portal,router,body,cookies,token,out location);
                    if(scope!=Scope.Logout&&response.Code>=300&&response.Code<=399&&!String.IsNullOrEmpty(location)){
                        uri=new Uri(uri,location);if(response.Code!=307&&response.Code!=308)body=null;continue;
                    }
                    return response;
                }catch(Exception ex){token.ThrowIfCancellationRequested();if(ex is InvalidOperationException)throw;throw new NetworkFailure("No se pudo acceder al portal.",ex);}
            }
            throw new InvalidOperationException("El portal redirigió demasiadas veces.");
        }
    }
    public sealed class ConnectionCheck {
        public bool Connected;
        public NetworkLink Interface;
        public bool DnsFailed;
        public int? LatencyMs;
        public string LatencyHost;
        public IPAddress ProbeAddress;
    }
    public static class Connectivity {
        static readonly object probeGate=new object();
        static readonly System.Collections.Generic.Dictionary<string,string> probeAddresses=new System.Collections.Generic.Dictionary<string,string>();
        static void Remember(Uri uri,IPAddress address){lock(probeGate)probeAddresses[uri.Host]=address.ToString();}
        public static bool CheckRouter(NetworkLink router,CancellationToken token){
            // DNS through the router can fail during an expired Nauta session.
            // The last probe address is only a fallback; HTTPS still validates its host.
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){
                deadline.CancelAfter(12000);
                try{return CheckCurrent(delegate(string host,CancellationToken cancel){string cached;lock(probeGate)probeAddresses.TryGetValue(host,out cached);return new[]{Networks.RouterAddress(router,host,cached??"",cancel)};},address=>router,
                    delegate(Uri uri,IPAddress address,NetworkLink link,CancellationToken cancel){string location;return PinnedHttp.Send(uri,address,link,null,new CookieContainer(),cancel,out location,4000);},deadline.Token).Connected;}
                catch(OperationCanceledException){token.ThrowIfCancellationRequested();return false;}
            }
        }
        public static ConnectionCheck CheckCurrent(CancellationToken token,System.Collections.Generic.List<string> trace=null){
            return CheckCurrent(Networks.Resolve,Networks.InternetRoute,delegate(Uri uri,IPAddress address,NetworkLink link,CancellationToken cancellation){
                string redirect;return PinnedHttp.Send(uri,address,link,null,new CookieContainer(),cancellation,out redirect,5000);
            },token,trace);
        }
        // Follow the route Windows currently uses for each public probe. The
        // Nauta portal still uses the independent physical-router path.
        // A healthy first probe answers well within this; past it, the second
        // probe starts too, so a dead route costs one timeout instead of two.
        internal const int ProbeStaggerMs=1200;
        internal static ConnectionCheck CheckCurrent(Func<string,CancellationToken,IPAddress[]> resolve,Func<IPAddress,NetworkLink> route,Func<Uri,IPAddress,NetworkLink,CancellationToken,PageResponse> send,CancellationToken token,System.Collections.Generic.List<string> trace=null){
            token.ThrowIfCancellationRequested();
            var traceGate=new object();
            Action<string> note=text=>{if(trace!=null)lock(traceGate)trace.Add(text);};
            var group=CancellationTokenSource.CreateLinkedTokenSource(token);
            Func<int,Task<ConnectionCheck>> launch=index=>Task.Factory.StartNew(()=>Probe(index,resolve,route,send,group.Token,note),CancellationToken.None,TaskCreationOptions.None,TaskScheduler.Default);
            var pending=new System.Collections.Generic.List<Task<ConnectionCheck>>{launch(0)};bool second=false;
            int dnsFailures=0;
            try{
                while(pending.Count>0){
                    int done=Task.WaitAny(pending.ToArray(),second?Timeout.Infinite:ProbeStaggerMs,token);
                    if(done<0){pending.Add(launch(1));second=true;continue;}
                    var finished=pending[done];pending.RemoveAt(done);
                    if(finished.Status==TaskStatus.RanToCompletion&&finished.Result.DnsFailed)dnsFailures++;
                    if(finished.Status==TaskStatus.RanToCompletion&&finished.Result.Connected){token.ThrowIfCancellationRequested();return finished.Result;}
                    if(!second){pending.Add(launch(1));second=true;}
                }
            }finally{
                group.Cancel();
                // Probes still running stop on the canceled token; release the source after them.
                if(pending.Count==0)group.Dispose();
                else Task.Factory.ContinueWhenAll(pending.ToArray(),all=>{foreach(var t in all){var ignored=t.Exception;}group.Dispose();},CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
            }
            token.ThrowIfCancellationRequested();
            return new ConnectionCheck{DnsFailed=dnsFailures==2};
        }
        static ConnectionCheck Probe(int i,Func<string,CancellationToken,IPAddress[]> resolve,Func<IPAddress,NetworkLink> route,Func<Uri,IPAddress,NetworkLink,CancellationToken,PageResponse> send,CancellationToken token,Action<string> note){
            string[] urls={"https://www.gstatic.com/generate_204","https://www.msftconnecttest.com/connecttest.txt"};
            token.ThrowIfCancellationRequested();Uri uri=new Uri(urls[i]);
            bool resolved=false;
            try{
                foreach(var address in resolve(uri.Host,token).Where(a=>a.AddressFamily==AddressFamily.InterNetwork).Take(2)){
                    resolved=true;
                    try{
                        token.ThrowIfCancellationRequested();var link=route(address);if(link==null)continue;
                        Remember(uri,address);
                        var response=send(uri,address,link,token);token.ThrowIfCancellationRequested();
                        if(IsExpected(i,response.Code,response.Body)){
                            note("Prueba "+i+": correcta");
                            return new ConnectionCheck{Connected=true,Interface=link,LatencyMs=response.ConnectMs,LatencyHost=uri.Host,ProbeAddress=address};
                        }
                        note("Prueba "+i+": respuesta no confirmada");
                    }catch(Exception ex){token.ThrowIfCancellationRequested();note("Prueba "+i+": "+ex.GetType().Name);}
                }
            }catch(Exception ex){token.ThrowIfCancellationRequested();note("Prueba "+i+": "+ex.GetType().Name);}
            Networks.Addresses.Invalidate(uri.Host);
            return new ConnectionCheck{DnsFailed=!resolved};
        }
        public static bool Verify(NetworkLink vpn,CancellationToken token) {
            return Verify(vpn,token,null);
        }
        public static bool Verify(NetworkLink vpn,CancellationToken token,System.Collections.Generic.List<string> trace) {
            if(vpn==null)return false;
            string[] urls={"https://www.gstatic.com/generate_204","https://www.msftconnecttest.com/connecttest.txt"};
            for(int i=0;i<urls.Length;i++) {
                token.ThrowIfCancellationRequested();
                try{
                    Uri uri=new Uri(urls[i]); var addresses=Networks.Resolve(uri.Host,token).Where(a=>a.AddressFamily==AddressFamily.InterNetwork).ToList();
                    if(addresses.Count==0||addresses.Any(a=>SocketPath.BestInterface(a)!=(uint)vpn.Index)){Networks.Addresses.Invalidate(uri.Host);if(trace!=null)trace.Add("Prueba "+i+": DNS sin IPv4 o ruta fuera de la interfaz VPN "+vpn.Index);continue;}
                    foreach(var address in addresses.Take(2)){
                        try{
                            string location;var response=PinnedHttp.Send(uri,address,vpn,null,new CookieContainer(),token,out location,5000);
                            if(IsExpected(i,response.Code,response.Body)){if(trace!=null)trace.Add("Prueba "+i+": correcta");return true;}
                            if(trace!=null)trace.Add("Prueba "+i+": HTTP "+response.Code+" no coincide con la respuesta esperada.");
                        }catch(Exception ex){token.ThrowIfCancellationRequested();if(trace!=null)trace.Add("Prueba "+i+": "+ex.GetType().Name);}
                    }
                    Networks.Addresses.Invalidate(uri.Host);
                }catch(Exception ex){token.ThrowIfCancellationRequested();if(trace!=null)trace.Add("Prueba "+i+": "+ex.GetType().Name+" "+ex.Message);}
            }
            return false;
        }
        public static bool IsExpected(int endpoint,int code,string body){return endpoint==0?code==204&&body.Length==0:code==200&&body.Trim()=="Microsoft Connect Test";}
    }
}
