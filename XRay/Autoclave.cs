using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ElhattabXRay
{
    /// <summary>
    /// Autoclave records: reads the TXT file the autoclave (Joinchamp B23, and others that print the same record) saves on its USB flash
    /// for every cycle, checks each one, and makes the CSV and PDF reports. It only reads: nothing on the flash is ever changed.
    /// </summary>
    public static class Autoclave
    {
        public enum State { Passed, Check, Fault, CutOff }
        public enum Flag { NoVacuum, NoValues, TooCool, TooHot, TooShort, Impossible, UnderPressure, WeakVacuum, SameNumber, Fault, CutOff }

        /// <summary>A pressure and temperature written together.</summary>
        public class Reading { public double Bar, Temp; }

        /// <summary>One moment of the cycle: the start or the end of a vacuum step.</summary>
        public class Step
        {
            public bool Start; public int No; public TimeSpan? At; public Reading Value;
            public string Name { get { return "Vacuum " + No + (Start ? " start" : " end"); } }
        }

        public class Cycle
        {
            public string File = "", Printed = "";          // where it came from, and the record as the autoclave wrote it
            public int Number;
            public DateTime? Date;
            public TimeSpan? Start, HoldStart, HoldEnd, DryStart, End;
            public string Setting = "";                      // as written: "134 2.10", "B&D Test"
            public double SetTemp, SetBar;                   // 0 = a test, its record has no set values
            public string Class = "";
            public double HoldMinutes, DryMinutes;
            public readonly List<Step> Steps = new List<Step>();
            public Reading Max, Min, Ave, Dry;
            public readonly List<string> Errors = new List<string>();
            public string Result = "", Operator = "", StoppedAt = "";
            public State State;
            public readonly List<KeyValuePair<Flag, string>> Flags = new List<KeyValuePair<Flag, string>>();

            public bool IsTest { get { return SetTemp == 0; } }
            public string Program { get { return IsTest ? (Setting == "" ? "Unknown" : Setting) : SetTemp.ToString("0.#", Inv) + " °C · " + HoldMinutes.ToString("0.#", Inv) + " min"; } }
            public bool Has(Flag f) { return Flags.Any(x => x.Key == f); }
            /// <summary>The deepest pressure of each vacuum step (below 0 = vacuum).</summary>
            public List<double> Vacuums { get { return Steps.Where(s => !s.Start && s.Value != null).Select(s => s.Value.Bar).ToList(); } }
            /// <summary>The clock moved during the cycle, so its times mean something.</summary>
            public bool ClockRan { get { return Start.HasValue && new[] { HoldStart, HoldEnd, DryStart, End }.Concat(Steps.Select(s => s.At)).Any(t => t.HasValue && t != Start); } }
            public TimeSpan? Held { get { return !ClockRan || !HoldStart.HasValue || !HoldEnd.HasValue ? (TimeSpan?)null : HoldEnd.Value - HoldStart.Value + (HoldEnd < HoldStart ? TimeSpan.FromDays(1) : TimeSpan.Zero); } }
            /// <summary>What to check, in a few words ("No vacuum, too cool").</summary>
            public string Short { get { return string.Join(", ", Flags.Select((f, i) => f.Key == Flag.Fault ? (Errors.Count > 0 ? string.Join(" ", Errors) : "No error code") : i == 0 ? Names[(int)f.Key] : Names[(int)f.Key].ToLowerInvariant())); } }
            public string When { get { return Date.HasValue ? Date.Value.ToString("dd/MM/yyyy", Inv) + (Start.HasValue ? " " + new DateTime(Start.Value.Ticks).ToString("HH:mm", Inv) : "") : ""; } }
        }

        /// <summary>Something about the whole folder worth telling: how many, what, why, and which cycles to show for it.</summary>
        public class Note { public bool Serious; public string Title = "", Detail = ""; public Flag? Show; public string Program; }

        public class Book
        {
            public string Folder = "";
            public DateTime ReadAt;
            public List<Cycle> Cycles = new List<Cycle>();
            public int Files, Copies, Unreadable, Other, Missing;
            public bool ClockStopped;
            public List<Note> Notes = new List<Note>();
            public int First { get { return Cycles.Count == 0 ? 0 : Cycles[0].Number; } }
            public int Last { get { return Cycles.Count == 0 ? 0 : Cycles[Cycles.Count - 1].Number; } }
            /// <summary>The number of the newest cycle of a kind, 0 if there is none.</summary>
            public int Newest(Func<Cycle, bool> kind) { return Cycles.Where(kind).Select(c => c.Number).DefaultIfEmpty(0).Max(); }
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        /// <summary>The autoclave wrote Passed, but no vacuum was pulled.</summary>
        public static bool NoVacuumPass(Cycle c) { return c.State == State.Check && c.Has(Flag.NoVacuum); }
        public static readonly string[] StateNames = { "Passed", "Passed, check", "Fault", "Cut off" };
        public static readonly string[] Names = { "No vacuum", "No sterilizing values", "Too cool", "Too hot", "Held too short", "Impossible reading", "Started under pressure", "Weak vacuum", "Number used twice", "Fault", "Cut off" };

        const double VacuumNeeded = -0.6;      // a step that stays above this pulled no real vacuum (a good one reaches about -0.8)
        const double Band = 3;                 // degrees allowed above the set temperature (EN 13060, HTM 01-01)

        // ------------------------------------------------------------------ one record
        static readonly Regex rDate = new Regex(@"^Date:\s*Y(\d+)M(\d+)D(\d+)"), rCycle = new Regex(@"^Cycle:\s*(\d+)"), rSet = new Regex(@"^(\d+(?:\.\d+)?)\s+(\d+(?:\.\d+)?)$"),
            rTimes = new Regex(@"^-([A-Z])-\s*SP=([\d.]+)m?\s*DP=([\d.]+)"), rStep = new Regex(@"^([VP])p(\d+):\s*(\d\d:\d\d:\d\d)?"), rValue = new Regex(@"^(-?\d+\.\d+)\s+(-?\d+\.\d+)$"),
            rExit = new Regex(@"\*Cycle Exit\*\s*(\w+)");

        static double D(string s) { double v; return double.TryParse(s, NumberStyles.Float, Inv, out v) ? v : 0; }
        static TimeSpan? T(string s) { TimeSpan t; return TimeSpan.TryParseExact((s ?? "").Trim(), @"hh\:mm\:ss", Inv, out t) ? t : (TimeSpan?)null; }
        static Reading V(string s) { var m = rValue.Match((s ?? "").Trim()); return m.Success ? new Reading { Bar = D(m.Groups[1].Value), Temp = D(m.Groups[2].Value) } : null; }

        /// <summary>Reads one record; null when the text isn't one.</summary>
        public static Cycle Parse(string text)
        {
            // the file is padded with zero bytes, and one sometimes sits in the middle where a line should end
            var lines = Regex.Split(text ?? "", "[\r\n\0]+").Where(l => l.Trim() != "").Select(l => l.TrimEnd()).ToList();
            var c = new Cycle { Printed = string.Join("\r\n", lines) };
            bool numbered = false, set = false, stopped = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string l = lines[i].Trim(), next = i + 1 < lines.Count ? lines[i + 1] : ""; Match m;
                string rest = l.Substring(l.IndexOf(':') + 1).Trim();
                if ((m = rCycle.Match(l)).Success) numbered = int.TryParse(m.Groups[1].Value, out c.Number);
                else if ((m = rDate.Match(l)).Success) { DateTime d; if (DateTime.TryParseExact("20" + m.Groups[1].Value.PadLeft(2, '0') + "-" + m.Groups[2].Value + "-" + m.Groups[3].Value, "yyyy-M-d", Inv, DateTimeStyles.None, out d)) c.Date = d; }
                else if (l.StartsWith("C.N.:")) { set = true; c.Setting = rest; if ((m = rSet.Match(rest)).Success) { c.SetTemp = D(m.Groups[1].Value); c.SetBar = D(m.Groups[2].Value); } }
                else if ((m = rTimes.Match(l)).Success) { c.Class = m.Groups[1].Value; c.HoldMinutes = D(m.Groups[2].Value); c.DryMinutes = D(m.Groups[3].Value); }
                else if ((m = rStep.Match(l)).Success) c.Steps.Add(new Step { Start = m.Groups[1].Value == "V", No = int.Parse(m.Groups[2].Value, Inv), At = T(m.Groups[3].Value), Value = V(next) });
                else if (l.StartsWith("C.S.T.")) c.Start = T(rest);
                else if (l.StartsWith("H.S.T.")) c.HoldStart = T(rest);
                else if (l.StartsWith("H.E.T.")) c.HoldEnd = T(rest);
                else if (l.StartsWith("C.E.T.")) c.End = T(rest);
                else if (l.StartsWith("Max:")) c.Max = V(rest);
                else if (l.StartsWith("Min:")) c.Min = V(rest);
                else if (l.StartsWith("Ave:")) c.Ave = V(rest);
                else if (l.StartsWith("D.S.T.")) { if (!stopped) c.StoppedAt = Stage(c); stopped = true; c.DryStart = T(rest); c.Dry = V(next); }
                else if ((m = rExit.Match(l)).Success) { if (!stopped) c.StoppedAt = Stage(c); stopped = true; c.Errors.Add(m.Groups[1].Value); }
                else if (l.StartsWith("Result:")) c.Result = rest;
                else if (l.StartsWith("Operator:")) c.Operator = rest;
            }
            if (!numbered && !set) return null;
            if (!stopped) c.StoppedAt = Stage(c);
            Check(c);
            return c;
        }

        /// <summary>How far the cycle had come.</summary>
        static string Stage(Cycle c)
        {
            if (c.HoldEnd.HasValue) return "after sterilizing";
            if (c.HoldStart.HasValue) return "while sterilizing";
            if (c.Steps.Count == 0) return "right at the start";
            var s = c.Steps[c.Steps.Count - 1];
            return (s.Start ? "during vacuum " : "while building up pressure after vacuum ") + s.No;
        }

        /// <summary>What the codes mean in the manual of a similar autoclave with the same record (Joinchamp's own list isn't known).</summary>
        static readonly Dictionary<string, string> Codes = new Dictionary<string, string>
        {
            { "E0", "stopped by hand" }, { "E1", "sensor fault" }, { "E2", "pressure too high" }, { "E3", "temperature too high" }, { "E4", "couldn't hold the temperature" }, { "E5", "steam pipe blocked" },
            { "E6", "door fault" }, { "E7", "steam generator too hot" }, { "E8", "heating took too long" }, { "E9", "building up pressure took too long" }
        };
        public static string Meaning(string code) { string s; return Codes.TryGetValue(code, out s) ? code + " (in similar autoclaves: " + s + ")" : code; }

        static string Bar(double v) { return v.ToString("0.00", Inv); }
        static string Deg(double v) { return v.ToString("0.0", Inv) + " °C"; }

        static void Check(Cycle c)
        {
            Action<Flag, string> add = (f, s) => c.Flags.Add(new KeyValuePair<Flag, string>(f, s));
            bool passed = c.Result.StartsWith("Pass", StringComparison.OrdinalIgnoreCase), fault = !passed && c.Result != "";
            if (passed)
            {
                var v = c.Vacuums; int n = v.Count; var weak = c.Steps.Where(s => !s.Start && s.Value != null && s.Value.Bar > VacuumNeeded).ToList();
                if (n > 0 && weak.Count == n) add(Flag.NoVacuum, (n == 1 ? "The vacuum step pulled no real vacuum" : "None of the " + n + " vacuum steps pulled a real vacuum") + " (best " + Bar(v.Min()) + " bar, a good one reaches about -0.8). Air most likely stayed inside packs and hollow instruments.");
                else if (weak.Count > 0) add(Flag.WeakVacuum, "Vacuum " + string.Join(" and ", weak.Select(s => s.No)) + " of " + n + " was weak (" + string.Join(" and ", weak.Select(s => Bar(s.Value.Bar))) + " bar, a good one reaches about -0.8).");
                if (!c.IsTest && (c.Min == null || c.Max == null)) add(Flag.NoValues, "It says Passed, but the record has no sterilizing temperature.");
                if (!c.IsTest && c.Min != null && c.Min.Temp < c.SetTemp) add(Flag.TooCool, "It went down to " + Deg(c.Min.Temp) + " while sterilizing, below the set " + c.SetTemp.ToString("0.#", Inv) + " °C.");
                if (!c.IsTest && c.Max != null && c.Max.Temp > c.SetTemp + Band) add(Flag.TooHot, "It went up to " + Deg(c.Max.Temp) + " while sterilizing, more than " + Band + " °C above the set " + c.SetTemp.ToString("0.#", Inv) + " °C.");
                if (c.Held.HasValue && c.Held.Value.TotalMinutes < c.HoldMinutes - 0.1) add(Flag.TooShort, "It sterilized for " + c.Held.Value.TotalMinutes.ToString("0.0", Inv) + " min, the program needs " + c.HoldMinutes.ToString("0.#", Inv) + ".");
            }
            else if (fault) add(Flag.Fault, "It stopped " + c.StoppedAt + (c.Errors.Count == 0 ? ". The record has no error code." : " with " + string.Join(" and ", c.Errors.Select(Meaning)) + "."));
            else add(Flag.CutOff, "The record ends " + c.StoppedAt + ", before the result, so it can't show whether the cycle passed.");
            var odd = c.Steps.Select(s => s.Value).Concat(new[] { c.Max, c.Min, c.Dry }).FirstOrDefault(r => r != null && (r.Temp > 150 || r.Temp < 0 || r.Bar > 3 || r.Bar < -1.05));
            if (odd != null) add(Flag.Impossible, "It shows " + Deg(odd.Temp) + " at " + Bar(odd.Bar) + " bar, which can't be right: a faulty sensor or a damaged record.");
            if (c.Steps.Count > 0 && c.Steps[0].Start && c.Steps[0].Value != null && c.Steps[0].Value.Bar > 0.2) add(Flag.UnderPressure, "There was already " + Bar(c.Steps[0].Value.Bar) + " bar inside when it started.");
            SetState(c);
        }

        static void SetState(Cycle c) { c.State = c.Has(Flag.Fault) ? State.Fault : c.Has(Flag.CutOff) ? State.CutOff : c.Flags.Count > 0 ? State.Check : State.Passed; }

        // ------------------------------------------------------------------ the folder
        /// <summary>Reads every record in a folder and its sub-folders. Tells <paramref name="progress"/> how many are done and how many there are (0 = still looking for files);
        /// null when stopped. Throws when the folder can't be opened or is taken out.</summary>
        public static Book Read(string folder, Action<int, int> progress, Func<bool> stop)
        {
            var b = new Book { Folder = folder, ReadAt = DateTime.Now };
            var files = new List<string>();
            Find(new DirectoryInfo(folder), files, progress, stop, 0);
            var seen = new HashSet<string>();
            for (int i = 0; i < files.Count; i++)
            {
                if (stop()) return null;
                if (i % 25 == 0) progress(i, files.Count);
                byte[] raw;
                try { using (var fs = new FileStream(files[i], FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var ms = new MemoryStream()) { fs.CopyTo(ms); raw = ms.ToArray(); } }
                catch (Exception)
                {
                    if (!Directory.Exists(folder)) throw new IOException("The flash was taken out while it was being read.");
                    b.Unreadable++; continue;
                }
                var c = Parse(Encoding.GetEncoding(28591).GetString(raw));
                if (c == null) { b.Other++; continue; }
                c.File = files[i];
                if (c.Number == 0) { int n; if (int.TryParse(Regex.Replace(Path.GetFileNameWithoutExtension(files[i]), "^(\\d+)-[0-9a-f]{16}$", "$1"), out n)) c.Number = n; }
                if (!seen.Add(c.Printed)) { b.Copies++; continue; }           // the same record saved in two places
                b.Cycles.Add(c);
            }
            if (stop()) return null;
            b.Files = files.Count;
            b.Cycles = b.Cycles.OrderBy(c => c.Number).ThenBy(c => c.File, StringComparer.OrdinalIgnoreCase).ToList();
            LookOver(b);
            return b;
        }

        /// <summary>This PC's own log: every record ever read from the flash, as the autoclave wrote it. It is in the app's folder, so it moves and is backed up with it.</summary>
        public static string LogDir { get { return Path.Combine(Store.DataDir, "autoclave"); } }

        /// <summary>Adds the records of a folder that the log doesn't have yet, and says how many. The name holds a mark of the content, so a record is kept once
        /// and nothing kept is ever replaced, also when the autoclave starts its numbers again.</summary>
        public static int Keep(Book from, string log)
        {
            Directory.CreateDirectory(log); int added = 0;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                foreach (var c in from.Cycles)
                {
                    string to = Path.Combine(log, c.Number.ToString("00000", Inv) + "-" + BitConverter.ToString(sha.ComputeHash(Encoding.GetEncoding(28591).GetBytes(c.Printed)), 0, 8).Replace("-", "").ToLowerInvariant() + ".txt");
                    if (File.Exists(to)) continue;
                    File.Copy(c.File, to + ".part", true); File.SetAttributes(to + ".part", FileAttributes.Normal); File.Move(to + ".part", to); added++;
                }
            return added;
        }

        /// <summary>A saved cycle in short, for the clinic app: mark, number, date, program, result, temperatures, pressures, vacuums, what to check. Null when it isn't from the log.</summary>
        public static object[] LogRow(Cycle c)
        {
            var m = Regex.Match(Path.GetFileName(c.File), @"^\d+-([0-9a-f]{16})\.txt$"); if (!m.Success) return null;
            Func<Func<Reading, double>, string, string> range = (v, f) => c.Min == null || c.Max == null ? "" : v(c.Min).ToString(f, Inv) + " - " + v(c.Max).ToString(f, Inv);
            return new object[] { m.Groups[1].Value, c.Number, c.ClockRan && c.Date.HasValue ? (c.Date.Value.Date + c.Start.Value).ToString("yyyy-MM-dd HH:mm", Inv) : "", c.Program, (int)c.State,
                range(r => r.Temp, "0.0"), range(r => r.Bar, "0.00"), string.Join("  ", c.Vacuums.Select(v => v.ToString("0.00", Inv))), c.Short };
        }

        /// <summary>Copies the log's new files to a backup.</summary>
        public static void BackUp(string log, string to)
        {
            if (!Directory.Exists(log)) return;
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(log, "*.txt"))
            {
                string t = Path.Combine(to, Path.GetFileName(f)); if (File.Exists(t)) continue;
                File.Copy(f, t + ".part", true); File.Move(t + ".part", t);
            }
        }

        static void Find(DirectoryInfo dir, List<string> files, Action<int, int> progress, Func<bool> stop, int depth)
        {
            if (stop() || depth > 8 || files.Count > 50000) return;
            DirectoryInfo[] subs;
            try
            {
                files.AddRange(dir.GetFiles().Where(f => f.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase) && f.Length > 0 && f.Length <= 64 * 1024).Select(f => f.FullName));
                subs = dir.GetDirectories();
            }
            catch (Exception) when (depth > 0) { return; }                    // Windows' own folders on the drive can't be opened
            progress(files.Count, 0);
            foreach (var s in subs) if ((s.Attributes & FileAttributes.ReparsePoint) == 0) Find(s, files, progress, stop, depth + 1);
        }

        /// <summary>What can only be seen from all the records together: numbers used twice or missing, the clock, the B&amp;D tests, and where the problems sit.</summary>
        public static void LookOver(Book b)
        {
            foreach (var g in b.Cycles.GroupBy(c => c.Number).Where(g => g.Count() > 1))
                foreach (var c in g) if (!c.Has(Flag.SameNumber)) { c.Flags.Add(new KeyValuePair<Flag, string>(Flag.SameNumber, "Another record with different values has the same cycle number.")); SetState(c); }

            b.Notes.Clear();
            Func<int, string, string> n = (k, s) => k.ToString("N0", Inv) + " " + s;
            Action<Flag, bool, string, string, string> flag = (f, serious, one, many, why) =>
            {
                var nums = b.Cycles.Where(c => c.Has(f)).Select(c => c.Number).ToList();
                if (nums.Count > 0) b.Notes.Add(new Note { Serious = serious, Title = n(nums.Count, nums.Count == 1 ? one : many), Detail = (Stretch(nums) + " " + why).Trim(), Show = f });
            };
            flag(Flag.NoVacuum, true, "cycle passed without a vacuum", "cycles passed without a vacuum", "Air most likely stayed inside packs and hollow instruments. Have the vacuum pump checked, and run a B&D or Helix test.");
            Tests(b);
            flag(Flag.NoValues, true, "cycle passed without sterilizing values", "cycles passed without sterilizing values", "The record doesn't show how hot it got.");
            flag(Flag.TooCool, true, "cycle passed below its set temperature", "cycles passed below their set temperature", Worst(b, Flag.TooCool, c => c.SetTemp - c.Min.Temp, "too cool"));
            flag(Flag.TooHot, true, "cycle passed more than 3 °C too hot", "cycles passed more than 3 °C too hot", Worst(b, Flag.TooHot, c => c.Max.Temp - c.SetTemp, "too hot"));
            flag(Flag.TooShort, true, "cycle held for less than its set time", "cycles held for less than their set time", "");
            var codes = b.Cycles.Where(c => c.State == State.Fault).SelectMany(c => c.Errors.Count > 0 ? c.Errors.Distinct() : new[] { "" }).GroupBy(e => e).OrderByDescending(g => g.Count()).ToList();
            flag(Flag.Fault, true, "cycle stopped with a fault", "cycles stopped with a fault", string.Join(", ", codes.Take(4).Select(g => (g.Key == "" ? "no code" : Meaning(g.Key)) + ": " + g.Count())) + (codes.Count > 4 ? ", and others." : "."));
            flag(Flag.CutOff, false, "record is cut off before the result", "records are cut off before the result", "They can't show whether the cycle passed.");
            flag(Flag.WeakVacuum, false, "cycle passed with a weak vacuum step", "cycles passed with a weak vacuum step", "At least one vacuum step stayed weaker than " + VacuumNeeded.ToString("0.0", Inv) + " bar; a good one reaches about -0.8.");
            flag(Flag.Impossible, false, "record shows an impossible reading", "records show an impossible reading", "A faulty sensor or a damaged record.");
            flag(Flag.UnderPressure, false, "cycle started with pressure inside", "cycles started with pressure inside", "");
            flag(Flag.SameNumber, false, "record shares its cycle number", "records share their cycle number", "The values differ, so both are kept.");

            int prev = -1, longest = 0, from = 0, to = 0; b.Missing = 0;
            foreach (int k in b.Cycles.Select(c => c.Number).Distinct())
            {
                int gap = prev < 0 ? 0 : k - prev - 1;
                b.Missing += gap;
                if (gap > longest) { longest = gap; from = prev + 1; to = k - 1; }
                prev = k;
            }
            if (b.Missing > 0) b.Notes.Add(new Note { Title = n(b.Missing, b.Missing == 1 ? "cycle number has no record here" : "cycle numbers have no record here"), Detail = longest > 1 ? "The longest gap is " + from + " to " + to + "." : "" });

            var timed = b.Cycles.Where(c => c.Start.HasValue && c.End.HasValue).ToList();
            b.ClockStopped = timed.Count > 1 && !timed.Any(c => c.ClockRan);
            if (b.ClockStopped)
            {
                var same = timed.Select(c => c.When).Distinct().ToList();
                b.Notes.Add(new Note { Title = "The autoclave's clock is stopped", Detail = (same.Count == 1 ? "Every record says " + same[0] + ". " : "") + "The records can't show when a cycle ran or how long it stayed hot. Set the date and time on the autoclave." });
            }
            else if (timed.Count(c => !c.ClockRan) > 0) b.Notes.Add(new Note { Title = n(timed.Count(c => !c.ClockRan), "records have a stopped clock"), Detail = "They can't show how long the cycle stayed hot." });
            if (b.Unreadable > 0) b.Notes.Add(new Note { Title = n(b.Unreadable, b.Unreadable == 1 ? "file couldn't be read" : "files couldn't be read"), Detail = "The flash may be damaged. Copy the folder somewhere safe." });
        }

        static string Worst(Book b, Flag f, Func<Cycle, double> by, string what)
        {
            var c = b.Cycles.Where(x => x.Has(f)).OrderByDescending(by).FirstOrDefault();
            return c == null ? "" : "The worst was cycle " + c.Number + ", " + Deg(by(c)) + " " + what + " while sterilizing.";
        }

        static void Tests(Book b)
        {
            var tests = b.Cycles.Where(c => c.IsTest && Regex.IsMatch(c.Setting, "B&D|Bowie|Helix", RegexOptions.IgnoreCase)).ToList();
            if (tests.Count == 0) { if (b.Cycles.Count > 0) b.Notes.Add(new Note { Serious = true, Title = "No B&D or Helix test in these records", Detail = "UK guidance asks for one every day a vacuum autoclave is used." }); return; }
            var t = tests[tests.Count - 1]; int since = b.Cycles.Count(c => c.Number > t.Number), bad = tests.AsEnumerable().Reverse().TakeWhile(c => c.State == State.Fault || c.State == State.CutOff).Count();
            if (bad == 0 && since <= 15) return;
            b.Notes.Add(new Note
            {
                Serious = true, Program = t.Program,
                Title = bad > 1 ? "The last " + bad + " " + t.Setting + "s failed" : bad == 1 ? "The last " + t.Setting + " failed" : "No " + t.Setting + " for " + since.ToString("N0", Inv) + " cycles",
                Detail = "The last one was cycle " + t.Number + (bad > 0 ? "" : ", it passed") + (since > 0 ? ", with " + since.ToString("N0", Inv) + (since == 1 ? " cycle" : " cycles") + " after it" : "") + ". UK guidance asks for one every day a vacuum autoclave is used."
            });
        }

        /// <summary>"40 of them between cycles 1200 and 1250." when most of them sit close together, else nothing.</summary>
        public static string Stretch(List<int> nums)
        {
            if (nums.Count < 8) return nums.Count == 1 ? "Cycle " + nums[0] + "." : "Cycles " + string.Join(", ", nums.Distinct()) + ".";
            int best = 0, bestFrom = 0, start = 0;
            for (int i = 1; i <= nums.Count; i++)
                if (i == nums.Count || nums[i] - nums[i - 1] > 30) { if (i - start > best) { best = i - start; bestFrom = start; } start = i; }
            if (best * 2 < nums.Count) return "";
            return (best == nums.Count ? "All" : best.ToString("N0", Inv)) + " of them between cycles " + nums[bestFrom] + " and " + nums[bestFrom + best - 1] + ".";
        }

        // ------------------------------------------------------------------ search
        /// <summary>The cycles that fit the search words and the choices made. Words: a cycle number, a range (1200-1250), a temperature, an error code, or any words of the row ("class S").</summary>
        public static List<Cycle> Search(Book b, string words, State? state, string program, Flag? flag)
        {
            string all = (words ?? "").Trim();
            var list = b.Cycles.Where(c => (!state.HasValue || c.State == state) && (program == null || c.Program == program) && (!flag.HasValue || c.Has(flag.Value))).ToList();
            var ws = all.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (ws.Length > 1) { var phrase = list.Where(c => Says(c, all)).ToList(); if (phrase.Count > 0) return phrase; }
            return list.Where(c => ws.All(w => Fits(c, w))).ToList();
        }

        static readonly Regex rRange = new Regex(@"^(\d+)[-–](\d+)$");
        static bool Fits(Cycle c, string w)
        {
            var m = rRange.Match(w); int lo, hi;
            if (m.Success && int.TryParse(m.Groups[1].Value, out lo) && int.TryParse(m.Groups[2].Value, out hi)) return c.Number >= Math.Min(lo, hi) && c.Number <= Math.Max(lo, hi);
            if (w.All(char.IsDigit)) return c.Number.ToString(Inv).Contains(w) || (!c.IsTest && c.SetTemp.ToString("0", Inv) == w);
            return Says(c, w);
        }
        static bool Says(Cycle c, string w)
        {
            return (c.Program + " class " + c.Class + " " + StateNames[(int)c.State] + " " + c.Short + " " + c.Operator + " " + c.When).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ------------------------------------------------------------------ CSV
        /// <summary>The list for Excel: this PC's own separator and decimal point, so it opens in columns.</summary>
        public static string Csv(IEnumerable<Cycle> list)
        {
            var cu = CultureInfo.CurrentCulture; string sep = cu.TextInfo.ListSeparator;
            var sb = new StringBuilder();
            Action<IEnumerable<object>> row = cells => sb.Append(string.Join(sep, cells.Select(o =>
            {
                if (o is double) return ((double)o).ToString("0.##", cu);
                string s = Convert.ToString(o, cu) ?? "";
                if (s.Length > 0 && !(o is int) && "=+-@".IndexOf(s[0]) >= 0) s = "'" + s;       // Excel would run it as a formula
                return s.IndexOfAny(new[] { '"', '\r', '\n' }) >= 0 || s.Contains(sep) ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            }))).Append("\r\n");
            int steps = Math.Max(1, list.Select(c => c.Vacuums.Count).DefaultIfEmpty(0).Max());
            row(new object[] { "Cycle", "Status", "What to check", "Result in the record", "Error", "Program", "Set temperature C", "Set pressure bar", "Class", "Sterilizing min", "Drying min",
                "Highest C", "Lowest C", "Average C", "Highest bar", "Lowest bar", "Average bar" }.Concat(Enumerable.Range(1, steps).Select(i => (object)("Vacuum " + i + " bar")))
                .Concat(new object[] { "Drying C", "Drying bar", "Date in the record", "Start in the record", "Operator", "File" }));
            foreach (var c in list)
            {
                var v = c.Vacuums; Func<Reading, bool, object> r = (x, temp) => x == null ? (object)"" : temp ? x.Temp : x.Bar;
                row(new object[] { c.Number, StateNames[(int)c.State], c.Short, c.Result, string.Join(" ", c.Errors), c.IsTest ? c.Setting : "Sterilizing", c.IsTest ? (object)"" : c.SetTemp, c.IsTest ? (object)"" : c.SetBar, c.Class, c.HoldMinutes, c.DryMinutes,
                    r(c.Max, true), r(c.Min, true), r(c.Ave, true), r(c.Max, false), r(c.Min, false), r(c.Ave, false) }.Concat(Enumerable.Range(0, steps).Select(i => i < v.Count ? (object)v[i] : ""))
                    .Concat(new object[] { r(c.Dry, true), r(c.Dry, false), c.Date.HasValue ? c.Date.Value.ToString("yyyy-MM-dd", Inv) : "", c.Start.HasValue ? c.Start.Value.ToString(@"hh\:mm\:ss", Inv) : "", c.Operator, Path.GetFileName(c.File) }));
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ PDF
        /// <summary>One cycle's values, name and value, for the page and the PDF.</summary>
        public static List<KeyValuePair<string, string>> Values(Cycle c)
        {
            var l = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (k, v) => { if (!string.IsNullOrEmpty(v)) l.Add(new KeyValuePair<string, string>(k, v)); };
            Func<Reading, string> r = x => x == null ? "" : Deg(x.Temp) + ", " + Bar(x.Bar) + " bar";
            add("Program", c.Program + (c.Class == "" ? "" : ", class " + c.Class) + (c.DryMinutes > 0 ? ", drying " + c.DryMinutes.ToString("0.#", Inv) + " min" : ""));
            if (!c.IsTest) add("Set to", c.SetTemp.ToString("0.#", Inv) + " °C, " + Bar(c.SetBar) + " bar");
            foreach (var s in c.Steps) add(s.Name, r(s.Value));
            add("Sterilizing, highest", r(c.Max)); add("Sterilizing, lowest", r(c.Min)); add("Sterilizing, average", r(c.Ave));
            if (c.Held.HasValue) add("Sterilizing time", c.Held.Value.TotalMinutes.ToString("0.0", Inv) + " min");
            add("Drying start", r(c.Dry));
            add("Date in the record", c.When + (c.When != "" && c.End.HasValue && !c.ClockRan ? " (clock stopped)" : ""));
            add("Operator", c.Operator); add("File", Path.GetFileName(c.File));
            return l;
        }

        public static readonly int[] StateColors = { 0x2E7D4F, 0xF0961E, 0xE24848, 0x8C969C };
        const int Ink = 0x1F2D25, Dim = 0x526157, Rule = 0xD7DED5;

        /// <summary>The report of these cycles: totals, programs, what to check, then every cycle. <paramref name="only"/> says what the list was narrowed to ("" = all of them).</summary>
        public static byte[] Pdf(Book b, List<Cycle> list, string only, byte[] head, int headW, int headH)
        {
            var d = new TextPdf("Elhattab X-Ray  ·  autoclave records, made " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", Inv));
            const float L = TextPdf.Side, R = TextPdf.W - TextPdf.Side; float y = Head(d, head, headW, headH);
            d.Text(L, y += 18, "Autoclave report", 18, true, Ink);
            d.Text(L, y += 16, list.Count.ToString("N0", Inv) + (list.Count == 1 ? " cycle" : " cycles") + (list.Count == 0 ? "" : ", " + list.Min(c => c.Number) + " to " + list.Max(c => c.Number)) + (only == "" ? "" : ". Only " + only + ", out of " + b.Cycles.Count.ToString("N0", Inv)) + ".", 10, false, Dim);
            y += 14;
            float bw = (R - L - 3 * 10) / 4;
            for (int i = 0; i < 4; i++)
            {
                float x = L + i * (bw + 10);
                d.Box(x, y, 3, 36, StateColors[i]);
                d.Text(x + 10, y + 11, StateNames[i], 9, false, Dim);
                d.Text(x + 10, y + 32, list.Count(c => (int)c.State == i).ToString("N0", Inv), 18, true, Ink);
            }
            y += 36;

            var progs = list.GroupBy(c => c.Program).OrderByDescending(g => g.Count()).ToList();
            if (progs.Count > 1)
            {
                d.Text(L, y += 26, "By program", 12, true, Ink);
                float[] px = { L, L + 150, L + 210, L + 270, L + 350, L + 410 };
                y += 16; d.Text(px[0], y, "Program", 8, true, Dim); d.Text(px[1], y, "Cycles", 8, true, Dim); for (int i = 0; i < 4; i++) d.Text(px[2 + i], y, StateNames[i], 8, true, Dim);
                foreach (var g in progs)
                {
                    d.Line(L, y + 4, R, y + 4, Rule); y += 14;
                    d.Text(px[0], y, g.Key, 9, false, Ink); d.Text(px[1], y, g.Count().ToString("N0", Inv), 9, false, Ink);
                    for (int i = 0; i < 4; i++) d.Text(px[2 + i], y, g.Count(c => (int)c.State == i).ToString("N0", Inv), 9, false, Ink);
                }
            }
            if (only == "" && b.Notes.Count > 0)
            {
                d.Text(L, y += 28, "What to check", 12, true, Ink); y += 4;
                foreach (var n in b.Notes)
                {
                    var lines = TextPdf.Wrap(n.Detail, 9, R - L - 12);
                    if (y + 16 + lines.Count * 12 > TextPdf.H - 60) { d.Page(); y = 40; }
                    d.Box(L, y + 7, 5, 5, n.Serious ? StateColors[2] : StateColors[3]);
                    d.Text(L + 12, y += 13, n.Title, 9.5f, true, Ink);
                    foreach (var t in lines) d.Text(L + 12, y += 12, t, 9, false, Dim);
                    y += 4;
                }
            }

            bool when = !b.ClockStopped && list.Any(c => c.ClockRan);
            var cols = new List<KeyValuePair<string, float>> { new KeyValuePair<string, float>("Cycle", 32), new KeyValuePair<string, float>("Program", 78), new KeyValuePair<string, float>("Class", 26),
                new KeyValuePair<string, float>("Vacuums, bar", 74), new KeyValuePair<string, float>("Sterilizing °C", 62), new KeyValuePair<string, float>("bar", 50), new KeyValuePair<string, float>("Result", 66), new KeyValuePair<string, float>("What to check", 0) };
            if (when) cols.Insert(1, new KeyValuePair<string, float>("Date", 72));
            Action titles = () => { float x = L; y += 12; foreach (var c in cols) { d.Text(x, y, c.Key, 8, true, Dim); x += c.Value; } y += 4; d.Line(L, y, R, y, Dim); };
            if (y + 90 > TextPdf.H - 50) { d.Page(); y = 28; }
            d.Text(L, y += 28, "Cycles", 12, true, Ink); y += 4; titles();
            foreach (var c in list)
            {
                if (y + 12.5f > TextPdf.H - 46) { d.Page(); y = 28; titles(); }
                y += 12.5f; float x = L; int k = 0;
                var cells = new List<string> { c.Number.ToString(Inv), c.Program, c.Class, string.Join("  ", c.Vacuums.Select(Bar)), c.Min == null || c.Max == null ? "" : c.Min.Temp.ToString("0.0", Inv) + " – " + c.Max.Temp.ToString("0.0", Inv),
                    c.Min == null || c.Max == null ? "" : Bar(c.Min.Bar) + " – " + Bar(c.Max.Bar), StateNames[(int)c.State], c.Short };
                if (when) cells.Insert(1, c.When);
                foreach (var t in cells)
                {
                    float w = k == cells.Count - 1 ? R - x : cols[k].Value; bool mark = k == cells.Count - 2;
                    if (mark) d.Box(x, y - 6, 5, 5, StateColors[(int)c.State]);
                    d.Text(x + (mark ? 8 : 0), y - 1, TextPdf.Fit(t, 8, w - (mark ? 10 : 4)), 8, false, Ink);
                    x += w; k++;
                }
                d.Line(L, y + 2.5f, R, y + 2.5f, Rule);
            }
            return d.Bytes();
        }

        /// <summary>One cycle on one page: what to check, its values, the charts (a picture) and the record as the autoclave wrote it.</summary>
        public static byte[] PdfOne(Cycle c, byte[] head, int headW, int headH, byte[] chart, int chartW, int chartH)
        {
            var d = new TextPdf("Elhattab X-Ray  ·  autoclave record, made " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", Inv));
            const float L = TextPdf.Side, R = TextPdf.W - TextPdf.Side, Mid = 360; float y = Head(d, head, headW, headH);
            d.Text(L, y += 18, "Autoclave cycle " + c.Number, 18, true, Ink);
            d.Box(L, y + 9, 8, 8, StateColors[(int)c.State]); d.Text(L + 14, y += 17, StateNames[(int)c.State], 11, true, Ink);
            foreach (var f in c.Flags) foreach (var t in TextPdf.Wrap(f.Value, 9.5f, R - L)) d.Text(L, y += 13, t, 9.5f, false, Ink);
            float top = y += 14;
            foreach (var v in Values(c))
            {
                d.Text(L, y += 14, v.Key, 9, false, Dim); d.Text(L + 110, y, TextPdf.Fit(v.Value, 9, Mid - L - 116), 9, false, Ink);
                d.Line(L, y + 4, Mid - 14, y + 4, Rule);
            }
            float yr = top; d.Text(Mid, yr += 14, "The record as written", 9, true, Dim); yr += 4;
            foreach (var t in c.Printed.Split(new[] { "\r\n" }, StringSplitOptions.None).Take(56)) d.Text(Mid, yr += 10, t, 8, false, Ink, true);
            if (chart != null) { float w = Mid - L - 14, h = w * chartH / chartW; d.Picture(chart, chartW, chartH, L, y + 16, w, h); }
            return d.Bytes();
        }

        static float Head(TextPdf d, byte[] head, int w, int h)
        {
            d.Page();
            if (head == null) return 40;
            float hh = (TextPdf.W - 2 * TextPdf.Side) * h / w;
            d.Picture(head, w, h, TextPdf.Side, 36, TextPdf.W - 2 * TextPdf.Side, hh);
            return 36 + hh + 8;
        }

        // ------------------------------------------------------------------ build check, with made-up records
        /// <summary>A made-up record, written the way the autoclave writes it.</summary>
        static string Made(int no, string set, string times, double[] vacuums, double lo, double hi, string result, string error = null, string holdFrom = "10:12:00", string holdTo = "10:30:30", string op = "", string start = "10:00:00")
        {
            var sb = new StringBuilder("Sterilization   \r\n         Records\r\n================\r\nDate:Y26M03D14\r\nCycle: " + no.ToString("00000") + "\r\nC.N.: " + set + "\r\n" + times + "\0----------------\r\nC.S.T.: " + start + "\r\n");
            for (int i = 0; i < vacuums.Length; i++)
                sb.Append("  Vp" + (i + 1) + ":  " + start + "\r\n      " + (i == 0 ? "0.00 045.0" : "0.30 108.0") + "\r\n  Pp" + (i + 1) + ":  " + start + "\r\n     " + vacuums[i].ToString("0.00", Inv) + " 060.0\r\n");
            if (error != null) sb.Append("Time :  " + holdFrom + "\r\n*Cycle Exit*" + error + "**\r\n");
            else sb.Append("H.S.T.: " + holdFrom + "\r\n Max: 2.10 " + hi.ToString("000.0", Inv) + "\r\n Min: 2.04 " + lo.ToString("000.0", Inv) + "\r\n Ave: 2.07 " + ((lo + hi) / 2).ToString("000.0", Inv) + "\r\nH.E.T.: " + holdTo + "\r\n");
            return sb + "D.S.T.: " + holdTo + "\r\n      0.30 112.0\r\nC.E.T.: " + holdTo + "\r\n----------------\r\nResult: " + result + "\r\nOperator:" + op + "\r\n \r\n================\r\n    Thanks" + new string('\0', 200);
        }

        public static int SelfTest(string folder, Func<Cycle, byte[]> onePdf)
        {
            var log = new List<string>(); int fails = 0;
            Action<bool, string> ok = (c, what) => { log.Add((c ? "ok   " : "FAIL ") + what); if (!c) fails++; };
            try
            {
                string root = Path.Combine(folder, "flash"); if (Directory.Exists(root)) Directory.Delete(root, true);
                string a = Path.Combine(root, "2026", "03", "14"), b2 = Path.Combine(root, "copy"); Directory.CreateDirectory(a); Directory.CreateDirectory(b2);
                Action<string, string, string> put = (dir, name, text) => File.WriteAllText(Path.Combine(dir, name), text, Encoding.ASCII);
                const string B18 = "-B-SP=18mDP=5m"; var good = new[] { -0.81, -0.80, -0.81 };
                string plain = Made(101, "134 2.10", B18, good, 134.5, 134.8, "Passed");
                put(a, "00101.TXT", plain); put(b2, "00101.txt", plain);
                put(a, "00102.TXT", Made(102, "134 2.10", B18, new[] { 0.0, -0.02, -0.05 }, 134.5, 134.8, "Passed"));
                put(a, "00103.TXT", Made(103, "121 1.10", "-B-SP=20mDP=5m", new[] { 0.0, -0.81, -0.81 }, 121.0, 121.6, "Passed", null, "10:12:00", "10:32:30"));
                put(a, "00104.TXT", Made(104, "134 2.10", B18, good, 133.2, 134.8, "Passed"));
                put(a, "00105.TXT", Made(105, "134 2.10", B18, good, 134.5, 137.4, "Passed"));
                put(a, "00106.TXT", Made(106, "134 2.10", B18, good, 134.5, 134.8, "Passed", null, "10:12:00", "10:24:00"));
                put(a, "00107.TXT", Made(107, "134 2.10", B18, good, 134.5, 134.8, "Passed", null, "23:50:00", "00:08:30", "=1+1", "23:38:00"));
                put(a, "00108.TXT", Made(108, "134 2.10", B18, good, 0, 0, "Fault", "E9"));
                put(a, "00109.TXT", Made(109, "134 2.10", B18, good, 134.5, 134.8, "Passed").Substring(0, 340));
                put(a, "00112.TXT", Made(112, "B&D Test", "-B-SP=3.5m DP=1", new[] { -0.8 }, 0, 0, "Fault", "E9"));
                put(a, "00113.TXT", Made(113, "134 2.10", B18, new[] { -0.81, -0.81, -0.81 }, 134.5, 134.8, "Passed").Replace("0.30 108.0", "0.30 218.2"));
                put(b2, "00104.txt", Made(104, "134 2.10", B18, good, 134.4, 134.8, "Passed"));
                put(root, "notes.txt", "Bring the flash back on Sunday."); put(root, "empty.txt", "");
                Func<string> state = () => string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).Select(f => f + File.GetLastWriteTimeUtc(f).Ticks + Convert.ToBase64String(File.ReadAllBytes(f))));
                string before = state();
                var b = Read(root, (i, n) => { }, () => false);
                Func<int, Cycle> c1 = no => b.Cycles.First(c => c.Number == no); Func<int, Flag, bool> only = (no, f) => c1(no).Flags.Count == 1 && c1(no).Has(f);

                ok(b.Cycles.Count == 12 && b.Copies == 1 && b.Other == 1, "every record read once, a copy and a note that is no record left out");
                var g1 = c1(101);
                ok(g1.State == State.Passed && g1.Flags.Count == 0, "a good cycle: passed, nothing to check");
                ok(g1.Program == "134 °C · 18 min" && g1.Class == "B" && g1.DryMinutes == 5 && g1.SetBar == 2.1 && g1.Date == new DateTime(2026, 3, 14) && g1.Steps.Count == 6 && g1.Vacuums.SequenceEqual(good), "its program, class, date and vacuum steps");
                ok(g1.Min.Temp == 134.5 && g1.Max.Temp == 134.8 && g1.Max.Bar == 2.1 && g1.Dry.Temp == 112 && g1.Held == new TimeSpan(0, 18, 30), "its temperatures, pressures and sterilizing time");
                ok(only(102, Flag.NoVacuum) && c1(102).State == State.Check, "\"Passed\" without a vacuum is flagged");
                ok(b.Newest(c => c.State == State.Fault) == 112 && b.Newest(NoVacuumPass) == 102 && b.Newest(c => c.Number > 999) == 0, "the newest failed cycle and the newest one without a vacuum, for the assistants' alert");
                ok(only(103, Flag.WeakVacuum), "one weak vacuum step is flagged");
                ok(only(105, Flag.TooHot), "too hot is flagged");
                ok(only(106, Flag.TooShort), "held too short is flagged");
                ok(c1(107).State == State.Passed && c1(107).Held == new TimeSpan(0, 18, 30), "a cycle over midnight is timed right");
                ok(c1(108).State == State.Fault && c1(108).Errors.SequenceEqual(new[] { "E9" }) && c1(108).StoppedAt == "while building up pressure after vacuum 3", "a fault, its code and where it stopped");
                ok(c1(109).State == State.CutOff, "a record cut off before its result is not called passed");
                ok(c1(112).IsTest && c1(112).Program == "B&D Test" && b.Notes.Any(n => n.Program == "B&D Test" && n.Serious), "a failed B&D test is told");
                ok(c1(113).Has(Flag.Impossible), "an impossible reading is flagged");
                var two = b.Cycles.Where(c => c.Number == 104).ToList();
                ok(two.Count == 2 && two.All(c => c.Has(Flag.SameNumber)) && two.Count(c => c.Has(Flag.TooCool)) == 1, "one number with two different records: both kept and told, the cool one flagged");
                ok(b.Missing == 2 && !b.ClockStopped, "missing numbers counted, a running clock seen");

                var still = new Book { Cycles = new[] { 7, 8 }.Select(no => Parse(Made(no, "134 2.10", B18, good, 134.5, 134.8, "Passed", null, "08:27:00", "08:27:00", "", "08:27:00"))).ToList() }; LookOver(still);
                ok(still.ClockStopped && still.Cycles.All(c => c.State == State.Passed && c.Held == null), "a stopped clock is told, and nobody is blamed for the time");
                ok(Parse("Shopping list: 134 gloves") == null && Parse("") == null && Parse(new string('\0', 1024)) == null, "other text is not a record");

                Func<string, int> find = w => Search(b, w, null, null, null).Count;
                ok(find("105-107") == 3 && find("107-105") == 3 && find("112") == 1 && find("e9") == 2 && find("fault 134") == 1 && find("121") == 1 && find("b&d test") == 1 && find("class b") == 12 && find("zzz") == 0, "search by number, range, code, temperature and words");
                ok(Search(b, "", State.Fault, null, null).Count == 2 && Search(b, "", null, "121 °C · 20 min", null).Count == 1 && Search(b, "", null, null, Flag.TooShort).Count == 1, "filters by result, program and what to check");

                var csv = Csv(b.Cycles).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries); string sep = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
                ok(csv.Length == 13 && csv.All(l => l.Split(new[] { sep }, StringSplitOptions.None).Length >= csv[0].Split(new[] { sep }, StringSplitOptions.None).Length) && csv.Any(l => l.Contains("'=1+1")), "the CSV has a row for each cycle, and Excel can't run a cell");
                File.WriteAllBytes(Path.Combine(folder, "report.pdf"), Pdf(b, b.Cycles, "", null, 0, 0));
                ok(PdfOk(Pdf(b, b.Cycles, "", null, 0, 0)) && PdfOk(Pdf(b, new List<Cycle>(), "Fault", null, 0, 0)), "the PDF report is a sound file, also with nothing in it");
                var many = Enumerable.Range(0, 50).SelectMany(i => b.Cycles).ToList();
                ok(PdfOk(Pdf(b, many, "", null, 0, 0)), "a long report too");
                if (onePdf != null) foreach (int no in new[] { 101, 108, 109 }) { var one = onePdf(c1(no)); File.WriteAllBytes(Path.Combine(folder, "cycle" + no + ".pdf"), one); ok(PdfOk(one), "the PDF of cycle " + no + " is a sound file"); }

                ok(state() == before, "nothing on the flash was changed");
                ok(Read(root, (i, n) => { }, () => true) == null, "Stop stops it");
                bool threw = false; try { Read(Path.Combine(folder, "not here"), (i, n) => { }, () => false); } catch (Exception) { threw = true; }
                ok(threw, "a flash that isn't there is told, not read as empty");

                // the log on this PC
                string logDir = Path.Combine(folder, "log"), bak = Path.Combine(folder, "backup"); foreach (var x in new[] { logDir, bak }) if (Directory.Exists(x)) Directory.Delete(x, true);
                Func<Book> kept = () => Read(logDir, (i, n) => { }, () => false); Func<Book, string> all = x => string.Join("|", x.Cycles.Select(c => c.Number + ":" + c.State + ":" + c.Short + ":" + c.Printed).OrderBy(t => t, StringComparer.Ordinal));
                ok(Keep(b, logDir) == 12 && all(kept()) == all(b), "every record is saved, and reads back the same");
                var lr = LogRow(kept().Cycles.First(c => c.Number == 102)); ok(LogRow(c1(102)) == null && lr.Length == 9 && ((string)lr[0]).Length == 16 && (int)lr[1] == 102 && (string)lr[2] == "2026-03-14 10:00" && (int)lr[4] == 1 && (string)lr[5] == "134.5 - 134.8" && (string)lr[7] == "0.00  -0.02  -0.05" && (string)lr[8] == "No vacuum", "a saved cycle in short, for the clinic app: " + string.Join(";", lr));
                ok(Keep(b, logDir) == 0 && kept().Cycles.Count == 12, "reading the same flash again adds nothing");
                foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) File.Delete(f);
                put(a, "00101.TXT", Made(101, "121 1.10", "-B-SP=20mDP=5m", good, 121.2, 121.6, "Passed", null, "10:12:00", "10:32:30")); put(a, "00114.TXT", Made(114, "134 2.10", B18, good, 134.5, 134.8, "Passed")); put(a, "00115.TXT", plain.Substring(0, 60));
                var b3 = Read(root, (i, n) => { }, () => false); int more = Keep(b3, logDir); var k = kept();
                ok(more == b3.Cycles.Count && more >= 2 && k.Cycles.Count == 12 + more && k.Cycles.Count(c => c.Number == 101) >= 2 && b.Cycles.All(c => k.Cycles.Any(z => z.Printed == c.Printed)), "an emptied flash loses nothing, and a number used again replaces nothing");
                BackUp(logDir, bak); BackUp(logDir, bak); ok(all(Read(bak, (i, n) => { }, () => false)) == all(k), "the backup holds the whole log and can be read back");
            }
            catch (Exception ex) { ok(false, ex.ToString()); }
            File.WriteAllLines(Path.Combine(folder, "report.txt"), log);
            return fails;
        }

        /// <summary>Every object of the PDF is where its table says.</summary>
        static bool PdfOk(byte[] pdf)
        {
            string t = Encoding.GetEncoding(28591).GetString(pdf); var x = Regex.Match(t, @"startxref\n(\d+)\n%%EOF\n$"); if (!t.StartsWith("%PDF-1.4") || !x.Success) return false;
            var at = Regex.Matches(t.Substring(int.Parse(x.Groups[1].Value)), @"(\d{10}) 00000 n ").Cast<Match>().Select(m => int.Parse(m.Groups[1].Value)).ToList();
            return at.Count > 6 && at.Select((o, i) => string.CompareOrdinal(t, o, (i + 1) + " 0 obj\n", 0, ((i + 1) + " 0 obj\n").Length) == 0).All(z => z);
        }
    }

    /// <summary>A PDF with real text, boxes, lines and pictures, so it can be searched and stays small with thousands of rows. A4 upright, in points from the top left.</summary>
    class TextPdf
    {
        public const float W = 595, H = 842, Side = 40;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Encoding Win = Encoding.GetEncoding(1252);
        // the widths of Helvetica's letters from space to ~, in thousandths of the size
        static readonly int[] Regular = { 278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556, 1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556, 333,
            556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584 };
        readonly string foot;
        readonly List<StringBuilder> pages = new List<StringBuilder>();
        readonly List<Tuple<byte[], int, int>> pics = new List<Tuple<byte[], int, int>>();
        public TextPdf(string footer) { foot = footer; }

        static string N(float v) { return v.ToString("0.##", Inv); }
        static string Rgb(int c, string op) { return N((c >> 16 & 255) / 255f) + " " + N((c >> 8 & 255) / 255f) + " " + N((c & 255) / 255f) + " " + op + " "; }
        StringBuilder P { get { return pages[pages.Count - 1]; } }
        public void Page() { pages.Add(new StringBuilder()); }
        public void Box(float x, float y, float w, float h, int color) { P.Append(Rgb(color, "rg") + N(x) + " " + N(H - y - h) + " " + N(w) + " " + N(h) + " re f\n"); }
        public void Line(float x, float y, float x2, float y2, int color) { P.Append("0.5 w " + Rgb(color, "RG") + N(x) + " " + N(H - y) + " m " + N(x2) + " " + N(H - y2) + " l S\n"); }
        public void Picture(byte[] jpg, int pw, int ph, float x, float y, float w, float h)
        {
            pics.Add(Tuple.Create(jpg, pw, ph));
            P.Append("q " + N(w) + " 0 0 " + N(h) + " " + N(x) + " " + N(H - y - h) + " cm /Im" + (pics.Count - 1) + " Do Q\n");
        }
        /// <summary>Text on the line y (its foot).</summary>
        public void Text(float x, float y, string s, float size, bool bold, int color, bool mono = false) { Text(P, x, y, s, size, bold, color, mono); }
        static void Text(StringBuilder to, float x, float y, string s, float size, bool bold, int color, bool mono)
        {
            var sb = new StringBuilder();
            foreach (byte b in Win.GetBytes(s ?? ""))
                if (b == '(' || b == ')' || b == '\\') sb.Append('\\').Append((char)b);
                else if (b < 32 || b > 126) sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
                else sb.Append((char)b);
            to.Append("BT /F" + (mono ? 3 : bold ? 2 : 1) + " " + N(size) + " Tf " + Rgb(color, "rg") + N(x) + " " + N(H - y) + " Td (" + sb + ") Tj ET\n");
        }

        public static float Width(string s, float size) { return s.Sum(ch => ch >= ' ' && ch <= '~' ? Regular[ch - ' '] : ch == '·' ? 278 : ch == '°' ? 400 : ch == '…' ? 1000 : 556) * size / 1000; }
        /// <summary>The text, cut with … when it is wider than w.</summary>
        public static string Fit(string s, float size, float w)
        {
            if (Width(s, size) <= w) return s;
            while (s.Length > 0 && Width(s + "…", size) > w) s = s.Substring(0, s.Length - 1);
            return s.TrimEnd(' ', ',') + "…";
        }
        public static List<string> Wrap(string s, float size, float w)
        {
            var l = new List<string>(); string line = "";
            foreach (var word in (s ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (line != "" && Width(line + " " + word, size) > w) { l.Add(line); line = word; }
                else line += (line == "" ? "" : " ") + word;
            if (line != "") l.Add(line);
            return l;
        }

        public byte[] Bytes()
        {
            for (int i = 0; i < pages.Count; i++)
            {
                string no = "Page " + (i + 1) + " of " + pages.Count;
                Text(pages[i], Side, H - 24, foot, 8, false, 0x7A857E, false); Text(pages[i], W - Side - Width(no, 8), H - 24, no, 8, false, 0x7A857E, false);
            }
            using (var ms = new MemoryStream())
            {
                var at = new List<long>();
                Action<string> w = t => { var b = Encoding.ASCII.GetBytes(t); ms.Write(b, 0, b.Length); };
                Action<string> obj = t => { at.Add(ms.Position); w(at.Count + " 0 obj\n" + t + "\nendobj\n"); };
                int pic0 = 6, page0 = pic0 + pics.Count;               // 1 catalog, 2 pages, 3-5 fonts, pictures, then a page and its text for each page
                w("%PDF-1.4\n"); ms.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);
                obj("<< /Type /Catalog /Pages 2 0 R >>");
                obj("<< /Type /Pages /Count " + pages.Count + " /Kids [" + string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => (page0 + i * 2) + " 0 R")) + "] >>");
                foreach (var f in new[] { "Helvetica", "Helvetica-Bold", "Courier" }) obj("<< /Type /Font /Subtype /Type1 /BaseFont /" + f + " /Encoding /WinAnsiEncoding >>");
                foreach (var p in pics)
                {
                    at.Add(ms.Position);
                    w(at.Count + " 0 obj\n<< /Type /XObject /Subtype /Image /Width " + p.Item2 + " /Height " + p.Item3 + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + p.Item1.Length + " >>\nstream\n");
                    ms.Write(p.Item1, 0, p.Item1.Length); w("\nendstream\nendobj\n");
                }
                string res = "<< /Font << /F1 3 0 R /F2 4 0 R /F3 5 0 R >>" + (pics.Count == 0 ? "" : " /XObject << " + string.Join(" ", pics.Select((p, i) => "/Im" + i + " " + (pic0 + i) + " 0 R")) + " >>") + " >>";
                for (int i = 0; i < pages.Count; i++)
                {
                    obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + N(W) + " " + N(H) + "] /Resources " + res + " /Contents " + (page0 + i * 2 + 1) + " 0 R >>");
                    obj("<< /Length " + pages[i].Length + " >>\nstream\n" + pages[i] + "endstream");
                }
                long xref = ms.Position;
                w("xref\n0 " + (at.Count + 1) + "\n0000000000 65535 f \n" + string.Concat(at.Select(o => o.ToString("0000000000", Inv) + " 00000 n \n")));
                w("trailer\n<< /Size " + (at.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
                return ms.ToArray();
            }
        }
    }
}
