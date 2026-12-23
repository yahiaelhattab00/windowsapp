using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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

        /// <summary>Films every case of the document, one after the other. A few threads draw the pictures ahead; this one puts them in the film in order.</summary>
        public static void Film(Doc doc, string file, Action<double> progress, CancellationToken stop)
        {
            int s = doc.Video.Video4K ? 2 : 1, w = 1920 * s, h = 1080 * s; var tl = new Timeline(doc.Video, doc.Cases.Count); int n = tl.Frames;
            // moments where nothing moves are drawn once
            var pic = new int[n]; var when = new List<Moment>(); string last = null;
            for (int i = 0; i < n; i++) { var m = tl.At(i / (double)Timeline.Fps); string k = m.Key(); if (k != last) { when.Add(m); last = k; } pic[i] = when.Count - 1; }

            int hands = Math.Max(1, Math.Min(s == 2 ? 3 : 4, Environment.ProcessorCount - 1));
            string tmp = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + ".part.mp4");
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                var full = new BlockingCollection<byte[]>[hands]; var empty = new BlockingCollection<byte[]>[hands]; var crew = new Task[hands];
                for (int k = 0; k < hands; k++)
                {
                    int me = k; full[k] = new BlockingCollection<byte[]>(); empty[k] = new BlockingCollection<byte[]>(); for (int i = 0; i < 3; i++) empty[k].Add(new byte[w * h * 4]);
                    crew[k] = Run(() =>
                    {
                        try
                        {
                            var sc = new Scene(s); var rt = sc.NewTarget(); var d = doc.Clone();
                            for (int j = me; j < when.Count; j += hands) { var px = empty[me].Take(cts.Token); rt.Clear(); sc.Render(rt, d, when[j]); rt.CopyPixels(px, w * 4, 0); full[me].Add(px); }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { cts.Cancel(); throw; }
                    });
                }
                try
                {
                    using (var v = new VideoWriter(tmp, w, h, Timeline.Fps, s == 2 ? 40000000 : 14000000))
                    {
                        int now = -1;
                        for (int i = 0; i < n; i++)
                        {
                            stop.ThrowIfCancellationRequested();
                            if (pic[i] != now) { now = pic[i]; int k = now % hands; var px = full[k].Take(cts.Token); v.Picture(px); empty[k].Add(px); }
                            v.Frame(); if (progress != null && i % 5 == 0) progress((i + 1) / (double)n);
                        }
                        v.Finish();
                    }
                    Replace(tmp, file);
                }
                catch (OperationCanceledException)
                {
                    foreach (var c in crew) try { c.Wait(); } catch { }
                    foreach (var c in crew) if (c.IsFaulted) throw new InvalidOperationException(c.Exception.InnerException.Message, c.Exception.InnerException);   // a drawing problem, not the Stop button
                    throw;
                }
                finally { cts.Cancel(); foreach (var c in crew) try { c.Wait(); } catch { } try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
            }
        }

        static void Replace(string tmp, string file) { if (File.Exists(file)) File.Delete(file); File.Move(tmp, file); }
    }
}
