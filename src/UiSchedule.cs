using System;
using System.Drawing;
using System.Windows.Forms;
namespace NautaReconnect {
    // Confirmation before closing the Nauta session, with "don't ask again".
    internal sealed class LogoutConfirmDialog : Form {
        readonly CheckBox skip;
        internal bool DontAskAgain { get { return skip.Checked; } }
        internal LogoutConfirmDialog() {
            Text = "Cerrar sesión Nauta"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; TopMost = true;
            StartPosition = FormStartPosition.CenterScreen; BackColor = Palette.Background; ForeColor = Palette.Text; Font = Theme.Body; AutoScaleMode = AutoScaleMode.None;
            int pad = Theme.S(16), width = Theme.S(340);
            var title = new Label { Text = "¿Cerrar ahora la sesión Nauta?", AutoSize = true, Font = Theme.Strong, ForeColor = Palette.Text, BackColor = Palette.Background, Location = new Point(pad,pad) };
            var info = new Label { Text = "Se corta Internet en esta red y deja de consumirse tiempo. La vigilancia queda en pausa; pulsa Iniciar cuando quieras volver a conectar.", AutoSize = false, ForeColor = Palette.Secondary, BackColor = Palette.Background, Width = width };
            info.Location = new Point(pad,title.Top + Theme.S(28));
            info.Height = TextRenderer.MeasureText(info.Text,Font,new Size(width,0),TextFormatFlags.WordBreak).Height + Theme.S(4);
            skip = new CheckBox { Text = "No volver a preguntar", AutoSize = true, ForeColor = Palette.Secondary, BackColor = Palette.Background, FlatStyle = FlatStyle.Flat, Location = new Point(pad,info.Bottom + Theme.S(12)) };
            var close = new FlatButton("Cerrar sesión",ButtonKind.Danger);
            var cancel = new FlatButton("Cancelar",ButtonKind.Secondary);
            foreach(var button in new[] { close,cancel }) { button.BackColor = Palette.Background; button.Width = Math.Max(Theme.S(92),button.PreferredWidthFor(button.Text)); }
            int top = skip.Bottom + Theme.S(16), right = pad + width;
            cancel.Location = new Point(right - cancel.Width,top); close.Location = new Point(cancel.Left - Theme.S(8) - close.Width,top);
            close.Click += delegate { DialogResult = DialogResult.OK; };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            AcceptButton = close; CancelButton = cancel;
            Controls.AddRange(new Control[] { title,info,skip,close,cancel });
            ClientSize = new Size(width + pad * 2,close.Bottom + pad);
            Shown += delegate { close.Focus(); };
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkFrame(Handle); }
    }
    // Small dialog for "close the Nauta session at HH:mm". OK = schedule,
    // Abort = remove the current schedule, Cancel = leave it unchanged.
    internal sealed class LogoutScheduleDialog : Form {
        readonly DateTimePicker time;
        internal LogoutScheduleDialog(DateTime? current) {
            Text = "Programar cierre de sesión"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; BackColor = Palette.Background; ForeColor = Palette.Text; Font = Theme.Body; AutoScaleMode = AutoScaleMode.None;
            int pad = Theme.S(16), width = Theme.S(340);
            var info = new Label { Text = "A esta hora AutoNauta cerrará la sesión Nauta y pausará la vigilancia, para que deje de consumirse tiempo. La computadora debe seguir encendida y sin suspender.", AutoSize = false, ForeColor = Palette.Secondary, BackColor = Palette.Background, Location = new Point(pad,pad), Width = width };
            info.Height = TextRenderer.MeasureText(info.Text,Font,new Size(width,0),TextFormatFlags.WordBreak).Height + Theme.S(4);
            var caption = new Label { Text = "Hora de cierre", AutoSize = true, Font = Theme.Strong, ForeColor = Palette.Text, BackColor = Palette.Background, Location = new Point(pad,info.Bottom + Theme.S(12)) };
            DateTime initial = current ?? DateTime.Now.Date.AddHours(DateTime.Now.Hour).AddMinutes(DateTime.Now.Minute < 30 ? 30 : 60);
            time = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Value = initial, Width = Theme.S(96), Location = new Point(pad,caption.Bottom + Theme.S(6)) };
            var save = new FlatButton(current.HasValue ? "Cambiar hora" : "Programar",ButtonKind.Primary);
            var remove = new FlatButton("Quitar programación",ButtonKind.Danger) { Visible = current.HasValue };
            var cancel = new FlatButton("Cancelar",ButtonKind.Quiet);
            foreach(var button in new[] { save,remove,cancel }) { button.BackColor = Palette.Background; button.Width = button.PreferredWidthFor(button.Text); }
            int top = time.Bottom + Theme.S(18), right = pad + width;
            cancel.Location = new Point(right - cancel.Width,top); save.Location = new Point(cancel.Left - Theme.S(8) - save.Width,top);
            remove.Location = new Point(pad,top);
            save.Click += delegate { DialogResult = DialogResult.OK; };
            remove.Click += delegate { DialogResult = DialogResult.Abort; };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            AcceptButton = save; CancelButton = cancel;
            Controls.AddRange(new Control[] { info,caption,time,save,remove,cancel });
            ClientSize = new Size(width + pad * 2,save.Bottom + pad);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkFrame(Handle); }
        // The picker shows only hours and minutes: a time already past today means tomorrow.
        internal DateTime NextOccurrence(DateTime now) { return Next(now,time.Value.Hour,time.Value.Minute); }
        internal static DateTime Next(DateTime now,int hour,int minute) {
            DateTime target = now.Date.AddHours(hour).AddMinutes(minute);
            return target <= now ? target.AddDays(1) : target;
        }
    }
}
