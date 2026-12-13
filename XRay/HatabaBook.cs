using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Hataba's X-ray book: what dental radiology teaches about reading periapicals and bitewings, written for him in
    /// plain words (not copied from any textbook). He uses it to explain what he marks, to warn about look-alikes
    /// (normal anatomy that looks like disease), and to check where a finding sits before he shows it.
    /// It is general teaching, not a diagnosis: the dentist decides.
    /// </summary>
    public static class HatabaBook
    {
        public class Page
        {
            public string Id, Title;
            public string[] Words;          // what the doctor might type when he asks about it
            public string[] Classes;        // the teach-pen / trained-eye names this page explains
            public string Looks;            // how it shows on the X-ray
            public string Where;            // where to look for it
            public string[] LookAlikes;     // what can fool you
            public string Check;            // how to make sure
            public string Short() { return Title + ": " + Looks; }
        }

        public static readonly Page[] Pages =
        {
            new Page { Id = "read", Title = "Reading an X-ray, step by step",
                Words = new[] { "how to read", "read an x-ray", "systematic", "step by step", "routine", "normal" },
                Classes = new string[0],
                Looks = "Go in the same order every time so nothing is missed: picture quality first, then which teeth and which side, then the bone crest between the teeth, then each tooth from crown to root tip (enamel, dentin, pulp, the thin dark PDL line and the white lamina dura around the root), then the restorations, then the bone around the roots and anything at the edges of the picture.",
                Where = "The whole picture, including the corners: findings away from the tooth you were worried about are easy to miss.",
                LookAlikes = new[] { "A poor angle or a bent sensor can make healthy bone look lost and roots look short or long (see Picture faults)." },
                Check = "Compare with the other side and with the patient's older X-rays: a change over time says more than one picture." },

            new Page { Id = "caries", Title = "Caries", Words = new[] { "caries", "decay", "cavity", "carious", "proximal", "interproximal" },
                Classes = new[] { "Caries", "Deep caries" },
                Looks = "A dark (radiolucent) area in the crown. Between teeth it starts just below the contact point as a small dark notch or triangle in the enamel; once it reaches dentin it spreads out along the enamel-dentin junction and heads towards the pulp. Under a biting surface it often only shows once it is in dentin, as a dark band under intact-looking enamel.",
                Where = "Between the contact point and the neck of the tooth (proximal), under the biting surface (occlusal), and along the edges of fillings and crowns.",
                LookAlikes = new[] {
                    "Cervical burnout: a dark band at the neck of the tooth between the enamel edge and the bone crest. It has no clear edge, fades gradually and often shows on both sides of the tooth.",
                    "Mach band: the eye sees a dark rim next to bright enamel at the enamel-dentin junction; there is no real loss there.",
                    "A radiolucent liner or old composite under a filling: smooth, even and with a clean outline, unlike caries.",
                    "Overlapping contacts hide early lesions, and abrasion or erosion at the neck can look like decay." },
                Check = "Bitewings show proximal caries best. An X-ray shows a lesion smaller and shallower than it really is, so confirm in the mouth; for a doubtful spot, compare with a second angle or an older X-ray." },

            new Page { Id = "secondary", Title = "Caries next to a filling or crown (secondary caries)", Words = new[] { "secondary caries", "recurrent caries", "under the filling", "under filling", "margin caries" },
                Classes = new string[0],
                Looks = "A dark area right at the edge of a restoration, usually at the gingival margin, with a ragged outline that eats into the tooth.",
                Where = "The cervical margins of fillings and crowns, especially on the proximal sides.",
                LookAlikes = new[] { "A radiolucent base or liner (smooth, even thickness, follows the cavity floor).", "A composite with low radio-opacity, which can look dark all over.", "An open margin: a dark gap between restoration and tooth without the tooth itself being softened." },
                Check = "Look at the margin in the mouth with a probe, and compare with the X-ray taken when the restoration was new." },

            new Page { Id = "periapical", Title = "Periapical lesion (apical periodontitis)", Words = new[] { "periapical", "apical", "lesion", "granuloma", "cyst", "abscess", "pai", "root tip", "dark area at the root" },
                Classes = new[] { "Periapical lesion" },
                Looks = "Earliest signs: the dark PDL line widens at the root tip and the white lamina dura around the apex is lost. Later: a round or drop-shaped dark area centred on the root tip and joined to the PDL line. A long-standing one may have a white (sclerotic) rim. A cyst and a granuloma can't be told apart reliably on an X-ray.",
                Where = "At the root tip, or beside the root where a lateral canal exits. It belongs to the tooth: it stays on the apex when the angle changes.",
                LookAlikes = new[] {
                    "Mental foramen (lower premolars): a round dark area near the apex, but the lamina dura and PDL run intact past it, and it moves away from the apex on a second angle.",
                    "Incisive canal or foramen (between the upper central incisors): in the midline, between the roots, with intact lamina dura on each root.",
                    "Maxillary sinus (upper premolars and molars): a large dark space whose thin white floor line may dip between the roots.",
                    "A young tooth with an open apex: the wide dark papilla around the forming root is normal.",
                    "Early periapical cemento-osseous dysplasia (often lower incisors in middle-aged women): dark areas at the apices of teeth that test vital.",
                    "Marrow spaces and the submandibular fossa can look dark too." },
                Check = "Follow the lamina dura around the apex: intact means anatomy is likely. Take a second X-ray at a different horizontal angle (anatomy moves, a lesion stays on the apex), test the pulp, and compare with older X-rays." },

            new Page { Id = "opaque", Title = "White areas at the root tip", Words = new[] { "condensing osteitis", "sclerosis", "osteosclerosis", "hypercementosis", "radiopaque", "white area" },
                Classes = new string[0],
                Looks = "A white (radiopaque) area of dense bone around the apex of a tooth with an inflamed or dead pulp is condensing osteitis; the PDL at the apex is often widened.",
                Where = "Around the apex, most often of lower premolars and molars.",
                LookAlikes = new[] { "Idiopathic osteosclerosis: dense bone near the roots, but the tooth is healthy and the PDL line around the root is normal.", "Hypercementosis: the root tip itself is bulbous, with a normal PDL line around the bulb." },
                Check = "Pulp tests and the PDL line around the apex tell them apart." },

            new Page { Id = "boneloss", Title = "Bone loss (periodontal)", Words = new[] { "bone loss", "bone level", "periodontal", "periodontitis", "crest", "furcation", "vertical defect", "horizontal" },
                Classes = new[] { "Bone loss" },
                Looks = "Healthy crestal bone sits about 1 to 2 mm below the cemento-enamel junction (CEJ) and has a crisp white top edge. The first sign of disease is a fuzzy, lost crest edge. Horizontal loss: the crest drops evenly, parallel to the line joining the CEJs. Vertical (angular) loss: a slanted defect down one side of a root. Furcation loss: a dark area between the roots of a molar.",
                Where = "Between the teeth, measured from the CEJ to the crest, and between molar roots.",
                LookAlikes = new[] { "A steep vertical angle (elongation or foreshortening) changes how much bone seems to be there.", "Burnout at the neck can hide the true crest edge." },
                Check = "Measure CEJ to crest in millimetres or as a share of the root length (coronal third, middle third, beyond), use bitewings or parallel periapicals, and confirm with probing." },

            new Page { Id = "calculus", Title = "Calculus", Words = new[] { "calculus", "tartar" },
                Classes = new[] { "Calculus" },
                Looks = "Bright, irregular spurs or rings on the root surface at or below the CEJ, often pointing out from the side of the tooth between the teeth.",
                Where = "Proximal root surfaces; the lingual of lower incisors and the buccal of upper molars collect most.",
                LookAlikes = new[] { "A restoration overhang (it is joined to the filling).", "Left-over cement under a crown.", "An enamel pearl at a molar furcation." },
                Check = "Feel it with a probe; calculus is often missed on X-rays when it is thin." },

            new Page { Id = "rootfilling", Title = "Root fillings", Words = new[] { "root filling", "root canal", "endo", "gutta", "obturation", "short filling", "overfilled", "void", "missed canal" },
                Classes = new[] { "Root filling" },
                Looks = "A good root filling is dense and even, tapers smoothly, follows the canal and ends about 0 to 2 mm short of the radiographic apex. Short: more than about 2 mm from the apex. Over: past the apex (a sealer puff is less worrying than gutta-percha). Voids show as dark lines or gaps inside the filling or between it and the canal wall.",
                Where = "Every canal of the tooth. Count them: an empty canal outline, or a filling that runs off-centre in a wide root, hints at a missed canal (for example the second mesiobuccal canal of upper first molars, the second canal of lower incisors, or a second distal canal in lower molars).",
                LookAlikes = new[] { "Two canals on top of each other look like one; a second horizontal angle separates them.", "A post looks like a very dense root filling: check how much root filling is left below it (about 4 to 5 mm is the usual aim)." },
                Check = "Shift the tube horizontally and take a second X-ray (same-lingual, opposite-buccal rule) to separate canals and see voids." },

            new Page { Id = "restoration", Title = "Fillings and crowns", Words = new[] { "filling", "crown", "restoration", "overhang", "open margin", "amalgam", "composite", "post", "bridge" },
                Classes = new[] { "Crown or filling" },
                Looks = "Metal and most composites are bright white. Check four things: an overhang (a spur that sticks out past the tooth's outline at the margin), an open margin (a dark gap between restoration and tooth), caries at the margins, and the contact with the next tooth.",
                Where = "The margins, especially the gingival margins on the proximal sides.",
                LookAlikes = new[] { "A radiolucent liner or an older composite can look like decay (smooth and even outline).", "Two restorations overlapping look like one." },
                Check = "Probe the margin and floss the contact; compare with the X-ray taken when it was placed." },

            new Page { Id = "implant", Title = "Implants", Words = new[] { "implant", "peri-implant", "peri implant", "threads", "osseointegration" },
                Classes = new[] { "Implant" },
                Looks = "A bright screw. Read the bone level at the first thread on each side and compare it with the first X-ray after loading: a saucer-shaped dip around the neck is bone loss; a thin dark line all the way round means the implant isn't joined to bone.",
                Where = "The neck and the first threads, and the gap between implant and abutment or crown.",
                LookAlikes = new[] { "If the threads look blurred the beam wasn't at right angles to the implant, and bone levels on that picture aren't reliable." },
                Check = "Take the X-ray square to the implant so the threads are sharp, and measure from a fixed point such as the implant shoulder." },

            new Page { Id = "fracture", Title = "Root fractures", Words = new[] { "fracture", "crack", "vertical root fracture", "split", "horizontal fracture" },
                Classes = new[] { "Root fracture" },
                Looks = "Horizontal: a dark line across the root, sharpest when the beam runs along it. Vertical: rarely seen directly; suspect it with a J-shaped or halo-shaped dark area down one side of the root, a PDL widened along one side only, or a root filling that has split apart.",
                Where = "Root-filled teeth, especially with posts, and front teeth after trauma.",
                LookAlikes = new[] { "The PDL of another root, the edge of the sinus or a sealer line can cross a root and look like a crack." },
                Check = "Take two or three angles, probe for one narrow deep pocket, and consider a CBCT." },

            new Page { Id = "resorption", Title = "Root resorption", Words = new[] { "resorption", "internal resorption", "external resorption", "replacement resorption", "blunted root" },
                Classes = new[] { "Resorption" },
                Looks = "Internal: a round or oval, smooth ballooning of the canal; the canal outline runs into it and disappears. External: an irregular dark area on the root surface; the canal outline can still be followed through it. Replacement: root turns into bone and the PDL line is gone. Apical: blunt, shortened roots, often after orthodontics.",
                Where = "Anywhere along the root; after trauma, orthodontics, bleaching or next to an impacted tooth.",
                LookAlikes = new[] { "A canal that is simply wide in a young tooth.", "Burnout at the neck of the tooth." },
                Check = "Change the horizontal angle: internal resorption stays centred on the canal, external moves away from it. A CBCT shows its size and where it opens." },

            new Page { Id = "impacted", Title = "Impacted and unerupted teeth", Words = new[] { "impacted", "unerupted", "wisdom", "third molar", "canine impaction", "follicle", "dentigerous" },
                Classes = new[] { "Impacted tooth" },
                Looks = "A tooth below the biting plane, held in bone or blocked by a neighbour. The follicle around its crown shows as a thin dark space; a follicle much wider than usual deserves a closer look for a cyst.",
                Where = "Third molars and upper canines most often. Look at its neighbours' roots (resorption), the inferior alveolar canal and the sinus.",
                LookAlikes = new[] { "A tooth that is still erupting normally in a young patient." },
                Check = "Compare with the age of the patient; a panoramic or CBCT shows its position against the canal and neighbours." },

            new Page { Id = "anatomy", Title = "Normal anatomy that fools you", Words = new[] { "anatomy", "look alike", "look-alike", "lookalike", "mimic", "foramen", "sinus", "canal", "fools", "normal structure" },
                Classes = new string[0],
                Looks = "Dark (radiolucent) look-alikes: the incisive foramen and the midline suture (upper incisors), the nasal fossa, the maxillary sinus (upper premolars and molars), the mental foramen (lower premolars), the lingual foramen (lower incisors), the inferior alveolar canal and the submandibular fossa (lower molars), nutrient canals, and the open apex of young teeth. White (radiopaque) look-alikes: the nasal septum and inverted-Y where sinus meets nasal floor (upper canine), the zygomatic buttress and the coronoid process (upper molars), the hamulus, the genial tubercles (lower incisors), the external oblique and mylohyoid ridges (lower molars), and soft tissue such as the nose and tongue.",
                Where = "Usually away from the apex or with an intact lamina dura between them and the root.",
                LookAlikes = new string[0],
                Check = "Anatomy is symmetrical and moves against the teeth when the angle changes; disease stays with its tooth." },

            new Page { Id = "faults", Title = "Picture faults", Words = new[] { "elongation", "foreshortening", "cone cut", "overlap", "blur", "angle", "fault", "error", "distortion" },
                Classes = new string[0],
                Looks = "Too steep a vertical angle makes teeth look short (foreshortening), too flat makes them long (elongation). A wrong horizontal angle makes neighbours overlap and hides contacts. A cone cut leaves a curved blank edge. Movement blurs everything, and too much exposure burns out thin edges like the crest and the enamel at the neck.",
                Where = "Whole picture.",
                LookAlikes = new[] { "Elongation and foreshortening change root-filling lengths and bone levels: don't measure on a distorted X-ray." },
                Check = "Use a holder (paralleling technique) and retake before measuring." },

            new Page { Id = "slob", Title = "The tube-shift rule (SLOB)", Words = new[] { "slob", "tube shift", "buccal object", "clark", "second angle", "which side", "buccal or lingual" },
                Classes = new string[0],
                Looks = "Take two X-rays with the tube moved sideways between them. An object that moves the Same way as the tube is Lingual (palatal); one that moves Opposite to the tube is Buccal.",
                Where = "Separating buccal and lingual canals, finding impacted canines, telling anatomy from lesions.",
                LookAlikes = new string[0],
                Check = "Keep the vertical angle the same so only the sideways shift changes." },
        };

        /// <summary>The page that explains a teach-pen / trained-eye name, or a heuristic finding kind (lesion, endo, void, overhang).</summary>
        public static Page For(string labelOrKind)
        {
            var l = (labelOrKind ?? "").Trim().ToLowerInvariant();
            if (l == "") return null;
            if (l == "lesion") return Get("periapical");
            if (l == "endo" || l == "void") return Get("rootfilling");
            if (l == "overhang") return Get("restoration");
            var p = Pages.FirstOrDefault(x => x.Classes.Any(c => c.ToLowerInvariant() == l));
            return p ?? Find(l);
        }

        public static Page Get(string id) { return Pages.FirstOrDefault(p => p.Id == id); }

        /// <summary>The page a question is about (by its words), or null.</summary>
        public static Page Find(string text)
        {
            var t = " " + (text ?? "").ToLowerInvariant() + " ";
            Page best = null; int bestLen = 0;
            foreach (var p in Pages)
                foreach (var w in p.Words.Concat(new[] { p.Title.ToLowerInvariant() }))
                    if (w.Length > bestLen && System.Text.RegularExpressions.Regex.IsMatch(t, @"(?<![\p{L}])" + System.Text.RegularExpressions.Regex.Escape(w) + @"(?![\p{L}])")) { best = p; bestLen = w.Length; }
            return best;
        }

        /// <summary>One short line on what could fool him for this finding here, from the jaw and tooth (or "").</summary>
        public static string LookAlike(string labelOrKind, string jaw, string toothType)
        {
            var p = For(labelOrKind); if (p == null) return "";
            jaw = jaw ?? ""; toothType = toothType ?? "";
            if (p.Id == "periapical")
            {
                if (jaw == "Lower" && toothType == "Premolar") return "could be the mental foramen";
                if (jaw == "Upper" && toothType == "Incisor") return "could be the incisive canal";
                if (jaw == "Upper" && (toothType == "Premolar" || toothType == "Molar")) return "could be the sinus";
                if (jaw == "Lower" && toothType == "Incisor") return "could be early cemento-osseous dysplasia if the tooth is vital";
                if (jaw == "Lower" && toothType == "Molar") return "could be the submandibular fossa";
                return "check the lamina dura is lost";
            }
            if (p.Id == "caries") return "could be cervical burnout if it's at the neck";
            if (p.Id == "boneloss") return "angle changes the bone level";
            if (p.Id == "calculus") return "could be an overhang or cement";
            return "";
        }

        /// <summary>What he says when asked "study" or about his book.</summary>
        public static string Studied()
        {
            return "I've studied my X-ray book: " + Pages.Length + " pages, from caries and periapical lesions to bone loss, root fillings, fractures, resorption and the normal anatomy that fools people. "
                + "Ask me things like \"what does caries look like?\" or \"what looks like a periapical lesion?\". Right-click me → My X-ray book to read it all. "
                + Findings.Summary;
        }

        /// <summary>His answer to a question about one page.</summary>
        public static string Answer(Page p, string asked)
        {
            var t = (asked ?? "").ToLowerInvariant();
            bool aboutLookAlikes = new[] { "look like", "looks like", "mimic", "confuse", "fool", "mistake", "look-alike", "lookalike", "differen", " vs " }.Any(w => t.Contains(w)) && !t.Contains("what does");
            if (aboutLookAlikes && p.LookAlikes.Length > 0) return "📖 What can look like " + p.Title.ToLowerInvariant() + ": " + string.Join(" ", p.LookAlikes.Take(3)) + " To be sure: " + p.Check;
            if (t.Contains("check") || t.Contains("sure") || t.Contains("confirm") || t.Contains("how do i know")) return "📖 " + p.Title + " — to be sure: " + p.Check;
            if (t.Contains("where")) return "📖 " + p.Title + " — where: " + p.Where;
            return "📖 " + p.Short() + (p.LookAlikes.Length > 0 ? " Careful: " + p.LookAlikes[0] : "");
        }

        static HatabaBookForm open;
        /// <summary>Opens the book (at a page when given).</summary>
        public static void Open(string pageId = null, IWin32Window owner = null)
        {
            try
            {
                if (open == null || open.IsDisposed) { open = new HatabaBookForm(); open.FormClosed += (a, b) => open = null; open.Show(owner); }
                else { if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal; open.Activate(); }
                if (pageId != null) open.ShowPage(pageId);
            }
            catch (Exception ex) { Log.Write("Could not open Hataba's book", ex); }
        }
    }

    /// <summary>The book's window: pages on the left, the page on the right.</summary>
    public class HatabaBookForm : Form
    {
        readonly ListBox list = new ListBox { Dock = DockStyle.Left, Width = 260, IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 34 };
        readonly Label title = new Label { Dock = DockStyle.Top, Height = 44, Font = Theme.Big };
        readonly RichTextBox body = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false };

        public HatabaBookForm()
        {
            Text = "Hataba's X-ray book"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterScreen; ShowInTaskbar = true; MinimizeBox = true;
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(940, 620); MinimumSize = new Size(680, 440); Padding = new Padding(14);
            try { Icon = MainForm.AppIcon; } catch { }
            body.BackColor = BackColor; body.Font = Theme.UiFont;
            foreach (var p in HatabaBook.Pages) list.Items.Add(p.Title);
            list.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                bool sel = (e.State & DrawItemState.Selected) != 0;
                using (var b = new SolidBrush(sel ? Theme.Accent : Theme.Field)) e.Graphics.FillRectangle(b, e.Bounds);
                TextRenderer.DrawText(e.Graphics, list.Items[e.Index].ToString(), sel ? Theme.Bold : Theme.UiFont, new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height), sel ? Color.White : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            };
            list.SelectedIndexChanged += (s, e) => Show_(list.SelectedIndex);
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(22, 0, 0, 0) };
            right.Controls.Add(body); right.Controls.Add(title);
            var foot = new Label { Dock = DockStyle.Bottom, Height = 40, ForeColor = Theme.Dim, TextAlign = ContentAlignment.MiddleLeft,
                Text = "General teaching in Hataba's own words, to help him explain and double-check what he marks. Not a diagnosis: always look yourself." };
            Controls.Add(right); Controls.Add(list); Controls.Add(foot);
            list.SelectedIndex = 0;
        }

        public void ShowPage(string id)
        {
            int i = Array.FindIndex(HatabaBook.Pages, p => p.Id == id);
            if (i >= 0) list.SelectedIndex = i;
        }

        void Show_(int i)
        {
            if (i < 0 || i >= HatabaBook.Pages.Length) return;
            var p = HatabaBook.Pages[i];
            title.Text = p.Title;
            body.Clear();
            Action<string, string> part = (head, text) =>
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                body.SelectionFont = Theme.Bold; body.AppendText(head + "\n");
                body.SelectionFont = Theme.UiFont; body.AppendText(text + "\n\n");
            };
            part("How it looks", p.Looks);
            part("Where to look", p.Where);
            if (p.LookAlikes.Length > 0) part("What can fool you", string.Join("\n", p.LookAlikes.Select(l => "•  " + l)));
            part("How to be sure", p.Check);
            body.SelectionStart = 0; body.ScrollToCaret();
        }
    }
}
