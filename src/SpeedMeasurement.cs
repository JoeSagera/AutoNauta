using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace NautaReconnect {
    internal static class ConnectionKind {
        internal static string Mobile(uint flags){
            if((flags&192)!=0)return "5G";
            if((flags&32)!=0)return "4G / LTE";
            if((flags&(28|0x3E0000))!=0)return "3G";
            if((flags&3)!=0)return "2G";
            return "Móvil";
        }
        static object Property(object obj,string name){return obj.GetType().GetProperty(name).GetValue(obj,null);}
        internal static string Detect(){
            int type=0;
            try{
                var api=Type.GetType("Windows.Networking.Connectivity.NetworkInformation, Windows.Networking.Connectivity, ContentType=WindowsRuntime");
                var profile=api.GetMethod("GetInternetConnectionProfile").Invoke(null,null);
                if(profile!=null){
                    type=Convert.ToInt32(Property(Property(profile,"NetworkAdapter"),"IanaInterfaceType"));
                    if((bool)Property(profile,"IsWwanConnectionProfile")){
                        var mobile=Property(profile,"WwanConnectionProfileDetails");
                        return Mobile(Convert.ToUInt32(mobile.GetType().GetMethod("GetCurrentDataClass").Invoke(mobile,null)));
                    }
                    if(type==71 || (bool)Property(profile,"IsWlanConnectionProfile"))return "Wi-Fi";
                }
            }catch(Exception){}
            if(type==243 || type==244)return "Móvil";
            try{
                var links=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up &&
                    RateMonitor.IsPhysical(n.NetworkInterfaceType,n.Description) && n.GetIPProperties().GatewayAddresses.Count>0)
                    .Select(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211?"Wi-Fi":"Ethernet").Distinct().ToArray();
                if(links.Length==1)return links[0]+(type==53 || type==131 || type==23?" · virtual":"");
                if(type==6)return "Ethernet";
                if(links.Length>1)return "Varias redes";
            }catch(Exception){}
            return type==53 || type==131?"Virtual / VPN":"Desconocida";
        }
    }

    internal sealed class SpeedRecord {
        public string Date {get;set;}
        public string Link {get;set;}
        public bool Short {get;set;}
        public int Down {get;set;}
        public int Up {get;set;}
        public int Latency {get;set;}
        public int Jitter {get;set;}
        public int Bytes {get;set;}
        internal string Mode {get{return Short?"Breve":"Normal";}}
        internal string Describe(){
            return Date+" | "+Link+" | "+Mode+" | ↓ "+Down+" kb/s | ↑ "+Up+" kb/s | HTTPS "+Latency+" ms | variación "+Jitter+" ms";
        }
    }

    internal sealed class SpeedLog {
        readonly string file;
        internal List<SpeedRecord> Items {get;private set;}
        internal SpeedLog(string directory){
            file=Path.Combine(directory,"velocidad.json");
            Items=new List<SpeedRecord>();
            if(!File.Exists(file))return;
            var saved=new JavaScriptSerializer().Deserialize<List<SpeedRecord>>(File.ReadAllText(file));
            if(saved==null || saved.Any(x=>x==null || x.Down<=0 || x.Up<=0 || x.Latency<0 || x.Jitter<0 ||
                String.IsNullOrEmpty(x.Date) || String.IsNullOrEmpty(x.Link)))throw new InvalidDataException("Revisa velocidad.json.");
            Items=saved.Take(100).ToList();
        }
        internal void Add(SpeedRecord result){
            Save(new[]{result}.Concat(Items).Take(100).ToList());
        }
        internal void Clear(){Save(new List<SpeedRecord>());}
        void Save(List<SpeedRecord> data){
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(temp,new JavaScriptSerializer().Serialize(data));
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                Items=data;
            }finally{try{File.Delete(temp);}catch(IOException){}}
        }
    }

    internal sealed class SpeedMeasurement {
        const string Host="https://speed.cloudflare.com/";
        readonly CancellationToken token;
        readonly Action<string> report;
        readonly string group="AutoNautaSpeed-"+Guid.NewGuid().ToString("N");
        int transferred;
        internal SpeedMeasurement(CancellationToken cancel,Action<string> progress){token=cancel;report=progress;}
        void Request(bool upload,int size){
            token.ThrowIfCancellationRequested();
            var req=(HttpWebRequest)WebRequest.Create(Host+(upload?"__up":"__down")+"?bytes="+size+"&id="+Guid.NewGuid().ToString("N"));
            req.ConnectionGroupName=group;req.AllowAutoRedirect=false;req.Timeout=30000;req.ReadWriteTimeout=30000;
            req.Headers[HttpRequestHeader.CacheControl]="no-cache";
            req.UserAgent="AutoNauta/NetworkTest";
            req.ServicePoint.Expect100Continue=false;
            using(token.Register(req.Abort)){
                if(upload){
                    req.Method="POST";req.ContentType="application/octet-stream";req.ContentLength=size;req.AllowWriteStreamBuffering=false;
                    byte[] chunk=new byte[Math.Min(16384,size)];
                    new Random().NextBytes(chunk);
                    using(var stream=req.GetRequestStream())for(int left=size;left>0;left-=chunk.Length){
                        token.ThrowIfCancellationRequested();stream.Write(chunk,0,Math.Min(left,chunk.Length));
                    }
                }
                using(var response=(HttpWebResponse)req.GetResponse())
                using(var stream=response.GetResponseStream()){
                    if(response.StatusCode!=HttpStatusCode.OK || response.ContentType.StartsWith("text/html",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Respuesta inesperada del servidor de medición.");
                    var buffer=new byte[16384];int received=0,n;
                    while((n=stream.Read(buffer,0,buffer.Length))>0){
                        token.ThrowIfCancellationRequested();received+=n;
                        if(received>(upload?65536:size))throw new InvalidDataException("Tamaño de respuesta inesperado.");
                    }
                    if(!upload && received!=size)throw new InvalidDataException("Descarga incompleta.");
                }
            }
        }
        internal static int Rate(int bytes,double elapsed){
            return Math.Max(1,(int)Math.Round(bytes*8.0/Math.Max(1,elapsed)));
        }
        internal static int Variation(double[] samples){
            return (int)Math.Round(samples.Skip(1).Select((x,i)=>Math.Abs(x-samples[i])).Average());
        }
        // Both streams share the same stopwatch and byte budget. Count only completed transfers.
        double Pair(bool upload,int bytes){
            var clock=Stopwatch.StartNew();
            Parallel.Invoke(new ParallelOptions{CancellationToken=token},()=>Request(upload,bytes/2),()=>Request(upload,bytes-bytes/2));
            clock.Stop();transferred+=bytes;
            return clock.Elapsed.TotalMilliseconds;
        }
        int Direction(bool upload,bool brief){
            int cap=(upload?128:512)*1024;
            if(brief)return Rate(cap,Pair(upload,cap));
            int pilot=upload?32768:131072;
            double elapsed=Pair(upload,pilot);
            int size=(int)Math.Min(cap*16-pilot,Math.Max(pilot,pilot*4000.0/Math.Max(1,elapsed)));
            return Rate(size,Pair(upload,size));
        }
        internal SpeedRecord Run(bool brief){
            var result=new SpeedRecord{Short=brief,Link=ConnectionKind.Detect()};
            try{
                report("Preparando conexiones HTTPS…");Pair(false,0);
                var samples=new double[5];
                for(int i=0;i<samples.Length;i++){
                    report("Latencia HTTPS  ·  "+(i+1)+" de 5");
                    var timer=Stopwatch.StartNew();Request(false,0);samples[i]=timer.Elapsed.TotalMilliseconds;
                }
                result.Latency=(int)Math.Round(samples.OrderBy(x=>x).ElementAt(2));result.Jitter=Variation(samples);
                report("Midiendo bajada…");result.Down=Direction(false,brief);
                report("↓ "+result.Down+" kb/s  ·  Midiendo subida…");result.Up=Direction(true,brief);
                token.ThrowIfCancellationRequested();
                if(ConnectionKind.Detect()!=result.Link)result.Link="Cambio de red";
                result.Date=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");result.Bytes=transferred;
                return result;
            }finally{ServicePointManager.FindServicePoint(new Uri(Host)).CloseConnectionGroup(group);}
        }
    }
}
