using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KPSensorHelper
{
    /// <summary>The icon by the clock: menu with tick boxes, keyboard shortcuts, notifications and updates.</summary>
    public class TrayApp : ApplicationContext
    {
        readonly Settings S = Settings.Load();
        readonly KpEngine engine;
        readonly NotifyIcon icon;
        readonly Control ui = new Control();
        readonly HotkeyWindow hotkeys;
        ToolStripMenuItem miOpen, miFull, miClear, miStatus, miUpdate, miLimit;
        readonly Timer updTimer = new Timer(), applyTimer = new Timer();
        bool updateReady;

        class Shortcut { public int Id; public string Keys; public string What; public Action Run; public bool Ok; }
        readonly List<Shortcut> shortcuts = new List<Shortcut>();

        public TrayApp()
        {
            ui.CreateControl();
            var h = ui.Handle;   // makes BeginInvoke work

            engine = new KpEngine(S);
            engine.Notify += (msg, important) => OnUi(() => Balloon(msg, important));
            engine.StatusChanged += st => OnUi(() => SetStatus(st));

            icon = new NotifyIcon
            {
                Icon = LoadIcon(),
                Text = "KP Sensor Helper",
                Visible = true,
                ContextMenuStrip = BuildMenu()
            };
            icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Balloon(StatusLine(), true); };

            hotkeys = new HotkeyWindow(id => { foreach (var k in shortcuts) if (k.Id == id) k.Run(); });
            AddShortcut(1, "Ctrl+Alt+O", "Keep sensor open on/off", () => Toggle(miOpen));
            AddShortcut(2, "Ctrl+Alt+F", "Full screen new X-rays on/off", () => Toggle(miFull));
            AddShortcut(3, "Ctrl+Alt+A", "Clear view when full on/off", () => Toggle(miClear));
            AddShortcut(4, "Ctrl+Alt+S", "Open sensor now", () => Task.Run(() => engine.OpenSensorNow()));
            AddShortcut(5, "Ctrl+Alt+L", "Show newest X-ray full screen", () => Task.Run(() => engine.ShowNewestNow()));
            AddShortcut(6, "Ctrl+Alt+C", "Clear view now (images stay saved)", () => Task.Run(() => engine.ClearNow()));

            engine.Start();
            Log.Write("Helper started");

            // first start after an update: say what's new, once
            if (S.LastVersion != Updater.CurrentText)
            {
                string note = "";
                try { note = File.ReadAllText(Path.Combine(Updater.AppDir, "whatsnew.txt")).Trim(); } catch { }
                Balloon(string.IsNullOrEmpty(S.LastVersion) ? "Running. Right-click the icon by the clock for options." : "Updated to v" + Updater.CurrentText + (note != "" ? ": " + note : ""), true);
                S.LastVersion = Updater.CurrentText; S.Save();
            }
            if (S.Thumb.Mode == 0 && S.FullScreenNew)
                Balloon("One-time setup: right-click this icon > Setup > Teach: newest X-ray, so I know where new X-rays appear.", true);

            updTimer.Interval = 4 * 60 * 60 * 1000;
            updTimer.Tick += (s, e) => CheckUpdate(false);
            updTimer.Start();
            var first = new Timer { Interval = 30000 };
            first.Tick += (s, e) => { first.Stop(); first.Dispose(); CheckUpdate(false); };
            first.Start();

            // install a downloaded update only when the X-ray workflow is quiet
            applyTimer.Interval = 60000;
            applyTimer.Tick += (s, e) =>
            {
                if (!updateReady) return;
                if ((DateTime.Now - engine.LastNewImage).TotalMinutes < 3 || Native.IdleSeconds() < 60) return;
                InstallUpdate();
            };
            applyTimer.Start();
        }

        static Icon LoadIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { return SystemIcons.Application; }
        }

        void OnUi(Action a) { try { if (ui.IsHandleCreated) ui.BeginInvoke(a); } catch { } }

        void Balloon(string msg, bool important)
        {
            if (!important) return;
            icon.BalloonTipTitle = "KP Sensor Helper";
            icon.BalloonTipText = msg;
            icon.BalloonTipIcon = ToolTipIcon.None;
            icon.ShowBalloonTip(4000);
        }

        string StatusLine()
        {
            return engine.Status +
                "\nKeep open: " + (S.KeepSensorOpen ? "ON" : "off") +
                " | Full screen: " + (S.FullScreenNew ? "ON" : "off") +
                " | Clear at " + S.ImageLimit + ": " + (S.AutoClear ? "ON" : "off");
        }

        void SetStatus(string st)
        {
            if (miStatus != null) miStatus.Text = st;
            string tip = "KP Sensor Helper - " + st;
            icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        }

        // ------------------------------------------------------------------ menu
        ContextMenuStrip BuildMenu()
        {
            var m = new ContextMenuStrip();
            m.Items.Add(new ToolStripMenuItem("KP Sensor Helper v" + Updater.CurrentText) { Enabled = false });
            miStatus = new ToolStripMenuItem(engine.Status) { Enabled = false };
            m.Items.Add(miStatus);
            m.Items.Add(new ToolStripSeparator());

            miOpen = Check("Keep sensor open", "Ctrl+Alt+O", S.KeepSensorOpen, v => S.KeepSensorOpen = v);
            miFull = Check("Full screen new X-rays", "Ctrl+Alt+F", S.FullScreenNew, v => S.FullScreenNew = v);
            miClear = Check("Clear view when " + S.ImageLimit + " images", "Ctrl+Alt+A", S.AutoClear, v => S.AutoClear = v);
            m.Items.AddRange(new ToolStripItem[] { miOpen, miFull, miClear, new ToolStripSeparator() });

            m.Items.Add(Item("Open sensor now", "Ctrl+Alt+S", () => Task.Run(() => engine.OpenSensorNow())));
            m.Items.Add(Item("Show newest X-ray full screen", "Ctrl+Alt+L", () => Task.Run(() => engine.ShowNewestNow())));
            m.Items.Add(Item("Clear view now (images stay saved)", "Ctrl+Alt+C", () => Task.Run(() => engine.ClearNow())));
            m.Items.Add(new ToolStripSeparator());

            var setup = new ToolStripMenuItem("Setup");
            setup.DropDownItems.Add(Item("Teach: newest X-ray...", null, TeachThumb));
            setup.DropDownItems.Add(Item("Teach: Clear button...", null, TeachClear));
            miLimit = new ToolStripMenuItem("Images before clearing");
            for (int n = 3; n <= 10; n++)
            {
                int k = n;
                var it = new ToolStripMenuItem(n.ToString()) { Checked = S.ImageLimit == n };
                it.Click += (s, e) =>
                {
                    S.ImageLimit = k; S.Save();
                    foreach (ToolStripMenuItem x in miLimit.DropDownItems) x.Checked = x == it;
                    miClear.Text = "Clear view when " + k + " images";
                };
                miLimit.DropDownItems.Add(it);
            }
            setup.DropDownItems.Add(miLimit);
            var reopen = new ToolStripMenuItem("Start KP Dental if it gets closed") { Checked = S.StartKpIfClosed, CheckOnClick = true };
            reopen.CheckedChanged += (s, e) => { S.StartKpIfClosed = reopen.Checked; S.Save(); };
            setup.DropDownItems.Add(reopen);
            setup.DropDownItems.Add(new ToolStripSeparator());
            setup.DropDownItems.Add(Item("Keyboard shortcuts", null, ShowShortcuts));
            setup.DropDownItems.Add(Item("Save KP Dental control list (for support)", null, SaveControls));
            setup.DropDownItems.Add(Item("Open log", null, () => { try { Process.Start("notepad.exe", "\"" + Log.FilePath + "\""); } catch { } }));
            m.Items.Add(setup);

            miUpdate = Item("Check for updates", null, () => CheckUpdate(true));
            m.Items.Add(miUpdate);
            m.Items.Add(Item("Exit", null, () =>
            {
                if (MessageBox.Show("Stop KP Sensor Helper until the next time Windows starts?", "KP Sensor Helper",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Quit();
            }));
            return m;
        }

        ToolStripMenuItem Check(string text, string keys, bool value, Action<bool> set)
        {
            var it = new ToolStripMenuItem(text) { Checked = value, CheckOnClick = true, ShortcutKeyDisplayString = keys };
            it.CheckedChanged += (s, e) => { set(it.Checked); S.Save(); Log.Write(text + ": " + (it.Checked ? "on" : "off")); };
            return it;
        }

        static ToolStripMenuItem Item(string text, string keys, Action a)
        {
            var it = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys };
            it.Click += (s, e) => a();
            return it;
        }

        void Toggle(ToolStripMenuItem it)
        {
            it.Checked = !it.Checked;
            Balloon(it.Text + ": " + (it.Checked ? "ON" : "OFF"), true);
        }

        void TeachThumb()
        {
            MessageBox.Show("Take an X-ray (or have at least 2 images showing), press OK, then click the NEWEST X-ray in KP Dental's image list the way you normally do to see it big.\n\nI'll remember where it was.",
                "Teach: newest X-ray", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Balloon("Now click the newest X-ray in KP Dental (30 seconds).", true);
            Task.Run(() => engine.TeachThumbnail());
        }

        void TeachClear()
        {
            MessageBox.Show("Press OK, then click KP Dental's Clear button once.\n\n(Clear only hides the images from the view; they stay saved.)",
                "Teach: Clear button", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Balloon("Now click KP Dental's Clear button (30 seconds).", true);
            Task.Run(() => engine.TeachClear());
        }

        void ShowShortcuts()
        {
            var lines = new List<string>();
            foreach (var k in shortcuts) lines.Add(k.Keys + "    " + k.What + (k.Ok ? "" : "   (in use by another program)"));
            MessageBox.Show(string.Join("\n", lines), "Keyboard shortcuts", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void SaveControls()
        {
            Task.Run(() =>
            {
                string text = engine.DumpControls();
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "KPDental-controls.txt");
                try { File.WriteAllText(f, text); OnUi(() => Balloon("Saved KPDental-controls.txt on the Desktop.", true)); }
                catch (Exception ex) { Log.Write("Could not save control list", ex); }
            });
        }

        void AddShortcut(int id, string keys, string what, Action run)
        {
            uint mods = Native.MOD_NOREPEAT; Keys key = Keys.None;
            foreach (var part in keys.Split('+'))
            {
                switch (part.Trim().ToLowerInvariant())
                {
                    case "ctrl": mods |= Native.MOD_CONTROL; break;
                    case "alt": mods |= Native.MOD_ALT; break;
                    case "shift": mods |= Native.MOD_SHIFT; break;
                    default: key = (Keys)Enum.Parse(typeof(Keys), part.Trim(), true); break;
                }
            }
            bool ok = Native.RegisterHotKey(hotkeys.Handle, id, mods, (uint)key);
            if (!ok) Log.Write("Shortcut " + keys + " is used by another program");
            shortcuts.Add(new Shortcut { Id = id, Keys = keys, What = what, Run = run, Ok = ok });
        }

        // ------------------------------------------------------------------ updates
        async void CheckUpdate(bool fromUser)
        {
            var r = await Task.Run(() => Updater.CheckAndDownload());
            if (r.State == "ready")
            {
                updateReady = true;
                miUpdate.Text = "Install update v" + r.Version + " now";
                if (fromUser) InstallUpdate();
            }
            else if (fromUser) Balloon(r.Msg, true);
            else if (r.State == "error") Log.Write(r.Msg);
        }

        void InstallUpdate()
        {
            if (Updater.ApplyPending()) { Log.Write("Installing update"); Quit(); }
            else if (!updateReady) CheckUpdate(true);
        }

        void Quit()
        {
            try { engine.Stop(); } catch { }
            foreach (var k in shortcuts) Native.UnregisterHotKey(hotkeys.Handle, k.Id);
            icon.Visible = false;
            icon.Dispose();
            ExitThread();
        }

        /// <summary>Hidden window that receives the keyboard shortcuts.</summary>
        class HotkeyWindow : NativeWindow
        {
            readonly Action<int> onKey;
            public HotkeyWindow(Action<int> onKey) { this.onKey = onKey; CreateHandle(new CreateParams()); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0312) onKey(m.WParam.ToInt32());   // WM_HOTKEY
                base.WndProc(ref m);
            }
        }
    }
}
