using System;
using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Settings are locked with the doctor's passcode. Once opened, they stay open for 10 minutes after you leave them.</summary>
    public static class Passcode
    {
        // the doctor's first passcode (stored only as a hash); he can change it in Settings
        const string FirstHash = "1b08d3b6c3552edd6d51336c07394041c94ba2d97f1e9ecb70e6266340f0747d";
        static DateTime openUntil = DateTime.MinValue;

        public static string Hash(string code)
        {
            using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes("elhattab-settings|" + (code ?? "").Trim()))).Replace("-", "").ToLowerInvariant();
        }

        static string Current { get { var s = Settings.Current; return s != null && !string.IsNullOrEmpty(s.SettingsLock) ? s.SettingsLock : FirstHash; } }
        public static bool On { get { var s = Settings.Current; return s == null || !s.SettingsUnlocked; } }

        /// <summary>Keeps Settings open a while longer (called while they're on screen and when you leave).</summary>
        public static void Touch() { openUntil = DateTime.Now.AddMinutes(10); }

        /// <summary>True when Settings may open: no lock, still open from a moment ago, or the right passcode.</summary>
        public static bool Check(IWin32Window owner)
        {
            if (!On || DateTime.Now < openUntil) { Touch(); return true; }
            using (var f = new PasscodeForm("Settings are locked", "Enter your passcode"))
            {
                while (f.ShowDialog(owner) == DialogResult.OK)
                {
                    if (Hash(f.Code) == Current) { Touch(); return true; }
                    f.Wrong();
                }
            }
            return false;
        }

        /// <summary>Asks for a new passcode twice and saves it.</summary>
        public static bool Change(IWin32Window owner)
        {
            string a, b;
            using (var f = new PasscodeForm("New passcode", "Type the new passcode (4–8 digits)")) { if (f.ShowDialog(owner) != DialogResult.OK) return false; a = f.Code; }
            if (a.Length < 4) { MessageBox.Show(owner, "Use at least 4 digits.", "Passcode"); return false; }
            using (var f = new PasscodeForm("New passcode", "Type it again")) { if (f.ShowDialog(owner) != DialogResult.OK) return false; b = f.Code; }
            if (a != b) { MessageBox.Show(owner, "They didn't match. The passcode wasn't changed.", "Passcode"); return false; }
            var s = Settings.Current; s.SettingsLock = Hash(a); s.Save();
            Log.Write("Settings passcode changed");
            MessageBox.Show(owner, "Passcode changed.", "Passcode");
            return true;
        }
    }

    public class PasscodeForm : Form
    {
        readonly TextBox box; readonly Label hint;
        public string Code { get { return box.Text.Trim(); } }

        public PasscodeForm(string title, string prompt)
        {
            Text = title; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(320, 170);
            BackColor = Theme.Panel; ForeColor = Theme.Text; Font = Theme.UiFont;
            var lock_ = new Label { Text = "", Font = new Font("Segoe MDL2 Assets", 20f), AutoSize = true, Location = new Point(20, 18), ForeColor = Theme.Accent };
            var l = new Label { Text = prompt, AutoSize = true, Location = new Point(64, 26), Font = Theme.Bold };
            box = new TextBox { Location = new Point(64, 60), Width = 190, UseSystemPasswordChar = true, MaxLength = 8, Font = new Font("Segoe UI", 16f), TextAlign = HorizontalAlignment.Center };
            box.KeyPress += (s, e) => { if (!char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar)) e.Handled = true; };
            hint = new Label { AutoSize = true, Location = new Point(64, 104), ForeColor = Theme.Red, Font = Theme.Small };
            var ok = new Pill { Text = "Open", Primary = true, DialogResult = DialogResult.OK, Location = new Point(124, 126), Size = new Size(86, 32) };
            var cancel = new Pill { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(218, 126), Size = new Size(86, 32) };
            AcceptButton = ok; CancelButton = cancel;
            Controls.AddRange(new Control[] { lock_, l, box, hint, ok, cancel });
            WinLook.Dress(this);
            Shown += (s, e) => box.Focus();
        }

        public void Wrong() { hint.Text = "Wrong passcode — try again."; box.SelectAll(); box.Focus(); System.Media.SystemSounds.Hand.Play(); }
    }
}
