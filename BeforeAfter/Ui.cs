using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace ElhattabBeforeAfter
{
    /// <summary>Small helpers that build the window: the clinic theme, labels, buttons, sliders and lists.</summary>
    public static class Ui
    {
        public static ResourceDictionary Theme()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("theme.xaml")) return (ResourceDictionary)XamlReader.Load(s);
        }
        public static Brush Res(string k) { return (Brush)Application.Current.Resources[k]; }
        public static T With<T>(this T e, Action<T> a) { a(e); return e; }

        public static TextBlock Label(string s, double size = 13, string ink = "Ink", bool bold = false)
        {
            return new TextBlock { Text = s, FontSize = size, Foreground = Res(ink), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
        }
        public static Button Btn(string text, Action click, string tip = null, bool gold = false)
        {
            var b = new Button { Content = text, ToolTip = tip }; if (gold) b.Style = (Style)Application.Current.Resources["GoldButton"];
            b.Click += (s, e) => click(); return b;
        }
        public static StackPanel Col(params UIElement[] c) { var p = new StackPanel(); foreach (var x in c) p.Children.Add(x); return p; }
        /// <summary>Things side by side, sharing the width equally.</summary>
        public static Grid Row(params UIElement[] c)
        {
            var g = new Grid(); for (int i = 0; i < c.Length; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); Grid.SetColumn(c[i], i); var f = c[i] as FrameworkElement; if (f != null) f.Margin = new Thickness(i == 0 ? 0 : 4, f.Margin.Top, i == c.Length - 1 ? 0 : 4, f.Margin.Bottom); g.Children.Add(c[i]);
            }
            return g;
        }
        public static FrameworkElement Gap(double h) { return new Border { Height = h }; }
        public static FrameworkElement Field(string label, FrameworkElement box) { var l = Label(label, 12.5, "Soft"); l.Margin = new Thickness(0, 0, 0, 5); var p = Col(l, box); p.Margin = new Thickness(0, 0, 0, 13); System.Windows.Automation.AutomationProperties.SetName(box, label); return p; }

        /// <summary>A named slider with its value on the right; double-click puts it back.</summary>
        public class Knob : Grid
        {
            public readonly Slider Bar; readonly TextBlock _v; readonly Func<double, string> _show; readonly double _back; bool _quiet; public event Action<double> Moved;
            public Knob(string name, double min, double max, double back, double step, Func<double, string> show)
            {
                _show = show; _back = back; RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Margin = new Thickness(0, 0, 0, 7);
                var l = Label(name, 12.5, "Soft"); _v = Label("", 12.5); _v.HorizontalAlignment = HorizontalAlignment.Right; Children.Add(l); Children.Add(_v);
                Bar = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 5, ToolTip = "Double-click to put it back" }; if (step >= .5) { Bar.TickFrequency = step; Bar.IsSnapToTickEnabled = true; }
                SetRow(Bar, 1); Children.Add(Bar); System.Windows.Automation.AutomationProperties.SetName(Bar, name);
                Bar.ValueChanged += (s, e) => { _v.Text = _show(Bar.Value); if (!_quiet && Moved != null) Moved(Bar.Value); };
                Bar.PreviewMouseDoubleClick += (s, e) => { Bar.Value = _back; e.Handled = true; };
                Set(back);
            }
            public void Set(double v) { _quiet = true; Bar.Value = v; _v.Text = _show(Bar.Value); _quiet = false; }
        }
        public static ComboBox Pick(string[] items, Action<int> chosen) { var c = new ComboBox(); foreach (var i in items) c.Items.Add(i); c.SelectionChanged += (s, e) => { if (c.SelectedIndex >= 0) chosen(c.SelectedIndex); }; return c; }
        public static TextBox Box(Action<string> typed) { var t = new TextBox(); t.TextChanged += (s, e) => typed(t.Text); return t; }
    }
}
