using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace NautaReconnect {
    internal sealed class ProviderSpeed {
        public int Down {get;set;}
        public int Up {get;set;}
        public string Plan {get;set;}
        internal bool Known {get{return Down>0 && Up>0;}}
        internal string Rates {get{return "↓ "+Down+"   ↑ "+Up+" kb/s";}}
        public override string ToString(){return Known?Plan+"    ·    "+Rates:Plan;}
        internal static readonly ProviderSpeed[] Plans={
            new ProviderSpeed{Plan="Sin configurar"},
            new ProviderSpeed{Plan="Personalizada"},
            new ProviderSpeed{Plan="Nauta Hogar · 30 h · 250 CUP",Down=1024,Up=512},
            new ProviderSpeed{Plan="Nauta Hogar · 40 h · 300 CUP",Down=1024,Up=512},
            new ProviderSpeed{Plan="Nauta Hogar · 60 h · 500 CUP",Down=2048,Up=512},
            new ProviderSpeed{Plan="Nauta Hogar · 60 h · 875 CUP",Down=3072,Up=1024},
            new ProviderSpeed{Plan="Nauta Hogar · 120 h · 1375 CUP",Down=4096,Up=1024},
            new ProviderSpeed{Plan="Nauta Hogar Plus · 2 Mb/s",Down=2048,Up=512},
            new ProviderSpeed{Plan="Nauta Hogar Plus · 4 Mb/s",Down=4096,Up=1024},
            new ProviderSpeed{Plan="Nauta Hogar Plus · 6 Mb/s",Down=6144,Up=1024},
            new ProviderSpeed{Plan="Nauta Hogar Plus · 8 Mb/s",Down=8192,Up=1024},
            new ProviderSpeed{Plan="Nauta Hogar Plus · 10 Mb/s",Down=10240,Up=1024}
        };
        internal int Index {
            get{
                if(!Known)return 0;
                for(int i=2;i<Plans.Length;i++)if(Plan==Plans[i].Plan && Down==Plans[i].Down && Up==Plans[i].Up)return i;
                return 1;
            }
        }
        internal static ProviderSpeed Load(string directory){
            string path=Path.Combine(directory,"conexion.json");
            if(!File.Exists(path))return Plans[0];
            var data=new JavaScriptSerializer().Deserialize<ProviderSpeed>(File.ReadAllText(path));
            if(data==null || data.Down<0 || data.Up<0 || data.Down>10000000 || data.Up>10000000 || (data.Down==0)!=(data.Up==0))
                throw new InvalidDataException("Revisa conexion.json.");
            data.Plan=Plans[data.Index].Plan;
            return data;
        }
        internal void Save(string directory){
            string path=Path.Combine(directory,"conexion.json"),temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(temp,new JavaScriptSerializer().Serialize(this));
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            }finally{try{File.Delete(temp);}catch(IOException){}}
        }
    }

    internal sealed class ProviderEditor:Form {
        readonly ComboBox plans=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        readonly NumericUpDown down=new NumericUpDown(),up=new NumericUpDown();
        readonly Label capacity=new Label();
        readonly FlatButton save=new FlatButton("Guardar",ButtonKind.Primary){DialogResult=DialogResult.OK};
        bool changing;
        static int S(int n){return Theme.S(n);}
        void Add(Control c,int x,int y,int w,int h){c.SetBounds(S(x),S(y),S(w),S(h));Controls.Add(c);}
        internal ProviderEditor(ProviderSpeed current){
            Text="Configuración  ·  Mi conexión";AutoScaleMode=AutoScaleMode.None;Font=Theme.Body;
            ForeColor=Palette.Text;BackColor=Palette.Background;FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=MinimizeBox=MaximizeBox=false;
            ClientSize=new Size(S(510),S(363));
            Add(new Label{Text="Velocidad contratada",Font=Theme.Headline},20,16,470,30);
            Add(new Label{Text="Plan del proveedor  ·  Nauta Hogar de ETECSA o conexión personalizada",ForeColor=Palette.Secondary},20,55,470,22);
            plans.Items.AddRange(ProviderSpeed.Plans);plans.AccessibleName="Plan del proveedor";plans.MaxDropDownItems=12;
            Add(plans,20,81,470,30);
            Add(new Label{Text="↓  Bajada (kb/s)",ForeColor=Palette.Accent,Font=Theme.Strong},20,126,220,24);
            Add(new Label{Text="↑  Subida (kb/s)",ForeColor=Palette.Accent,Font=Theme.Strong},266,126,220,24);
            foreach(var n in new[]{down,up}){
                n.Maximum=10000000;n.ThousandsSeparator=true;n.Increment=64;
                n.AccessibleName=n==down?"Bajada en kb/s":"Subida en kb/s";
                Add(n,n==down?20:266,153,224,30);
                n.ValueChanged+=delegate{if(!changing){plans.SelectedIndex=1;UpdateLabel();}};
            }
            capacity.ForeColor=Palette.Accent;Add(capacity,20,194,470,30);
            Add(new Label{Text="Se usa como referencia en todos los perfiles y en el prompt para la IA. Puedes editar las dos velocidades. Guardarlas no cambia el contrato ni aplica límites de tráfico.",ForeColor=Palette.Secondary},20,234,470,66);
            var cancel=new FlatButton("Cancelar",ButtonKind.Secondary){DialogResult=DialogResult.Cancel};
            Add(cancel,254,310,110,34);Add(save,376,310,114,34);
            AcceptButton=save;CancelButton=cancel;
            down.Value=current.Down;up.Value=current.Up;
            plans.SelectedIndexChanged+=delegate{
                if(plans.SelectedIndex!=1){
                    var plan=ProviderSpeed.Plans[plans.SelectedIndex];
                    changing=true;down.Value=plan.Down;up.Value=plan.Up;changing=false;
                }
                UpdateLabel();
            };
            plans.SelectedIndex=current.Index;UpdateLabel();
        }
        void UpdateLabel(){
            bool none=plans.SelectedIndex==0;
            save.Enabled=none || (down.Value>0 && up.Value>0);
            capacity.Text=none?"El prompt pedirá las velocidades si son necesarias.":!save.Enabled?"Introduce las dos velocidades en kb/s.":
                "Máximo teórico    ↓ "+(down.Value/8).ToString("0.###")+" kB/s     ↑ "+(up.Value/8).ToString("0.###")+" kB/s";
        }
        internal ProviderSpeed Result {get{return new ProviderSpeed{Down=(int)down.Value,Up=(int)up.Value,Plan=ProviderSpeed.Plans[plans.SelectedIndex].Plan};}}
    }
}
