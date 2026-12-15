using System;
using System.Runtime.InteropServices;

namespace ElhattabXRay
{
    /// <summary>
    /// Light mode, for slower PCs: Hataba moves and redraws less, thinks on the processor (no graphics-card start-up),
    /// studies slowly and later, his surprise effects (fire, screen cleaning) stay off, and the clinic sync, cloud copy and backups
    /// start a minute after the window instead of with it. X-rays, the sensor and everything you click work the same.
    /// Auto (the default) turns it on by itself on a PC with less than about 6 GB of memory or only 1–2 processor threads.
    /// </summary>
    public static class Light
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        class MEMORYSTATUSEX
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            public uint dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX buffer);

        static long ramMb = -1;
        /// <summary>The PC's memory in MB (0 when Windows doesn't say).</summary>
        public static long RamMb
        {
            get
            {
                if (ramMb < 0)
                {
                    try { var m = new MEMORYSTATUSEX(); ramMb = GlobalMemoryStatusEx(m) ? (long)(m.ullTotalPhys / (1024 * 1024)) : 0; }
                    catch { ramMb = 0; }
                }
                return ramMb;
            }
        }
        public static int Cores { get { return Environment.ProcessorCount; } }

        /// <summary>For testing on a fast PC: ELHATTAB_WEAK_PC=1 makes it count as a slow one.</summary>
        static bool Pretend { get { return Environment.GetEnvironmentVariable("ELHATTAB_WEAK_PC") == "1"; } }

        /// <summary>Less than about 6 GB of memory, or 1–2 processor threads.</summary>
        public static bool WeakPc { get { return Pretend || (RamMb > 0 && RamMb < 6200) || Cores <= 2; } }

        /// <summary>Settings.LightMode: 0 Auto, 1 On, 2 Off (this PC only).</summary>
        public static bool On
        {
            get
            {
                var s = Settings.Current; int m = s == null ? 0 : s.LightMode;
                return m == 1 || (m == 0 && WeakPc);
            }
        }

        public static string PcLine
        {
            get
            {
                return "This PC: " + (RamMb > 0 ? (RamMb / 1024.0).ToString("0.#") + " GB of memory, " : "") + Cores + " processor threads" +
                       (WeakPc ? " (counts as a slower PC)." : ".");
            }
        }
    }
}
