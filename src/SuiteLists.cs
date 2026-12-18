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
    internal abstract class SuiteList:Panel {
        protected readonly ListView Rows=new ListView{View=View.Details,FullRowSelect=true,HideSelection=false,MultiSelect=false,BorderStyle=BorderStyle.None,BackColor=Palette.Surface,ForeColor=Palette.Text,ShowItemToolTips=true};
        protected readonly Label Note=new Label{AutoEllipsis=true,ForeColor=Palette.Secondary,TextAlign=ContentAlignment.MiddleLeft};
        protected readonly Timer Pulse=new Timer();
        protected bool busy;
        protected static int S(int x){return Theme.S(x);}
        protected FlatButton AddButton(string label,int x,int w,Action action,bool primary=false){
            var b=new FlatButton(label,primary?ButtonKind.Primary:ButtonKind.Secondary);
            b.SetBounds(S(x),S(70),S(w),S(34));b.Click+=delegate{if(!busy)action();};Controls.Add(b);return b;
        }
        protected SuiteList(string caption,string description,string[] columns,int[] widths){
            Dock=DockStyle.Fill;Visible=false;Font=Theme.Body;ForeColor=Palette.Text;BackColor=Palette.Background;
            var title=new Label{Text=caption,Font=Theme.Headline,AutoSize=true,Location=new Point(S(22),S(17))};
            var detail=new Label{Text=description,ForeColor=Palette.Secondary,AutoSize=true,Location=new Point(S(23),S(44))};
            Controls.AddRange(new Control[]{title,detail,Rows,Note});
            var heights=new ImageList{ImageSize=new Size(1,S(33))};Rows.SmallImageList=heights;
            for(int i=0;i<columns.Length;i++)Rows.Columns.Add(columns[i]);
            Rows.OwnerDraw=true;
            Rows.DrawColumnHeader+=(s,e)=>{
                using(var brush=new SolidBrush(Palette.Raised))e.Graphics.FillRectangle(brush,e.Bounds);
                TextRenderer.DrawText(e.Graphics,e.Header.Text,Theme.Strong,Rectangle.Inflate(e.Bounds,-S(5),0),Palette.Secondary,TextFormatFlags.VerticalCenter|TextFormatFlags.Left);
            };
            Rows.DrawSubItem+=(s,e)=>{
                var bg=e.Item.Selected?Color.FromArgb(40,65,90):e.ItemIndex%2==0?Palette.Surface:Color.FromArgb(28,33,40);
                using(var brush=new SolidBrush(bg))e.Graphics.FillRectangle(brush,e.Bounds);
                TextRenderer.DrawText(e.Graphics,e.SubItem.Text,e.ColumnIndex==0?Theme.Strong:Theme.Body,Rectangle.Inflate(e.Bounds,-S(5),0),
                    e.SubItem.Text=="Activo" || e.SubItem.Text=="Establecida"?Palette.ForLight(Light.Green):Palette.Text,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
            };
            Resize+=delegate{
                Rows.SetBounds(S(24),S(120),Width-S(48),Height-S(172));
                Note.SetBounds(S(24),Height-S(47),Width-S(48),S(38));
                for(int i=0;i<columns.Length;i++)Rows.Columns[i].Width=Math.Max(S(50),(Rows.Width-SystemInformation.VerticalScrollBarWidth-4)*widths[i]/100);
            };
            VisibleChanged+=delegate{if(Visible){RefreshList();Pulse.Start();}else Pulse.Stop();};
            Pulse.Tick+=delegate{RefreshList();};
            Disposed+=delegate{Pulse.Dispose();heights.Dispose();};
        }
        protected abstract void RefreshList();
        protected ListViewItem Picked{get{return Rows.SelectedItems.Count==0?null:Rows.SelectedItems[0];}}
        protected void Render(IEnumerable<ListViewItem> items){
            string key=Picked==null?null:Picked.Name;
            int top=Rows.TopItem==null?0:Rows.TopItem.Index;
            Rows.BeginUpdate();
            try{
                Rows.Items.Clear();Rows.Items.AddRange(items.ToArray());
                if(key!=null && Rows.Items.ContainsKey(key))Rows.Items[key].Selected=true;
                if(Rows.Items.Count>0)Rows.TopItem=Rows.Items[Math.Min(top,Rows.Items.Count-1)];
            }finally{Rows.EndUpdate();}
        }
    }

    internal sealed class VpnPage:SuiteList {
        readonly NetworkWorker worker;
        readonly bool live;
        readonly FlatButton change;
        bool full;
        string result="";
        internal VpnPage(NetworkWorker worker,bool live):base("VPN  /  WireGuard","Consulta el estado del servicio. Cargar túneles requiere permisos de administrador para ver los guardados.",
            new[]{"Túnel","Servicio","Configuración","Último intercambio","Recibido","Enviado"},new[]{24,13,16,19,14,14}){
            this.worker=worker;this.live=live;Pulse.Interval=8000;
            AddButton("Cargar túneles",24,145,()=>Run(null,true),true).Enabled=live;
            AddButton("Importar ZIP o .conf",179,170,Import).Enabled=live;
            change=AddButton("Conectar",359,145,Change);change.Enabled=false;
            Rows.SelectedIndexChanged+=delegate{Selection();};
        }
        void Selection(){
            var t=Picked==null?null:(TunnelInfo)Picked.Tag;
            change.Enabled=live && !busy && t!=null && t.Managed;
            change.Text=t!=null && t.Running?"Desconectar":"Conectar";
        }
        void Change(){
            if(Picked==null)return;
            var t=(TunnelInfo)Picked.Tag;
            if(MessageBox.Show(this,t.Running?"¿Desconectar "+t.Name+"? Se retirará el servicio de este túnel. El tráfico podría salir sin VPN.":"¿Conectar "+t.Name+"? Se instalará un servicio de inicio automático que seguirá activo al cerrar AutoNauta.",
                "Cambiar VPN",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                Run(()=>worker.Vpn(t.Name,!t.Running),true);
        }
        void Import(){
            using(var dlg=new OpenFileDialog{Filter="Túneles WireGuard|*.zip;*.conf"}){
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                string file=dlg.FileName;
                if(MessageBox.Show(this,"Importa solo configuraciones de confianza. Se cifrarán en este equipo. El archivo original seguirá conteniendo claves privadas. ¿Continuar?",
                    "Importar sin conectar",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                Run(()=>{
                    int added=0,skipped=0;
                    VpnVault.ReadExport(file,(name,b)=>{});
                    worker.Vpn();
                    VpnVault.ReadExport(file,(name,b)=>{
                        try{worker.Vpn(name,false,b);added++;}catch(InvalidOperationException){skipped++;}
                    });
                    result=added+" importados, "+skipped+" duplicados o rechazados.   ";
                },true);
            }
        }
        protected override void RefreshList(){Run(null,full && worker.Connected);}
        async void Run(Action action,bool privileged){
            if(busy)return;busy=true;Selection();
            if(action!=null || privileged!=full){result="";Note.Text="Consultando el servicio…";}
            try{
                var data=await Task.Run(()=>{
                    if(!live)return new[]{new TunnelInfo{Name="Casa",Running=true,Local=true,Managed=true,Received=357192000,Sent=18902800,Handshake=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-31},new TunnelInfo{Name="Trabajo",Local=true,Managed=true}};
                    if(action!=null)action();
                    return privileged?worker.Vpn():WireGuardVpn.Read(false);
                });
                if(IsDisposed)return;
                full=privileged;
                Render(data.Select(t=>new ListViewItem(new[]{t.Name,t.Running?"Activo":"Inactivo",t.Local?"AutoNauta":t.Managed?"WireGuard":"Sin consultar",t.LastContact,TunnelInfo.Volume(t.Received),TunnelInfo.Volume(t.Sent)}){Name=t.Name,Tag=t}));
                Note.Text=result+data.Length+" túneles visibles   ·   "+data.Count(t=>t.Running)+" activos   ·   El almacén indica dónde se guardó la configuración, no qué motor inició el servicio.";
            }catch(Exception ex){
                full=false;
                if(!IsDisposed){Note.Text="Operación incompleta. Vuelve a cargar los túneles.";
                    if(privileged)MessageBox.Show(this,action!=null && ex is InvalidDataException?"Archivo no compatible. Revisa las directivas y el formato.":ex is InvalidOperationException?ex.Message:"No se pudo completar la operación. Revisa el archivo y los permisos.","VPN");}
            }finally{busy=false;if(!IsDisposed)Selection();}
        }
    }
}
