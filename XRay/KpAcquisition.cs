using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Brings KP Dental's window to the front and opens its Acquisition tab, the way KP Sensor Helper does: by the tab's
    /// place in KP Dental's window (measured on the X-ray PC) and its red icon once it is open. KP Dental runs as administrator,
    /// so Windows may not let this program click inside it; then the doctor clicks Acquisition and nothing else happens.
    /// </summary>
    public static class KpAcquisition
    {
        static readonly string[] KpNames = { "KP Dental", "KPDental" };
        const int AcquisitionIconX = -77;          // from the window's centre, at 96 DPI (KP Sensor Helper's layout)

        /// <summary>KP Dental's main window (its biggest visible one), or zero.</summary>
        public static IntPtr Window()
        {
            var pids = KpNames.SelectMany(n => { try { return Process.GetProcessesByName(n); } catch { return new Process[0]; } }).Select(p => (uint)p.Id).ToList();
            if (pids.Count == 0) return IntPtr.Zero;
            IntPtr best = IntPtr.Zero; long area = 0;
            EnumWindows((h, l) =>
            {
                uint pid; GetWindowThreadProcessId(h, out pid);
                if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
                RECT r; if (!GetWindowRect(h, out r)) return true;
                long a = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
                if (IsIconic(h)) a = Math.Max(a, 1);
                if (a > area) { area = a; best = h; }
                return true;
            }, IntPtr.Zero);
            return best;
        }

        /// <summary>Waits up to <paramref name="seconds"/> for KP Dental's window. Runs on a background thread.</summary>
        public static IntPtr WaitForWindow(int seconds)
        {
            for (int i = 0; i < seconds * 2; i++)
            {
                var h = Window();
                if (h != IntPtr.Zero) { RECT r; if (GetWindowRect(h, out r) && r.Right - r.Left > 600) return h; }
                Thread.Sleep(500);
            }
            return Window();
        }

        /// <summary>Brings KP Dental to the front and opens Acquisition. True when its red icon shows Acquisition is open.</summary>
        public static bool Open(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            try
            {
                if (IsIconic(h)) ShowWindow(h, 9);                 // SW_RESTORE
                keybd_event(0x12, 0, 0, UIntPtr.Zero);              // Alt down / up lets SetForegroundWindow work
                keybd_event(0x12, 0, 2, UIntPtr.Zero);
                SetForegroundWindow(h);
                Thread.Sleep(600);
                if (Showing(h)) return true;
                var p = TabPoint(h, false);
                if (ProcessAt(p.X, p.Y) != WindowPid(h)) { Log.Write("KP acquisition: another window covers KP Dental's tabs"); return false; }
                POINT old; GetCursorPos(out old);
                SetCursorPos(p.X, p.Y); Thread.Sleep(40);
                mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                Thread.Sleep(40); SetCursorPos(old.X, old.Y);
                for (int i = 0; i < 15; i++) { Thread.Sleep(200); if (Showing(h)) return true; }
                Log.Write("KP acquisition: clicked the Acquisition tab but couldn't see it open");
            }
            catch (Exception ex) { Log.Write("KP acquisition", ex); }
            return false;
        }

        static double Scale(IntPtr h) { try { int d = (int)GetDpiForWindow(h); return d > 0 ? d / 96.0 : 1.0; } catch { return 1.0; } }

        static Rectangle Frame(IntPtr h)
        {
            RECT r; GetWindowRect(h, out r);
            var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            return Rectangle.Intersect(rect, Screen.FromRectangle(rect).Bounds);   // a maximised window pokes a few pixels off screen
        }

        static Point TabPoint(IntPtr h, bool icon)
        {
            var f = Frame(h); double k = Scale(h);
            return new Point(f.X + f.Width / 2 + (int)(AcquisitionIconX * k), f.Y + (int)((icon ? 28 : 36) * k));
        }

        /// <summary>KP Dental draws the open tab's icon in red.</summary>
        static bool Showing(IntPtr h)
        {
            var p = TabPoint(h, true); double k = Scale(h); int red = 0;
            foreach (var d in new[] { new[] { -14, -10 }, new[] { 14, -10 }, new[] { -14, 10 }, new[] { 14, 10 }, new[] { 0, -15 } })
                if (IsRed(p.X + (int)(d[0] * k), p.Y + (int)(d[1] * k))) red++;
            return red >= 2;
        }

        static bool IsRed(int x, int y)
        {
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                uint c = GetPixel(dc, x, y);
                if (c == 0xFFFFFFFF) return false;
                int r = (int)(c & 0xFF), g = (int)((c >> 8) & 0xFF), b = (int)((c >> 16) & 0xFF);
                return r > 170 && g < 90 && b < 90;
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }

        static uint WindowPid(IntPtr h) { uint pid; GetWindowThreadProcessId(h, out pid); return pid; }
        static uint ProcessAt(int x, int y)
        {
            var h = WindowFromPoint(new POINT { X = x, Y = y });
            if (h == IntPtr.Zero) return 0;
            var root = GetAncestor(h, 2);
            uint pid; GetWindowThreadProcessId(root == IntPtr.Zero ? h : root, out pid);
            return pid;
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    }
}
