using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ElhattabBeforeAfter
{
    /// <summary>Saves the pictures and films. Works on its own thread and writes to a temporary name first, so a stopped or failed film never leaves half a file.</summary>
    public static class Exporter
    {
        /// <summary>Runs drawing work on a new thread that WPF accepts.</summary>
        public static Task Run(Action work)
        {
            var done = new TaskCompletionSource<bool>();
            var t = new Thread(() =>
            {
                try { work(); done.SetResult(true); }
                catch (OperationCanceledException) { done.SetCanceled(); }
                catch (Exception ex) { done.SetException(ex); }
                finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            }) { IsBackground = true, Name = "export", Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA); t.Start(); return done.Task;
        }

        public static void Picture(Doc doc, int index, string file, bool big)
        {
            var sc = new Scene(big ? 2 : 1); var rt = sc.NewTarget(); sc.Render(rt, doc, Moment.Still(index));
            BitmapEncoder enc = Path.GetExtension(file).ToLowerInvariant() == ".png" ? (BitmapEncoder)new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 95 };
            enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(rt, System.Windows.Media.PixelFormats.Bgr24, null, 0)));
            string tmp = file + ".part"; using (var f = File.Create(tmp)) enc.Save(f); Replace(tmp, file);
        }

        /// <summary>Films every case of the document, one after the other.</summary>
        public static void Film(Doc doc, string file, Action<double> progress, CancellationToken stop)
        {
            int s = doc.Video.Video4K ? 2 : 1; var sc = new Scene(s); var tl = new Timeline(doc.Video, doc.Cases.Count); var rt = sc.NewTarget();
            string tmp = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + ".part.mp4");
            try
            {
                using (var w = new VideoWriter(tmp, sc.PixelW, sc.PixelH, Timeline.Fps, s == 2 ? 40000000 : 14000000))
                {
                    var px = new byte[sc.PixelW * sc.PixelH * 4]; string last = null; int n = tl.Frames;
                    for (int i = 0; i < n; i++)
                    {
                        stop.ThrowIfCancellationRequested();
                        var m = tl.At(i / (double)Timeline.Fps); string k = m.Key();
                        if (k != last) { rt.Clear(); sc.Render(rt, doc, m); rt.CopyPixels(px, sc.PixelW * 4, 0); w.Picture(px); last = k; }
                        w.Frame(); if (progress != null && i % 5 == 0) progress((i + 1) / (double)n);
                    }
                    w.Finish();
                }
                Replace(tmp, file);
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        static void Replace(string tmp, string file) { if (File.Exists(file)) File.Delete(file); File.Move(tmp, file); }
    }
}
