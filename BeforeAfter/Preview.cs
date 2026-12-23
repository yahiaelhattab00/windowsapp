using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ElhattabBeforeAfter
{
    /// <summary>The live picture in the middle of the window. While editing: drag a photo to move it, scroll to zoom, double-click to choose, drop files.
    /// While playing: shows the film in real time with the same drawing code as the saved video.</summary>
    public class Preview : FrameworkElement
    {
        readonly Scene _scene = new Scene(1);
        public Doc Doc = new Doc(); public int Index; public bool After;      // the chosen case and side
        public event Action<bool> SidePicked, ChooseAsked; public event Action PhotoMoved, PlayEnded; public event Action<double> Ticked; public event Action<bool?, string[]> Dropped;
        Doc _film; Timeline _tl; readonly Stopwatch _clock = new Stopwatch(); double _from; public bool Repeat, Bare;
        bool _drag, _over; Point _at;

        public Preview() { AllowDrop = true; ClipToBounds = true; Focusable = false; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); }
        public bool Playing { get { return _film != null; } }
        public double Length { get { return _tl == null ? 0 : _tl.Total; } }
        double Now { get { return _from + _clock.Elapsed.TotalSeconds; } }

        double Fit { get { return Math.Max(.01, Math.Min(ActualWidth / Scene.W, ActualHeight / Scene.H)); } }
        Point Origin { get { return new Point((ActualWidth - Scene.W * Fit) / 2, (ActualHeight - Scene.H * Fit) / 2); } }
        Point Page(Point p) { return new Point((p.X - Origin.X) / Fit, (p.Y - Origin.Y) / Fit); }
        static bool? Hit(Point p) { if (Scene.PanelRect(false).Contains(p)) return false; if (Scene.PanelRect(true).Contains(p)) return true; return null; }
        Case Cur { get { return Index >= 0 && Index < Doc.Cases.Count ? Doc.Cases[Index] : null; } }

        public void Play(Doc film) { Stop(); _film = film; _tl = new Timeline(film.Video, film.Cases.Count); _from = 0; _clock.Restart(); CompositionTarget.Rendering += Tick; Cursor = null; InvalidateVisual(); }
        public void Seek(double t) { if (_film == null) return; _from = Math.Max(0, Math.Min(Length - .01, t)); if (_clock.IsRunning) _clock.Restart(); else _clock.Reset(); InvalidateVisual(); }
        public bool Paused { get { return _film != null && !_clock.IsRunning; } set { if (value) { _from = Math.Min(Now, Length - .01); _clock.Reset(); } else _clock.Start(); } }
        public void Stop() { if (_film == null) return; CompositionTarget.Rendering -= Tick; _clock.Reset(); _film = null; _tl = null; InvalidateVisual(); }
        void Tick(object s, EventArgs e)
        {
            if (_film == null || !_clock.IsRunning) return;
            if (Now >= Length) { if (Repeat) { _from = 0; _clock.Restart(); } else { Stop(); if (PlayEnded != null) PlayEnded(); return; } }
            if (Ticked != null) Ticked(Now); InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Bare ? Brushes.Black : Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            dc.PushTransform(new TranslateTransform(Origin.X, Origin.Y)); dc.PushTransform(new ScaleTransform(Fit, Fit));
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, Scene.W, Scene.H)));
            try
            {
                if (_film != null) _scene.Draw(dc, _film, _tl.At(Math.Min(Now, Length)));
                else
                {
                    _scene.Draw(dc, Doc, Moment.Still(Index), true);
                    var c = Cur; if (c != null) for (int i = 0; i < 2; i++)
                        {
                            bool a = i == 1; var r = Scene.PanelRect(a); bool has = c.Side(a).Has;
                            if (!has)
                            {
                                Say(dc, a ? "After photo" : "Before photo", r, -24, 46, "#F1F5F2", FontWeights.SemiBold); Say(dc, "Drop it here, or double-click to choose", r, 34, 28, "#A9BDB1", FontWeights.Normal);
                                var dash = new Pen(new SolidColorBrush(Color.FromRgb(0x6E, 0x8A, 0x7A)), 3) { DashStyle = new DashStyle(new double[] { 5, 4 }, 0) }; var q = r; q.Inflate(-22, -22); dc.DrawRoundedRectangle(null, dash, q, 14, 14);
                            }
                            if (a == After) dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(0xF3, 0xDF, 0x9E)), 6), new Rect(r.X - 4, r.Y - 4, r.Width + 8, r.Height + 8), Scene.Round + 4, Scene.Round + 4);
                            if (_drag && a == After && has)
                            {
                                var g = new Pen(new SolidColorBrush(Color.FromArgb(130, 255, 255, 255)), 1.5);
                                for (int k = 1; k < 3; k++) { dc.DrawLine(g, new Point(r.X + r.Width * k / 3, r.Y), new Point(r.X + r.Width * k / 3, r.Bottom)); dc.DrawLine(g, new Point(r.X, r.Y + r.Height * k / 3), new Point(r.Right, r.Y + r.Height * k / 3)); }
                            }
                        }
                    if (_over) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 210, 180, 96)), null, new Rect(0, 0, Scene.W, Scene.H));
                }
            }
            catch (Exception ex) { Log.Write("Preview", ex); Say(dc, "Can't show this: " + ex.Message, new Rect(200, 300, 1520, 400), 0, 30, "#F3DF9E", FontWeights.Normal); }
            dc.Pop(); dc.Pop(); dc.Pop();
        }
        static void Say(DrawingContext dc, string s, Rect r, double dy, double size, string col, FontWeight w)
        {
            var t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, w, FontStretches.Normal), size, new SolidColorBrush((Color)ColorConverter.ConvertFromString(col)), 1.0) { MaxTextWidth = r.Width, TextAlignment = TextAlignment.Center };
            dc.DrawText(t, new Point(r.X, r.Y + r.Height / 2 + dy - t.Height / 2));
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            if (Bare || e.ChangedButton != MouseButton.Left || Cur == null) return;
            if (_film != null) return;
            var h = Hit(Page(e.GetPosition(this))); if (h == null) return;
            if (After != h.Value && SidePicked != null) SidePicked(h.Value);
            if (e.ClickCount == 2 || !Cur.Side(h.Value).Has && e.ClickCount == 2) { if (ChooseAsked != null) ChooseAsked(h.Value); return; }
            if (Cur.Side(h.Value).Has) { _drag = true; _at = Page(e.GetPosition(this)); CaptureMouse(); }
            InvalidateVisual();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = Page(e.GetPosition(this));
            if (!_drag) { if (!Bare) Cursor = _film == null && Hit(p) != null ? Cursors.SizeAll : null; return; }
            PhotoStore.Move(Cur.Side(After), (p.X - _at.X) / Scene.Q, (p.Y - _at.Y) / Scene.Q); _at = p;
            if (PhotoMoved != null) PhotoMoved(); InvalidateVisual();
        }
        protected override void OnMouseUp(MouseButtonEventArgs e) { if (_drag) { _drag = false; ReleaseMouseCapture(); InvalidateVisual(); } }
        protected override void OnLostMouseCapture(MouseEventArgs e) { _drag = false; }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (Bare || _film != null || Cur == null) return; var p = Page(e.GetPosition(this)); var h = Hit(p); if (h == null || !Cur.Side(h.Value).Has) return;
            if (After != h.Value && SidePicked != null) SidePicked(h.Value);
            // zoom around the mouse
            var ph = Cur.Side(h.Value); var r = Scene.PanelRect(h.Value); double dx = (p.X - r.X - r.Width / 2) / r.Width, dy = (p.Y - r.Y - r.Height / 2) / r.Height, old = ph.Zoom;
            PhotoStore.Move(ph, -dx, -dy); ph.Zoom = old * Math.Pow(1.0014, e.Delta); double z = ph.Zoom; PhotoStore.Tidy(ph); PhotoStore.Move(ph, dx, dy);
            if (PhotoMoved != null) PhotoMoved(); InvalidateVisual(); e.Handled = true;
        }
        protected override void OnDragOver(DragEventArgs e) { e.Effects = !Bare && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; if (!_over) { _over = true; InvalidateVisual(); } }
        protected override void OnDragLeave(DragEventArgs e) { _over = false; InvalidateVisual(); }
        protected override void OnDrop(DragEventArgs e)
        {
            _over = false; InvalidateVisual(); var f = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (f != null && Dropped != null) Dropped(Hit(Page(e.GetPosition(this))), f); e.Handled = true;
        }
    }
}
