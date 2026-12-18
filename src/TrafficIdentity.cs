using System;
using System.IO;
using System.Diagnostics;
using System.Linq;

namespace NautaReconnect {
    // These strings identify a file for display only. Never use them for access decisions.
    internal sealed class TrafficIdentity {
        internal readonly string Column,Details,Search;
        static string Join(params string[] values){
            return String.Join("  ·  ",values.Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase));
        }
        internal TrafficIdentity(string key,string displayName){
            if(key.StartsWith("pkg:")){
                try{displayName=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppContainer\Mappings\"+key.Substring(4),"Moniker",null) as string;}catch{}
                Column=displayName??key.Substring(4);Details=Column;Search="Paquete UWP "+key+" "+Column;return;
            }
            if(key.StartsWith("svc:")){
                Column=displayName??key.Substring(4);
                Details=Column;
                Search=key+" "+Column;
                return;
            }
            string folder=null,description=null,company=null,product=null;
            if(key.Length>3 && key[1]==':' && key[2]=='\\'){
                try{
                    string directory=Path.GetDirectoryName(key);
                    folder=Path.GetFileName(directory);
                    if(String.IsNullOrEmpty(folder))folder=directory;
                    if(NetworkFilters.LocalFile(key)){
                        var info=FileVersionInfo.GetVersionInfo(key);
                        description=info.FileDescription;
                        company=info.CompanyName;
                        product=info.ProductName;
                    }
                }catch(Exception){ /* Closed, missing or protected executable. */ }
            }
            Column=Join(folder,String.IsNullOrWhiteSpace(description)?product:description);
            if(Column.Length==0)Column="—";
            Details=Join(description,product,company);
            Search=key+" "+Details;
        }
    }
}