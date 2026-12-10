using System;
using System.Collections.Generic;
using System.IO;
using System.Media;

namespace ElhattabXRay
{
    /// <summary>Hataba's little retro sounds: 8-bit chirps made in code (no sound files), so they match his pixel look.
    /// Settings → Hataba → "His sounds": Normal, Soft or Off (kept per PC, because each PC has its own speakers).</summary>
    public static class HatabaSound
    {
        public static readonly string[] Levels = { "Normal", "Soft", "Off" };
        const int Rate = 22050;
        static readonly Random rnd = new Random();
        static readonly object gate = new object();
        static SoundPlayer player;            // kept alive while it plays (Windows reads the sound from its memory)
        static DateTime last = DateTime.MinValue, lastSneeze = DateTime.MinValue;

        static int Level { get { var s = Settings.Current; return s == null ? 0 : Math.Max(0, Math.Min(2, s.HatabaSoundLevel)); } }
        public static bool On { get { return Level < 2; } }

        // ---------- what he sounds like

        /// <summary>His "voice" for a speech bubble: a short babble of blips, higher when happy, lower when worried.</summary>
        public static void Talk(string text, HatabaMood mood)
        {
            if (mood == HatabaMood.Party || mood == HatabaMood.Shock || mood == HatabaMood.Alert || mood == HatabaMood.Love || mood == HatabaMood.Wave) { Mood(mood); return; }
            int letters = 0; foreach (var ch in text ?? "") if (char.IsLetter(ch)) letters++;
            int n = Math.Max(3, Math.Min(7, letters / 8));
            double baseHz = mood == HatabaMood.Happy ? 880 : mood == HatabaMood.Sweat || mood == HatabaMood.Think ? 520 : 700;
            double[] steps = { 1, 1.125, 1.25, 1.5, 1.6875 };      // a pentatonic scale, so random blips still sound like a tune
            var notes = new List<Note>();
            for (int i = 0; i < n; i++)
            {
                double hz = baseHz * steps[rnd.Next(steps.Length)];
                if (mood == HatabaMood.Think && i == n - 1) hz = baseHz * 1.5;   // a little "hmm?" at the end
                notes.Add(new Note(hz, 0.045 + rnd.Next(25) / 1000.0, Wave.Pulse) { Gap = 0.018 });
            }
            Play(notes, 0.55);
        }

        /// <summary>A short jingle for a mood (no speech).</summary>
        public static void Mood(HatabaMood mood)
        {
            switch (mood)
            {
                case HatabaMood.Happy: Play(Seq(Wave.Pulse, 0.06, 1047, 1319, 1568)); break;
                case HatabaMood.Wave: Play(Seq(Wave.Pulse, 0.08, 784, 1047)); break;                       // "hi!"
                case HatabaMood.Party: Play(Seq(Wave.Pulse, 0.07, 523, 659, 784, 1047).Then(new Note(1047, 0.22, Wave.Pulse) { Vibrato = 6 })); break;
                case HatabaMood.Shock: Play(new[] { new Note(300, 0.12, Wave.Triangle) { SlideTo = 1100 }, new Note(1100, 0.05, Wave.Triangle) }); break;   // "boing!"
                case HatabaMood.Alert: Play(Seq(Wave.Square, 0.07, 1760, 0, 1760)); break;
                case HatabaMood.Sweat: Play(new[] { new Note(760, 0.22, Wave.Triangle) { SlideTo = 330 } }); break;
                case HatabaMood.Think: Play(new[] { new Note(330, 0.14, Wave.Triangle) { Vibrato = 5 }, new Note(392, 0.16, Wave.Triangle) { Vibrato = 5 } }); break;   // "hmm…"
                case HatabaMood.Love: Play(Seq(Wave.Triangle, 0.11, 1319, 1047, 1568), 0.8); break;
            }
        }

        public static void Sad() { Play(Seq(Wave.Triangle, 0.13, 659, 622, 587, 523)); }

        /// <summary>For the moves you ask him for (menu or chat).</summary>
        public static void Move(string name)
        {
            switch ((name ?? "").ToLowerInvariant())
            {
                case "jump": Play(new[] { new Note(260, 0.16, Wave.Pulse) { SlideTo = 900 } }); break;
                case "spin": Play(new[] { new Note(500, 0.25, Wave.Pulse) { SlideTo = 1500, Vibrato = 14 } }); break;
                case "walk": Play(Seq(Wave.Triangle, 0.04, 330, 0, 392, 0, 330, 0, 392)); break;
                case "dance": Mood(HatabaMood.Party); break;
                case "wave": Mood(HatabaMood.Wave); break;
                case "peek": Play(Seq(Wave.Pulse, 0.05, 1568, 1319)); break;
                default: Play(Seq(Wave.Pulse, 0.05, 880)); break;
            }
        }

