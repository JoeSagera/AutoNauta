using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace NautaReconnect {
    internal sealed class SocketPage:SuiteList {
        [DllImport("iphlpapi.dll")]static extern int GetExtendedTcpTable(IntPtr b,ref int size,bool sort,int family,int type,int reserved);
        [DllImport("iphlpapi.dll")]static extern int GetExtendedUdpTable(IntPtr b,ref int size,bool sort,int family,int type,int reserved);
        static readonly string[] states={"—","Cerrada","Escucha","SYN enviado","SYN recibido","Establecida","FIN 1","FIN 2","Espera cierre","Cierre","Último ACK","TIME WAIT","Eliminando"};
        static string Endpoint(IntPtr ptr,int at,bool six){
            byte[] bytes=new byte[six?16:4];Marshal.Copy(IntPtr.Add(ptr,at),bytes,0,bytes.Length);
            var ip=six?new IPAddress(bytes,(uint)Marshal.ReadInt32(ptr,at+16)):new IPAddress(bytes);
            return new IPEndPoint(ip,(ushort)IPAddress.NetworkToHostOrder(Marshal.ReadInt16(ptr,at+(six?20:4)))).ToString();
        }
        internal static List<ListViewItem> Snapshot(){
            var paths=new Dictionary<int,string>();var data=new List<ListViewItem>();
            foreach(bool tcp in new[]{true,false})foreach(bool six in new[]{false,true}){
                int family=six?23:2,size=0,stride=tcp?(six?56:24):(six?28:12);
                for(int tries=0;tries<5;tries++){
                    int capacity=size;IntPtr buffer=capacity==0?IntPtr.Zero:Marshal.AllocHGlobal(capacity);
                    try{
                        int err=tcp?GetExtendedTcpTable(buffer,ref size,false,family,5,0):GetExtendedUdpTable(buffer,ref size,false,family,1,0);
                        if(err==122 && size>0 && size<67108864 && tries<4)continue;
                        if(err!=0 || capacity<4)throw new IOException();
                        int n=Marshal.ReadInt32(buffer);if(n<0 || n>(capacity-4)/stride)throw new IOException();
                        for(int i=0;i<n;i++){
                            var p=IntPtr.Add(buffer,4+i*stride);
                            int pid=Marshal.ReadInt32(p,stride-4),state=tcp?Marshal.ReadInt32(p,six?48:0):0;
                            string path;if(!paths.TryGetValue(pid,out path))paths[pid]=path=TrafficInventory.Image(pid);
                            var values=new[]{path==null?(pid==4?"System":"PID "+pid):Path.GetFileName(path),pid.ToString(),(tcp?"TCP":"UDP")+(six?" v6":" v4"),
                                Endpoint(p,tcp && !six?4:0,six),!tcp || state==2?"—":Endpoint(p,six?24:12,six),
                                !tcp?"Puerto local":state>=0 && state<states.Length?states[state]:"—"};
                            data.Add(new ListViewItem(values){Tag=path,Name=String.Join(" ",values),ToolTipText=path});
                        }
                        break;
                    }finally{Marshal.FreeHGlobal(buffer);}
                }
            }
            return data.OrderByDescending(x=>x.SubItems[5].Text=="Establecida").ThenBy(x=>x.Text).ToList();
        }
        readonly TextBox filter=new TextBox{BackColor=Palette.Raised,ForeColor=Palette.Text,AccessibleName="Buscar aplicación, dirección, protocolo o puerto"};
        readonly bool live;
        bool paused;
        List<ListViewItem> data=new List<ListViewItem>();
        internal SocketPage(bool live,Action<string> reveal):base("Conexiones","Busca por proceso, IP, puerto o estado. Windows solo muestra el extremo local de los puertos UDP.",
            new[]{"Aplicación","PID","Protocolo","Local","Remoto","Estado"},new[]{22,7,10,23,23,15}){
            this.live=live;Pulse.Interval=3500;
            filter.SetBounds(S(24),S(75),S(290),S(28));Controls.Add(filter);filter.TextChanged+=delegate{ShowData();};
            FlatButton pause=null;pause=AddButton("Pausar",324,100,()=>{paused=!paused;pause.Text=paused?"Reanudar":"Pausar";if(!paused)RefreshList();else ShowData();});
            Action jump=()=>{if(Picked!=null && Picked.Tag!=null)reveal((string)Picked.Tag);else Note.Text="Elige una aplicación con ruta accesible.";};
            AddButton("Ver en aplicaciones",434,174,jump,true);
            Rows.DoubleClick+=delegate{jump();};
        }
        void ShowData(){
            Render(data.Where(x=>x.Name.IndexOf(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0));
            Note.Text=Rows.Items.Count+" de "+data.Count+" registros    ·    "+(paused?"En pausa":"Actualización cada 3,5 s")+"    ·    Doble clic para ver los permisos del proceso.";
        }
        protected override async void RefreshList(){
            if(busy || paused)return;busy=true;
            try{
                var snapshot=live?await Task.Run(()=>Snapshot()):new List<ListViewItem>{new ListViewItem(new[]{"Juego.exe","2140","TCP v4","192.0.2.1:52014","203.0.113.7:443","Establecida"}){Name="Juego.exe TCP",Tag=@"C:\Ejemplo\Juegos\Juego.exe"}};
                if(!IsDisposed && !paused){data=snapshot;ShowData();}
            }catch{if(!IsDisposed)Note.Text="No se pudieron actualizar las conexiones.";}
            finally{busy=false;}
        }
    }
}