using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace NautaReconnect {
    internal sealed class QosRule {
        public string Path {get;set;}
        public int Dscp {get;set;}
        public int Kbps {get;set;}
        internal bool Empty {get{return Kbps==0 && Dscp==-1;}}
        internal string Priority {get{return Dscp==46?"Alta":Dscp==8?"Baja":"Normal";}}
        internal string Limit {get{return Kbps==0?"—":Kbps+" kb/s";}}
        internal string Description {get{return Kbps==0?Priority:(Dscp==-1?Limit:Priority+" · "+Limit);}}
        internal void Validate(){
            if(!NetworkFilters.Safe(Path) || Path.StartsWith("svc:") || Path.StartsWith("pkg:") || Path.IndexOfAny(new[]{'*','?','%'})>=0 ||
                (Dscp!=-1 && Dscp!=8 && Dscp!=46) || Kbps<0 || Kbps>10000000)
                throw new InvalidDataException("Ruta, prioridad o límite no válido para QoS.");
        }
    }

    // Separate file for compatibility with the original red.json block lists.
    internal sealed class QosProfiles {
        readonly string file;
        readonly List<Dictionary<string,QosRule>> sets=new List<Dictionary<string,QosRule>>();
        internal Dictionary<string,QosRule> this[int i]{get{return sets[i];}}
        internal QosProfiles(string directory){
            file=Path.Combine(directory,"qos.json");
            var data=File.Exists(file)?new JavaScriptSerializer().Deserialize<QosRule[][]>(File.ReadAllText(file)):
                TrafficProfiles.Names.Select(n=>new QosRule[0]).ToArray();
            if(data!=null && data.Length==3)data=data.Concat(new[]{new QosRule[0]}).ToArray();
            if(data==null || data.Length!=TrafficProfiles.Names.Length)throw new InvalidDataException("qos.json");
            foreach(var list in data){
                var set=new Dictionary<string,QosRule>(StringComparer.OrdinalIgnoreCase);
                foreach(var rule in list){rule.Validate();if(!rule.Empty)set.Add(rule.Path,rule);}
                sets.Add(set);
            }
        }
        internal void Save(int index,QosRule rule){
            rule.Validate();
            var copy=new Dictionary<string,QosRule>(sets[index],StringComparer.OrdinalIgnoreCase);
            if(rule.Empty)copy.Remove(rule.Path);else copy[rule.Path]=rule;
            Replace(index,copy);
        }
        internal void Replace(int index,Dictionary<string,QosRule> copy){
            string json=new JavaScriptSerializer().Serialize(sets.Select((set,i)=>(i==index?copy:set).Values.ToArray()).ToArray());
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(temp,json);
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                sets[index]=copy;
            }finally{try{File.Delete(temp);}catch(IOException){}}
        }
        internal Dictionary<string,QosRule> Effective(int index,HashSet<string> blocked){
            return sets[index].Values.Where(x=>!blocked.Contains(x.Path)).ToDictionary(x=>x.Path,StringComparer.OrdinalIgnoreCase);
        }
    }

    // The PowerShell child owns a unique set of temporary policies. Closing the
    // input pipe (even on a parent crash) releases them in its finally block.
    internal sealed class NetworkQos : IDisposable {
        const string Script=@"
$ErrorActionPreference='Stop'
$WarningPreference='SilentlyContinue'
$ProgressPreference='SilentlyContinue'
$owned=@()
$prefix='AutoNauta-'+[guid]::NewGuid().ToString('N')+'-'
function Reply($s){[Console]::Out.WriteLine($s);[Console]::Out.Flush()}
try {
    Import-Module ($PSHOME+'\Modules\NetQos\NetQos.psd1')
    $json=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::ReadLine()))
    $items=ConvertFrom-Json -InputObject $json
    foreach($item in $items){
        $name=$prefix+$owned.Count
        $params=@{Name=$name;PolicyStore='ActiveStore';NetworkProfile='All';AppPathNameMatchCondition=$item.Path}
        if($item.Dscp -ge 0){$params.DSCPAction=[sbyte]$item.Dscp}
        if($item.Kbps -gt 0){$params.ThrottleRateActionBitsPerSecond=[uint64]$item.Kbps*1000}
        $owned+=$name
        $null=New-NetQosPolicy @params
        $check=Get-NetQosPolicy -Name $name -PolicyStore ActiveStore
        if($check.AppPathNameMatchCondition -ne $item.Path -or
            ($item.Dscp -ge 0 -and $check.DSCPAction -ne $item.Dscp) -or
            ($item.Kbps -gt 0 -and $check.ThrottleRateAction -ne $params.ThrottleRateActionBitsPerSecond)){
            throw ('Windows no confirmó la política para '+$item.Path)
        }
    }
    Reply 'OK'
    $null=[Console]::ReadLine()
} catch {
    Reply ('ERROR '+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($_.Exception.Message)))
} finally {
    $failed=$false
    foreach($name in $owned){
        try{
            $policy=Get-NetQosPolicy -PolicyStore ActiveStore | Where-Object Name -eq $name
            if($policy){Remove-NetQosPolicy -PolicyStore ActiveStore -Name $name -Confirm:$false}
        }catch{$failed=$true}
    }
    try{
        if(@(Get-NetQosPolicy -PolicyStore ActiveStore | Where-Object {$owned -contains $_.Name}).Count){$failed=$true}
    }catch{$failed=$true}
    if($failed){Reply 'CLEANUP_FAILED'}else{Reply 'CLOSED'}
}";
        Process worker;
        internal bool Alive {get{return worker!=null && !worker.HasExited;}}
        internal bool Clean=true;
        internal void Start(IEnumerable<QosRule> rules){
            var items=rules.ToArray();
            if(items.Length==0)return;
            foreach(var item in items){
                item.Validate();
                if(item.Empty || !NetworkFilters.LocalFile(item.Path))throw new InvalidDataException("Revisa el ejecutable de QoS\n"+item.Path);
            }
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoLogo -NoProfile -NonInteractive -Command \""+Script+"\""){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
                WorkingDirectory=Environment.SystemDirectory
            };
            info.EnvironmentVariables["PSModulePath"]=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\Modules");
            worker=Process.Start(info);
            try{
                worker.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(items))));
                worker.StandardInput.Flush();
                var result=worker.StandardOutput.ReadLineAsync();
                if(!result.Wait(30000))throw new TimeoutException("Windows tardó demasiado en aplicar QoS.");
                string answer=result.Result;
                if(answer!=null && answer.StartsWith("ERROR "))throw new InvalidOperationException(Encoding.UTF8.GetString(Convert.FromBase64String(answer.Substring(6))));
                if(answer!="OK" || !Alive)throw new InvalidOperationException("Windows no confirmó la política QoS.");
            }catch{Dispose();throw;}
        }
        public void Dispose(){
            if(worker==null)return;
            Clean=false;
            try{
                worker.StandardInput.Close();
                if(worker.WaitForExit(8000))Clean=worker.StandardOutput.ReadToEnd().Trim().EndsWith("CLOSED");
            }catch(IOException){}catch(InvalidOperationException){}
            finally{worker.Dispose();worker=null;}
        }
    }
}