        /// <summary>"Achoo!" — at most once a minute, he's ill while the sensor is unplugged.</summary>
        public static void Sneeze()
        {
            if ((DateTime.Now - lastSneeze).TotalSeconds < 60) return;
            lastSneeze = DateTime.Now;
            Play(new[] { new Note(500, 0.12, Wave.Triangle) { SlideTo = 800 }, new Note(700, 0.10, Wave.Triangle) { SlideTo = 900, Gap = 0.05 }, new Note(0, 0.16, Wave.Noise) });
        }

        // ---------- the little synthesiser

        enum Wave { Pulse, Square, Triangle, Noise }
        class Note
        {
            public double Hz, Sec, SlideTo, Vibrato, Gap; public Wave W;
            public Note(double hz, double sec, Wave w) { Hz = hz; Sec = sec; W = w; }
        }
        static List<Note> Seq(Wave w, double sec, params double[] hz)
        {
            var l = new List<Note>();
            foreach (var h in hz) l.Add(new Note(h, sec, w) { Gap = 0.012 });
            return l;
        }
        static List<Note> Then(this List<Note> l, Note n) { l.Add(n); return l; }

        static void Play(IEnumerable<Note> notes, double gain = 1)
        {
            int level = Level;
            if (level >= 2) return;
            lock (gate)
            {
                // one buddy per window: when he speaks in several windows at once, only the first one makes a sound
                if ((DateTime.Now - last).TotalMilliseconds < 300) return;
                last = DateTime.Now;
            }
            try
            {
                double vol = (level == 1 ? 0.10 : 0.26) * gain;
                var wav = Render(notes, vol);
                lock (gate)
                {
                    if (player != null) { try { player.Stop(); player.Dispose(); } catch { } }
                    player = new SoundPlayer(new MemoryStream(wav));
                    player.Play();
                }
            }
            catch (Exception ex) { Log.Write("Hataba sound failed", ex); }
        }

        static byte[] Render(IEnumerable<Note> notes, double vol)
        {
            var pcm = new List<short>();
            uint noise = 0xACE1u;
            foreach (var n in notes)
            {
                int len = (int)(n.Sec * Rate), att = Math.Min(len / 4, (int)(0.004 * Rate)), rel = Math.Min(len / 3, (int)(0.02 * Rate));
                double phase = 0;
                for (int i = 0; i < len; i++)
                {
                    double t = (double)i / len;
                    double hz = n.SlideTo > 0 ? n.Hz + (n.SlideTo - n.Hz) * t : n.Hz;
                    if (n.Vibrato > 0) hz *= 1 + 0.025 * Math.Sin(2 * Math.PI * n.Vibrato * i / Rate);
                    double v;
                    if (n.W == Wave.Noise) { noise = (noise >> 1) ^ (uint)(-(int)(noise & 1u) & 0xB400u); v = (noise & 1) == 0 ? 0.7 : -0.7; v *= 1 - t; }
                    else if (hz <= 0) v = 0;
                    else
                    {
                        phase += hz / Rate; phase -= Math.Floor(phase);
                        v = n.W == Wave.Triangle ? 4 * Math.Abs(phase - 0.5) - 1
                          : n.W == Wave.Square ? (phase < 0.5 ? 0.8 : -0.8)
                          : (phase < 0.25 ? 0.8 : -0.8);   // pulse: the classic Game Boy voice
                    }
                    double env = i < att ? (double)i / att : i > len - rel ? (double)(len - i) / rel : 1;
                    pcm.Add((short)(v * env * vol * short.MaxValue));
                }
                for (int i = 0; i < (int)(n.Gap * Rate); i++) pcm.Add(0);
            }
            for (int i = 0; i < Rate / 50; i++) pcm.Add(0);   // a short tail, so the end isn't clipped

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                int bytes = pcm.Count * 2;
                w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + bytes); w.Write(new[] { 'W', 'A', 'V', 'E' });
                w.Write(new[] { 'f', 'm', 't', ' ' }); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(new[] { 'd', 'a', 't', 'a' }); w.Write(bytes);
                foreach (var s in pcm) w.Write(s);
                w.Flush();
                return ms.ToArray();
            }
        }
    }
}
