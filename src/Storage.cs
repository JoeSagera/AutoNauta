using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Linq;
using System.Text.RegularExpressions;
namespace NautaReconnect {
    public sealed class SettingsStore {
        public static string DataDirectory(){
            string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);string current=Path.Combine(local,"AutoNauta");Directory.CreateDirectory(current);
            string destination=Path.Combine(current,"config.json"),legacy=Path.Combine(local,"ReconectorNauta","config.json");
            if(!File.Exists(destination)&&File.Exists(legacy))File.Copy(legacy,destination,false);
            return current;
        }
        public readonly string DirectoryPath;
        public readonly string ConfigPath;
        // Mirror of the last complete save. A power cut can leave config.json empty or zero-filled.
        public readonly string BackupPath;
        public bool RecoveredFromBackup {get;private set;}
        readonly object fileGate=new object();
        string savedJson;
        DateTime savedWriteTime;
        bool backupSaved;
        internal Action<string,string> ReplaceFile=(source,destination)=>File.Replace(source,destination,null);
        public SettingsStore(string path) { DirectoryPath=path; ConfigPath=Path.Combine(path,"config.json"); BackupPath=ConfigPath+".bak"; Directory.CreateDirectory(path); }
        static AppSettings Read(string path) {
            try { var c=new JavaScriptSerializer().Deserialize<AppSettings>(File.ReadAllText(path)); if(c==null) return null; c.IntervalSeconds=Math.Max(10,Math.Min(120,c.IntervalSeconds)); return c; }
            catch { return null; }
        }
        public AppSettings Load() {
            if(!File.Exists(ConfigPath)) return new AppSettings();
            var current=Read(ConfigPath); if(current!=null) return current;
            var backup=File.Exists(BackupPath)?Read(BackupPath):null;
            if(backup==null) throw new InvalidDataException("La configuración guardada no se puede leer. Conserva config.json y revisa el archivo antes de continuar.");
            RecoveredFromBackup=true;
            Log(new Status(Light.Yellow,"Configuración recuperada","config.json no se podía leer; se usó la copia de respaldo del último guardado completo."));
            return backup;
        }
        // The data reaches the disk before the rename, so the file is the old or the new version, never a partial one.
        static void WriteDurable(string path,string json,Action<string,string> replace) {
            string temp=path+".tmp";
            using(var stream=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None))using(var writer=new StreamWriter(stream,Encoding.UTF8)){writer.Write(json);writer.Flush();stream.Flush(true);}
            if(File.Exists(path)){
                for(int attempt=0;;attempt++){
                    try{replace(temp,path);break;}
                    catch(IOException error){int code=error.HResult&0xffff;if(attempt>=4||(code!=32&&code!=33&&code!=5&&code!=1175))throw;System.Threading.Thread.Sleep(25*(attempt+1));}
                }
            }else File.Move(temp,path);
        }
        // A copy that could not be refreshed must not keep older credentials than config.json.
        void DropBackup() { try{File.Delete(BackupPath);}catch(IOException){}catch(UnauthorizedAccessException){} }
        public void Save(AppSettings value) {
            lock(fileGate){
            string json=new JavaScriptSerializer().Serialize(value);
            bool current=json==savedJson&&File.Exists(ConfigPath)&&File.GetLastWriteTimeUtc(ConfigPath)==savedWriteTime;
            if(current&&backupSaved)return;
            if(!current){WriteDurable(ConfigPath,json,ReplaceFile);savedJson=json;savedWriteTime=File.GetLastWriteTimeUtc(ConfigPath);backupSaved=false;}
            // Written after the main file: one interruption never damages both. A failure here is retried on the next save.
            try{WriteDurable(BackupPath,json,(source,destination)=>File.Replace(source,destination,null));backupSaved=true;}
            catch(IOException){DropBackup();}
            catch(UnauthorizedAccessException){DropBackup();}
            }
        }
        public static string Protect(string password) {
            byte[] bytes=Encoding.UTF8.GetBytes(password);
            try { return Convert.ToBase64String(ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser)); }
            finally { Array.Clear(bytes,0,bytes.Length); }
        }
        public static string Unprotect(string data) {
            if(String.IsNullOrEmpty(data)) return "";
            byte[] bytes=ProtectedData.Unprotect(Convert.FromBase64String(data),null,DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(bytes); } finally { Array.Clear(bytes,0,bytes.Length); }
        }
        public void Log(Status status) {
            try {
                lock(fileGate){
                string path=Path.Combine(DirectoryPath,"eventos.log");
                if(File.Exists(path)&&new FileInfo(path).Length>512*1024){
                    File.Move(path,Path.Combine(DirectoryPath,"eventos-"+DateTime.Now.ToString("yyyyMMdd-HHmmssfff")+".log"));
                    var archives=Directory.GetFiles(DirectoryPath,"eventos-*.log").Where(file=>Regex.IsMatch(Path.GetFileName(file),@"^eventos-\d{8}-\d{9}\.log$")).OrderByDescending(file=>Path.GetFileName(file),StringComparer.Ordinal).Skip(4);
                    foreach(string archive in archives)File.Delete(archive);
                }
                File.AppendAllText(path,status.Time.ToString("yyyy-MM-dd HH:mm:ss")+" | "+status.Light+" | "+status.Message+" | "+status.Detail.Replace("\r"," ").Replace("\n"," ")+Environment.NewLine,Encoding.UTF8);
                }
            } catch { }
        }
    }
}
