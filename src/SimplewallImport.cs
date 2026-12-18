using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Web.Script.Serialization;

namespace NautaReconnect {
    internal sealed class SimplewallImport {
        public string[] Inventory {get;set;}
        public string[] Blocked {get;set;}
        public string[] Skipped {get;set;}
        public int OtherRules {get;set;}
        internal static string Source {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Henry++\simplewall\profile.xml");}}
        internal static SimplewallImport Read(string source){
            var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4194304};
            var doc=new XmlDocument{XmlResolver=null};
            using(var reader=XmlReader.Create(source,settings))doc.Load(reader);
            if(doc.SelectSingleNode("/root/apps")==null)throw new InvalidDataException("No se encontró un perfil de simplewall.");
            var inventory=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var blocked=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var skipped=new List<string>();
            foreach(XmlElement item in doc.SelectNodes("/root/apps/item")){
                string raw=item.GetAttribute("path");
                foreach(string variable in new[]{"SystemRoot","windir","ProgramFiles","ProgramFiles(x86)","LOCALAPPDATA","APPDATA","USERPROFILE"}){
                    string token="%"+variable+"%";
                    if(raw.StartsWith(token+"\\",StringComparison.OrdinalIgnoreCase))
                        raw=(Environment.GetEnvironmentVariable(variable)??token)+raw.Substring(token.Length);
                }
                string key=raw;
                if(raw.StartsWith("S-1-15-2-"))key="pkg:"+raw;
                else if(raw.IndexOf('\\')<0 && raw!="System")key="svc:"+raw;
                bool allow=item.GetAttribute("is_enabled")=="true" || item.GetAttribute("is_enabled")=="1";
                if(!NetworkFilters.Safe(key) && !(allow && raw.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))){
                    skipped.Add(raw);continue;
                }
                if(key.StartsWith("svc:") && !allow){
                    try{NetworkFilters.Descriptor(key.Substring(4));}catch{skipped.Add(raw);continue;}
                }
                if(key.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) && !NetworkFilters.LocalFile(key)){skipped.Add(raw);continue;}
                inventory.Add(key);
                if(!allow)blocked.Add(key);
            }
            return new SimplewallImport{Inventory=inventory.ToArray(),Blocked=blocked.ToArray(),Skipped=skipped.ToArray(),
                OtherRules=doc.SelectNodes("/root/rules_custom/item | /root/rules_config/item").Count};
        }
        internal void Save(string file){
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(temp,new JavaScriptSerializer().Serialize(this));
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal string Summary(){
            return Inventory.Length+" identificados, "+Blocked.Length+" bloqueos y "+Skipped.Length+" omitidos. Reglas específicas sin convertir: "+OtherRules+".";
        }
    }
}