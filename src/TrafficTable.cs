using System;
using System.IO;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;

namespace NautaReconnect {
    // A single dark header, section counters and compact access controls.
    internal sealed class TrafficTable:IDisposable {
        readonly ListView list;
        readonly ImageList height=new ImageList();
        readonly Dictionary<string,Icon> icons=new Dictionary<string,Icon>(StringComparer.OrdinalIgnoreCase);
        static readonly string[] Titles={"Aplicación o servicio","Carpeta · Descripción","Bajada","Subida","Total","Prioridad","Tope subida","Ahora"};
        internal Func<string,bool> Editable=NetworkFilters.Safe;
        static int S(int n){return Theme.S(n);}
        internal TrafficTable(ListView table){
            list=table;
            height.ImageSize=new Size(S(16),S(23));list.SmallImageList=height;
            int[] widths={200,228,80,80,72,76,94,123};
            for(int i=0;i<Titles.Length;i++)list.Columns.Add(Titles[i],S(widths[i]),i>=2 && i<=4?HorizontalAlignment.Right:HorizontalAlignment.Left);
            list.Resize+=delegate{Fit();};
            Fit();
            list.OwnerDraw=true;
            list.DrawColumnHeader+=delegate(object o,DrawListViewColumnHeaderEventArgs e){
                Fill(e.Graphics,e.Bounds,Palette.Raised);Text(e.Graphics,e.Bounds,e.Header.Text,Palette.Secondary,Theme.Strong,e.ColumnIndex);
            };
            list.DrawItem+=delegate(object o,DrawListViewItemEventArgs e){
                if(e.Item.Tag!=null)return;
                Fill(e.Graphics,e.Bounds,Palette.Border);
                Text(e.Graphics,e.Bounds,e.Item.Text,Palette.Text,Theme.Strong,0);
            };
            list.DrawSubItem+=Paint;
        }
        internal void Fit(){
            int width=list.Width-SystemInformation.VerticalScrollBarWidth-S(4);
            for(int i=1;i<list.Columns.Count;i++)width-=list.Columns[i].Width;
            width=Math.Max(S(160),width);
            if(list.Columns[0].Width!=width)list.Columns[0].Width=width;
        }
        internal void SetSort(int column,bool asc){
            for(int i=0;i<Titles.Length;i++)list.Columns[i].Text=Titles[i]+(i==column?(asc?"  ▴":"  ▾"):"");
        }
        static void Fill(Graphics g,Rectangle r,Color color){using(var b=new SolidBrush(color))g.FillRectangle(b,r);}
        static void Text(Graphics g,Rectangle bounds,string text,Color color,Font font,int column){
            bounds.Inflate(-S(6),0);
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
            if(column>=2 && column<=4)flags|=TextFormatFlags.Right;
            TextRenderer.DrawText(g,text,font,bounds,color,flags);
        }
        Icon IconFor(string key){
            if(!NetworkFilters.Safe(key) || key.StartsWith("svc:") || key.StartsWith("pkg:"))return SystemIcons.Application;
            Icon icon;
            if(!icons.TryGetValue(key,out icon) && icons.Count<512){
                try{if(NetworkFilters.LocalFile(key))icon=Icon.ExtractAssociatedIcon(key);}catch(Exception){}
                icons[key]=icon;
            }
            return icon??SystemIcons.Application;
        }
        void Paint(object sender,DrawListViewSubItemEventArgs e){
            if(e.Item.Tag==null)return;
            var r=e.Bounds;
            if(e.ColumnIndex==0)r.Width=list.Columns[0].Width;
            Fill(e.Graphics,r,e.Item.Selected?Color.FromArgb(42,67,99):e.Item.BackColor);
            if(e.ColumnIndex==0){
                string key=(string)e.Item.Tag;
                int mid=r.Top+r.Height/2;
                var box=new Rectangle(r.Left+S(7),mid-S(7),S(14),S(14));
                bool enabled=Editable(key) || e.Item.Checked;
                bool allowed=!e.Item.Checked;
                Fill(e.Graphics,box,!enabled?Palette.Border:allowed?Palette.Accent:Palette.Danger);
                if(allowed){
                    using(var p=new Pen(Palette.OnAccent,S(2)))e.Graphics.DrawLines(p,new[]{new Point(box.X+S(3),mid),new Point(box.X+S(6),mid+S(3)),new Point(box.X+S(11),mid-S(3))});
                }else Fill(e.Graphics,new Rectangle(box.X+S(3),mid-S(1),S(8),S(2)),Palette.OnAccent);
                e.Graphics.DrawIcon(IconFor(key),new Rectangle(r.Left+S(27),mid-S(8),S(16),S(16)));
                r.X+=S(43);r.Width-=S(43);
            }
            Text(e.Graphics,r,e.SubItem.Text,e.SubItem.ForeColor,Theme.Body,e.ColumnIndex);
        }
        public void Dispose(){
            foreach(var icon in icons.Values)if(icon!=null)icon.Dispose();
            icons.Clear();height.Dispose();
        }
    }
}