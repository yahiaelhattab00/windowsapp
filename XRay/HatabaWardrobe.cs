using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ElhattabXRay
{
    /// <summary>What Hataba wears. Automatic: holidays first (Ramadan lantern, Eid party hat, New Year Santa hat),
    /// then the weather in Damietta (umbrella when it rains, beanie and scarf when it's cold, sunglasses on a hot sunny day),
    /// then the time (nightcap at night, scrub cap in clinic hours, cap on Fridays). His mood can add a party hat or a crown.</summary>
    public static class HatabaWardrobe
    {
        // weather (Open-Meteo, free, no key); refreshed every 30 minutes in the background
        public static double? TempC; public static int WeatherCode = -1; public static bool IsDay = true;
        static DateTime lastFetch = DateTime.MinValue; static bool fetching;
        public static string WeatherText
        {
            get
            {
                if (TempC == null) return "";
                string w = WeatherCode >= 95 ? "stormy" : WeatherCode >= 80 || (WeatherCode >= 51 && WeatherCode <= 67) ? "rainy" : WeatherCode >= 45 && WeatherCode <= 48 ? "foggy" : WeatherCode >= 1 && WeatherCode <= 3 ? "cloudy" : "clear";
                return Math.Round(TempC.Value) + "°C and " + w;
            }
        }
        static bool Raining { get { return WeatherCode >= 51 && WeatherCode <= 67 || WeatherCode >= 80; } }

        static void Fetch()
        {
            if (fetching || (DateTime.Now - lastFetch).TotalMinutes < 30) return;
            fetching = true; lastFetch = DateTime.Now;
            Task.Run(() =>
            {
                try
                {
                    var s = Settings.Current;
                    double lat = s != null && s.WeatherLat != 0 ? s.WeatherLat : 31.4165, lon = s != null && s.WeatherLon != 0 ? s.WeatherLon : 31.8133;   // Damietta
                    string url = string.Format(CultureInfo.InvariantCulture, "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=temperature_2m,weather_code,is_day", lat, lon);
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "ElhattabXRay";
                        string j = wc.DownloadString(url);
                        int at = j.IndexOf("\"current\":"); if (at < 0) return;
                        string cur = j.Substring(at);
                        var t = Regex.Match(cur, "\"temperature_2m\":\\s*(-?[0-9.]+)"); var c = Regex.Match(cur, "\"weather_code\":\\s*([0-9]+)"); var d = Regex.Match(cur, "\"is_day\":\\s*([01])");
                        if (t.Success) TempC = double.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture);
                        if (c.Success) WeatherCode = int.Parse(c.Groups[1].Value);
                        if (d.Success) IsDay = d.Groups[1].Value == "1";
                    }
                }
                catch (Exception ex) { Log.Write("Hataba could not check the weather", ex); }
                finally { fetching = false; }
            });
        }

        // first day of Ramadan, Eid al-Adha (approximate; a day either way is fine for a hat)
        static readonly DateTime[] ramadan = { new DateTime(2026, 2, 18), new DateTime(2027, 2, 8), new DateTime(2028, 1, 28), new DateTime(2029, 1, 16), new DateTime(2030, 1, 5), new DateTime(2030, 12, 26), new DateTime(2031, 12, 15), new DateTime(2032, 12, 4) };
        static readonly DateTime[] adha = { new DateTime(2026, 5, 27), new DateTime(2027, 5, 16), new DateTime(2028, 5, 5), new DateTime(2029, 4, 24), new DateTime(2030, 4, 13), new DateTime(2031, 4, 2), new DateTime(2032, 3, 22) };

        public static string Occasion(DateTime d)
        {
            d = d.Date;
            foreach (var r in ramadan) { if (d >= r && d < r.AddDays(29)) return "Ramadan"; if (d >= r.AddDays(29) && d < r.AddDays(33)) return "Eid"; }
            foreach (var a in adha) if (d >= a.AddDays(-1) && d < a.AddDays(4)) return "Adha";
            if ((d.Month == 12 && d.Day >= 24) || (d.Month == 1 && d.Day <= 7)) return "New Year";
            return "";
        }

        static DateTime crownTill = DateTime.MinValue;
        /// <summary>He earned a crown (several ✓ in a row): wears it for an hour.</summary>
        public static void Crown() { crownTill = DateTime.Now.AddHours(1); }

        public static string[] Now(HatabaMood mood = HatabaMood.Idle)
        {
            var s = Settings.Current;
            string pick = s != null ? (s.HatabaOutfit ?? "auto") : "auto";
            if (pick == "none") return new string[0];
            if (pick != "auto") return pick == "beanie" ? new[] { "beanie", "scarf" } : new[] { pick };
            Fetch();
            var now = DateTime.Now; int h = now.Hour;
            var wear = new List<string>();
            string hat = null;
            string occ = Occasion(now);
            if (mood == HatabaMood.Party) hat = "party";
            else if (now < crownTill) hat = "crown";
            else if (occ == "Eid") hat = "party";
            else if (occ == "Adha") hat = "taqiya";
            else if (occ == "New Year") hat = "santa";
            else if (occ == "Ramadan" && h >= 6 && h < 16) hat = "taqiya";
            else if (Raining) hat = "umbrella";
            else if (h >= 23 || h < 6) hat = "nightcap";
            else if (TempC.HasValue && TempC.Value <= 14) hat = "beanie";
            else if (now.DayOfWeek == DayOfWeek.Friday) hat = "cap";
            else if (h >= 12 && h < 23) hat = "scrubs";
            if (hat != null) wear.Add(hat);
            if (TempC.HasValue && TempC.Value <= 18 && hat != "nightcap") wear.Add("scarf");
            if (TempC.HasValue && TempC.Value >= 30 && IsDay && !Raining && mood != HatabaMood.Sweat && hat != "nightcap") wear.Add("sunglasses");
            // Ramadan: the lantern all day, the crescent once it's dark. Eid al-Fitr: balloons and kahk. Eid al-Adha: the sheep.
            if (occ == "Ramadan") { wear.Add("fanoos"); if (h >= 18 || h < 4) wear.Add("crescent"); }
            if (occ == "Eid") { wear.Add("balloons"); wear.Add("kahk"); }
            if (occ == "Adha") { wear.Add("balloons"); wear.Add("sheep"); }
            return wear.ToArray();
        }
    }
}
