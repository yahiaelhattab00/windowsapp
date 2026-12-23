using System;
using System.Collections.Generic;

namespace ElhattabBeforeAfter
{
    /// <summary>What is on screen at one moment of a video. The still picture is <see cref="Still"/>.</summary>
    public struct Moment
    {
        public int Case;
        public double Line, Logo, Before, BeforeZoom, After, AfterOpen, AfterZoom, LabelBefore, LabelAfter, Title;
        public double Gleam;    // place of the light on the line, 0..1; below 0 = none
        public double Sweep;    // place of the light on the name, 0..1; below 0 = none

        public static Moment Still(int c)
        {
            return new Moment { Case = c, Line = 1, Logo = 1, Before = 1, BeforeZoom = 1, After = 1, AfterOpen = 1, AfterZoom = 1, LabelBefore = 1, LabelAfter = 1, Title = 1, Gleam = -1, Sweep = -1 };
        }
        public string Key()
        {
            Func<double, string> f = v => v.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture);
            return string.Join(",", Case, f(Line), f(Logo), f(Before), f(BeforeZoom), f(After), f(AfterOpen), f(AfterZoom), f(LabelBefore), f(LabelAfter), f(Title), f(Gleam), f(Sweep));
        }
    }

    /// <summary>The timing of a video: when each photo, word and light comes and goes. The doctor's name, the QR code and the
    /// background never leave the screen, and the last frame meets the first one, so a repeating video has no jump.</summary>
    public class Timeline
    {
        public const int Fps = 30;
        readonly VideoOptions _o; readonly int _n;
        public Timeline(VideoOptions o, int cases) { _o = o; _n = Math.Max(1, cases); }

        public double Each { get { return Math.Max(6, Math.Min(60, _o.Seconds)); } }
        double Hold { get { return Math.Max(1.2, Math.Min(Each - 4, _o.Hold)); } }
        double In { get { return _o.Line == 0 ? 1.6 : 0; } }
        double Out { get { return _o.Line == 0 ? 1.1 : 0; } }
        public double Total { get { return In + _n * Each + Out; } }
        public int Frames { get { return (int)Math.Round(Total * Fps); } }

        static double C(double x) { return x < 0 ? 0 : x > 1 ? 1 : x; }
        static double Io(double x) { x = C(x); return x < .5 ? 4 * x * x * x : 1 - Math.Pow(-2 * x + 2, 3) / 2; }
        static double Ease(double x) { return 1 - Math.Pow(1 - C(x), 3); }

        public Moment At(double t)
        {
            var m = new Moment { Line = 1, Logo = 1, BeforeZoom = 1, AfterZoom = 1, Gleam = -1, Sweep = -1 };
            if (t < In) { m.Line = Io(t / 1.1); m.Logo = Io((t - 1.0) / .6); return m; }
            t -= In;
            if (t >= _n * Each)
            {
                t -= _n * Each; m.Case = _n - 1;
                m.Logo = Io(1 - t / .45); m.Line = Io(1 - (t - .3) / .7);
                return m;
            }
            m.Case = Math.Min(_n - 1, (int)(t / Each));
            double u = t - m.Case * Each, h = Hold, gone = 1 - Io((u - (Each - .7)) / .65);
            m.Before = Io(u) * gone; m.BeforeZoom = 1.05 - .05 * Ease(u / 2.6); m.LabelBefore = Ease((u - .4) / .6) * gone;
            double e = Io((u - h) / 1.4);
            if (_o.Reveal == 1) { m.After = e * gone; m.AfterOpen = 1; m.AfterZoom = 1.05 - .05 * Ease((u - h) / 2.6); }
            else if (_o.Reveal == 2) { m.After = C((u - h) / .6) * gone; m.AfterOpen = 1; m.AfterZoom = 1.35 - .35 * Ease((u - h) / 1.8); }
            else { m.After = u > h ? gone : 0; m.AfterOpen = e; m.AfterZoom = 1.05 - .05 * Ease((u - h) / 2.6); }
            m.LabelAfter = Ease((u - h - .8) / .6) * gone; m.Title = Ease((u - h - 1.0) / .7) * gone;
            if (_o.Shine)
            {
                if (u < 1.5) m.Gleam = u / 1.5; else if (u >= h && u < h + 1.7) m.Gleam = (u - h) / 1.7;
                if (u >= h + .9 && u < h + 2.9) m.Sweep = (u - h - .9) / 2.0;
            }
            return m;
        }
    }
}
