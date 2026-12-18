using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Management;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace NautaReconnect {
    internal sealed class TrafficProfiles {
        internal static readonly string[] Names={"Gaming","Productividad","Entretenimiento","simplewall"};
        internal SimplewallImport Legacy;
        readonly string legacyFile;
        readonly string file;
        readonly List<HashSet<string>> rules=new List<HashSet<string>>();
        internal HashSet<string> this[int index]{get{return rules[index];}}
        internal TrafficProfiles(string directory){
            file=Path.Combine(directory,"red.json");
            var saved=File.Exists(file)?new JavaScriptSerializer().Deserialize<string[][]>(File.ReadAllText(file)):new[]{new string[0],new string[0],new string[0]};
            if(saved==null || saved.Length!=3)throw new InvalidDataException();
            foreach(var items in saved){
                if(items==null || items.Any(String.IsNullOrWhiteSpace))throw new InvalidDataException();
                rules.Add(new HashSet<string>(items,StringComparer.OrdinalIgnoreCase));
            }
            legacyFile=Path.Combine(directory,"simplewall.json");
            Legacy=File.Exists(legacyFile)?new JavaScriptSerializer().Deserialize<SimplewallImport>(File.ReadAllText(legacyFile)):
                new SimplewallImport{Inventory=new string[0],Blocked=new string[0],Skipped=new string[0]};
            rules.Add(new HashSet<string>(Legacy.Blocked,StringComparer.OrdinalIgnoreCase));
        }
        internal void Import(SimplewallImport incoming){
            incoming.Save(legacyFile);Legacy=incoming;
            rules[3]=new HashSet<string>(incoming.Blocked,StringComparer.OrdinalIgnoreCase);
        }
        internal void Toggle(int index,string key){
            SetAllowed(index,new[]{key},rules[index].Contains(key));
        }
        internal void SetAllowed(int index,IEnumerable<string> keys,bool allow){
            var set=new HashSet<string>(rules[index],StringComparer.OrdinalIgnoreCase);
            foreach(string key in keys){
                if(allow){set.Remove(key);continue;}
                if(!NetworkFilters.Safe(key))throw new InvalidOperationException("Destino protegido o no válido.");
                set.Add(key);
            }
            Replace(index,set);
        }
        internal void Replace(int index,HashSet<string> set){
            if(set.SetEquals(rules[index]))return;
            if(index==3){
                Import(new SimplewallImport{Inventory=Legacy.Inventory.Union(set,StringComparer.OrdinalIgnoreCase).ToArray(),
                    Blocked=set.ToArray(),Skipped=Legacy.Skipped,OtherRules=Legacy.OtherRules});
                return;
            }
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(temp,new JavaScriptSerializer().Serialize(rules.Take(3).Select((x,i)=>(i==index?set:x).OrderBy(y=>y).ToArray()).ToArray()));
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                rules[index]=set;
            }finally{try{File.Delete(temp);}catch(IOException){}}
        }
    }

    internal sealed class TrafficInventory {
        internal readonly Dictionary<string,string> DisplayNames=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal readonly HashSet<string> EditableServices=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal readonly HashSet<string> Packages=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<int,string> Processes=new Dictionary<int,string>();
        internal readonly Dictionary<string,int> Services=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<int,int> Owners=new Dictionary<int,int>();
        internal string Warning="";
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access,bool inherit,int pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr handle,int flags,StringBuilder path,ref int length);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        internal static string Image(int pid){
            IntPtr handle=OpenProcess(0x1000,false,pid);
            if(handle==IntPtr.Zero)return null;
            try{
                int size=2048;var path=new StringBuilder(size);
                return QueryFullProcessImageName(handle,0,path,ref size)?path.ToString():null;
            }finally{CloseHandle(handle);}
        }
        internal TrafficInventory(bool refresh,TrafficInventory previous=null){
            if(!refresh)return;
            try{
                using(var mappings=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppContainer\Mappings")){
                    if(mappings!=null)foreach(string sid in mappings.GetSubKeyNames())
                        if(NetworkFilters.Safe("pkg:"+sid))Packages.Add("pkg:"+sid);
                }
            }catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(IOException){}
            foreach(var process in Process.GetProcesses())using(process){
                string path=Image(process.Id);
                if(path!=null)Processes[process.Id]=path;
            }
            try{
                using(var query=new ManagementObjectSearcher("SELECT Name,DisplayName,ProcessId FROM Win32_Service"))
                using(var results=query.Get())foreach(ManagementObject service in results)using(service){
                    int pid=Convert.ToInt32(service["ProcessId"]);
                    string key="svc:"+(string)service["Name"];
                    Services[key]=pid;
                    DisplayNames[key]=(string)service["DisplayName"]??key.Substring(4);
                    if(previous!=null && previous.Services.ContainsKey(key)){
                        if(previous.EditableServices.Contains(key))EditableServices.Add(key);
                    }else if(NetworkFilters.Safe(key)){
                        try{NetworkFilters.Descriptor(key.Substring(4));EditableServices.Add(key);}
                        catch(Exception){ /* Unsupported service identity. */ }
                    }
                    if(pid>0)Owners[pid]=Owners.ContainsKey(pid)?Owners[pid]+1:1;
                }
            }catch(Exception){Warning=" · Servicios no disponibles";}
        }
    }
}