using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace NautaReconnect {
    internal sealed class Dashboard:Panel {
        readonly TrafficWindow apps;
        readonly Func<Telemetry> metrics;
        readonly Func<Status> status;
        readonly bool live;
        readonly Timer timer=new Timer{Interval=1000};
        readonly Queue<Telemetry> series=new Queue<Telemetry>();
        readonly Color mint=Color.FromArgb(78,219,190);
        readonly FlatButton[] links=new FlatButton[3];
        readonly FlatButton measure;
        string vpn="Consultando…",vpnDetail="WireGuard";
        int tick;
        bool reading;
        static int S(int n){return Theme.S(n);}
        internal Dashboard(TrafficWindow apps,Func<Telemetry> metrics,Func<Status> status,Action<int> go,bool live){
            this.apps=apps;this.live=live;this.metrics=metrics;this.status=status;
            Dock=DockStyle.Fill;Visible=false;DoubleBuffered=true;ResizeRedraw=true;BackColor=Palette.Background;
            int[] destinations={1,2,4};
            for(int i=0;i<3;i++){
                int page=destinations[i];
                var button=new FlatButton(new[]{"Gestionar cuenta   →","Editar perfiles   →","Gestionar VPN   →"}[i],ButtonKind.Secondary);
                button.Click+=delegate{go(page);};Controls.Add(button);links[i]=button;
            }
            measure=new FlatButton("Medir conexión",ButtonKind.Primary);measure.Click+=delegate{apps.Measure();};Controls.Add(measure);
            if(!live){
                var rng=new Random(42);
                for(int i=0;i<59;i++)series.Enqueue(new Telemetry{RatesReady=true,DownloadBytesPerSecond=120000+63000*Math.Sin(i*.24)+rng.Next(93000),UploadBytesPerSecond=19000+rng.Next(54000)});
            }
            timer.Tick+=delegate{Sample();};
            VisibleChanged+=delegate{if(Visible){tick=0;Sample();timer.Start();}else{timer.Stop();if(live)series.Clear();}};
            Disposed+=delegate{timer.Dispose();};
        }
        async void Sample(){
            series.Enqueue(metrics());while(series.Count>60)series.Dequeue();Invalidate();
            if(tick++%10!=0 || reading)return;
            reading=true;
            try{
                var tunnel=live?await Task.Run(()=>WireGuardVpn.Read(false).FirstOrDefault(t=>t.Running)):new TunnelInfo{Name="Casa",Received=357192000,Sent=18902800};
                vpn=tunnel==null?"Sin túnel activo":tunnel.Name;
                vpnDetail=tunnel==null?"WireGuard":"↓ "+TunnelInfo.Volume(tunnel.Received)+"    ↑ "+TunnelInfo.Volume(tunnel.Sent);
            }catch{vpn="Estado no disponible";}
            finally{reading=false;if(!IsDisposed)Invalidate();}
        }
        protected override void OnResize(EventArgs e){
            base.OnResize(e);if(measure==null)return;
            measure.SetBounds(Width-S(173),S(21),S(149),S(35));
            for(int i=0;i<3;i++)links[i].SetBounds(S(42)+i*((Width-S(34))/3),Height-S(76),S(169),S(34));
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            var m=metrics();var st=status();
            Action<string,int,int,int,Font,Color> label=(text,x,yy,width,font,c)=>TextRenderer.DrawText(g,text,font,new Rectangle(x,yy,width,S(28)),c,
                TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            Action<Rectangle> card=r=>Theme.FillRounded(g,r,S(12),Palette.Surface,Palette.Border);
            using(var brush=new SolidBrush(Palette.ForLight(st.Light)))g.FillEllipse(brush,S(27),S(32),S(12),S(12));
            label(st.Message,S(49),S(23),Width-S(245),Theme.Headline,Palette.Text);
            int step=(Width-S(34))/3,y=Height-S(177);
            card(new Rectangle(S(24),S(76),Width-S(48),y-S(90)));
            string[] captions={"↓  Bajada","↑  Subida","Latencia TCP","Pérdida"};
            string[] fields={m.RatesReady?RateMonitor.Speed(m.DownloadBytesPerSecond):"—",m.RatesReady?RateMonitor.Speed(m.UploadBytesPerSecond):"—",m.LatencyMs.HasValue?m.LatencyMs+" ms":"—",m.LossText};
            for(int i=0;i<4;i++){
                int x=S(45)+i*((Width-S(90))/4);
                label(captions[i],x,S(89),S(174),Theme.Strong,i==0?mint:i==1?Palette.Accent:Palette.Secondary);
                label(fields[i],x,S(114),S(180),Theme.Metric,Palette.Text);
            }
            int bottom=y-S(53),h=bottom-S(158),left=S(45),w=Width-S(90);
            if(h>0 && w>0){
                using(var pen=new Pen(Palette.Border))for(int i=0;i<5;i++)g.DrawLine(pen,left,bottom-i*h/4,left+w,bottom-i*h/4);
                var data=series.ToArray();double peak=Math.Max(1,data.Where(t=>t.RatesReady).Select(t=>Math.Max(t.DownloadBytesPerSecond,t.UploadBytesPerSecond)).DefaultIfEmpty().Max());
                foreach(bool down in new[]{true,false}){
                    var color=down?mint:Palette.Accent;
                    var points=new List<PointF>();
                    for(int i=0;i<=data.Length;i++){
                        if(i<data.Length && data[i].RatesReady){
                            var v=down?data[i].DownloadBytesPerSecond:data[i].UploadBytesPerSecond;
                            points.Add(new PointF(left+w*(60-data.Length+i)/59f,bottom-h*(float)(v/peak)*.95f));continue;
                        }
                        if(points.Count>1){
                            using(var fill=new LinearGradientBrush(new Rectangle(left,bottom-h,w,h),Color.FromArgb(65,color),Color.FromArgb(0,color),90f))
                                g.FillPolygon(fill,points.Concat(new[]{new PointF(points.Last().X,bottom),new PointF(points.First().X,bottom)}).ToArray());
                            using(var pen=new Pen(color,Theme.F(1.7f)){LineJoin=LineJoin.Round})g.DrawLines(pen,points.ToArray());
                        }
                        points.Clear();
                    }
                }
                label("Tráfico del equipo   /   últimos 60 s",left,bottom+S(3),S(310),Theme.Small,Palette.Secondary);
                label("Pico    "+(peak>1?RateMonitor.Speed(peak):"—"),Width-S(192),bottom+S(3),S(160),Theme.Small,Palette.Secondary);
            }
            string[] names={"CUENTA NAUTA","CONTROL DE RED","VPN   /   WIREGUARD"};
            string[] values={m.Remaining.HasValue?RateMonitor.TimeText(m.Remaining):"Sin estimación",apps.ActiveProfile,vpn};
            string[] subs={"Tiempo restante   ·   "+m.ConnectionDrops+" caídas",apps.RuleCount,vpnDetail};
            for(int i=0;i<3;i++){
                int x=S(24)+i*step;
                card(new Rectangle(x,y,step-S(14),S(153)));
                label(names[i],x+S(17),y+S(9),step-S(46),Theme.Section,Palette.Secondary);
                label(values[i],x+S(17),y+S(35),step-S(46),Theme.Metric,Palette.Text);
                label(subs[i],x+S(17),y+S(61),step-S(46),Theme.Body,Palette.Secondary);
            }
        }
    }
}