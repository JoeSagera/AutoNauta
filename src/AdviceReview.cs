using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace NautaReconnect {
    internal sealed class AdviceReview:Form {
        readonly AdviceImport import;
        readonly TextBox input=new TextBox{Multiline=true,MaxLength=100000,ScrollBars=ScrollBars.Vertical};
        readonly ListView table=new ListView{View=View.Details,FullRowSelect=true,CheckBoxes=true,MultiSelect=false,HideSelection=false};
        readonly Label summary=new Label(),path=new Label();
        readonly TextBox issues=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical};
        readonly FlatButton save=new FlatButton("Guardar selección",ButtonKind.Secondary);
        readonly FlatButton apply=new FlatButton("Guardar y aplicar",ButtonKind.Primary);
        internal bool ActivateProfile;
        static int S(int x){return Theme.S(x);}
        void Add(Control c,int x,int y,int w,int h){
            c.SetBounds(S(x),S(y),S(w),S(h));Controls.Add(c);
        }
        FlatButton ButtonAt(string title,int x,int y,int w,Action click){
            var button=new FlatButton(title,ButtonKind.Secondary);
            Add(button,x,y,w,32);button.Click+=delegate{click();};return button;
        }
        internal AdviceReview(AdviceImport proposal){
            import=proposal;
            Text="Revisar respuesta de IA  ·  "+import.Profile;
            StartPosition=FormStartPosition.CenterParent;Font=Theme.Body;BackColor=Palette.Background;ForeColor=Palette.Text;
            AutoScaleMode=AutoScaleMode.None;ShowInTaskbar=false;
            ClientSize=new Size(S(855),S(618));MinimumSize=SizeFromClientSize(new Size(S(780),S(535)));
            var wide=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            var bottom=AnchorStyles.Bottom|AnchorStyles.Right;
            var title=new Label{Text="Cambios para "+import.Profile,Font=Theme.Headline};
            Add(title,18,16,425,31);
            ButtonAt("Pegar respuesta",537,12,150,delegate{
                try{if(Clipboard.ContainsText()){input.Text=Clipboard.GetText();Analyze();}else summary.Text="No hay texto en el portapapeles.";}
                catch(System.Runtime.InteropServices.ExternalException){summary.Text="Portapapeles ocupado. Usa Ctrl+V.";}
            }).Anchor=AnchorStyles.Top|AnchorStyles.Right;
            ButtonAt("Analizar",697,12,140,Analyze).Anchor=AnchorStyles.Top|AnchorStyles.Right;
            Add(new Label{Text="Pega la respuesta o filas con nombre.exe | permitir | alta | 0. Usa mantener para conservar prioridad o tope.",ForeColor=Palette.Secondary},18,53,740,22);
            input.BackColor=Palette.Surface;input.ForeColor=Palette.Text;input.AccessibleName="Respuesta de la IA";
            Add(input,18,80,819,102);input.Anchor=wide;
            Add(summary,18,197,545,27);summary.ForeColor=Palette.Accent;
            ButtonAt("Marcar todo",582,188,122,delegate{Mark(true);}).Anchor=AnchorStyles.Top|AnchorStyles.Right;
            ButtonAt("Desmarcar",714,188,123,delegate{Mark(false);}).Anchor=AnchorStyles.Top|AnchorStyles.Right;
            table.Columns.Add("Aplicación o servicio",S(235));table.Columns.Add("Guardado",S(260));table.Columns.Add("Propuesta",S(280));
            table.BackColor=Palette.Surface;table.ForeColor=Palette.Text;
            Add(table,18,231,819,195);table.Anchor=wide|AnchorStyles.Bottom;
            table.SelectedIndexChanged+=delegate{
                if(table.SelectedItems.Count>0)path.Text=((AdviceChange)table.SelectedItems[0].Tag).Key;
            };
            table.ItemChecked+=delegate{if(IsHandleCreated)BeginInvoke(new Action(UpdateButtons));};
            path.AutoEllipsis=true;path.ForeColor=Palette.Secondary;
            Add(path,18,435,819,24);path.Anchor=bottom|AnchorStyles.Left;
            issues.BackColor=Palette.Surface;issues.ForeColor=Palette.Warning;
            Add(issues,18,462,819,59);issues.Anchor=path.Anchor;
            var note=new Label{Text="Guardar y aplicar activa el perfil completo, incluidos los cambios que ya tenía guardados.",ForeColor=Palette.Secondary};
            Add(note,18,534,819,23);note.Anchor=path.Anchor;
            var cancel=ButtonAt("Cancelar",356,568,124,delegate{DialogResult=DialogResult.Cancel;});
            cancel.Anchor=bottom;CancelButton=cancel;
            Add(save,491,568,166,32);Add(apply,667,568,170,32);save.Anchor=apply.Anchor=bottom;
            save.Click+=delegate{Save(false);};apply.Click+=delegate{Save(true);};
            input.TextChanged+=delegate{ResetReview();};ResetReview();
        }
        void ResetReview(){
            table.Items.Clear();summary.Text="Analiza el texto para comparar las reglas.";
            path.Text="";issues.Text="";save.Enabled=apply.Enabled=false;
        }
        void Mark(bool value){
            foreach(ListViewItem item in table.Items)if(item.Checked!=value)item.Checked=value;
            UpdateButtons();
        }
        void Analyze(){
            ResetReview();import.Parse(input.Text);
            foreach(var change in import.Changes){
                table.Items.Add(new ListViewItem(new[]{AdviceChange.Name(change.Key),change.Before,change.After}){Tag=change});
            }
            if(table.Items.Count>0)table.Items[0].Selected=true;
            issues.Text=import.Issues.Count==0?"Marca los cambios que quieras aceptar. Las demás reglas se conservan.":String.Join(Environment.NewLine,import.Issues);
            UpdateButtons();
        }
        void UpdateButtons(){
            if(IsDisposed)return;
            int n=table.CheckedItems.Count;
            save.Enabled=apply.Enabled=n>0;
            summary.Text=n+" de "+table.Items.Count+" cambios seleccionados   ·   "+import.Issues.Count+" avisos";
        }
        void Save(bool activate){
            var items=table.CheckedItems.Cast<ListViewItem>().Select(x=>(AdviceChange)x.Tag).ToArray();
            if(items.Length==0)return;
            try{import.Save(items);}
            catch(Exception e){MessageBox.Show(this,e.Message,"No se pudo completar la importación");return;}
            ActivateProfile=activate;DialogResult=DialogResult.OK;
        }
    }
}
