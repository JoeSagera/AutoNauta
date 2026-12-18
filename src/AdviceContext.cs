using System;
using System.Drawing;
using System.Windows.Forms;

namespace NautaReconnect {
    internal sealed class AdviceContext:Form {
        readonly CheckBox apps=new CheckBox(),services=new CheckBox(),usage=new CheckBox(),plan=new CheckBox(),history=new CheckBox(),link=new CheckBox();
        readonly ComboBox count=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        readonly TextBox goal=new TextBox{Multiline=true,MaxLength=600,BackColor=Palette.Surface,ForeColor=Palette.Text};
        static int S(int value){return Theme.S(value);}
        void Add(Control c,int x,int y,int w,int h){c.SetBounds(S(x),S(y),S(w),S(h));Controls.Add(c);}
        void Option(CheckBox check,int y,string text,bool value){
            check.Text=text;check.Checked=value;Add(check,20,y,505,28);
        }
        internal AdviceContext(string profile,ProviderSpeed speed,int measurements,string connection,bool hasUsage){
            Text="Consultar IA  ·  "+profile;Font=Theme.Body;BackColor=Palette.Background;ForeColor=Palette.Text;
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=ShowInTaskbar=false;
            StartPosition=FormStartPosition.CenterParent;AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(S(552),S(518));
            Add(new Label{Text="✦  Elige qué incluir en el prompt",Font=Theme.Headline},20,15,510,33);
            Add(new Label{Text="Perfil seleccionado  ·  "+profile,ForeColor=Palette.Accent},20,55,510,23);
            Option(apps,84,"Programas y reglas del perfil, incluidos bloqueos y QoS",true);
            Option(services,115,"Servicios en ejecución y sus reglas",false);
            Option(usage,146,"Consumo actual y acumulado de los elementos elegidos",hasUsage);
            Option(plan,177,speed.Known?"Plan y velocidades contratadas    "+speed.Rates:"Plan sin configurar  ·  Usa Mi conexión para añadirlo",speed.Known);
            plan.Enabled=speed.Known;
            Option(link,208,"Tipo de conexión actual  ·  "+connection,false);
            Option(history,239,measurements>0?"Historial con fecha, red y resultados":"Sin registros  ·  Usa Medir conexión",false);
            history.Enabled=measurements>0;history.Width=S(332);
            count.Items.AddRange(new[]{"Última prueba","Últimas 5","Últimas 10","Últimas 20","Todo el historial"});
            count.SelectedIndex=0;count.Enabled=false;count.AccessibleName="Pruebas para el prompt";
            Add(count,362,240,170,27);
            history.CheckedChanged+=delegate{count.Enabled=history.Checked;};
            EventHandler update=delegate{usage.Enabled=hasUsage && (apps.Checked || services.Checked);};
            apps.CheckedChanged+=update;services.CheckedChanged+=update;update(null,EventArgs.Empty);
            Add(new Label{Text="Actividad o programas que quieres conservar (opcional)",ForeColor=Palette.Accent},20,285,510,23);
            Add(goal,20,310,512,68);goal.AccessibleName="Actividad que quieres priorizar";
            Add(new Label{Text="Se usa el inventario completo de cada categoría elegida, aunque hayas filtrado la tabla. No se incluyen rutas, direcciones IP, nombres de Wi-Fi ni cuentas. Al continuar se copiará el texto sin enviarlo a Internet.",ForeColor=Palette.Secondary},20,390,512,63);
            var cancel=new FlatButton("Cancelar",ButtonKind.Secondary){DialogResult=DialogResult.Cancel};
            var generate=new FlatButton("Generar y copiar",ButtonKind.Primary){DialogResult=DialogResult.OK};
            Add(cancel,235,465,117,34);Add(generate,363,465,169,34);
            CancelButton=cancel;
        }
        internal bool Apps {get{return apps.Checked;}}
        internal bool Services {get{return services.Checked;}}
        internal bool Usage {get{return usage.Enabled && usage.Checked;}}
        internal bool Plan {get{return plan.Checked;}}
        internal bool Link {get{return link.Checked;}}
        internal string Goal {get{return goal.Text.Trim();}}
        internal int HistoryCount {get{return history.Checked?new[]{1,5,10,20,100}[count.SelectedIndex]:0;}}
    }
}
