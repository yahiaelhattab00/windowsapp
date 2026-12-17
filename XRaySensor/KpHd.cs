using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ElhattabSensor
{
    /// <summary>
    /// KP Dental's own picture processing, run with KP's own library (woodImage.dll + opencv_world440.dll, 32-bit, in KP's
    /// client folder), so the X-ray looks exactly as KP Dental shows it.
    ///   ElhattabSensor.exe --kphd "&lt;KP client folder&gt;" "&lt;16-bit X-ray png&gt;" "&lt;out png&gt;" &lt;prehandle 0|1&gt; &lt;hd 0|1&gt; &lt;nbegin&gt; &lt;nend&gt;
    /// The same steps as KP's viewer: wood_InitSensorImg (prehandle), wood_HD(img, 2.0, 3) (HD), wood_HistogramProc(nbegin, nend).
    /// Writes an 8-bit grey PNG in the file's own orientation. Exit 0 = done.
    ///
    /// KP's functions take and return cv::Mat by value (MSVC, 32-bit). A Mat is 56 bytes:
    /// flags, dims, rows, cols, data, datastart, dataend, datalimit, allocator, u, size.p, step.p, step.buf[2].
    /// A by-value Mat is destroyed by the called function, which frees step.p when it is not its own step.buf, so step.p is
    /// always given memory from cv::fastMalloc. Returned Mats are never destroyed here (the program ends right after).
    /// </summary>
    static class KpHd
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Mat
        {
            public int flags, dims, rows, cols;
            public IntPtr data, datastart, dataend, datalimit, allocator, u, sizeP, stepP, buf0, buf1;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr FnInit(IntPtr ret, Mat m, IntPtr lum);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr FnHd(IntPtr ret, Mat m, double clip, int tiles);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr FnHist(IntPtr ret, Mat m, int lo, int hi);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr FnMalloc(IntPtr size);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetDllDirectory(string p);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibrary(string p);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)] static extern IntPtr GetProcAddress(IntPtr h, string name);

        const int MagicVal = 0x42FF0000, Continuous = 1 << 14, CV_8U = 0, CV_16U = 2;
        static FnMalloc fastMalloc;
        static string log;

        public static int Run(string[] a)
        {
            if (a.Length < 8) return 2;
            string kp = a[1].TrimEnd('\\'), src = a[2], dst = a[3];
            log = dst + ".log";
            try
            {
                bool pre = a[4] != "0", hd = a[5] != "0";
                int nb = int.Parse(a[6]), ne = int.Parse(a[7]);
                if (IntPtr.Size != 4) { Say("not a 32-bit process"); return 5; }

                // the X-ray, 16-bit, exactly as stored (as OpenCV's imread(path, -1) gives it)
                int w, h; ushort[] raw;
                using (var fs = File.OpenRead(src))
                {
                    var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    BitmapSource f = dec.Frames[0];
                    if (f.Format != PixelFormats.Gray16) { Say("not a 16-bit grey X-ray: " + f.Format); return 4; }
                    w = f.PixelWidth; h = f.PixelHeight; raw = new ushort[w * h];
                    f.CopyPixels(raw, w * 2, 0);
                }

                SetDllDirectory(kp);
                IntPtr cv = LoadLibrary(Path.Combine(kp, "opencv_world440.dll"));
                IntPtr wood = LoadLibrary(Path.Combine(kp, "woodImage.dll"));
                if (cv == IntPtr.Zero || wood == IntPtr.Zero) { Say("KP's library can't be loaded (error " + Marshal.GetLastWin32Error() + ")"); return 6; }
                fastMalloc = Fn<FnMalloc>(cv, "?fastMalloc@cv@@YAPAXI@Z");
                var init = Fn<FnInit>(wood, "?wood_InitSensorImg@@YA?AVMat@cv@@V12@AAH@Z");
                var hdFn = Fn<FnHd>(wood, "?wood_HD@@YA?AVMat@cv@@V12@NH@Z");
                var hist = Fn<FnHist>(wood, "?wood_HistogramProc@@YA?AVMat@cv@@V12@HH@Z");
                if (fastMalloc == null || init == null || hdFn == null || hist == null) { Say("KP's library is a different version (functions missing)"); return 7; }

                var pin = GCHandle.Alloc(raw, GCHandleType.Pinned);
                try
                {
                    IntPtr cur = Own(pin.AddrOfPinnedObject(), w, h, CV_16U, w * 2);   // the X-ray, as a Mat that frees nothing
                    IntPtr lum = Marshal.AllocHGlobal(4); Marshal.WriteInt32(lum, 0);
                    if (pre) { var r = Marshal.AllocHGlobal(56); init(r, Pass(cur), lum); cur = r; }
                    if (hd) { var r = Marshal.AllocHGlobal(56); hdFn(r, Pass(cur), 2.0, 3); cur = r; }
                    { var r = Marshal.AllocHGlobal(56); hist(r, Pass(cur), nb, ne); cur = r; }

                    var m = (Mat)Marshal.PtrToStructure(cur, typeof(Mat));
                    int type = m.flags & 0xfff;
                    if (m.rows != h || m.cols != w || (type != CV_8U && type != CV_16U)) { Say("unexpected result " + m.cols + "x" + m.rows + " type " + type); return 8; }
                    int step = Marshal.ReadInt32(m.stepP);
                    var o = new byte[w * h];
                    if (type == CV_8U) for (int y = 0; y < h; y++) Marshal.Copy(m.data + y * step, o, y * w, w);
                    else
                    {
                        var row = new short[w];
                        for (int y = 0; y < h; y++) { Marshal.Copy(m.data + y * step, row, 0, w); for (int x = 0; x < w; x++) o[y * w + x] = (byte)((ushort)row[x] >> 8); }
                    }
                    string tmp = dst + ".tmp";
                    using (var fs = File.Create(tmp))
                    {
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, o, w)));
                        enc.Save(fs);
                    }
                    if (File.Exists(dst)) File.Delete(dst);
                    File.Move(tmp, dst);
                    try { File.Delete(log); } catch { }
                    return 0;
                }
                finally { pin.Free(); }
            }
            catch (Exception ex) { Say(ex.ToString()); return 9; }
        }

        static T Fn<T>(IntPtr lib, string name) where T : class
        {
            IntPtr p = GetProcAddress(lib, name);
            return p == IntPtr.Zero ? null : (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
        }

        /// <summary>A Mat over our own pixels: no allocator, no reference count, so nothing frees them.</summary>
        static IntPtr Own(IntPtr data, int w, int h, int type, int step)
        {
            IntPtr dims = Marshal.AllocHGlobal(12);            // size.p points at rows, size.p[-1] is dims
            Marshal.WriteInt32(dims, 0, 2); Marshal.WriteInt32(dims, 4, h); Marshal.WriteInt32(dims, 8, w);
            var m = new Mat
            {
                flags = MagicVal | Continuous | type, dims = 2, rows = h, cols = w,
                data = data, datastart = data, dataend = data + step * h, datalimit = data + step * h,
                sizeP = dims + 4,
            };
            IntPtr p = Marshal.AllocHGlobal(56);
            Marshal.StructureToPtr(m, p, false);
            return p;
        }

        /// <summary>The Mat at p, ready to hand over by value: the callee destroys its copy (and frees step.p), so step.p is
        /// fresh cv::fastMalloc memory each time. Each Mat is handed over once; its pixels then belong to the callee.</summary>
        static Mat Pass(IntPtr p)
        {
            var m = (Mat)Marshal.PtrToStructure(p, typeof(Mat));
            int s0 = 0, s1 = 0;
            if (m.stepP != IntPtr.Zero) { s0 = Marshal.ReadInt32(m.stepP); s1 = Marshal.ReadInt32(m.stepP, 4); }
            if (s0 == 0) { s1 = (m.flags & 7) == CV_16U ? 2 : 1; s0 = m.cols * s1; }
            IntPtr st = fastMalloc(new IntPtr(8));
            Marshal.WriteInt32(st, 0, s0); Marshal.WriteInt32(st, 4, s1);
            m.stepP = st; m.buf0 = new IntPtr(s0); m.buf1 = new IntPtr(s1);
            if (m.sizeP == IntPtr.Zero)
            {
                IntPtr dims = Marshal.AllocHGlobal(12);
                Marshal.WriteInt32(dims, 0, 2); Marshal.WriteInt32(dims, 4, m.rows); Marshal.WriteInt32(dims, 8, m.cols);
                m.sizeP = dims + 4;
            }
            return m;
        }

        static void Say(string s) { try { File.WriteAllText(log, DateTime.Now.ToString("s") + " " + s); } catch { } }
    }
}
