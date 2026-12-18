using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Text;
using System.Text.RegularExpressions;

namespace NautaReconnect {
    internal static class VpnVault {
        static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"AutoNauta VPN");
        internal static readonly string Folder=Path.Combine(Root,"Tunnels");
        internal static readonly string Engine=Path.Combine(Root,"wireguard.exe");
        internal static readonly string Tool=Path.Combine(Root,"wg.exe");
        const string EngineHash="04C71FB1A555A6ACE40D3AE9113C90C4829D7CA1D6C903FD20A8D41A0E2BEF94";
        const string ToolHash="E1F8CB5C9E30A878FA7EB0B2251BB4EB4946E669063E6FD5E4383CA4BD0DCAF2";
        [StructLayout(LayoutKind.Sequential)] struct Blob {internal int Size;internal IntPtr Data;}
        [DllImport("crypt32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CryptProtectData(ref Blob data,string description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr handle);
        internal static byte[] Protect(byte[] config,string name){
            var pin=GCHandle.Alloc(config,GCHandleType.Pinned);
            try{
                var source=new Blob{Data=pin.AddrOfPinnedObject(),Size=config.Length};
                Blob result;
                if(!CryptProtectData(ref source,name,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,5,out result))
                    throw new CryptographicException("Windows no pudo proteger el túnel.");
                try{var bytes=new byte[result.Size];Marshal.Copy(result.Data,bytes,0,result.Size);return bytes;}
                finally{LocalFree(result.Data);}
            }finally{pin.Free();}
        }
        static void SecureDirectory(string path){
            var acl=new DirectorySecurity();
            acl.SetSecurityDescriptorSddlForm("D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)");
            if(!Directory.Exists(path))Directory.CreateDirectory(path,acl);
            CheckDirectory(path);
        }
        static void CheckDirectory(string path){
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Carpeta de VPN no válida.");
            var owner=(System.Security.Principal.SecurityIdentifier)Directory.GetAccessControl(path).GetOwner(typeof(System.Security.Principal.SecurityIdentifier));
            if(!owner.IsWellKnown(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid) &&
                !owner.IsWellKnown(System.Security.Principal.WellKnownSidType.LocalSystemSid) &&
                !owner.Equals(System.Security.Principal.WindowsIdentity.GetCurrent().User))throw new UnauthorizedAccessException("Propietario de carpeta no válido.");
            var security=Directory.GetAccessControl(path);
            if(!security.AreAccessRulesProtected)throw new UnauthorizedAccessException("Se requiere una carpeta VPN aislada.");
            foreach(FileSystemAccessRule rule in security.GetAccessRules(true,true,typeof(System.Security.Principal.SecurityIdentifier))){
                var sid=(System.Security.Principal.SecurityIdentifier)rule.IdentityReference;
                if(rule.AccessControlType==AccessControlType.Allow && !sid.IsWellKnown(System.Security.Principal.WellKnownSidType.LocalSystemSid) &&
                    !sid.IsWellKnown(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid))
                    throw new UnauthorizedAccessException("Permisos de VPN no válidos.");
            }
        }
        internal static void CheckStore(){
            CheckDirectory(Root);CheckDirectory(Folder);
        }
        static string Digest(string path){
            using(var file=File.OpenRead(path))using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
        }
        static void CopyEngine(string destination,string hash){
            if(!File.Exists(destination)){
                string source=Path.Combine(WireGuardVpn.Root,Path.GetFileName(destination));
                if(!NetworkFilters.LocalFile(source) || Digest(source)!=hash)throw new InvalidDataException("No se encontró la versión verificada del motor WireGuard.");
                File.Copy(source,destination,false);
            }
            if((File.GetAttributes(destination)&FileAttributes.ReparsePoint)!=0 || Digest(destination)!=hash)
                throw new InvalidDataException("No se pudo verificar el motor VPN.");
        }
        internal static void Verify(string binary){
            bool engine=binary==Engine || binary==WireGuardVpn.Manager;
            if(!engine && binary!=Tool && binary!=Path.Combine(WireGuardVpn.Root,"wg.exe"))
                throw new InvalidDataException("Ejecutable VPN desconocido.");
            if(binary==Engine || binary==Tool)CheckStore();
            if(!NetworkFilters.LocalFile(binary) || Digest(binary)!=(engine?EngineHash:ToolHash))
                throw new InvalidDataException("El motor VPN no coincide con la versión verificada.");
        }
        internal static void Validate(string name,byte[] bytes){
            if(!WireGuardVpn.Valid(name) || bytes.Length==0 || bytes.Length>65536)throw new InvalidDataException("Nombre o tamaño de túnel no compatible.");
            string section="";bool key=false,peer=false,route=false,psk=false;
            if(Array.IndexOf(bytes,(byte)0)>=0)throw new InvalidDataException("Codificación incorrecta.");
            foreach(string raw in new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF').Split('\n')){
                string line=raw.Split('#')[0].Trim();
                if(line=="")continue;
                if(line.Equals("[Interface]",StringComparison.OrdinalIgnoreCase)){if(section!="")throw new InvalidDataException("Interfaz duplicada.");section="interface";continue;}
                if(line.Equals("[Peer]",StringComparison.OrdinalIgnoreCase)){if(!key || (section=="peer" && (!peer || !route)))throw new InvalidDataException("Par incompleto.");peer=route=psk=false;section="peer";continue;}
                int eq=line.IndexOf('=');
                if(eq<=0 || section=="" || line.Contains("\0"))throw new InvalidDataException("Formato de configuración incorrecto.");
                string field=line.Substring(0,eq).Trim().ToLowerInvariant(),value=line.Substring(eq+1).Trim();
                string allowed=section=="interface"?" privatekey address listenport dns mtu table ":" publickey presharedkey allowedips endpoint persistentkeepalive ";
                if(!Regex.IsMatch(field,"^[a-z]+$") || !allowed.Contains(" "+field+" ") || value.Length==0)
                    throw new InvalidDataException("Configuración no permitida. Revisa directivas y comandos del túnel.");
                if(field=="privatekey" || field=="publickey" || field=="presharedkey"){
                    if((field=="privatekey" && key) || (field=="publickey" && peer) || (field=="presharedkey" && psk))throw new InvalidDataException("Clave duplicada.");
                    psk|=field=="presharedkey";
                    byte[] material=Convert.FromBase64String(value);
                    try{if(material.Length!=32)throw new InvalidDataException("Clave de longitud incorrecta.");}
                    finally{Array.Clear(material,0,material.Length);}
                }
                key|=field=="privatekey";peer|=field=="publickey";route|=field=="allowedips";
            }
            if(!key || !peer || !route)throw new InvalidDataException("Faltan campos de WireGuard.");
        }
        internal static void Import(string name,byte[] config){
            Validate(name,config);
            SecureDirectory(Root);SecureDirectory(Folder);
            CopyEngine(Engine,EngineHash);CopyEngine(Tool,ToolHash);
            string file=Path.Combine(Folder,name+".conf.dpapi"),temp=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
            try{
                if(File.Exists(file))throw new IOException("Ese túnel ya está guardado en AutoNauta.");
                var encrypted=Protect(config,name);
                File.WriteAllBytes(temp,encrypted);
                byte[] check=ProtectedData.Unprotect(File.ReadAllBytes(temp),null,DataProtectionScope.LocalMachine);
                try{if(!System.Linq.Enumerable.SequenceEqual(check,config))throw new CryptographicException();}
                finally{Array.Clear(check,0,check.Length);}
                File.Move(temp,file);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal static int ReadExport(string path,Action<string,byte[]> consume){
            int count=0;
            if(!NetworkFilters.LocalFile(path))throw new InvalidDataException("Selecciona una copia local de la configuración.");
            using(var file=File.OpenRead(path)){
                if(file.Length>20*1024*1024)throw new InvalidDataException("La exportación supera 20 MiB.");
                if(path.EndsWith(".conf",StringComparison.OrdinalIgnoreCase)){
                    ReadOne(Path.GetFileName(path),file,file.Length,consume);return 1;
                }
                using(var archive=new ZipArchive(file,ZipArchiveMode.Read)){
                    var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if(archive.Entries.Count>256)throw new InvalidDataException("Demasiadas entradas.");
                    foreach(var entry in archive.Entries){
                        if(!entry.Name.EndsWith(".conf",StringComparison.OrdinalIgnoreCase))continue;
                        if(entry.FullName!=entry.Name || entry.Name.Contains("\\") || entry.Name.Contains(":") || !names.Add(entry.Name))
                            throw new InvalidDataException("Ruta de túnel o nombre duplicado.");
                        ++count;
                        using(var stream=entry.Open())ReadOne(entry.Name,stream,entry.Length,consume);
                    }
                }
            }
            if(count==0)throw new InvalidDataException("No hay archivos .conf en el ZIP.");
            return count;
        }
        static void ReadOne(string file,Stream stream,long size,Action<string,byte[]> consume){
            if(size<=0 || size>65536)throw new InvalidDataException("Archivo de túnel fuera de tamaño.");
            string name=Path.GetFileNameWithoutExtension(file);
            byte[] bytes=new byte[size];
            try{
                int offset=0;
                while(offset<size){int n=stream.Read(bytes,offset,bytes.Length-offset);if(n==0)throw new EndOfStreamException();offset+=n;}
                if(stream.ReadByte()!=-1)throw new InvalidDataException("Tamaño incorrecto.");
                Validate(name,bytes);consume(name,bytes);
            }finally{Array.Clear(bytes,0,bytes.Length);}
        }
    }
}