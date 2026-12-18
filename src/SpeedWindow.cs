using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;

namespace NautaReconnect {
    internal sealed class SpeedWindow:Form {
        readonly SpeedLog history;
        readonly ProviderSpeed plan;
        readonly Label phase=new Label(),current=new Label(),details=new Label();
        readonly ComboBox mode=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        readonly FlatButton run=new FlatButton("Iniciar prueba",ButtonKind.Primary);
        readonly FlatButton clear=new FlatButton("Borrar historial",ButtonKind.Danger);
        readonly ListView rows=new ListView();
        readonly ProgressBar progress=new ProgressBar();
        CancellationTokenSource cancel;
        static int S(int value){return Theme.S(value);}
        void Add(Control c,int x,int y,int w,int h){c.SetBounds(S(x),S(y),S(w),S(h));Controls.Add(c);}
        internal SpeedWindow(SpeedLog log,ProviderSpeed speed){
            history=log;plan=speed;
            Text="Medir conexión  ·  AutoNauta";Font=Theme.Body;ForeColor=Palette.Text;BackColor=Palette.Background;
            StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;AutoScaleMode=AutoScaleMode.None;
            MinimumSize=SizeFromClientSize(new Size(S(770),S(460)));ClientSize=new Size(S(850),S(540));
            Add(current,18,15,810,33);current.Font=Theme.Headline;
            current.Text=ConnectionKind.Detect()+(speed.Known?"     ·     Plan "+speed.Rates:"     ·     Sin plan configurado");
            Add(new Label{ForeColor=Palette.Secondary,Text="Prueba manual con speed.cloudflare.com. Se enviarán datos sintéticos. Puede consumir tu cuota y afectar la latencia.\nPausa descargas y juegos para medir la línea. Los límites indicados excluyen cabeceras y retransmisiones."},18,55,733,49);
            mode.Items.AddRange(new[]{"Breve  ·  hasta 640 KiB","Normal  ·  hasta 10 MiB"});mode.SelectedIndex=0;
            mode.AccessibleName="Duración y consumo de la prueba";Add(mode,18,114,223,32);
            Add(run,253,107,152,35);run.Click+=delegate{Measure();};
            Add(phase,420,107,396,35);phase.TextAlign=ContentAlignment.MiddleLeft;phase.ForeColor=Palette.Accent;
            phase.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            Add(progress,18,153,814,5);progress.Anchor=phase.Anchor;progress.Visible=false;
            Add(new Label{Text="Historial local  ·  últimas 100 pruebas",Font=Theme.Strong},18,176,359,24);
            Add(clear,680,166,152,32);clear.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            clear.Click+=delegate{
                if(MessageBox.Show(this,"¿Borrar todas las mediciones guardadas en este equipo?","Historial de velocidad",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                try{history.Clear();RefreshLog();phase.Text="Historial borrado.";}catch(Exception e){MessageBox.Show(this,e.Message,"No se pudo borrar el historial");}
            };
            Add(rows,18,204,814,244);rows.Anchor=phase.Anchor|AnchorStyles.Bottom;
            rows.View=View.Details;rows.FullRowSelect=true;rows.MultiSelect=false;rows.HideSelection=false;rows.HeaderStyle=ColumnHeaderStyle.Nonclickable;
            rows.BackColor=Palette.Surface;rows.ForeColor=Palette.Text;rows.BorderStyle=BorderStyle.None;
            string[] titles={"Fecha local","Conexión","Prueba","↓ kb/s","↑ kb/s","HTTPS","Variación"};
            int[] widths={148,145,76,95,95,88,100};
            for(int i=0;i<titles.Length;i++)rows.Columns.Add(titles[i],S(widths[i]),i>=3?HorizontalAlignment.Right:HorizontalAlignment.Left);
            rows.Resize+=delegate{rows.Columns[1].Width=Math.Max(S(112),rows.Width-S(608)-SystemInformation.VerticalScrollBarWidth);};
            rows.SelectedIndexChanged+=delegate{ShowDetails();};
            Add(details,18,458,810,31);details.ForeColor=Palette.Accent;details.Anchor=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
            var info=new Label{ForeColor=Palette.Secondary,Text="HTTPS muestra la mediana de cinco peticiones. Variación es el cambio medio entre muestras. El modo breve puede subestimar la velocidad. Windows solo identifica la red móvil si controla el módem."};
            Add(info,18,492,814,43);info.Anchor=details.Anchor;
            FormClosing+=delegate(object o,FormClosingEventArgs e){
                if(cancel!=null){cancel.Cancel();if(e.CloseReason==CloseReason.UserClosing)e.Cancel=true;}
            };
            RefreshLog();
        }
        void ShowDetails(){
            if(rows.SelectedItems.Count==0){details.Text=history.Items.Count==0?"Todavía no hay mediciones. Elige un modo y pulsa Iniciar prueba.":"";return;}
            var record=(SpeedRecord)rows.SelectedItems[0].Tag;
            details.Text="Carga útil  "+(record.Bytes/1024.0).ToString("0.#")+" KiB"+
                (plan.Known?"     ·     Frente al plan actual    ↓ "+(100.0*record.Down/plan.Down).ToString("0.#")+" %    ↑ "+(100.0*record.Up/plan.Up).ToString("0.#")+" %":"");
        }
        void RefreshLog(){
            rows.Items.Clear();
            foreach(var r in history.Items)rows.Items.Add(new ListViewItem(new[]{r.Date,r.Link,r.Mode,r.Down.ToString(),r.Up.ToString(),r.Latency+" ms",r.Jitter+" ms"}){Tag=r});
            if(rows.Items.Count>0)rows.Items[0].Selected=true;
            ShowDetails();clear.Enabled=cancel==null && history.Items.Count>0;
        }
        async void Measure(){
            if(cancel!=null){cancel.Cancel();run.Enabled=false;phase.Text="Cancelando…";return;}
            bool brief=mode.SelectedIndex==0;
            cancel=new CancellationTokenSource(TimeSpan.FromSeconds(100));var token=cancel.Token;
            mode.Enabled=clear.Enabled=false;run.Text="Cancelar";progress.Visible=true;progress.Style=ProgressBarStyle.Marquee;
            try{
                var measure=new SpeedMeasurement(token,s=>BeginInvoke(new Action(delegate{if(cancel!=null && cancel.Token==token && !token.IsCancellationRequested)phase.Text=s;})));
                var result=await Task.Run(()=>measure.Run(brief));
                token.ThrowIfCancellationRequested();
                phase.Text="↓ "+result.Down+" kb/s     ↑ "+result.Up+" kb/s     "+result.Latency+" ms";
                try{history.Add(result);RefreshLog();}
                catch(Exception e){MessageBox.Show(this,e.Message,"Prueba completada sin guardar");}
            }catch(Exception error){
                phase.Text=token.IsCancellationRequested?"Prueba cancelada o tiempo agotado.":"Prueba incompleta. Revisa la conexión.";
                if(!token.IsCancellationRequested)MessageBox.Show(this,error.GetBaseException().Message,"No se guardó la medición");
            }finally{
                cancel.Dispose();cancel=null;progress.Visible=false;run.Text="Iniciar prueba";mode.Enabled=run.Enabled=true;clear.Enabled=history.Items.Count!=0;
            }
        }
    }
}
