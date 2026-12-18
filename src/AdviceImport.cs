using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace NautaReconnect {
    internal sealed class AdviceChange {
        internal string Key,Before,After;
        internal bool Block;
        internal QosRule Policy;
        internal static string Name(string key){
            return key.StartsWith("svc:")?"Servicio "+key.Substring(4):Path.GetFileName(key);
        }
        static string Describe(bool block,QosRule policy){
            if(block)return "Bloqueado";
            if(policy==null || policy.Empty)return "Permitido";
            return "Permitido · "+policy.Description;
        }
        static bool Keep(string text){return text=="mantener" || text=="-" || text=="—";}
        internal static AdviceChange Create(string key,string[] values,TrafficProfiles blocks,QosProfiles qos,int index){
            if(!NetworkFilters.Safe(key))throw new InvalidDataException("Elemento protegido.");
            bool block=values[1]=="bloquear";
            if(!block && values[1]!="permitir")throw new InvalidDataException("Usa permitir o bloquear.");
            QosRule old;
            qos[index].TryGetValue(key,out old);
            var next=old;
            if(!Keep(values[2]) || !Keep(values[3])){
                if(block || key.StartsWith("svc:"))throw new InvalidDataException("Un servicio o bloqueo no admite cambios de QoS.");
                int dscp=old==null?-1:old.Dscp,kbps=old==null?0:old.Kbps;
                if(!Keep(values[2])){
                    switch(values[2]){
                        case "alta":dscp=46;break;
                        case "normal":dscp=-1;break;
                        case "baja":dscp=8;break;
                        default:throw new InvalidDataException("Prioridad no válida.");
                    }
                }
                if(!Keep(values[3]) && !Int32.TryParse(values[3],NumberStyles.None,CultureInfo.InvariantCulture,out kbps))
                    throw new InvalidDataException("El límite debe ser un entero en kb/s.");
                next=new QosRule{Path=key,Dscp=dscp,Kbps=kbps};next.Validate();
                if(next.Empty)next=null;
            }
            return new AdviceChange{Key=key,Block=block,Policy=next,Before=Describe(blocks[index].Contains(key),old),After=Describe(block,next)};
        }
    }

    internal sealed class AdviceImport {
        readonly int profile;
        readonly TrafficProfiles blocks;
        readonly QosProfiles qos;
        readonly Dictionary<string,string[]> catalog;
        readonly Func<string,bool> editable;
        internal readonly List<AdviceChange> Changes=new List<AdviceChange>();
        internal readonly List<string> Issues=new List<string>();
        internal string Profile {get{return TrafficProfiles.Names[profile];}}
        internal AdviceImport(int index,TrafficProfiles profiles,QosProfiles limits,IEnumerable<string> keys,Func<string,bool> canEdit){
            profile=index;blocks=profiles;qos=limits;editable=canEdit;
            catalog=keys.Distinct(StringComparer.OrdinalIgnoreCase).GroupBy(AdviceChange.Name,StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g=>g.Key,g=>g.ToArray(),StringComparer.OrdinalIgnoreCase);
        }
        internal void Parse(string input){
            Changes.Clear();Issues.Clear();
            if(input.Length>100000){Issues.Add("Respuesta demasiado larga. Pega solo el bloque de cambios.");return;}
            var lines=input.Split('\n').Select(x=>x.Trim().Trim('|').Trim()).ToArray();
            var markers=lines.Where(x=>x.StartsWith("AUTONAUTA",StringComparison.OrdinalIgnoreCase) && x.Contains("|")).ToArray();
            int start=0,end=lines.Length;
            if(markers.Length>0){
                if(markers.Length!=1 || !String.Equals(markers[0].Replace(" ",""),"AUTONAUTA|"+Profile,StringComparison.OrdinalIgnoreCase)){
                    Issues.Add("El perfil de la respuesta no coincide con "+Profile+" o hay varios bloques.");return;
                }
                start=Array.IndexOf(lines,markers[0])+1;
                end=Array.FindIndex(lines,start,x=>x.Equals("FIN AUTONAUTA",StringComparison.OrdinalIgnoreCase));
                if(end<0){Issues.Add("Falta FIN AUTONAUTA. Comprueba si la respuesta está completa.");return;}
            }
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int i=start;i<end;i++){
                string line=lines[i];
                if(line.Length==0 || line.StartsWith("\u0060\u0060\u0060"))continue;
                var values=line.Split('|').Select(x=>x.Trim().Trim('*','\u0060').Trim().ToLowerInvariant()).ToArray();
                if(values.Length==1 && markers.Length==0){
                    var parts=line.Split(new[]{' ',':'},2,StringSplitOptions.RemoveEmptyEntries);
                    if(parts.Length==2 && (parts[0].Equals("bloquear",StringComparison.OrdinalIgnoreCase) || parts[0].Equals("permitir",StringComparison.OrdinalIgnoreCase)))
                        values=new[]{parts[1].Trim(),parts[0].ToLowerInvariant()};
                    else continue;
                }
                if(values.Length==2)values=new[]{values[0],values[1],"mantener","mantener"};
                string prefix="Línea "+(i+1)+" · ";
                if(values.Length!=4){Issues.Add(prefix+"Se esperaban cuatro columnas.");continue;}
                string[] matching;
                if(!catalog.TryGetValue(values[0],out matching)){Issues.Add(prefix+"Nombre ausente del inventario.");continue;}
                if(matching.Length!=1){Issues.Add(prefix+"Varias rutas tienen el mismo nombre. Configúralas manualmente.");continue;}
                string key=matching[0];
                if(!seen.Add(key)){
                    Changes.RemoveAll(x=>x.Key==key);Issues.Add(prefix+"Nombre repetido. Se omiten todas sus propuestas.");continue;
                }
                if(!editable(key)){Issues.Add(prefix+"Elemento protegido o incompatible.");continue;}
                try{
                    var change=AdviceChange.Create(key,values,blocks,qos,profile);
                    if(change.Before!=change.After)Changes.Add(change);else Issues.Add(prefix+"La regla ya coincide.");
                }catch(InvalidDataException e){Issues.Add(prefix+e.Message);}
            }
            if(Changes.Count==0 && Issues.Count==0)Issues.Add("No hay cambios reconocibles. Usa el bloque AUTONAUTA del nuevo prompt.");
        }
        internal void Save(IEnumerable<AdviceChange> accepted){
            var previous=blocks[profile];
            var updated=new HashSet<string>(previous,StringComparer.OrdinalIgnoreCase);
            var limits=new Dictionary<string,QosRule>(qos[profile],StringComparer.OrdinalIgnoreCase);
            bool saveLimits=false;
            foreach(var item in accepted){
                if(!Changes.Contains(item) || !editable(item.Key) || !NetworkFilters.Safe(item.Key))
                    throw new InvalidDataException("Revisa el destino antes de guardar.");
                if(item.Block)updated.Add(item.Key);else updated.Remove(item.Key);
                QosRule old;limits.TryGetValue(item.Key,out old);
                if(old==item.Policy)continue;
                saveLimits=true;
                if(item.Policy==null)limits.Remove(item.Key);
                else{item.Policy.Validate();limits[item.Key]=item.Policy;}
            }
            blocks.Replace(profile,updated);
            try{if(saveLimits)qos.Replace(profile,limits);}
            catch{
                try{blocks.Replace(profile,previous);}
                catch{throw new IOException("No se pudo recuperar la lista anterior. Revisa los bloqueos antes de aplicar.");}
                throw;
            }
        }
    }
}
