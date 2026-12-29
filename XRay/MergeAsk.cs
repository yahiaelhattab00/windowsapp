using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Asked before a merge when the copies of a patient differ: which name stays, and which phone, birth date, gender,
    /// address or email. Nothing is chosen in advance, and what isn't chosen goes to the patient's notes.</summary>
    public class MergeAsk : Form
    {
        public readonly Dictionary<string, string> Chosen = new Dictionary<string, string>();
        readonly List<Merges.Question> qs;
        readonly Pill ok;

        /// <summary>OK with the choices (also when there is nothing to ask), Ignore = skip this patient, Cancel = stop.</summary>
        public static DialogResult For(IWin32Window owner, Patient keep, IEnumerable<Patient> others, bool canSkip, out Dictionary<string, string> choose)
        {
            choose = new Dictionary<string, string>();
            var q = Merges.Differences(new[] { keep }.Concat(others).Select(p => Store.GetPatient(p.Id) ?? p));
            if (q.Count == 0) return DialogResult.OK;
            using (var f = new MergeAsk(keep, q, canSkip)) { var r = f.ShowDialog(owner); choose = f.Chosen; return r == DialogResult.OK || r == DialogResult.Ignore ? r : DialogResult.Cancel; }
        }

        public MergeAsk(Patient keep, List<Merges.Question> questions, bool canSkip)
        {
            qs = questions;
            Text = "Choose what to keep"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi; Padding = new Padding(14);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
            ok = Theme.Btn("Merge", (s, e) => { DialogResult = DialogResult.OK; }, 110, true); ok.Enabled = false;
            bar.Controls.Add(ok);
            if (canSkip) bar.Controls.Add(Theme.Btn("Skip this patient", (s, e) => { DialogResult = DialogResult.Ignore; }, 150));
            var no = Theme.Btn("Cancel", (s, e) => { DialogResult = DialogResult.Cancel; }, 100); bar.Controls.Add(no); CancelButton = no;
            var note = new Label { Dock = DockStyle.Top, Height = 62, Text = "The copies of " + keep.Name.Trim() + " differ. Choose what stays. Nothing is deleted: what you don't choose is written in the notes (a second phone goes to the second phone box)." };
            var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            int rows = 0;
            foreach (var q in qs)
            {
                var g = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 12) };   // its own panel: one choice for each question
                g.Controls.Add(new Label { Text = q.Label, AutoSize = true, Font = new Font(Theme.UiFont, FontStyle.Bold), Margin = new Padding(0, 0, 0, 2) });
                foreach (var v in q.Values)
                {
                    var qq = q; var vv = v;
                    var rb = new RadioButton { Text = v.Replace("&", "&&"), AutoSize = true, MaximumSize = new Size(440, 0), Margin = new Padding(4, 2, 0, 2), Cursor = Cursors.Hand, TabStop = true };
                    rb.CheckedChanged += (s, e) => { if (!rb.Checked) return; Chosen[qq.Field] = vv; ok.Enabled = qs.All(z => Chosen.ContainsKey(z.Field)); ok.Invalidate(); };
                    g.Controls.Add(rb);
                }
                rows += 34 + q.Values.Count * 30;
                body.Controls.Add(g);
            }
            // never taller than the screen: the choices scroll and the buttons stay in sight
            float k = DeviceDpi / 96f;
            ClientSize = new Size(500, Math.Min(62 + rows + 56 + 34, (int)(Screen.FromPoint(Cursor.Position).WorkingArea.Height / k) - 60));
            Controls.Add(body); Controls.Add(note); Controls.Add(bar);
            Theme.Apply(this);
            note.ForeColor = Theme.Dim;
            ActiveControl = no;                                         // Windows ticks a radio button that gets the focus by itself: no value may be chosen that way
        }
    }
}
