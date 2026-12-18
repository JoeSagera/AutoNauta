using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace NautaReconnect {
    internal sealed class QosEditor:Form {
        readonly ComboBox priority=new ComboBox();
        readonly NumericUpDown limit=new NumericUpDown();
        readonly string path;
        static int S(int n){return Theme.S(n);}
        void Add(Control c,int x,int y,int w,int h){
            c.SetBounds(S(x),S(y),S(w),S(h));Controls.Add(c);
        }
        void Caption(string text,int y,int h,Color color,Font font){
            Add(new Label{Text=text,AutoEllipsis=true,ForeColor=color,Font=font,TextAlign=ContentAlignment.MiddleLeft},20,y,434,h);
        }
        internal QosEditor(string profile,string key,QosRule rule){
            path=key;Text="Prioridad y subida  ·  "+profile;Font=Theme.Body;BackColor=Palette.Background;ForeColor=Palette.Text;
            StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
            MinimizeBox=MaximizeBox=ShowInTaskbar=false;AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size(S(474),S(330));
            Caption(Path.GetFileName(key),12,29,Palette.Text,Theme.Headline);
            Caption(key,42,36,Palette.Secondary,Theme.Small);
            Add(new Label{Text="Prioridad de salida",Font=Theme.Strong,ForeColor=Palette.Accent,TextAlign=ContentAlignment.MiddleLeft},20,86,210,22);
            Add(new Label{Text="Límite de subida (kb/s)",Font=Theme.Strong,ForeColor=Palette.Accent,TextAlign=ContentAlignment.MiddleLeft},250,86,204,22);
            priority.DropDownStyle=ComboBoxStyle.DropDownList;
            priority.Items.AddRange(new[]{"Normal · sin marca","Alta · DSCP 46","Baja · DSCP 8"});
            priority.SelectedIndex=rule==null?0:rule.Dscp==46?1:rule.Dscp==8?2:0;
            priority.AccessibleName="Prioridad de salida";
            Add(priority,20,112,210,30);
            limit.Maximum=10000000;limit.Increment=64;limit.ThousandsSeparator=true;
            limit.AccessibleName="Límite de subida en kilobits por segundo";
            limit.Value=rule==null?0:rule.Kbps;Add(limit,250,112,204,30);
            Caption("0 deja la subida sin límite. 1.000 kb/s equivalen a 1 Mb/s.",142,26,Palette.Secondary,Theme.Body);
            Caption("Para jugar, elige Alta y deja el límite en 0. Limita la subida de las aplicaciones que compiten con el juego. La prioridad depende de que la red respete la marca DSCP.",173,67,Palette.Text,Theme.Body);
            Caption("Los cambios entran en vigor al aplicar el perfil.",242,24,Palette.Accent,Theme.Body);
            var reset=new FlatButton("Restablecer",ButtonKind.Secondary);
            reset.Click+=delegate{priority.SelectedIndex=0;limit.Value=0;};
            var cancel=new FlatButton("Cancelar",ButtonKind.Quiet){DialogResult=DialogResult.Cancel};
            var save=new FlatButton("Guardar",ButtonKind.Primary){DialogResult=DialogResult.OK};
            Add(reset,20,280,121,33);Add(cancel,235,280,103,33);Add(save,348,280,106,33);
            AcceptButton=save;CancelButton=cancel;
        }
        internal QosRule Result {get{return new QosRule{Path=path,Dscp=new[]{-1,46,8}[priority.SelectedIndex],Kbps=(int)limit.Value};}}
    }
}
