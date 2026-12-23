using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace ElhattabBeforeAfter
{
    /// <summary>What a project holds: the cases (two photos and a treatment name each), the design, and the video choices.</summary>
    public class Doc
    {
        public int Version = 2;
        public List<Case> Cases = new List<Case>();
        public Design Design = new Design();
        public VideoOptions Video = new VideoOptions();

        static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        public string ToJson() { return Js().Serialize(this); }
        public static Doc FromJson(string s)
        {
            var d = Js().Deserialize<Doc>(s) ?? new Doc();
            if (d.Cases == null) d.Cases = new List<Case>();
            if (d.Design == null) d.Design = new Design();
            if (d.Video == null) d.Video = new VideoOptions();
            if (d.Version < 2) { if (d.Design.NameStyle == 0) d.Design.NameStyle = 1; d.Video.Shine = false; d.Version = 2; }   // 1.2: the clear name and no moving light, also in older projects
            foreach (var c in d.Cases)
            {
                if (c.Before == null) c.Before = new Photo();
                if (c.After == null) c.After = new Photo();
                if (c.Title == null) c.Title = "";
            }
            return d;
        }
        public Doc Clone() { return FromJson(ToJson()); }
    }

    public class Case
    {
        public string Title = "حشو تجميلي";
        public bool InLoop = true;
        public Photo Before = new Photo();
        public Photo After = new Photo();
        public Photo Side(bool after) { return after ? After : Before; }
        [ScriptIgnore] public bool Ready { get { return Before.Has && After.Has; } }
    }

    /// <summary>One photo and how it sits in its square. The original file is never changed.</summary>
    public class Photo
    {
        public string Id = "";              // file name in the photo store
        public double Cx = 0.5, Cy = 0.5;   // point of the photo in the middle of the square
        public double Zoom = 1;             // 1 = just fills the square
        public double Angle;                // straighten, degrees
        public int Turns;                   // quarter turns
        public bool FlipH, FlipV;
        public double Bright, Contrast, Warm;   // -100..100, for the whole photo
        [ScriptIgnore] public bool Has { get { return !string.IsNullOrEmpty(Id); } }
        public void Reset() { Cx = Cy = 0.5; Zoom = 1; Angle = 0; Turns = 0; FlipH = FlipV = false; Bright = Contrast = Warm = 0; }
        public string Key() { return Id + "|" + Cx.ToString("R") + "|" + Cy.ToString("R") + "|" + Zoom.ToString("R") + "|" + Angle.ToString("R") + "|" + Turns + FlipH + FlipV + "|" + Bright + "|" + Contrast + "|" + Warm; }
    }

    public class Design
    {
        public string Name = "د. يحيى محمد الحطاب";
        public int NameStyle = 1;           // 0 gold signature, 1 modern gold, 2 modern white
        public double NameSize = 100;       // percent
        public string LabelBefore = "قبل", LabelAfter = "بعد";
        public string Follow = "تابعنا", Handle = "elhattabclinic";
        public bool ShowQr = true;
        public string QrLink = "https://kwekly.com/profile?key=8A74E3F88DF9BD270DC16201BBB29626";
        public int Background;              // 0 clinic green, 1 black, 2 midnight blue
        public string Key() { return string.Join("|", Name, NameStyle, NameSize, LabelBefore, LabelAfter, Follow, Handle, ShowQr, QrLink, Background); }
    }

    public class VideoOptions
    {
        public double Seconds = 10;         // each case
        public double Hold = 3.4;           // "before" alone on screen
        public int Reveal;                  // 0 opens from the line, 1 soft fade, 2 grows in
        public int Line;                    // 0 draws itself at the start and leaves at the end, 1 always there
        public bool Shine;                  // light passes over the line and the name
        public bool Video4K;
        public bool Image4K = true;
        public bool ImagePng;
    }
}
