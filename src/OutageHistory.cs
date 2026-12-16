using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace NautaReconnect {
    internal sealed class OutageHistory {
        const int Limit=100;
        sealed class Entry {
            internal DateTime Start;
            internal long Seconds;
            internal bool Physical;
            internal char Result;
        }
        readonly object gate=new object();
        readonly List<Entry> rows=new List<Entry>();
        readonly string path;
        Entry current;
        double started;
        bool storageError;
        internal OutageHistory(string directory){
            path=Path.Combine(directory,"interrupciones.tsv");
            try{
                if(!File.Exists(path))return;
                if(new FileInfo(path).Length>16384){storageError=true;return;}
                foreach(string line in File.ReadLines(path)){
                    string[] fields=line.Split('\t');
                    long ticks,seconds;
                    if(fields.Length!=4||!long.TryParse(fields[0],out ticks)||ticks<=0||ticks>DateTime.MaxValue.Ticks||
                        !long.TryParse(fields[1],out seconds)||seconds<0||seconds>Int32.MaxValue||
                        fields[3].Length!=1||"RPA?".IndexOf(fields[3][0])<0)continue;
                    rows.Add(new Entry{Start=new DateTime(ticks,DateTimeKind.Utc),Seconds=seconds,Physical=fields[2]=="1",Result=fields[3][0]});
                    if(rows.Count==Limit)break;
                }
            }catch(IOException){storageError=true;}catch(UnauthorizedAccessException){storageError=true;}
        }
        void Save(){
            try{
                var text=new StringBuilder();
                foreach(var row in rows)text.AppendFormat(CultureInfo.InvariantCulture,"{0}\t{1}\t{2}\t{3}\r\n",row.Start.Ticks,row.Seconds,row.Physical?1:0,row.Result);
                File.WriteAllText(path+".tmp",text.ToString());
                if(File.Exists(path))File.Replace(path+".tmp",path,null);
                else File.Move(path+".tmp",path);
                storageError=false;
            }catch(IOException){storageError=true;}catch(UnauthorizedAccessException){storageError=true;}
        }
        internal void Begin(bool physical,double now){
            lock(gate){
                if(current!=null)return;
                started=now;
                current=new Entry{Start=DateTime.UtcNow,Physical=physical,Result='?'};
                rows.Insert(0,current);
                if(rows.Count>Limit)rows.RemoveAt(Limit);
                Save();
            }
        }
        internal void Finish(double now,bool recovered,bool automatic){
            lock(gate){
                if(current==null)return;
                current.Seconds=(long)Math.Max(0,now-started);
                current.Result=recovered?(automatic?'A':'R'):'P';
                current=null;Save();
            }
        }
        internal string Report(double now){
            lock(gate){
                var text=new StringBuilder();
                if(storageError)text.AppendLine("El historial local no se pudo leer o guardar por completo.");
                if(rows.Count==0)return text.Append("Sin interrupciones confirmadas.").ToString();
                int restored=0;long total=0;
                foreach(var row in rows)if(row.Result=='R'||row.Result=='A'){restored++;total+=row.Seconds;}
                text.AppendFormat("Caídas registradas  {0}     Recuperaciones  {1}\r\nTiempo sin Internet en caídas recuperadas  {2}\r\n",rows.Count,restored,Duration(total));
                foreach(var row in rows){
                    string result=row==current?"En curso":row.Result=='R'?"Recuperada":row.Result=='A'?"Recuperada con AUTO":row.Result=='P'?"Vigilancia detenida":"Sin seguimiento";
                    string duration=row==current?Duration((long)Math.Max(0,now-started)):row.Result=='?'?"Duración desconocida":Duration(row.Seconds);
                    text.AppendFormat("\r\n{0:dd/MM/yyyy HH:mm:ss}  ·  {1}  ·  {2}\r\n{3}\r\n",row.Start.ToLocalTime(),duration,result,row.Physical?"Sin enlace físico":"Sin salida a Internet");
                }
                return text.ToString();
            }
        }
        static string Duration(long seconds){return String.Format("{0:00}:{1:00}:{2:00}",seconds/3600,seconds/60%60,seconds%60);}
    }
}
