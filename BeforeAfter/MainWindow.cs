using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ElhattabBeforeAfter
{
    /// <summary>The main window: cases on the left, the live design in the middle, photo / design / video choices on the right, and the save buttons.</summary>
    public class MainWindow : Window
    {
        const string AppName = "Elhattab Before After", PhotoFilter = "Photos|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.heic;*.webp;*.cr2;*.cr3;*.nef;*.arw;*.dng|All files|*.*";
        static readonly string[] Treatments = { "حشو تجميلي", "كراون إيماكس", "كراون زيركون", "أوفرلاي إيماكس", "فينير إيماكس", "علاج عصب", "زراعة أسنان", "تبييض الأسنان", "تركيبات ثابتة" };

        Doc _doc = new Doc(); int _at; bool _after, _quiet; string _file, _last;
        readonly Stack<string> _undo = new Stack<string>(), _redo = new Stack<string>();
        readonly DispatcherTimer _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        readonly Preview _view = new Preview(); readonly ListBox _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        readonly TextBlock _hint = Ui.Label("", 12.5, "Soft"), _length = Ui.Label("", 12.5, "Soft"), _titleBar = Ui.Label("", 13, "Soft"), _version = Ui.Label("Version " + Updater.CurrentText, 12, "Soft"); Window _full;
        Button _undoBtn, _redoBtn, _update, _check, _loopBtn, _playBtn, _editBtn; Slider _seek; bool _seeking; Grid _root; Border _busy; TextBlock _busyText; ProgressBar _busyBar; StackPanel _busyBtns;
        ComboBox _title, _nameStyle, _back, _reveal, _lineMode, _vq, _iq, _fmt; RadioButton _rb, _ra; Ui.Knob _zoom, _angle, _bright, _contrast, _warm, _nameSize, _secs, _hold; TextBox _name, _lb, _la, _follow, _handle, _qr; CheckBox _showQr, _shine; StackPanel _photoTools;
        CancellationTokenSource _stop;

        Case Cur { get { return _doc.Cases.Count == 0 ? null : _doc.Cases[Math.Max(0, Math.Min(_doc.Cases.Count - 1, _at))]; } }
        Photo Ph { get { return Cur == null ? null : Cur.Side(_after); } }

        public MainWindow(string open)
        {
            Title = AppName; Width = 1380; Height = 830; MinWidth = 1120; MinHeight = 680; WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = Ui.Res("Back"); FontFamily = new FontFamily("Segoe UI"); FontSize = 13.5; Foreground = Ui.Res("Ink"); UseLayoutRounding = true;
            using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Build();
            _settle.Tick += (s, e) => { _settle.Stop(); Settle(); };
            Doc d = null; if (open != null) try { d = ProjectFile.Load(open); _file = open; } catch (Exception ex) { Log.Write("Open", ex); Tell("That project could not be opened: " + ex.Message); }
            if (d == null) { d = ProjectFile.LoadDraft(); string was = AppData.Get("reopen"); if (d != null && was != "" && File.Exists(was)) _file = was; }   // after an update: the same project, with its latest changes
            if (AppData.Get("reopen") != "") AppData.Set("reopen", ""); if (AppData.Get("behind") == "1") { AppData.Set("behind", ""); ShowActivated = false; WindowState = WindowState.Minimized; }
            Use(d ?? new Doc { Cases = { new Case() } }); _last = _doc.ToJson(); PhotoStore.Clean(_doc);
            Closing += (s, e) => { if (_stop != null) { if (MessageBox.Show("A video is still being made. Stop it and close?", AppName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { e.Cancel = true; return; } _stop.Cancel(); } _view.Stop(); Settle(); if (!Program.Testing) Updater.MarkHealthy(); };
            PreviewKeyDown += Keys;
            if (!Program.Testing) Loaded += (s, e) => Updates();
        }

        // ================= building the window =================
        void Build()
        {
            _root = new Grid(); foreach (var w in new[] { 264.0, 0, 344 }) _root.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); _root.RowDefinitions.Add(new RowDefinition());

            var bar = new DockPanel { Margin = new Thickness(14, 10, 14, 10), LastChildFill = true };
            var left = new StackPanel { Orientation = Orientation.Horizontal }; Action<Button> add = b => { b.Margin = new Thickness(0, 0, 7, 0); left.Children.Add(b); };
            add(Ui.Btn("New", NewProject, "Start an empty project (Ctrl+N)")); add(Ui.Btn("Open…", OpenProject, "Open a saved project (Ctrl+O)")); add(Ui.Btn("Save", () => SaveProject(false), "Save this project with its photos (Ctrl+S)")); add(Ui.Btn("Save as…", () => SaveProject(true)));
            add(_undoBtn = Ui.Btn("Undo", Undo, "Ctrl+Z")); add(_redoBtn = Ui.Btn("Redo", Redo, "Ctrl+Y"));
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _update = Ui.Btn("Update ready", () => Install(false), "Installs the new version and opens the app again", true); _update.Visibility = Visibility.Collapsed; _update.Margin = new Thickness(0, 0, 8, 0); right.Children.Add(_update);
            right.Children.Add(Ui.Btn("Play full screen", FullScreen, "Plays the loop on this PC's second screen or TV, or on this screen (F11). Esc closes it."));
            DockPanel.SetDock(left, Dock.Left); DockPanel.SetDock(right, Dock.Right); bar.Children.Add(left); bar.Children.Add(right); _titleBar.VerticalAlignment = VerticalAlignment.Center; _titleBar.Margin = new Thickness(12, 0, 12, 0); _titleBar.TextTrimming = TextTrimming.CharacterEllipsis; _titleBar.TextWrapping = TextWrapping.NoWrap; bar.Children.Add(_titleBar);
            Grid.SetColumnSpan(bar, 3); _root.Children.Add(bar);

            // left: cases
            var cases = new DockPanel { Margin = new Thickness(12) };
            var head = Ui.Col(Ui.Label("Cases", 16, "Ink", true), Ui.Gap(9), Ui.Row(Ui.Btn("Add case", AddCase, "An empty case"), Ui.Btn("Add photos…", AddPhotos, "Pick many photos at once. By file name they become: before, after, before, after…")), Ui.Gap(10)); DockPanel.SetDock(head, Dock.Top); cases.Children.Add(head);
            var foot = Ui.Col(Ui.Gap(8), Ui.Row(Ui.Btn("Up", () => Shift(-1), "Move this case up"), Ui.Btn("Down", () => Shift(1), "Move this case down"), Ui.Btn("Delete", DeleteCase, "Remove this case (Undo brings it back)")), Ui.Gap(8), Ui.Label("Ticked cases go in the loop video.", 12, "Soft"), Ui.Gap(16), _version, Ui.Gap(7), _check = Ui.Btn("Check for updates", CheckNow, "The app also looks by itself every half hour")); DockPanel.SetDock(foot, Dock.Bottom); cases.Children.Add(foot);
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled); _list.SelectionChanged += (s, e) => { if (_quiet || _list.SelectedIndex < 0) return; _at = _list.SelectedIndex; ShowCase(); }; System.Windows.Automation.AutomationProperties.SetName(_list, "Cases"); cases.Children.Add(_list);
            Place(new Border { Background = Ui.Res("Side"), Child = cases }, 0);

            // middle: preview and play bar
            var mid = new DockPanel { Margin = new Thickness(16, 12, 16, 12) };
            _seek = new Slider { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Visibility = Visibility.Hidden }; System.Windows.Automation.AutomationProperties.SetName(_seek, "Place in the film"); _seek.ValueChanged += (s, e) => { if (!_seeking) _view.Seek(_seek.Value * _view.Length); };
            _playBtn = Ui.Btn("Play this case", () => PlayPause(false), "Space"); var pl = Ui.Btn("Play the loop", () => PlayPause(true)); pl.Margin = new Thickness(7, 0, 0, 0); var st = _editBtn = Ui.Btn("Back to editing", StopPlay, "Esc"); st.IsEnabled = false; st.Margin = new Thickness(7, 0, 0, 0);
            var play = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; var pb = new StackPanel { Orientation = Orientation.Horizontal }; pb.Children.Add(_playBtn); pb.Children.Add(pl); pb.Children.Add(st); play.Children.Add(pb); play.Children.Add(_seek);
            _hint.Margin = new Thickness(0, 10, 0, 0); DockPanel.SetDock(_hint, Dock.Bottom); DockPanel.SetDock(play, Dock.Bottom); mid.Children.Add(_hint); mid.Children.Add(play); mid.Children.Add(_view); Place(mid, 1);
            _view.SidePicked += a => { _after = a; ShowPhoto(); }; _view.ChooseAsked += a => { _after = a; ShowPhoto(); ChoosePhoto(); }; _view.PhotoMoved += () => { ShowPhoto(); Touch(); }; _view.Dropped += Drop; _view.PlayEnded += StopPlay; _view.Ticked += t => { _seeking = true; _seek.Value = t / Math.Max(.1, _view.Length); _seeking = false; };

            // right: choices
            var pages = new[] { PhotoPage(), DesignPage(), VideoPage() }; var names = new[] { "Photos", "Design", "Video" }; var host = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = pages[0], Padding = new Thickness(0, 0, 8, 0) };
            var tabs = names.Select((n, i) => { var r = new RadioButton { Content = n, GroupName = "tabs", IsChecked = i == 0 }; r.Checked += (s, e) => { host.Content = pages[i]; host.ScrollToTop(); }; return (UIElement)r; }).ToArray(); _tabs = tabs.Cast<RadioButton>().ToArray();
            var side = new DockPanel { Margin = new Thickness(14, 12, 8, 14) }; var th = Ui.Row(tabs); th.Margin = new Thickness(0, 0, 8, 14); DockPanel.SetDock(th, Dock.Top); side.Children.Add(th);
            _loopBtn = Ui.Btn("Make loop video", () => Film(true), "One film with all the ticked cases. It ends exactly where it starts, so it repeats without a jump.", true);
            var save = Ui.Col(new Border { Height = 1, Background = Ui.Res("Edge"), Margin = new Thickness(0, 8, 0, 12) }, _loopBtn, Ui.Gap(4), _length, Ui.Gap(8), Ui.Row(Ui.Btn("Video of this case", () => Film(false)), Ui.Btn("Save picture", SavePicture, "This case as a picture (Ctrl+E)")), Ui.Gap(8), Ui.Btn("Save all pictures…", SaveAll, "One picture for every finished case")); save.Margin = new Thickness(0, 0, 8, 0); _length.HorizontalAlignment = HorizontalAlignment.Center;
            DockPanel.SetDock(save, Dock.Bottom); side.Children.Add(save); side.Children.Add(host); Place(new Border { Background = Ui.Res("Side"), Child = side }, 2);

            // work in progress
            _busyText = Ui.Label("", 17, "Ink", true); _busyText.TextAlignment = TextAlignment.Center; _busyBar = new ProgressBar { Height = 8, Maximum = 1, Foreground = Ui.Res("Gold"), Background = Ui.Res("Field"), BorderThickness = new Thickness(0), Margin = new Thickness(0, 18, 0, 18) }; _busyBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            _busy = new Border { Background = new SolidColorBrush(Color.FromArgb(190, 8, 14, 10)), Visibility = Visibility.Collapsed, Child = new Border { Background = Ui.Res("Side"), CornerRadius = new CornerRadius(12), Padding = new Thickness(30, 26, 30, 24), Width = 470, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Ui.Col(_busyText, _busyBar, _busyBtns) } };
            Grid.SetColumnSpan(_busy, 3); Grid.SetRowSpan(_busy, 2); _root.Children.Add(_busy); Content = _root;
        }
        RadioButton[] _tabs; public void Tab(int i) { _tabs[i].IsChecked = true; }
        void Place(FrameworkElement e, int col) { Grid.SetRow(e, 1); Grid.SetColumn(e, col); _root.Children.Add(e); }

        FrameworkElement PhotoPage()
        {
            _title = new ComboBox { IsEditable = true, FontSize = 16, IsTextSearchEnabled = false }; foreach (var t in Treatments) _title.Items.Add(t);
            _title.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => { if (_quiet || Cur == null) return; Cur.Title = _title.Text; Touch(); }));
            _rb = new RadioButton { Content = "Before", GroupName = "side", IsChecked = true }; _ra = new RadioButton { Content = "After", GroupName = "side" }; _rb.Checked += (s, e) => { if (!_quiet) { _after = false; ShowPhoto(); } }; _ra.Checked += (s, e) => { if (!_quiet) { _after = true; ShowPhoto(); } };
            Func<double, string> pct = v => (v > 0 ? "+" : "") + Math.Round(v);
            _zoom = new Ui.Knob("Zoom", -2, 3, 0, .05, v => Math.Pow(2, v).ToString("0.0") + "×"); _zoom.Moved += v => Edit(p => p.Zoom = Math.Pow(2, v));
            _angle = new Ui.Knob("Straighten", -30, 30, 0, .5, v => v.ToString("0.0") + "°"); _angle.Moved += v => Edit(p => p.Angle = v);
            _bright = new Ui.Knob("Brightness", -100, 100, 0, 1, pct); _bright.Moved += v => Edit(p => p.Bright = v); _contrast = new Ui.Knob("Contrast", -100, 100, 0, 1, pct); _contrast.Moved += v => Edit(p => p.Contrast = v); _warm = new Ui.Knob("Warmth", -100, 100, 0, 1, pct); _warm.Moved += v => Edit(p => p.Warm = v);
            _photoTools = Ui.Col(Ui.Gap(12), _zoom, _angle,
                Ui.Row(Ui.Btn("Turn left", () => Edit(p => p.Turns = (p.Turns + 3) % 4)), Ui.Btn("Turn right", () => Edit(p => p.Turns = (p.Turns + 1) % 4))), Ui.Gap(8),
                Ui.Row(Ui.Btn("Mirror", () => Edit(p => { if (p.Turns % 2 == 0) p.FlipH = !p.FlipH; else p.FlipV = !p.FlipV; }), "Left becomes right, for photos taken in a mirror"), Ui.Btn("Upside down", () => Edit(p => { if (p.Turns % 2 == 0) p.FlipV = !p.FlipV; else p.FlipH = !p.FlipH; }), "Top becomes bottom")), Ui.Gap(8),
                Ui.Row(Ui.Btn("Whole photo", () => Edit(p => { p.Zoom = PhotoStore.WholeZoom(p); p.Cx = p.Cy = .5; }), "Shows the complete photo, with nothing cut"), Ui.Btn("Fill square", () => Edit(p => { p.Zoom = 1; p.Cx = p.Cy = .5; }))), Ui.Gap(16),
                Ui.Label("Light of the whole photo", 13, "Ink", true), Ui.Gap(8), _bright, _contrast, _warm, Ui.Btn("Put this photo back as it was", () => Edit(p => p.Reset())));
            return Ui.Col(Ui.Field("Treatment", _title), Ui.Row(_rb, _ra), Ui.Gap(10), Ui.Row(Ui.Btn("Choose photo…", ChoosePhoto), Ui.Btn("Swap the two", Swap, "Before becomes after")), _photoTools);
        }

        FrameworkElement DesignPage()
        {
            Action<Action<Design>> d = a => { if (_quiet) return; a(_doc.Design); Touch(); };
            _name = Ui.Box(v => d(x => x.Name = v)); _name.FontSize = 16; _nameStyle = Ui.Pick(new[] { "Gold signature", "Modern gold", "Modern white" }, i => d(x => x.NameStyle = i)); _nameSize = new Ui.Knob("Size of the name", 50, 130, 100, 1, v => Math.Round(v) + "%"); _nameSize.Moved += v => d(x => x.NameSize = v);
            _lb = Ui.Box(v => d(x => x.LabelBefore = v)); _la = Ui.Box(v => d(x => x.LabelAfter = v)); _follow = Ui.Box(v => d(x => x.Follow = v)); _handle = Ui.Box(v => d(x => x.Handle = v)); _qr = Ui.Box(v => d(x => x.QrLink = v));
            _showQr = new CheckBox { Content = "Show the QR code", Margin = new Thickness(0, 0, 0, 12) }; RoutedEventHandler q = (s, e) => d(x => x.ShowQr = _showQr.IsChecked == true); _showQr.Checked += q; _showQr.Unchecked += q;
            _back = Ui.Pick(new[] { "Clinic green", "Black", "Midnight blue" }, i => d(x => x.Background = i));
            return Ui.Col(Ui.Field("Your name", _name), Ui.Field("Style of the name", _nameStyle), _nameSize, Ui.Gap(6), Ui.Field("Background", _back), Ui.Row(Ui.Field("Word for before", _lb), Ui.Field("Word for after", _la)), Ui.Row(Ui.Field("Follow us", _follow), Ui.Field("Page name", _handle)), _showQr, Ui.Field("QR code opens", _qr), Ui.Btn("Back to the clinic design", () => { _doc.Design = new Design(); ShowDesign(); Touch(); }));
        }

        FrameworkElement VideoPage()
        {
            Action<Action<VideoOptions>> d = a => { if (_quiet) return; a(_doc.Video); Touch(); ShowLength(); };
            _secs = new Ui.Knob("Time for each case", 6, 30, 10, .5, v => v.ToString("0.#") + " s"); _secs.Moved += v => d(x => x.Seconds = v); _hold = new Ui.Knob("“Before” alone on screen", 1.5, 10, 3.4, .1, v => v.ToString("0.0") + " s"); _hold.Moved += v => d(x => x.Hold = v);
            _reveal = Ui.Pick(new[] { "Opens from the gold line", "Soft fade", "Grows in" }, i => d(x => x.Reveal = i)); _lineMode = Ui.Pick(new[] { "Draws itself and writes the logo", "Always on screen" }, i => d(x => x.Line = i));
            _shine = new CheckBox { Content = "Light passes over the line and your name", Margin = new Thickness(0, 0, 0, 14) }; RoutedEventHandler q = (s, e) => d(x => x.Shine = _shine.IsChecked == true); _shine.Checked += q; _shine.Unchecked += q;
            _vq = Ui.Pick(new[] { "Full HD (plays on every TV)", "4K (slower to make)" }, i => d(x => x.Video4K = i == 1)); _iq = Ui.Pick(new[] { "4K", "Full HD" }, i => d(x => x.Image4K = i == 0)); _fmt = Ui.Pick(new[] { "JPG", "PNG" }, i => d(x => x.ImagePng = i == 1));
            return Ui.Col(_secs, _hold, Ui.Gap(6), Ui.Field("How the “after” appears", _reveal), Ui.Field("The gold line", _lineMode), _shine, Ui.Field("Video quality", _vq), Ui.Row(Ui.Field("Picture size", _iq), Ui.Field("Picture type", _fmt)), Ui.Label("Your name stays on screen from the first second to the last.", 12.5, "Soft"));
        }

        // ================= showing the document =================
        void Use(Doc d)
        {
            _doc = d; if (_doc.Cases.Count == 0) _doc.Cases.Add(new Case()); _at = Math.Max(0, Math.Min(_doc.Cases.Count - 1, _at)); _view.Doc = _doc; ShowList(); ShowDesign(); ShowVideo(); ShowCase(); Buttons();
        }
        void ShowList()
        {
            _quiet = true; _list.Items.Clear(); for (int i = 0; i < _doc.Cases.Count; i++) _list.Items.Add(Item(i)); _list.SelectedIndex = _at; _list.ScrollIntoView(_list.SelectedItem); _quiet = false; ShowLength();
        }
        ListBoxItem Item(int i)
        {
            var c = _doc.Cases[i]; var g = new DockPanel(); var tick = new CheckBox { IsChecked = c.InLoop, VerticalAlignment = VerticalAlignment.Center, ToolTip = "In the loop video", Margin = new Thickness(0, 0, -4, 0) }; System.Windows.Automation.AutomationProperties.SetName(tick, "Case " + (i + 1) + " in the loop video");
            RoutedEventHandler q = (s, e) => { c.InLoop = tick.IsChecked == true; Touch(); ShowLength(); }; tick.Checked += q; tick.Unchecked += q; DockPanel.SetDock(tick, Dock.Right); g.Children.Add(tick);
            foreach (bool a in new[] { false, true })
            {
                var p = c.Side(a); var im = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(5), Background = Ui.Res("Field"), Margin = new Thickness(0, 0, 5, 0) };
                if (p.Has) try { im.Background = new ImageBrush(PhotoStore.Square(p, 92)); } catch (Exception ex) { Log.Write("Thumbnail", ex); }
                DockPanel.SetDock(im, Dock.Left); g.Children.Add(im);
            }
            var t = Ui.Label(c.Title, 13); t.TextTrimming = TextTrimming.CharacterEllipsis; t.TextWrapping = TextWrapping.NoWrap; g.Children.Add(Ui.Col(Ui.Label("Case " + (i + 1), 12, "Soft"), t).With(x => { x.VerticalAlignment = VerticalAlignment.Center; x.Margin = new Thickness(5, 0, 4, 0); }));
            return new ListBoxItem { Content = g };
        }
        void ShowCase() { StopPlay(); _view.Index = _at; _quiet = true; _title.Text = Cur == null ? "" : Cur.Title; _quiet = false; ShowPhoto(); }
        void ShowPhoto()
        {
            _quiet = true; _view.After = _after; _rb.IsChecked = !_after; _ra.IsChecked = _after; var p = Ph; bool has = p != null && p.Has; _photoTools.IsEnabled = has; _photoTools.Opacity = has ? 1 : .4;
            if (has) { try { _zoom.Bar.Minimum = Math.Log(PhotoStore.WholeZoom(p) * .9, 2); } catch { } _zoom.Set(Math.Log(p.Zoom, 2)); _angle.Set(p.Angle); _bright.Set(p.Bright); _contrast.Set(p.Contrast); _warm.Set(p.Warm); }
            _hint.Text = "Drag a photo to move it. Scroll to zoom. Double-click to choose another, or drop photos from a folder."; _quiet = false; _view.InvalidateVisual();
        }
        void ShowDesign()
        {
            _quiet = true; var d = _doc.Design; _name.Text = d.Name; _nameStyle.SelectedIndex = d.NameStyle; _nameSize.Set(d.NameSize); _lb.Text = d.LabelBefore; _la.Text = d.LabelAfter; _follow.Text = d.Follow; _handle.Text = d.Handle; _qr.Text = d.QrLink; _showQr.IsChecked = d.ShowQr; _back.SelectedIndex = d.Background; _quiet = false; _view.InvalidateVisual();
        }
        void ShowVideo()
        {
            _quiet = true; var v = _doc.Video; _secs.Set(v.Seconds); _hold.Set(v.Hold); _reveal.SelectedIndex = v.Reveal; _lineMode.SelectedIndex = v.Line; _shine.IsChecked = v.Shine; _vq.SelectedIndex = v.Video4K ? 1 : 0; _iq.SelectedIndex = v.Image4K ? 0 : 1; _fmt.SelectedIndex = v.ImagePng ? 1 : 0; _quiet = false; ShowLength();
        }
        void ShowLength() { int n = _doc.Cases.Count(c => c.InLoop && c.Ready); double t = n == 0 ? 0 : new Timeline(_doc.Video, n).Total; _length.Text = n == 0 ? "No finished cases are ticked yet" : n + (n == 1 ? " case, " : " cases, ") + (t >= 60 ? (int)(t / 60) + " min " + (int)(t % 60) + " s" : (int)t + " s"); _loopBtn.IsEnabled = n > 0; }
        void Buttons() { _undoBtn.IsEnabled = _undo.Count > 0; _redoBtn.IsEnabled = _redo.Count > 0; _titleBar.Text = _file == null ? "" : Path.GetFileNameWithoutExtension(_file); }

        // ================= changes, undo, draft =================
        void Touch() { _view.InvalidateVisual(); _settle.Stop(); _settle.Start(); }
        void Settle()
        {
            string now = _doc.ToJson(); if (now == _last) return; if (_last != null) { _undo.Push(_last); _redo.Clear(); } _last = now; ProjectFile.SaveDraft(_doc); Buttons();
            if (_at < _list.Items.Count && _list.Items.Count == _doc.Cases.Count) { _quiet = true; bool f = _list.IsKeyboardFocusWithin; _list.Items[_at] = Item(_at); _list.SelectedIndex = _at; if (f) ((ListBoxItem)_list.Items[_at]).Focus(); _quiet = false; }
            ShowLength();
        }
        void Undo() { Settle(); if (_undo.Count == 0) return; _redo.Push(_last); Back(_undo.Pop()); }
        void Redo() { Settle(); if (_redo.Count == 0) return; _undo.Push(_last); Back(_redo.Pop()); }
        void Back(string s) { _last = s; Use(Doc.FromJson(s)); ProjectFile.SaveDraft(_doc); }
        void Edit(Action<Photo> a) { if (_quiet || Ph == null || !Ph.Has) return; a(Ph); PhotoStore.Tidy(Ph); ShowPhoto(); Touch(); }

        void AddCase() { Settle(); _doc.Cases.Add(new Case { Title = Cur == null ? "" : Cur.Title }); _at = _doc.Cases.Count - 1; _after = false; ShowList(); ShowCase(); Settle(); }
        void DeleteCase() { if (Cur == null) return; Settle(); _doc.Cases.RemoveAt(_at); if (_doc.Cases.Count == 0) _doc.Cases.Add(new Case()); _at = Math.Min(_at, _doc.Cases.Count - 1); ShowList(); ShowCase(); Settle(); }
        void Shift(int by) { int to = _at + by; if (Cur == null || to < 0 || to >= _doc.Cases.Count) return; Settle(); var c = Cur; _doc.Cases.RemoveAt(_at); _doc.Cases.Insert(to, c); _at = to; ShowList(); ShowCase(); Settle(); }
        void Swap() { if (Cur == null) return; var b = Cur.Before; Cur.Before = Cur.After; Cur.After = b; ShowPhoto(); Touch(); }

        void ChoosePhoto()
        {
            var d = new OpenFileDialog { Filter = PhotoFilter, Title = _after ? "Choose the AFTER photo" : "Choose the BEFORE photo", InitialDirectory = AppData.Get("photos") }; if (d.ShowDialog(this) != true) return;
            AppData.Set("photos", Path.GetDirectoryName(d.FileName)); SetPhoto(Cur, _after, d.FileName, true); ShowPhoto(); Touch();
        }
        void AddPhotos()
        {
            var d = new OpenFileDialog { Filter = PhotoFilter, Multiselect = true, Title = "Choose photos: before, after, before, after… (by file name)", InitialDirectory = AppData.Get("photos") }; if (d.ShowDialog(this) != true) return;
            AppData.Set("photos", Path.GetDirectoryName(d.FileNames[0])); Many(d.FileNames);
        }
        bool SetPhoto(Case c, bool after, string file, bool say)
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait; string id = PhotoStore.Import(file); var p = new Photo { Id = id }; PhotoStore.Tidy(p); if (after) c.After = p; else c.Before = p;
                if (after == false && !c.After.Has) { _after = true; } return true;
            }
            catch (Exception ex) { Log.Write("Photo " + file, ex); if (say) Tell("Windows can't open " + Path.GetFileName(file) + " as a photo. Save it as JPG and try again."); return false; }
            finally { Mouse.OverrideCursor = null; }
        }
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
        /// <summary>Several photos: in the order of their names, each two make a case.</summary>
        public void Many(string[] files)
        {
            Settle(); var f = files.Where(PhotoStore.IsPhoto).ToList(); f.Sort((a, b) => StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b))); if (f.Count == 0) { Tell("There are no photos in what you added."); return; }
            var bad = new List<string>(); string title = Cur == null ? "" : Cur.Title; int first = -1;
            for (int i = 0; i < f.Count; i += 2)
            {
                bool useCur = i == 0 && Cur != null && !Cur.Before.Has && !Cur.After.Has; var c = useCur ? Cur : new Case { Title = title }; if (!SetPhoto(c, false, f[i], false)) bad.Add(Path.GetFileName(f[i])); if (i + 1 < f.Count && !SetPhoto(c, true, f[i + 1], false)) bad.Add(Path.GetFileName(f[i + 1]));
                if (!useCur) _doc.Cases.Add(c); if (first < 0) first = _doc.Cases.IndexOf(c);
            }
            _at = first; _after = false; ShowList(); ShowCase(); Settle(); if (bad.Count > 0) Tell("Windows can't open these as photos: " + string.Join(", ", bad) + ". Save them as JPG and try again.");
        }
        void Drop(bool? side, string[] files)
        {
            var pr = files.FirstOrDefault(x => x.EndsWith(ProjectFile.Ext, StringComparison.OrdinalIgnoreCase)); if (pr != null) { OpenFile(pr); return; }
            var f = files.SelectMany(x => Directory.Exists(x) ? Directory.GetFiles(x) : new[] { x }).Where(PhotoStore.IsPhoto).ToArray();
            if (f.Length == 1 && Cur != null) { bool a = side ?? (Cur.Before.Has && !Cur.After.Has); _after = a; SetPhoto(Cur, a, f[0], true); ShowPhoto(); Touch(); } else Many(f);
        }

        // ================= projects =================
        void NewProject() { Settle(); if (_doc.Cases.Any(c => c.Before.Has || c.After.Has) && MessageBox.Show("Start a new, empty project? If you want to keep this one, save it first. (Undo also brings it back.)", AppName, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return; _file = null; _at = 0; Use(new Doc { Design = _doc.Design, Video = _doc.Video, Cases = { new Case() } }); Settle(); }
        void OpenProject() { var d = new OpenFileDialog { Filter = "Elhattab Before After project|*" + ProjectFile.Ext }; if (d.ShowDialog(this) == true) OpenFile(d.FileName); }
        void OpenFile(string f)
        {
            Settle(); try { Mouse.OverrideCursor = Cursors.Wait; var d = ProjectFile.Load(f); _file = f; _at = 0; Use(d); Settle(); } catch (Exception ex) { Log.Write("Open " + f, ex); Tell("That project could not be opened: " + ex.Message); } finally { Mouse.OverrideCursor = null; }
        }
        void SaveProject(bool ask)
        {
            Settle(); if (_file == null || ask) { var d = new SaveFileDialog { Filter = "Elhattab Before After project|*" + ProjectFile.Ext, FileName = _file == null ? "Clinic TV cases" : Path.GetFileNameWithoutExtension(_file) }; if (d.ShowDialog(this) != true) return; _file = d.FileName; }
            try { Mouse.OverrideCursor = Cursors.Wait; ProjectFile.Save(_doc, _file); _hint.Text = "Saved: " + _file; } catch (Exception ex) { Log.Write("Save", ex); Tell("The project could not be saved: " + ex.Message); } finally { Mouse.OverrideCursor = null; } Buttons();
        }

        // ================= playing =================
        Doc Pick(bool loop) { var d = _doc.Clone(); d.Cases = loop ? d.Cases.Where(c => c.InLoop && c.Ready).ToList() : new List<Case> { d.Cases[_at] }; return d; }
        bool Missing() { if (Cur != null && Cur.Ready) return false; Tell("This case still needs its " + (Cur != null && Cur.Before.Has ? "after" : Cur != null && Cur.After.Has ? "before" : "before and after") + " photo."); return true; }
        void PlayPause(bool loop)
        {
            if (_view.Playing && !loop) { _view.Paused = !_view.Paused; _playBtn.Content = _view.Paused ? "Continue" : "Pause"; return; }
            var d = Pick(loop); if (loop ? d.Cases.Count == 0 : Missing()) { if (loop) Tell("Tick at least one case that has both photos."); return; }
            _view.Repeat = loop; _view.Play(d); _seek.Visibility = Visibility.Visible; _playBtn.Content = "Pause"; _editBtn.IsEnabled = true; _hint.Text = "This is how the video will look.";
        }
        void StopPlay() { if (_playBtn == null) return; _view.Stop(); _playBtn.Content = "Play this case"; _editBtn.IsEnabled = false; _seek.Visibility = Visibility.Hidden; if (_hint.Text.StartsWith("This is how")) _hint.Text = ""; }

        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
        void FullScreen()
        {
            var d = Pick(true); if (d.Cases.Count == 0) { Tell("Tick at least one case that has both photos."); return; } StopPlay();
            var v = new Preview { Bare = true, Repeat = true }; var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.Black, Content = v, Title = AppName, ShowInTaskbar = false, Topmost = true, Cursor = Cursors.None, WindowStartupLocation = WindowStartupLocation.Manual };
            var here = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle); var tv = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName != here.DeviceName) ?? here;
            var m = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice; w.Left = tv.Bounds.Left * m.M11 + 20; w.Top = tv.Bounds.Top * m.M22 + 20; w.Width = 400; w.Height = 300;
            w.KeyDown += (s, e) => { if (e.Key == Key.Escape || e.Key == Key.F11) w.Close(); }; w.MouseDoubleClick += (s, e) => w.Close(); w.Loaded += (s, e) => { w.WindowState = WindowState.Maximized; v.Play(d); }; _full = w; w.Closed += (s, e) => { _full = null; v.Stop(); SetThreadExecutionState(0x80000000); };
            SetThreadExecutionState(0x80000003); w.Show(); w.Activate();
        }

        // ================= saving pictures and films =================
        string Folder(string key, Environment.SpecialFolder def) { var f = AppData.Get(key); if (!Directory.Exists(f)) { f = Path.Combine(Environment.GetFolderPath(def), AppName); try { Directory.CreateDirectory(f); } catch { } } return f; }
        string ImgExt { get { return _doc.Video.ImagePng ? ".png" : ".jpg"; } }
        async void SavePicture()
        {
            Activity.Use("picture.save");
            StopPlay(); if (Missing()) return; var s = new SaveFileDialog { Filter = "JPG picture|*.jpg|PNG picture|*.png", FilterIndex = _doc.Video.ImagePng ? 2 : 1, FileName = "Case " + (_at + 1).ToString("00"), InitialDirectory = Folder("pictures", Environment.SpecialFolder.MyPictures) }; if (s.ShowDialog(this) != true) return;
            AppData.Set("pictures", Path.GetDirectoryName(s.FileName)); var d = Pick(false); await Work("Saving the picture…", s.FileName, (p, c) => Exporter.Picture(d, 0, s.FileName, d.Video.Image4K));
        }
        async void SaveAll()
        {
            StopPlay(); var d = _doc.Clone(); int n = d.Cases.Count(c => c.Ready); if (n == 0) { Tell("There is no case with both photos yet."); return; }
            var f = new System.Windows.Forms.FolderBrowserDialog { Description = "Where should the " + n + " pictures go?", SelectedPath = Folder("pictures", Environment.SpecialFolder.MyPictures) }; if (f.ShowDialog() != System.Windows.Forms.DialogResult.OK) return; AppData.Set("pictures", f.SelectedPath);
            if (Enumerable.Range(0, d.Cases.Count).Any(i => d.Cases[i].Ready && File.Exists(Path.Combine(f.SelectedPath, "Case " + (i + 1).ToString("00") + ImgExt))) && MessageBox.Show("Some pictures with these names are already in that folder. Replace them?", AppName, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            string ext = ImgExt; await Work("Saving " + n + " pictures…", f.SelectedPath, (p, c) => { for (int i = 0, k = 0; i < d.Cases.Count; i++) if (d.Cases[i].Ready) { c.ThrowIfCancellationRequested(); Exporter.Picture(d, i, Path.Combine(f.SelectedPath, "Case " + (i + 1).ToString("00") + ext), d.Video.Image4K); p(++k / (double)n); } });
        }
        async void Film(bool loop)
        {
            Activity.Use(loop ? "video.loop" : "video.case");
            StopPlay(); Settle(); if (!loop && Missing()) return; var d = Pick(loop); if (d.Cases.Count == 0) { Tell("Tick at least one case that has both photos."); return; }
            int left = loop ? _doc.Cases.Count(c => c.InLoop && !c.Ready && (c.Before.Has || c.After.Has)) : 0; if (left > 0 && MessageBox.Show((left == 1 ? "One ticked case has" : left + " ticked cases have") + " only one photo and will be left out. Go on?", AppName, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            var s = new SaveFileDialog { Filter = "MP4 video|*.mp4", FileName = loop ? "Clinic TV loop" : "Case " + (_at + 1).ToString("00"), InitialDirectory = Folder("videos", Environment.SpecialFolder.MyVideos) }; if (s.ShowDialog(this) != true) return; AppData.Set("videos", Path.GetDirectoryName(s.FileName));
            await Work(loop ? "Making the loop video…" : "Making the video…", s.FileName, (p, c) => Exporter.Film(d, s.FileName, p, c));
        }
        async Task Work(string what, string result, Action<Action<double>, CancellationToken> job)
        {
            _stop = new CancellationTokenSource(); var stop = _stop; _busyText.Text = what; _busyBar.Value = 0; _busyBar.Visibility = Visibility.Visible; _busyBtns.Children.Clear(); _busyBtns.Children.Add(Ui.Btn("Stop", () => stop.Cancel())); _busy.Visibility = Visibility.Visible; var clock = Stopwatch.StartNew();
            Action<double> p = v => Dispatcher.BeginInvoke(new Action(() => { _busyBar.Value = v; if (v > .03 && clock.Elapsed.TotalSeconds > 4) { double r = clock.Elapsed.TotalSeconds / v * (1 - v); _busyText.Text = what + "\nAbout " + (r > 90 ? Math.Round(r / 60) + " minutes" : Math.Max(1, Math.Round(r)) + " seconds") + " left"; } }));
            try
            {
                await Exporter.Run(() => job(p, stop.Token)); _busyBar.Visibility = Visibility.Collapsed; _busyText.Text = "Done\n"; _busyBtns.Children.Clear(); bool dir = Directory.Exists(result);
                if (!dir) _busyBtns.Children.Add(Ui.Btn("Open it", () => { try { Process.Start(result); } catch (Exception ex) { Tell(ex.Message); } }, null, true).With(b => b.Margin = new Thickness(0, 0, 8, 0)));
                _busyBtns.Children.Add(Ui.Btn("Show in folder", () => Process.Start("explorer.exe", dir ? "\"" + result + "\"" : "/select,\"" + result + "\"")).With(b => b.Margin = new Thickness(0, 0, 8, 0))); _busyBtns.Children.Add(Ui.Btn("Close", () => _busy.Visibility = Visibility.Collapsed));
            }
            catch (OperationCanceledException) { _busy.Visibility = Visibility.Collapsed; }
            catch (DllNotFoundException ex) { _busy.Visibility = Visibility.Collapsed; Log.Write(what, ex); Tell("This Windows has no video part (Media Foundation). In Settings → Apps → Optional features, add “Media Feature Pack”, restart the PC and try again. Pictures still work."); }
            catch (Exception ex) { _busy.Visibility = Visibility.Collapsed; Log.Write(what, ex); Tell("It could not be saved: " + ex.Message); }
            finally { _stop = null; }
        }

        // ================= keys, messages, updates =================
        void Keys(object s, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, typing = Keyboard.FocusedElement is TextBox; if (_busy.Visibility == Visibility.Visible) return;
            if (ctrl && e.Key == Key.Z && !typing) Undo(); else if (ctrl && e.Key == Key.Y && !typing) Redo(); else if (ctrl && e.Key == Key.S) SaveProject(false); else if (ctrl && e.Key == Key.O) OpenProject(); else if (ctrl && e.Key == Key.N) NewProject(); else if (ctrl && e.Key == Key.E) SavePicture();
            else if (e.Key == Key.F11) FullScreen(); else if (e.Key == Key.Escape && _view.Playing) StopPlay(); else if (e.Key == Key.Space && !typing && !(Keyboard.FocusedElement is ButtonBase)) PlayPause(false); else return; e.Handled = true;
        }
        void Tell(string s) { if (Program.Testing) throw new Exception(s); if (IsVisible) MessageBox.Show(this, s, AppName, MessageBoxButton.OK, MessageBoxImage.Information); else MessageBox.Show(s, AppName, MessageBoxButton.OK, MessageBoxImage.Information); }
        async void Updates()
        {
            FileTypes.Register(); News(); await Task.Delay(8000); Updater.MarkHealthy();   // still running after 8 seconds: this version is good
            var free = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) }; free.Tick += (s, e) => { if (_update.Visibility == Visibility.Visible && NobodyHere()) Install(true); }; free.Start();
            while (true) { Found(await Task.Run(() => Updater.CheckAndDownload()), false); await Task.Delay(TimeSpan.FromMinutes(30)); }
        }
        async void News()
        {
            string back = Updater.WentBackFrom(), seen = AppData.Get("seen"), say = null; AppData.Set("seen", Updater.CurrentText);
            if (back != null) say = "Version " + back + " did not start on this PC, so the app went back to " + Updater.CurrentText + ". Your cases are safe.";
            else if (seen != "" && seen != Updater.CurrentText) try { say = "What's new\n\n" + File.ReadAllText(Path.Combine(Updater.AppDir, "whatsnew.txt")); } catch { }
            if (say == null) return; while (WindowState == WindowState.Minimized) await Task.Delay(1000); Tell(say);
        }
        async void CheckNow() { _check.IsEnabled = false; _version.Text = "Looking for a new version…"; Found(await Task.Run(() => Updater.CheckAndDownload()), true); _check.IsEnabled = true; }
        void Found(Updater.Result r, bool asked)
        {
            if (r.Ready) { _update.Content = "Update " + r.Version + " ready"; _update.Visibility = Visibility.Visible; _version.Text = "Version " + r.Version + " is ready. It installs the next time you open the app, or press the gold button now."; }
            else if (asked) _version.Text = r.Msg;
        }
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        /// <summary>Nobody has touched the PC for 20 minutes, no video is being made or played, and no question is open.</summary>
        bool NobodyHere() { return Updater.IdleMinutes() >= 20 && _stop == null && !_view.Playing && _full == null && IsWindowEnabled(new WindowInteropHelper(this).Handle) && !Updater.OpenTwice(); }
        void Install(bool byItself)
        {
            Settle(); if (Updater.OpenTwice()) { Tell("The app is open twice. Close the other window, then press the button again."); return; }
            AppData.Set("reopen", _file ?? ""); AppData.Set("behind", byItself && !IsActive ? "1" : "");   // by itself it must not jump in front of what the PC is showing
            if (Updater.ApplyPending()) Application.Current.Shutdown(); else if (!byItself) Tell("The update could not be installed. It will be tried again later.");
        }

        // for the self-test
        public void TestUse(Doc d) { _at = 0; Use(d); } public Doc TestDoc { get { return _doc; } } public void TestUndo() { Undo(); } public void TestSettle() { Settle(); } public Preview TestView { get { return _view; } } public void TestSelect(int i, bool after) { _list.SelectedIndex = i; _after = after; ShowPhoto(); }
    }
}
