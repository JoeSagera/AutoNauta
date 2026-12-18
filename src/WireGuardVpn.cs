using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;

namespace NautaReconnect {
    internal sealed class TunnelInfo {
        internal string Name;
        internal bool Running,Managed,Local;
        internal long Received=-1,Sent=-1,Handshake=-1;
        internal string LastContact {
            get{
                if(!Running || Handshake<0)return "—";
                if(Handshake==0)return "Sin intercambio";
                long age=Math.Max(0,DateTimeOffset.UtcNow.ToUnixTimeSeconds()-Handshake);
                return age<60?age+" s":age<3600?age/60+" min":age/3600+" h";
            }
        }
        internal static string Volume(long n){
            if(n<0)return "—";
            double value=n;int i=0;
            while(value>=1024 && i<4){value/=1024;i++;}
            return value.ToString("0.##")+" "+new[]{"B","KiB","MiB","GiB","TiB"}[i];
        }
    }

    // Uses the official client and its DPAPI store. No private-key or full dump queries.
    internal static class WireGuardVpn {
        const string Prefix="WireGuardTunnel$",Extension=".conf.dpapi";
        internal static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WireGuard");
        internal static readonly string Store=Path.Combine(Root,"Data","Configurations");
        internal static readonly string Manager=Path.Combine(Root,"wireguard.exe");
        static readonly string Wg=Path.Combine(Root,"wg.exe");
        internal static bool Installed {get{return File.Exists(Manager) && File.Exists(Wg);}}
        // Adapted from WireGuard for Windows conf/name.go (MIT, see docs/WireGuard-LICENSE.txt).
        internal static bool Valid(string name){
            return !String.IsNullOrEmpty(name) && Regex.IsMatch(name,@"\A[A-Za-z0-9_=+.-]{1,32}\z") &&
                !name.StartsWith(".") && !name.EndsWith(".") && !Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        internal static TunnelInfo[] Read(bool privileged){
            var tunnels=new Dictionary<string,TunnelInfo>(StringComparer.OrdinalIgnoreCase);

            if(privileged){
                foreach(var folder in new[]{Store,VpnVault.Folder}){
                if(!Directory.Exists(folder))continue;
                if(folder==VpnVault.Folder)VpnVault.CheckStore();
                foreach(var path in Directory.GetFiles(folder,"*"+Extension)){
                    string file=Path.GetFileName(path);
                    string name=file.Substring(0,file.Length-Extension.Length);
                    if(file.EndsWith(Extension,StringComparison.Ordinal) && Valid(name) && (folder==Store || NetworkFilters.LocalFile(path)))
                        tunnels[name]=new TunnelInfo{Name=name,Managed=true,Local=folder==VpnVault.Folder};
                }
                }
            }
            foreach(var svc in ServiceController.GetServices())using(svc){
                if(!svc.ServiceName.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase))continue;
                string name=svc.ServiceName.Substring(Prefix.Length);
                if(!Valid(name))continue;
                TunnelInfo tunnel;
                if(!tunnels.TryGetValue(name,out tunnel))tunnels[name]=tunnel=new TunnelInfo{Name=name};
                tunnel.Running=svc.Status!=ServiceControllerStatus.Stopped;
            }
            foreach(var network in NetworkInterface.GetAllNetworkInterfaces()){
                TunnelInfo tunnel;
                if(!tunnels.TryGetValue(network.Name,out tunnel) || !tunnel.Running)continue;
                try{
                    var stats=network.GetIPStatistics();tunnel.Received=stats.BytesReceived;tunnel.Sent=stats.BytesSent;
                }catch(NetworkInformationException){}
            }
            if(privileged)foreach(var t in tunnels.Values.Where(x=>x.Running)){
                try{t.Handshake=Latest(Execute(t.Local?VpnVault.Tool:Wg,"show \""+t.Name+"\" latest-handshakes"));}
                catch(Exception){t.Handshake=-1;}
            }
            return tunnels.Values.OrderByDescending(x=>x.Running).ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToArray();
        }
        internal static long Latest(string text){
            long latest=-1;
            foreach(string line in text.Split('\n')){
                string[] pair=line.Trim().Split('\t');long seconds;
                if(pair.Length==2 && Int64.TryParse(pair[1],out seconds) && seconds>=0)latest=Math.Max(latest,seconds);
            }
            return latest;
        }
        internal static void ValidateChange(TunnelInfo[] snapshot,string name,bool enable){
            if(!Valid(name))throw new InvalidDataException("Nombre de túnel incorrecto.");
            var target=snapshot.FirstOrDefault(x=>x.Name==name && x.Managed);
            if(target==null)throw new InvalidOperationException("Selecciona un túnel guardado en WireGuard.");
            if(target.Running==enable)throw new InvalidOperationException("El estado cambió. Actualiza la lista.");
            if(enable && snapshot.Any(x=>x.Running))throw new InvalidOperationException("Ya hay un túnel activo. Desconéctalo antes de iniciar otro.");
        }
        internal static void Change(string name,bool enable){
            var snapshot=Read(true);ValidateChange(snapshot,name,enable);
            var local=snapshot.Any(t=>t.Name==name && t.Local);
            var path=Path.Combine(local?VpnVault.Folder:Store,name+Extension);
            Execute(local?VpnVault.Engine:Manager,enable?"/installtunnelservice \""+path+"\"":"/uninstalltunnelservice \""+name+"\"");
            for(int attempt=0;attempt<16;attempt++){
                Thread.Sleep(250);
                if(Read(false).Any(x=>x.Running && x.Name==name)==enable)return;
            }
            throw new InvalidOperationException("WireGuard no confirmó el cambio. Actualiza el estado.");
        }
        static string Execute(string binary,string args){
            VpnVault.Verify(binary);
            var start=new ProcessStartInfo(binary,args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(binary),RedirectStandardOutput=true,RedirectStandardError=true};
            using(var process=Process.Start(start)){
                var output=process.StandardOutput.ReadToEndAsync();
                var error=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(12000))throw new System.TimeoutException("WireGuard sigue ocupado. Comprueba el estado antes de reintentar.");
                if(process.ExitCode!=0)throw new InvalidOperationException("WireGuard rechazó la operación. Revisa el registro del cliente oficial.");
                error.Wait();return output.Result;
            }
        }
    }
}