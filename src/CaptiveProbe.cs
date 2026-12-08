using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
namespace NautaReconnect {
    public enum CaptiveState { Unknown,Internet,LoginRequired }
    public static class CaptiveProbe {
        // Short, data-free reason for the last answer, written to the activity log
        // when the router does not confirm a Nauta redirect.
        static volatile string lastDetail="Sin consultar.";
        public static string LastDetail{get{return lastDetail;}}
        public static CaptiveState Check(NetworkLink router,CancellationToken token){
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){
                deadline.CancelAfter(6000);return CheckWithinDeadline(router,deadline.Token,token);
            }
        }
        static CaptiveState CheckWithinDeadline(NetworkLink router,CancellationToken token,CancellationToken caller){
            string step="DNS del router";
            try{
                IPAddress target=Networks.RouterAddress(router,"www.msftconnecttest.com","",token);
                step="conexión al puerto 80";
                    using(var client=new TcpClient(new IPEndPoint(router.LocalIp,0)))
                    using(token.Register(delegate{try{client.Close();}catch{}})){
                        SocketPath.Select(client.Client,router);
                        SocketPath.Connect(client,target,80,token,3000);
                        client.ReceiveTimeout=3000;client.SendTimeout=3000;
                        step="respuesta HTTP";
                        using(var stream=client.GetStream()){
                            byte[] request=Encoding.ASCII.GetBytes("GET /connecttest.txt HTTP/1.1\r\nHost: www.msftconnecttest.com\r\nConnection: close\r\nUser-Agent: NautaReconnect/1.0\r\n\r\n");stream.Write(request,0,request.Length);
                            using(var response=new MemoryStream()){byte[] buffer=new byte[1024];int count;
                            while(response.Length<8192&&(count=stream.Read(buffer,0,buffer.Length))>0){response.Write(buffer,0,count);token.ThrowIfCancellationRequested();}
                            string detail;var state=Classify(Encoding.UTF8.GetString(response.ToArray()),out detail);lastDetail=detail;return state;}
                        }
                    }
            }catch(Exception error){
                caller.ThrowIfCancellationRequested();
                lastDetail="Router: falló "+step+(token.IsCancellationRequested?" (tiempo agotado)":" ("+error.GetType().Name+")")+".";
                return CaptiveState.Unknown;
            }
        }
        // True only when the page holds an absolute https://secure.etecsa.net:8443 address.
        internal static bool PointsToPortal(string body){
            if(String.IsNullOrEmpty(body)||body.Length>8192)return false;
            try{
                foreach(System.Text.RegularExpressions.Match match in HtmlRegex.Matches(body,@"https://secure\.etecsa\.net:8443(?=[/""'\s<>;)]|$)(?:/[^\s""'<>\\]*)?",System.Text.RegularExpressions.RegexOptions.IgnoreCase)){
                    Uri uri;if(Uri.TryCreate(WebUtility.HtmlDecode(match.Value),UriKind.Absolute,out uri)&&PortalParser.Trusted(uri))return true;
                }
            }catch(System.Text.RegularExpressions.RegexMatchTimeoutException){}
            return false;
        }
        public static CaptiveState Classify(string response){string detail;return Classify(response,out detail);}
        public static CaptiveState Classify(string response,out string detail){
            int end=response.IndexOf("\r\n\r\n",StringComparison.Ordinal);if(end<0){detail="Router: respuesta HTTP incompleta.";return CaptiveState.Unknown;}
            string[] headers=response.Substring(0,end).Split(new string[]{"\r\n"},StringSplitOptions.None);
            string[] status=headers[0].Split(' ');int code;if(status.Length<2||!status[0].StartsWith("HTTP/1.",StringComparison.Ordinal)||!Int32.TryParse(status[1],out code)){detail="Router: respuesta no HTTP.";return CaptiveState.Unknown;}
            if(code==200&&response.Substring(end+4).Trim()=="Microsoft Connect Test"){detail="Router: Internet disponible.";return CaptiveState.Internet;}
            if(code==200&&PointsToPortal(response.Substring(end+4))){
                // The router answers the Microsoft test URL with its own page that
                // sends the browser to the Nauta portal: the request was intercepted.
                // This only confirms the drop; credentials still go solely to the
                // HTTPS portal after its certificate is validated.
                detail="Router: página que envía al portal Nauta.";return CaptiveState.LoginRequired;
            }
            if(code!=301&&code!=302&&code!=303&&code!=307&&code!=308){detail="Router: HTTP "+code+" sin redirección"+(response.IndexOf("secure.etecsa.net",end,StringComparison.OrdinalIgnoreCase)>=0?" (la página menciona el portal Nauta, pero no su dirección HTTPS exacta).":".");return CaptiveState.Unknown;}
            string location=null;
            for(int i=1;i<headers.Length;i++)if(headers[i].StartsWith("Location:",StringComparison.OrdinalIgnoreCase)){if(location!=null){detail="Router: redirección ambigua.";return CaptiveState.Unknown;}location=headers[i].Substring(9).Trim();}
            Uri uri;if(location!=null&&Uri.TryCreate(location,UriKind.Absolute,out uri)&&PortalParser.Trusted(uri)){detail="Router: redirige al portal Nauta.";return CaptiveState.LoginRequired;}
            // Only scheme, host and port are logged: never the query, which can carry session data.
            detail="Router: HTTP "+code+" redirige a "+(location!=null&&Uri.TryCreate(location,UriKind.Absolute,out uri)?uri.Scheme+"://"+uri.Host+":"+uri.Port:"un destino no válido")+", no reconocido como portal Nauta.";
            return CaptiveState.Unknown;
        }
    }
}
