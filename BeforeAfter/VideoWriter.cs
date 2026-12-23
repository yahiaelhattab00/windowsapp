using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ElhattabBeforeAfter
{
    /// <summary>Writes an H.264 .mp4 with Windows' own Media Foundation, so nothing extra has to be installed.</summary>
    public sealed class VideoWriter : IDisposable
    {
        readonly int _w, _h, _fps; readonly byte[] _nv; IMFSinkWriter _sw; readonly int _stream; long _frame; bool _started, _done;

        public VideoWriter(string file, int w, int h, int fps, int bitrate)
        {
            _w = w; _h = h; _fps = fps; _nv = new byte[w * h * 3 / 2];
            Check(MFStartup(0x20070, 0)); _started = true;
            Check(MFCreateSinkWriterFromURL(file, IntPtr.Zero, null, out _sw));
            var o = Type(H264); Set(o, BitRate, bitrate); Set(o, Profile, 100); Check(_sw.AddStream(o, out _stream));
            var i = Type(NV12); Set(i, Stride, w); Set(i, Independent, 1); Check(_sw.SetInputMediaType(_stream, i, null));
            Marshal.ReleaseComObject(o); Marshal.ReleaseComObject(i);
            Check(_sw.BeginWriting());
        }

        IMFMediaType Type(Guid sub)
        {
            IMFMediaType t; Check(MFCreateMediaType(out t));
            Guid k = Major, v = Video; Check(t.SetGUID(ref k, ref v)); k = Subtype; v = sub; Check(t.SetGUID(ref k, ref v));
            Set(t, Interlace, 2); Set64(t, FrameSize, _w, _h); Set64(t, FrameRate, _fps, 1); Set64(t, Aspect, 1, 1);
            Set(t, Matrix, 1); Set(t, Primaries, 2); Set(t, Transfer, 5); Set(t, Range, 2);     // BT.709, TV range
            return t;
        }
        static void Set(IMFMediaType t, Guid k, int v) { Check(t.SetUINT32(ref k, v)); }
        static void Set64(IMFMediaType t, Guid k, int a, int b) { Check(t.SetUINT64(ref k, ((long)a << 32) | (uint)b)); }
        static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        /// <summary>Takes a new picture (BGRA, top row first).</summary>
        public void Picture(byte[] bgra)
        {
            int w = _w, h = _h; var nv = _nv;
            Parallel.For(0, h / 2, k =>
            {
                for (int y = k * 2; y < k * 2 + 2; y++)
                {
                    int s = y * w * 4, d = y * w;
                    for (int x = 0; x < w; x++, s += 4) nv[d + x] = (byte)((bgra[s] * 4064 + bgra[s + 1] * 40254 + bgra[s + 2] * 11966 + 1081344) >> 16);
                }
                int a = k * 2 * w * 4, b = a + w * 4, uv = w * h + k * w;
                for (int x = 0; x < w; x += 2, a += 8, b += 8)
                {
                    int B = bgra[a] + bgra[a + 4] + bgra[b] + bgra[b + 4], G = bgra[a + 1] + bgra[a + 5] + bgra[b + 1] + bgra[b + 5], R = bgra[a + 2] + bgra[a + 6] + bgra[b + 2] + bgra[b + 6];
                    nv[uv + x] = Clip((28784 * B - 22189 * G - 6596 * R) / 4 + 8421376 >> 16); nv[uv + x + 1] = Clip((28784 * R - 26145 * G - 2639 * B) / 4 + 8421376 >> 16);
                }
            });
        }
        static byte Clip(int v) { return (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }

        /// <summary>Adds the current picture as the next frame.</summary>
        public void Frame()
        {
            IMFMediaBuffer buf; Check(MFCreateMemoryBuffer(_nv.Length, out buf));
            IntPtr p; int max, cur; Check(buf.Lock(out p, out max, out cur)); Marshal.Copy(_nv, 0, p, _nv.Length); Check(buf.Unlock()); Check(buf.SetCurrentLength(_nv.Length));
            IMFSample smp; Check(MFCreateSample(out smp)); Check(smp.AddBuffer(buf));
            long t = _frame * 10000000L / _fps, n = (_frame + 1) * 10000000L / _fps; Check(smp.SetSampleTime(t)); Check(smp.SetSampleDuration(n - t));
            Check(_sw.WriteSample(_stream, smp)); _frame++;
            Marshal.ReleaseComObject(smp); Marshal.ReleaseComObject(buf);
        }

        public void Finish() { Check(_sw.DoFinalize()); _done = true; }
        public bool Finished { get { return _done; } }
        public void Dispose()
        {
            if (_sw != null) { Marshal.ReleaseComObject(_sw); _sw = null; }
            if (_started) { MFShutdown(); _started = false; }
        }

        // ---------------- Media Foundation ----------------
        static Guid G(string s) { return new Guid(s); }
        static readonly Guid Major = G("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = G("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), BitRate = G("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = G("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"),
            FrameSize = G("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = G("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), Aspect = G("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Profile = G("ad76a80b-2d5c-4e0b-b375-64e520137036"),
            Matrix = G("3e23d450-2c75-4d25-a00e-b91670d12327"), Primaries = G("dbfbe4d7-0740-4ee0-8192-850ab0e21935"), Transfer = G("5fb0fce9-be5c-4935-a811-ec838f8eed93"), Range = G("c21b8ee5-b956-4071-8daf-325edf5cab11"),
            Stride = G("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"), Independent = G("c9173739-5e56-461c-b713-46fb995cb95f"),
            Video = G("73646976-0000-0010-8000-00aa00389b71"), H264 = G("34363248-0000-0010-8000-00aa00389b71"), NV12 = G("3231564e-0000-0010-8000-00aa00389b71");

        [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] static extern int MFShutdown();
        [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IMFMediaType t);
        [DllImport("mfplat.dll")] static extern int MFCreateSample(out IMFSample s);
        [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(int max, out IMFMediaBuffer b);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, [MarshalAs(UnmanagedType.IUnknown)] object attr, out IMFSinkWriter w);

        // the first 30 methods of media types and samples are IMFAttributes; only the ones used here have real signatures
        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaType
        {
            void a01(); void a02(); void a03(); void a04(); void a05(); void a06(); void a07(); void a08(); void a09(); void a10(); void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18();
            [PreserveSig] int SetUINT32(ref Guid key, int v); [PreserveSig] int SetUINT64(ref Guid key, long v); void a21(); [PreserveSig] int SetGUID(ref Guid key, ref Guid v);
            void a23(); void a24(); void a25(); void a26(); void a27(); void a28(); void a29(); void a30();
        }
        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSample
        {
            void a01(); void a02(); void a03(); void a04(); void a05(); void a06(); void a07(); void a08(); void a09(); void a10(); void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18(); void a19(); void a20();
            void a21(); void a22(); void a23(); void a24(); void a25(); void a26(); void a27(); void a28(); void a29(); void a30();
            void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); [PreserveSig] int SetSampleTime(long t); void GetSampleDuration(); [PreserveSig] int SetSampleDuration(long t);
            void GetBufferCount(); void GetBufferByIndex(); void ConvertToContiguousBuffer(); [PreserveSig] int AddBuffer(IMFMediaBuffer b);
        }
        [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr p, out int max, out int cur); [PreserveSig] int Unlock(); [PreserveSig] int GetCurrentLength(out int n); [PreserveSig] int SetCurrentLength(int n); [PreserveSig] int GetMaxLength(out int n);
        }
        [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSinkWriter
        {
            [PreserveSig] int AddStream(IMFMediaType t, out int index); [PreserveSig] int SetInputMediaType(int index, IMFMediaType t, [MarshalAs(UnmanagedType.IUnknown)] object p); [PreserveSig] int BeginWriting(); [PreserveSig] int WriteSample(int index, IMFSample s);
            [PreserveSig] int SendStreamTick(int index, long t); [PreserveSig] int PlaceMarker(int index, IntPtr c); [PreserveSig] int NotifyEndOfSegment(int index); [PreserveSig] int Flush(int index); [PreserveSig] int DoFinalize();
        }
    }
}
