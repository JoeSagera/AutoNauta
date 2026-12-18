using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NautaReconnect {
    internal sealed class TrafficWindow : Form {
        sealed class Table:ListView {internal Table(){DoubleBuffered=true;}}
        readonly Table table=new Table();
        readonly Label status=new Label(),summary=new Label(),detail=new Label();
        readonly QosProfiles qos;
        bool polling,starting;
        Dictionary<string,QosRule> applied=new Dictionary<string,QosRule>(StringComparer.OrdinalIgnoreCase);
        readonly FlatButton configure,clear;
        readonly FlatButton[] views=new FlatButton[5];
        readonly Label hint=new Label();
        readonly CheckBox allAccess=new CheckBox{ThreeState=true,AutoCheck=false,ForeColor=Palette.Accent,Font=Theme.Strong};
        readonly Label identityLabel=new Label{AutoEllipsis=true};
        readonly Dictionary<string,TrafficIdentity> identities=new Dictionary<string,TrafficIdentity>(StringComparer.OrdinalIgnoreCase);
        string[] editable=new string[0];
        readonly TrafficTable painter;
        int view,sort=-1;
        bool ascending,busy;
        readonly TextBox search=new TextBox();
        internal NetworkWorker Worker {get{return trace;}}
        internal string ActiveProfile {get{return current<0?"Sin perfil activo":TrafficProfiles.Names[current];}}
        internal string RuleCount {get{return active.Count+" bloqueos   ·   "+applied.Count+" con QoS";}}
        internal void Reveal(string path){view=0;search.Text=path;RefreshRows();}
        internal void Measure(){if(history!=null)using(var dialog=new SpeedWindow(history,speed))dialog.ShowDialog(TopLevelControl);}
        void ImportLegacy(){
            if(busy)return;
            try{
                using(var pick=new OpenFileDialog{Filter="Perfil de simplewall|*.xml",FileName="profile.xml",InitialDirectory=Path.GetDirectoryName(SimplewallImport.Source)}){
                    if(pick.ShowDialog(this)!=DialogResult.OK)return;
                    var data=SimplewallImport.Read(pick.FileName);
                    if(MessageBox.Show(this,data.Summary()+"\nOmitidos: "+String.Join(", ",data.Skipped.Take(12))+
                        "\n\n¿Reemplazar los permisos del perfil simplewall? Se conserva la QoS. Solo se importan bloqueos salientes explícitos. Las aplicaciones nuevas quedan permitidas. No se activará automáticamente.",
                        "Importar simplewall",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    profiles.Import(data);chooser.SelectedIndex=3;view=2;search.Clear();RefreshRows();
                }
            }catch(Exception){MessageBox.Show(this,"No se pudo importar el perfil XML de simplewall.");}
        }
        readonly ComboBox chooser=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=Palette.Raised,ForeColor=Palette.Text,AccessibleName="Perfil de red"};
        readonly FlatButton toggle,apply;
        readonly TrafficProfiles profiles;
        readonly string directory;
        readonly SpeedLog history;
        ProviderSpeed speed;
        readonly Label planInfo=new Label{AutoEllipsis=true};
        readonly NetworkWorker trace=new NetworkWorker();
        readonly Timer timer=new Timer{Interval=1000};
        readonly Stopwatch watch=new Stopwatch();
        readonly Dictionary<string,Traffic> totals=new Dictionary<string,Traffic>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> active=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        TrafficInventory inventory=new TrafficInventory(false);
        Dictionary<string,Traffic> rates=new Dictionary<string,Traffic>(StringComparer.OrdinalIgnoreCase);
        int selected,current=-1,ticks;
        bool loading,refreshing;
        double seconds=1,measuredSeconds;
        static int S(int x){return Theme.S(x);}
        internal TrafficWindow(string directory,bool live){
            this.directory=directory;
            try{history=new SpeedLog(directory);}
            catch(Exception){Shown+=delegate{MessageBox.Show(this,"No se pudo leer velocidad.json. Se conserva el archivo y se deshabilita el historial.","Mediciones");};}
            try{speed=ProviderSpeed.Load(directory);}
            catch(Exception){
                speed=ProviderSpeed.Plans[0];
                Shown+=delegate{MessageBox.Show(this,"No se pudo leer conexion.json. Revisa Mi conexión para guardar los valores de nuevo.","Mi conexión");};
            }
            profiles=new TrafficProfiles(directory);
            qos=new QosProfiles(directory);
            Text="Control de red  ·  AutoNauta";Font=Theme.Body;BackColor=Palette.Background;ForeColor=Palette.Text;
            StartPosition=FormStartPosition.CenterScreen;AutoScaleMode=AutoScaleMode.None;
            MinimumSize=SizeFromClientSize(new Size(S(875),S(430)));
            ClientSize=new Size(S(1010),S(630));
            LabelAt(status,16,8,294,31);status.Font=Theme.Headline;
            LabelAt(planInfo,316,8,254,31);planInfo.ForeColor=Palette.Accent;
            ShowSpeed();
            LabelAt(summary,571,8,423,31);summary.TextAlign=ContentAlignment.MiddleRight;summary.AutoEllipsis=true;
            summary.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            chooser.Items.AddRange(TrafficProfiles.Names);chooser.SelectedIndex=0;Controls.Add(chooser);
            chooser.SelectedIndexChanged+=delegate{selected=chooser.SelectedIndex;RefreshRows();};
            var import=ButtonAt("Importar simplewall",224,48,154,ImportLegacy);
            apply=ButtonAt("Aplicar perfil",410,48,119,Apply);apply.Kind=ButtonKind.Primary;
            clear=ButtonAt("Desactivar",535,48,98,ClearFilters);
            var scan=ButtonAt("Actualizar",639,48,98,RefreshNetwork);
            var config=ButtonAt("Mi conexión",743,48,116,ConfigureSpeed);
            var measure=ButtonAt("Medir conexión",865,48,129,delegate{
                using(var dialog=new SpeedWindow(history,speed))dialog.ShowDialog(this);
            });
            measure.Enabled=history!=null;
            Action fitTools=delegate{
                int available=ClientSize.Width-S(32);
                int left=S(16);
                foreach(var button in new Control[]{chooser,import,apply,clear,scan,config,measure}){
                    double fraction=button==measure ? .15 : button==chooser?.185 : button==import?.165 : (button==scan || button==clear ? .115 : .135);
                    int width=(int)Math.Round(available*fraction);
                    button.SetBounds(left,S(button==chooser?53:48),width-S(5),S(33));left+=width;
                }
            };
            Resize+=delegate{fitTools();};fitTools();
            config.AccessibleDescription="Configurar plan y velocidad del proveedor para todos los perfiles";
            scan.Enabled=live;
            var captions=new[]{"Aplicaciones","Servicios","Mis reglas","Con tráfico","Paquetes"};
            for(int i=0;i<views.Length;i++){
                int index=i;
                views[i]=ButtonAt(captions[i],16+i*94,94,92,delegate{view=index;table.SelectedItems.Clear();RefreshRows();});
            }
            var searchLabel=new Label{Text="Buscar"};LabelAt(searchLabel,605,95,50,28);
            searchLabel.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            Place(search,657,99,212,26);search.BackColor=Palette.Raised;search.ForeColor=Palette.Text;
            search.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            search.TextChanged+=delegate{RefreshRows();};search.AccessibleName="Buscar por nombre, ruta, descripción o fabricante";
            var pick=ButtonAt("+ Ejecutable",875,94,119,delegate{});
            pick.Anchor=AnchorStyles.Right|AnchorStyles.Top;
            var addMenu=new ContextMenuStrip{Renderer=new MenuRenderer(),BackColor=Palette.Raised,ForeColor=Palette.Text,ShowImageMargin=false};
            addMenu.Items.Add("Prioridad y subida…",null,delegate{Pick(false);});
            addMenu.Items.Add("Bloquear ejecutable…",null,delegate{Pick(true);});
            pick.Click+=delegate{if(!busy)addMenu.Show(pick,0,pick.Height);};
            pick.Disposed+=delegate{addMenu.Dispose();};
            Place(allAccess,22,130,260,29);
            allAccess.Click+=delegate{ChangeAll();};
            LabelAt(hint,284,130,710,29);hint.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
            hint.TextAlign=ContentAlignment.MiddleRight;hint.AutoEllipsis=true;
            Place(table,16,164,978,325);table.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top|AnchorStyles.Bottom;
            table.ShowItemToolTips=true;
            table.View=View.Details;table.FullRowSelect=true;table.MultiSelect=false;table.HideSelection=false;
            table.BackColor=Palette.Surface;table.ForeColor=Palette.Text;table.BorderStyle=BorderStyle.None;
            painter=new TrafficTable(table);
            painter.Editable=Editable;
            table.ColumnClick+=delegate(object o,ColumnClickEventArgs e){
                ascending=sort==e.Column?!ascending:e.Column==0;sort=e.Column;
                painter.SetSort(sort,ascending);RefreshRows();
            };
            table.SelectedIndexChanged+=delegate{if(!refreshing)Selection();};
            table.MouseClick+=delegate(object o,MouseEventArgs e){
                var row=table.GetItemAt(e.X,e.Y);
                if(row==null || row.Tag==null || busy)return;
                if(e.Button==MouseButtons.Left && e.X-row.Bounds.Left<S(28) && toggle.Enabled)Toggle();
            };
            table.MouseDoubleClick+=delegate(object o,MouseEventArgs e){
                if(e.X>S(30) && configure.Enabled)Configure(Key);
            };
            table.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyCode==Keys.Space){e.SuppressKeyPress=true;if(toggle.Enabled)Toggle();}
                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;if(configure.Enabled)Configure(Key);}
            };
            KeyPreview=true;
            KeyDown+=delegate(object o,KeyEventArgs e){
                if(e.Control && e.KeyCode==Keys.F){search.Focus();search.SelectAll();e.SuppressKeyPress=true;}
                if(e.KeyCode==Keys.F5 && live)RefreshNetwork();
            };
            LabelAt(detail,16,501,676,34);detail.AutoEllipsis=true;detail.ForeColor=Palette.Accent;
            toggle=ButtonAt("Bloquear",707,501,116,Toggle);
            configure=ButtonAt("Prioridad y subida",830,501,164,delegate{Configure(Key);});
            foreach(var b in new[]{toggle,configure})b.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
            LabelAt(identityLabel,16,540,978,28);
            var note=new Label{Text="Casilla marcada = permitido. Doble clic para editar QoS. Las reglas siguen activas al volver al inicio. Usa Desactivar para retirarlas."};
            LabelAt(note,16,570,606,48);note.ForeColor=Palette.Muted;
            var review=ButtonAt("Pegar respuesta de IA",635,575,186,ReviewAdvice);
            review.Anchor=AnchorStyles.Bottom|AnchorStyles.Right;
            var ask=ButtonAt("✦  Consultar IA",830,575,164,ShowAdvice);
            ask.Anchor=AnchorStyles.Bottom|AnchorStyles.Right;ask.Kind=ButtonKind.Primary;
            ask.AccessibleDescription="Generar y copiar un prompt con el inventario y las reglas del perfil seleccionado";
            foreach(var label in new[]{detail,note,identityLabel})label.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom;
            FormClosing+=delegate(object o,FormClosingEventArgs e){if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
            RefreshRows();
            if(live)Shown+=delegate{
                RefreshNetwork();
                timer.Tick+=delegate{UpdateTraffic();};timer.Start();
            };
        }
        void Place(Control c,int x,int y,int w,int h){c.SetBounds(S(x),S(y),S(w),S(h));Controls.Add(c);}
        void LabelAt(Label label,int x,int y,int w,int h){
            label.TextAlign=ContentAlignment.MiddleLeft;label.ForeColor=Palette.Secondary;Place(label,x,y,w,h);
        }
        FlatButton ButtonAt(string caption,int x,int y,int w,Action click){
            var b=new FlatButton(caption,ButtonKind.Secondary);Place(b,x,y,w,33);b.Click+=delegate{click();};return b;
        }
        async void RefreshNetwork(){
            if(starting || busy)return;
            Scan();
            if(trace.Connected){if(!watch.IsRunning)watch.Restart();return;}
            starting=true;summary.Text="Solicitando permisos de red…";
            try{await Task.Run(()=>trace.Start());if(!IsDisposed)watch.Restart();}
            catch(Exception e){
                if(!IsDisposed)MessageBox.Show(this,e.Message+"\nPuedes editar el perfil y pulsar Actualizar para reintentar.","Permisos de red");
            }finally{starting=false;if(IsDisposed)trace.Dispose();}
        }
        async void Scan(){
            if(loading)return;
            loading=true;
            try{
                var previous=inventory;
                var result=await Task.Run(()=>new TrafficInventory(true,previous));
                if(!IsDisposed){
                    inventory=result;
                    foreach(var key in inventory.DisplayNames.Keys)identities.Remove(key);
                    RefreshRows();
                }
            }
            catch(Exception){inventory.Warning=" · Inventario incompleto";}
            finally{loading=false;}
        }
        static string Bytes(double n){
            string[] unit={"B","KB","MB","GB","TB"};int i=0;
            while(n>=1024 && i<4){n/=1024;i++;}
            return n.ToString(i==0?"0":"0.#")+" "+unit[i];
        }
        static Traffic Get(Dictionary<string,Traffic> items,string key){
            Traffic value;if(!items.TryGetValue(key,out value))items[key]=value=new Traffic();return value;
        }
        async void UpdateTraffic(){
            if(polling || starting || busy)return;
            polling=true;
            Dictionary<int,Traffic> batch;
            try{batch=await Task.Run(()=>trace.Read());}
            catch(Exception){
                trace.Dispose();active.Clear();applied.Clear();current=-1;rates.Clear();
                if(!IsDisposed){summary.Text=trace.Error;RefreshRows();}
                return;
            }finally{polling=false;}
            if(IsDisposed)return;
            if(applied.Count>0 && trace.PolicyLost){
                applied.Clear();current=-1;
                MessageBox.Show(this,"El proceso de QoS terminó. Revisa las políticas de Windows y vuelve a aplicar el perfil. Los bloqueos WFP se conservan.","QoS");
            }
            if(++ticks%12==0 && Visible && WindowState!=FormWindowState.Minimized)Scan();
            seconds=Math.Max(.01,watch.Elapsed.TotalSeconds);watch.Restart();
            if(trace.Error==null)measuredSeconds+=seconds;
            rates.Clear();var sum=new Traffic();
            foreach(var entry in batch){
                string path=TrafficInventory.Image(entry.Key)??("PID "+entry.Key+" · sin ruta");
                Get(rates,path).Add(entry.Value);Get(totals,path).Add(entry.Value);sum.Add(entry.Value);
            }
            foreach(var item in inventory.Services){
                int pid=item.Value;Traffic bytes;
                if(pid>0 && inventory.Owners[pid]==1 && batch.TryGetValue(pid,out bytes)){
                    Get(rates,item.Key).Add(bytes);Get(totals,item.Key).Add(bytes);
                }
            }
            summary.Text=(trace.Error??("↓ "+Bytes(sum.Down/seconds)+"/s     ↑ "+Bytes(sum.Up/seconds)+"/s"+(trace.Lost?" · Muestra parcial":"")))+inventory.Warning;
            if(Visible && WindowState!=FormWindowState.Minimized)RefreshRows();
        }
        string Key {get{return table.SelectedItems.Count==0?null:(string)table.SelectedItems[0].Tag;}}
        void ShowSpeed(){
            planInfo.Text=speed.Known?"Plan   "+speed.Rates:"Plan sin configurar";
        }
        void ConfigureSpeed(){
            using(var dialog=new ProviderEditor(speed)){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    var result=dialog.Result;result.Save(directory);speed=result;ShowSpeed();
                }catch(Exception e){MessageBox.Show(this,e.Message,"No se pudo guardar la conexión");}
            }
        }
        void ShowAdvice(){
            string connection=ConnectionKind.Detect();
            using(var context=new AdviceContext(TrafficProfiles.Names[selected],speed,history==null?0:history.Items.Count,connection,trace.Error==null && measuredSeconds>0)){
                if(context.ShowDialog(this)!=DialogResult.OK)return;
                GenerateAdvice(context,connection);
            }
        }
        HashSet<string> InventoryKeys(){
            var rules=profiles[selected];
            var keys=new HashSet<string>(inventory.Processes.Values,StringComparer.OrdinalIgnoreCase);
            keys.UnionWith(inventory.Services.Where(x=>x.Value>0).Select(x=>x.Key));
            keys.UnionWith(totals.Keys);keys.UnionWith(rules);keys.UnionWith(qos[selected].Keys);
            keys.RemoveWhere(x=>x.StartsWith("svc:WireGuardTunnel$",StringComparison.OrdinalIgnoreCase) || !x.StartsWith("svc:") && !x.EndsWith(".exe",StringComparison.OrdinalIgnoreCase));
            return keys;
        }
        void ReviewAdvice(){
            if(busy || starting){MessageBox.Show(this,"Espera a que termine la operación de red.");return;}
            var proposal=new AdviceImport(selected,profiles,qos,InventoryKeys(),Editable);
            using(var dialog=new AdviceReview(proposal)){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                search.Clear();view=2;RefreshRows();
                if(dialog.ActivateProfile)Apply();
            }
        }
        void GenerateAdvice(AdviceContext context,string connection){
            var rules=profiles[selected];
            var keys=InventoryKeys();
            keys.RemoveWhere(x=>x.StartsWith("svc:")?!context.Services:!context.Apps);
            bool measured=context.Usage && trace.Error==null && watch.IsRunning;
            var records=history==null?Enumerable.Empty<SpeedRecord>():history.Items.Take(context.HistoryCount);
            var advice=new TrafficAdvice(selected,TimeSpan.FromSeconds(measuredSeconds),measured,trace.Lost,
                context.Plan?speed:null,records,context.Link?connection:null,context.Goal,keys.Count>0);
            foreach(string key in keys.OrderBy(x=>x.StartsWith("svc:"))
                .ThenByDescending(x=>measured && totals.ContainsKey(x)?totals[x].Down+totals[x].Up:0)
                .ThenBy(x=>Path.GetFileName(x),StringComparer.OrdinalIgnoreCase)){
                Traffic rate,total;rates.TryGetValue(key,out rate);totals.TryGetValue(key,out total);
                int pid;bool service=key.StartsWith("svc:");
                bool running=inventory.Services.TryGetValue(key,out pid) && pid>0;
                advice.Add(key,Editable(key),rules.Contains(key),Rule(qos[selected],key),rate,total,seconds,
                    measured && (!service || running),measured && running && inventory.Owners[pid]>1);
            }
            using(var dialog=new AdviceWindow(TrafficProfiles.Names[selected],advice.ToString(),Clipboard.SetText))dialog.ShowDialog(this);
        }
        TrafficIdentity Identity(string key){
            TrafficIdentity identity;
            if(!identities.TryGetValue(key,out identity)){
                string name;inventory.DisplayNames.TryGetValue(key,out name);
                identities[key]=identity=new TrafficIdentity(key,name);
            }
            return identity;
        }
        bool Editable(string key){
            return NetworkFilters.Safe(key) && (!key.StartsWith("svc:") || inventory.EditableServices.Contains(key));
        }
        void ChangeAll(){
            if(busy || editable.Length==0)return;
            bool allow=allAccess.CheckState!=CheckState.Checked;
            try{
                profiles.SetAllowed(selected,editable,allow);
                RefreshRows();
            }catch(Exception e){MessageBox.Show(this,e.Message,"No se pudo guardar la selección");}
        }
        void Selection(){
            string key=Key;
            bool blocked=key!=null && profiles[selected].Contains(key);
            toggle.Text=blocked?"Permitir":"Bloquear";
            toggle.Enabled=!busy && (blocked || Editable(key));
            configure.Enabled=!busy && !blocked && NetworkFilters.Safe(key) && !key.StartsWith("svc:") && !key.StartsWith("pkg:");
            detail.Text=key==null?"Selecciona una aplicación o un servicio.":
                key.StartsWith("svc:")?"Servicio · "+key.Substring(4)+"  |  La prioridad se configura por ejecutable.":key;
            identityLabel.Text=key==null?"Busca por nombre, carpeta, descripción o fabricante. La casilla general solo cambia los resultados editables.":
                Identity(key).Details+(Editable(key)?"":"    ·    Protegido o sin identidad compatible");
        }
        static QosRule Rule(Dictionary<string,QosRule> set,string key){
            QosRule rule;return set.TryGetValue(key,out rule)?rule:null;
        }
        int Group(string key){
            var rule=Rule(qos[selected],key);
            if(profiles[selected].Contains(key))return 3;
            if(rule!=null)return rule.Dscp==46?0:1;
            return 2;
        }
        string State(string key){
            if(active.Contains(key))return "Bloqueado";
            var rule=Rule(applied,key);
            return rule==null?"Sin regla":rule.Description;
        }
        long Value(string key){
            Traffic rate,total;rates.TryGetValue(key,out rate);totals.TryGetValue(key,out total);
            var rule=Rule(qos[selected],key);
            if(sort==1)return 0;
            switch(sort>1?sort-1:sort){
                case 0:return 0;
                case 1:return rate==null?0:rate.Down;
                case 2:return rate==null?0:rate.Up;
                case 3:return total==null?0:total.Up+total.Down;
                case 4:return rule==null || rule.Dscp==-1?1:rule.Dscp==46?2:0;
                case 5:return rule==null?0:rule.Kbps;
                case 6:return active.Contains(key)?2:applied.ContainsKey(key)?1:0;
                default:return rate==null?0:rate.Up+rate.Down;
            }
        }
        ListViewItem Row(int index,string key,string[] cells){
            ListViewItem row;
            if(index<table.Items.Count){
                row=table.Items[index];
                for(int i=0;i<cells.Length;i++)if(row.SubItems[i].Text!=cells[i])row.SubItems[i].Text=cells[i];
            }else{
                row=new ListViewItem(cells){UseItemStyleForSubItems=false};table.Items.Add(row);
            }
            row.Tag=key;if(key==null)row.ToolTipText="";return row;
        }
        internal void RefreshRows(){
            var rules=profiles[selected];
            for(int i=0;i<views.Length;i++){
                views[i].Kind=i==view?ButtonKind.Secondary:ButtonKind.Quiet;
                views[i].BackColor=i==view?Palette.Raised:Palette.Background;
                views[i].Font=i==view?Theme.Strong:Theme.Body;
            }
            status.Text=busy?"Actualizando reglas…":current<0?(active.Count==0?"Control de red  ·  Inactivo":"Bloqueos activos  ·  QoS detenida"):TrafficProfiles.Names[current]+"  ·  Activo";
            status.ForeColor=current<0?Palette.Text:Palette.Accent;
            var effective=qos.Effective(selected,rules);
            bool same=active.SetEquals(rules) && applied.Count==effective.Count && effective.All(x=>Rule(applied,x.Key)==x.Value);
            apply.Enabled=!busy && (current!=selected || !same);
            clear.Enabled=!busy && (active.Count+applied.Count>0 || current>=0);
            hint.Text=TrafficProfiles.Names[selected]+"    ·    "+effective.Count+" con QoS    ·    "+rules.Count+" bloqueos    ·    "+
                (same && current==selected?"Perfil aplicado":"Cambios guardados. Pulsa Aplicar perfil para activarlos.");
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool services=view==1;
            if(view==2)keys.UnionWith(rules.Concat(qos[selected].Keys).Concat(active).Concat(applied.Keys));
            else if(view==3)keys.UnionWith(rates.Keys.Where(x=>!x.StartsWith("svc:")));
            else{
                if(selected==3)keys.UnionWith(profiles.Legacy.Inventory.Where(x=>x.StartsWith("svc:")==services));
                if(services)keys.UnionWith(inventory.Services.Keys);else keys.UnionWith(inventory.Processes.Values);
                keys.UnionWith(totals.Keys.Concat(active).Concat(rules).Concat(qos[selected].Keys).Concat(applied.Keys).Where(x=>x.StartsWith("svc:")==services));
            }
            if(view==4){
                keys.RemoveWhere(x=>!x.StartsWith("pkg:"));keys.UnionWith(inventory.Packages);
            }else if(view==0)keys.RemoveWhere(x=>x.StartsWith("pkg:"));
            string query=search.Text.Trim();
            keys.RemoveWhere(x=>Identity(x).Search.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0);
            editable=keys.Where(x=>rules.Contains(x) || Editable(x)).ToArray();
            int allowed=editable.Count(x=>!rules.Contains(x));
            allAccess.Enabled=!busy && editable.Length!=0;
            allAccess.CheckState=allowed==0?CheckState.Unchecked:allowed==editable.Length?CheckState.Checked:CheckState.Indeterminate;
            allAccess.Text="Permitir todas las visibles  ("+allowed+"/"+editable.Length+")";
            string previous=Key;
            int top=table.TopItem==null?0:table.TopItem.Index;
            bool freeze=table.ClientRectangle.Contains(table.PointToClient(Cursor.Position));
            var order=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            if(freeze)foreach(ListViewItem row in table.Items)if(row.Tag!=null)order[(string)row.Tag]=row.Index;
            table.BeginUpdate();refreshing=true;
            try{
                int index=0;
                string[] names={"Prioridad alta","Otras reglas de QoS","Acceso permitido","Sin acceso"};
                var groups=keys.GroupBy(Group).OrderBy(g=>g.Key);
                if(keys.Count==0)Row(index++,null,new[]{"Sin resultados","","","","","","",""});
                foreach(var group in groups){
                    var header=Row(index++,null,new[]{names[group.Key]+"   ("+group.Count()+"/"+keys.Count+")","","","","","","",""});
                    header.Selected=false;
                    foreach(string key in group.OrderBy(x=>order.ContainsKey(x)?order[x]:Int32.MaxValue)
                        .ThenBy(x=>(ascending?1:-1)*Value(x))
                        .ThenBy(x=>sort==1?Identity(x).Column:Path.GetFileName(x),(sort==0 || sort==1) && !ascending?ReverseName:StringComparer.OrdinalIgnoreCase)){
                        bool svc=key.StartsWith("svc:"),blocked=rules.Contains(key);
                        int pid;bool shared=svc && inventory.Services.TryGetValue(key,out pid) && pid>0 && inventory.Owners[pid]>1;
                        Traffic rate,total;
                        if(!rates.TryGetValue(key,out rate))rate=new Traffic();
                        if(!totals.TryGetValue(key,out total))total=new Traffic();
                        string missing=key.StartsWith("pkg:")?"—":shared?"Compartido":trace.Error!=null?"—":null;
                        var rule=Rule(qos[selected],key);
                        var identity=Identity(key);
                        var row=Row(index++,key,new[]{svc?key.Substring(4):key.StartsWith("pkg:")?"Paquete UWP":Path.GetFileName(key),identity.Column,missing??Bytes(rate.Down/seconds)+"/s",
                            missing??Bytes(rate.Up/seconds)+"/s",missing??Bytes(total.Down+total.Up),
                            blocked?"Bloqueado":svc?"—":rule==null?"Normal":rule.Priority,
                            blocked || rule==null?"—":rule.Limit,State(key)});
                        row.Checked=blocked;
                        row.ToolTipText=identity.Details+"\n"+key;
                        row.BackColor=blocked?Color.FromArgb(54,32,38):group.Key==0?Color.FromArgb(21,52,46):
                            group.Key==1?Color.FromArgb(27,41,61):Palette.Surface;
                        row.SubItems[1].ForeColor=Palette.Secondary;
                        row.SubItems[5].ForeColor=blocked?Palette.Danger:group.Key==0?Palette.ForLight(Light.Green):Palette.Secondary;
                        row.SubItems[6].ForeColor=blocked || rule==null?Palette.Muted:Palette.Accent;
                        row.SubItems[7].ForeColor=active.Contains(key)?Palette.Danger:applied.ContainsKey(key)?Palette.Accent:Palette.Muted;
                        if(row.Selected!=(key==previous))row.Selected=key==previous;
                        if(row.Selected && !row.Focused)row.Focused=true;
                    }
                }
                while(table.Items.Count>index)table.Items.RemoveAt(table.Items.Count-1);
            }finally{table.EndUpdate();refreshing=false;}
            painter.Fit();
            if(top>0 && top<table.Items.Count && table.TopItem!=table.Items[top])table.TopItem=table.Items[top];
            Selection();
        }
        static readonly IComparer<string> ReverseName=Comparer<string>.Create((a,b)=>StringComparer.OrdinalIgnoreCase.Compare(b,a));
        void Toggle(){if(Key!=null)Edit(Key);}
        void Edit(string key){
            try{
                if(key.StartsWith("svc:") && !profiles[selected].Contains(key))NetworkFilters.Descriptor(key.Substring(4));
                profiles.Toggle(selected,key);RefreshRows();
            }catch(Exception e){MessageBox.Show(this,e.Message,"No se pudo guardar el cambio");}
        }
        void Configure(string key){
            if(busy || key==null)return;
            if(!NetworkFilters.Safe(key) || key.StartsWith("svc:") || key.StartsWith("pkg:") || profiles[selected].Contains(key)){
                MessageBox.Show(this,"Elige un ejecutable permitido y sin protección.","QoS");return;
            }
            using(var editor=new QosEditor(TrafficProfiles.Names[selected],key,Rule(qos[selected],key))){
                if(editor.ShowDialog(this)!=DialogResult.OK)return;
                try{qos.Save(selected,editor.Result);RefreshRows();}
                catch(Exception e){MessageBox.Show(this,e.Message,"No se pudo guardar la regla");}
            }
        }
        void Pick(bool block){
            if(busy)return;
            using(var dialog=new OpenFileDialog{Filter="Aplicaciones (*.exe)|*.exe",Title=block?"Bloquear en el perfil":"Prioridad y subida"}){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                string key=dialog.FileName;
                if(!block)Configure(key);
                else if(!profiles[selected].Contains(key))Edit(key);
                view=2;search.Clear();RefreshRows();
            }
        }
        async void Apply(){
            if(busy || starting)return;
            int index=chooser.SelectedIndex;
            if(index==3 && MessageBox.Show(this,"Revisa los bloqueos, incluida cualquier VPN. Este perfil puede interrumpir la conexión. Solo afecta a salidas de los destinos incluidos.\n\nOmitidos en la importación: "+String.Join(", ",profiles.Legacy.Skipped.Take(12))+"\n¿Aplicar ahora?","simplewall",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            var rules=profiles[index];
            var next=qos.Effective(index,rules);
            if(rules.Any(x=>x.StartsWith("svc:")) && MessageBox.Show(this,"Bloquear servicios puede interrumpir funciones de Windows. ¿Aplicar estos bloqueos?\n\n"+
                String.Join(", ",rules.Where(x=>x.StartsWith("svc:")).Select(x=>x.Substring(4))),"Servicios",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            busy=true;RefreshRows();
            try{
                if(!trace.Connected){await Task.Run(()=>trace.Start());watch.Restart();}
                string warning=await Task.Run(()=>trace.Apply(rules.ToArray(),next.Values.ToArray()));
                if(IsDisposed)return;
                active.Clear();active.UnionWith(rules);applied=next;current=index;
                if(warning.Length>0)MessageBox.Show(this,warning,"Control de red");
            }catch(Exception e){
                if(!IsDisposed)MessageBox.Show(this,e.Message+"\nSe conservan las preferencias guardadas.","No se aplicó el perfil");
            }finally{busy=false;if(!IsDisposed)RefreshRows();}
        }
        async void ClearFilters(){
            if(busy || starting)return;
            busy=true;RefreshRows();
            try{
                string warning=await Task.Run(()=>trace.Apply(new string[0],new QosRule[0]));
                active.Clear();current=-1;applied.Clear();
                if(warning.Length>0 && !IsDisposed)MessageBox.Show(this,warning,"Control de red");
            }catch(Exception e){if(!IsDisposed)MessageBox.Show(this,e.Message,"No se pudieron retirar las reglas");}
            finally{busy=false;if(!IsDisposed)RefreshRows();}
        }
        protected override void Dispose(bool disposing){
            if(disposing && !IsDisposed){
                timer.Dispose();trace.Dispose();
                if(painter!=null)painter.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}