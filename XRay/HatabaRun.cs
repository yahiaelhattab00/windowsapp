using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Super Hataba (سوبر حطبة): a side-scrolling jump-and-run game starring Hataba, in the games window.
    /// Three short levels (Smile Street, Plaque Caves, Sugar Mountain): run and jump, stomp cavity bugs and
    /// flying sugar cubes, keep away from tartar spikes and spiky plaque, collect toothbrushes, bump gift boxes
    /// for a mint shield, ride the floss platforms and reach the golden tooth.
    /// Keys: ← → or A D move, Space / ↑ / W jump (hold for higher), Shift runs, P pauses, Esc goes back.
    /// It lives only in the games window, so it never shows on the patient screen and never touches the viewer.
    /// </summary>
    public partial class HatabaGames
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        static bool KeyHeld(Keys k) { return (GetAsyncKeyState((int)k) & 0x8000) != 0; }

        const int RT = 32, RRows = 15;                 // one tile in world pixels; rows in every level
        const float RDt = 1f / 60f, RGrav = 2000f, RPW = 20f, RPH = 28f;
        const int RLives = 3, RBrushLife = 50;
        static readonly string[] runNames = { "Smile Street", "Plaque Caves", "Sugar Mountain" };

        class RMob { public int Kind; public float X, Y, W, H, Vx, Vy, Y0, Ph; public bool Awake, Dead, Flipped, Ground; public int DeadT; }   // 0 bug, 1 sugar cube, 2 spiky plaque
        class RMover { public float X, Y, X0, Y0, W, Range, Ph, Speed, Dx, Dy; public bool Vertical; }
        class RItem { public int Kind; public float X, Y, Rise = 1; public bool Got; }                                                       // 0 toothbrush, 1 mint shield
        class RFx { public int Kind; public float X, Y, Vx, Vy; public int T, Life; public string Text; public Color C; }                     // 0 text, 1 brush pop, 2 spark, 3 confetti

        class RLevel
        {
            public readonly int Index, W; public readonly char[,] M;
            public readonly Dictionary<int, int> Boxes = new Dictionary<int, int>();
            public readonly List<RMob> Mobs = new List<RMob>(); public readonly List<RItem> Items = new List<RItem>(); public readonly List<RMover> Movers = new List<RMover>();
            public int Check = -1, Goal;
            public RLevel(int index, int w) { Index = index; W = w; M = new char[w, RRows]; for (int x = 0; x < w; x++) for (int y = 0; y < RRows; y++) M[x, y] = ' '; }
            void Set(int x, int y, char c) { if (x >= 0 && x < W && y >= 0 && y < RRows) M[x, y] = c; }
            public bool Solid(int x, int y)
            {
                if (x < 0 || x >= W) return true;            // the level's ends are walls
                if (y < 0 || y >= RRows) return false;        // open sky above, pits below
                char c = M[x, y]; return c == '#' || c == '=' || c == '?' || c == 'E';
            }
            public int Top(int x) { for (int y = 2; y < RRows; y++) if (x >= 0 && x < W && Solid(x, y)) return y; return RRows; }
            public RLevel Ground(int a, int b, int top = 13) { for (int x = a; x <= b; x++) for (int y = top; y < RRows; y++) Set(x, y, '#'); return this; }
            public RLevel Ceiling(int a, int b) { for (int x = a; x <= b; x++) { Set(x, 0, '#'); Set(x, 1, '#'); } return this; }
            public RLevel Blocks(int x, int y, int n) { for (int i = 0; i < n; i++) Set(x + i, y, '='); return this; }
            public RLevel Box(int x, int y, int what = 0) { Set(x, y, '?'); Boxes[x * 100 + y] = what; return this; }
            public RLevel Spikes(int a, int b) { for (int x = a; x <= b; x++) Set(x, Top(x) - 1, 'x'); return this; }
            public RLevel Stairs(int x, int h, bool up) { for (int i = 0; i < h; i++) { int hh = up ? i + 1 : h - i, t = Top(x + i); for (int k = 1; k <= hh; k++) Set(x + i, t - k, '='); } return this; }
            public RLevel Brushes(int x, int y, int n) { for (int i = 0; i < n; i++) Items.Add(new RItem { Kind = 0, X = (x + i) * RT + RT / 2f, Y = y * RT + RT / 2f }); return this; }
            public RLevel Mover(int x, int y, int len, float range, bool vertical = false, float speed = 1.4f)
            { Movers.Add(new RMover { X = x * RT, Y = y * RT, X0 = x * RT, Y0 = y * RT, W = len * RT, Range = range * RT, Vertical = vertical, Speed = speed, Ph = x * 0.7f }); return this; }
            public RLevel Checkpoint(int x) { Check = x; return this; }
            public RLevel Finish(int x) { Goal = x; return this; }
            public RLevel Bug(int x) { int t = Top(x); Mobs.Add(new RMob { Kind = 0, X = x * RT + 4, Y = t * RT - 18, W = 24, H = 18, Vx = -48 }); return this; }
            public RLevel Plaque(int x) { int t = Top(x); Mobs.Add(new RMob { Kind = 2, X = x * RT + 3, Y = t * RT - 22, W = 26, H = 22, Vx = -38 }); return this; }
            public RLevel Candy(int x, int y) { Mobs.Add(new RMob { Kind = 1, X = x * RT + 4, Y = y * RT + 4, Y0 = y * RT + 4, W = 24, H = 24, Vx = -30, Ph = x }); return this; }
        }

        /// <summary>The three levels, built fresh each time one starts (so bugs and boxes come back after a fall).</summary>
        static RLevel BuildRun(int i)
        {
            RLevel L;
            if (i == 0)
            {
                L = new RLevel(0, 180);
                L.Ground(0, 38).Ground(42, 75).Ground(79, 118).Ground(123, 179);
                L.Brushes(7, 11, 3).Blocks(13, 9, 1).Box(14, 9).Blocks(15, 9, 1).Box(16, 9, 1).Blocks(17, 9, 1).Box(15, 5);
                L.Blocks(30, 12, 1).Blocks(30, 11, 1);
                L.Brushes(38, 9, 5);
                L.Blocks(48, 9, 5).Brushes(48, 7, 5);
                L.Box(62, 9).Box(64, 9).Box(63, 5, 1);
                L.Spikes(68, 69);
                L.Brushes(75, 9, 5);
                L.Checkpoint(82);
                L.Stairs(86, 3, true).Stairs(91, 3, false).Brushes(86, 8, 8);
                L.Blocks(106, 9, 3).Box(107, 5);
                L.Mover(118, 10, 2, 3).Brushes(119, 8, 3);
                L.Spikes(140, 141);
                L.Blocks(144, 9, 4).Brushes(144, 8, 4);
                L.Stairs(158, 4, true);
                L.Finish(170);
                L.Bug(22).Bug(26).Bug(50).Bug(56).Bug(58).Candy(72, 8).Bug(97).Bug(100).Bug(103).Candy(128, 8).Bug(132).Bug(136).Bug(150);
            }
            else if (i == 1)
            {
                L = new RLevel(1, 190);
                L.Ceiling(0, 189).Ground(0, 30).Ground(35, 62).Ground(67, 95).Ground(102, 130).Ground(136, 189);
                L.Brushes(5, 11, 4).Box(10, 9).Box(11, 9, 1).Box(12, 9);
                L.Mover(30, 10, 2, 3).Brushes(31, 7, 3);
                L.Spikes(42, 44);
                L.Blocks(46, 9, 6).Brushes(46, 7, 6);
                L.Mover(62, 11, 2, 3);
                L.Checkpoint(70);
                L.Spikes(88, 89);
                L.Blocks(90, 8, 4).Box(91, 4, 1);
                L.Mover(95, 10, 2, 5, false, 1.2f).Brushes(97, 7, 4);
                L.Spikes(125, 127);
                L.Mover(130, 10, 2, 4);
                L.Blocks(154, 9, 5).Box(156, 5);
                L.Stairs(166, 4, true);
                L.Finish(178);
                L.Plaque(18).Bug(23).Bug(26).Plaque(48).Candy(55, 9).Candy(60, 7).Bug(74).Plaque(80).Bug(84).Candy(108, 8).Bug(112).Bug(115).Plaque(121).Bug(140).Candy(146, 7).Plaque(150).Bug(160);
            }
            else
            {
                L = new RLevel(2, 200);
                L.Ground(0, 20).Ground(26, 40).Ground(46, 54, 11).Ground(60, 82).Ground(90, 104, 12).Ground(111, 132).Ground(139, 199);
                L.Brushes(4, 11, 3).Box(9, 9).Box(10, 9, 1).Box(11, 9);
                L.Mover(20, 10, 2, 4).Brushes(22, 8, 3);
                L.Mover(40, 10, 2, 4, false, 1.7f);
                L.Mover(54, 9, 2, 4);
                L.Checkpoint(64);
                L.Spikes(70, 71);
                L.Blocks(74, 9, 3).Box(75, 5, 1);
                L.Mover(82, 10, 2, 6, false, 1.2f).Brushes(84, 7, 5);
                L.Mover(104, 11, 2, 5);
                L.Blocks(115, 10, 2).Blocks(118, 8, 2).Blocks(121, 6, 3).Brushes(121, 5, 3).Box(122, 2, 1);
                L.Spikes(127, 129);
                L.Mover(132, 10, 2, 5, false, 1.3f);
                L.Mover(148, 12, 2, 5, true).Brushes(148, 5, 2);
                L.Spikes(160, 161);
                L.Stairs(180, 5, true);
                L.Finish(192);
                L.Bug(30).Candy(34, 8).Bug(37).Plaque(50).Candy(57, 6).Bug(66).Bug(79).Candy(86, 6).Bug(95).Plaque(99).Candy(108, 7).Bug(114).Candy(136, 6)
                 .Bug(144).Bug(153).Plaque(156).Candy(165, 8).Bug(170).Bug(173).Plaque(176);
            }
            return L;
        }

        // ---------------------------------------------------------------- state
        RLevel lv; int runLevel, runLives, runScore, runBrushes, runCombo, runFrames, runPhaseT, runHurtT;
        string runPhase = "";                          // intro, play, dying, clear, over, won
        float px, py, pvx, pvy, pCoyote, pJumpBuf, camX, viewW = 600;
        bool pGround, pShield, pLeft, runPaused, runCheck, jumpWas, pauseWas, enterWas;
        RMover rider;
        readonly List<RFx> fx = new List<RFx>();
        readonly Dictionary<int, int> bumped = new Dictionary<int, int>();
        readonly Stopwatch runClock = new Stopwatch(); double runLast, runAcc;
        Bitmap bake; int bakeOf = -1; bool runHooked;

        void StartRun()
        {
            Begin("run"); tick.Interval = 15;
            if (!runHooked) { runHooked = true; FormClosed += (s, e) => { if (bake != null) { bake.Dispose(); bake = null; bakeOf = -1; } }; }
            runLevel = 0; runLives = RLives; runScore = 0; runBrushes = 0;
            LoadRun(false);
            runClock.Restart(); runLast = 0; runAcc = 0;
        }

        void LoadRun(bool keepCheck)
        {
            lv = BuildRun(runLevel);
            if (!keepCheck) runCheck = false;
            int sx = runCheck && lv.Check >= 0 ? lv.Check : 2;
            px = sx * RT + 6; py = lv.Top(sx) * RT - RPH; pvx = pvy = 0; pGround = true; pLeft = false; pShield = false; rider = null;
            runCombo = 0; runFrames = 0; runHurtT = 0; pJumpBuf = 0; runPaused = false; fx.Clear(); bumped.Clear();
            camX = Math.Max(0, px - 200);
            runPhase = "intro"; runPhaseT = 0;
            if (bakeOf != runLevel) { if (bake != null) bake.Dispose(); bake = Bake(lv); bakeOf = runLevel; }
        }

        // ---------------------------------------------------------------- the loop
        void StepRun()
        {
            if (game != "run" || lv == null) return;
            double now = runClock.Elapsed.TotalSeconds;
            runAcc += Math.Min(0.1, now - runLast); runLast = now;
            bool active = Form.ActiveForm == this;
            bool jumpHeld = active && (KeyHeld(Keys.Space) || KeyHeld(Keys.Up) || KeyHeld(Keys.W) || KeyHeld(Keys.Z));
            bool pause = active && KeyHeld(Keys.P), enter = active && KeyHeld(Keys.Return);
            if (jumpHeld && !jumpWas) pJumpBuf = 0.12f;
            if (pause && !pauseWas && (runPhase == "play" || runPhase == "intro")) { runPaused = !runPaused; HatabaSound.Move("peek"); }
            if (enter && !enterWas) { if (runPaused) runPaused = false; else if (runPhase == "intro") runPhaseT = 999; }
            jumpWas = jumpHeld; pauseWas = pause; enterWas = enter;
            if (!active && runPhase == "play") runPaused = true;
            while (runAcc >= RDt) { runAcc -= RDt; if (!runPaused) RunFrame(active, jumpHeld); }
        }

        void RunFrame(bool active, bool jumpHeld)
        {
            runPhaseT++;
            foreach (var f in fx) { f.T++; f.X += f.Vx * RDt; f.Y += f.Vy * RDt; if (f.Kind == 1 || f.Kind == 3) f.Vy += (f.Kind == 3 ? 300 : 0) * RDt; }
            fx.RemoveAll(f => f.T > f.Life);
            foreach (var k in bumped.Keys.ToList()) { if (++bumped[k] > 10) bumped.Remove(k); }
            MoveMovers();
            switch (runPhase)
            {
                case "intro": if (runPhaseT > 130) { runPhase = "play"; runPhaseT = 0; } return;
                case "dying":
                    pvy += RGrav * 0.8f * RDt; py += pvy * RDt;
                    if (runPhaseT > 110) { if (runLives > 0) LoadRun(true); else RunOver(false); }
                    return;
                case "clear":
                    if (runPhaseT % 6 == 0) Confetti(px + RPW / 2, py - 40, 3);
                    if (runPhaseT > 200) { if (runLevel < 2) { runLevel++; LoadRun(false); HatabaSound.Mood(HatabaMood.Wave); } else RunOver(true); }
                    return;
                case "play": break;
                default: return;
            }
            runFrames++;
            if (runHurtT > 0) runHurtT--;
            bool left = active && (KeyHeld(Keys.Left) || KeyHeld(Keys.A)), right = active && (KeyHeld(Keys.Right) || KeyHeld(Keys.D));
            bool run = active && (KeyHeld(Keys.ShiftKey) || KeyHeld(Keys.X));

            // carried by a floss platform
            float carryX = 0;
            if (rider != null) { carryX = rider.Dx; py += rider.Dy; }

            // walking and running
            float max = run ? 285 : 190, dir = (right ? 1 : 0) - (left ? 1 : 0);
            if (dir != 0)
            {
                float acc = pGround ? 1500 : 1000;
                if (Math.Sign(pvx) != Math.Sign(dir) && pvx != 0) acc *= 2.2f;      // quick turn
                pvx += dir * acc * RDt; if (Math.Abs(pvx) > max) pvx = Math.Sign(pvx) * Math.Max(max, Math.Abs(pvx) - 900 * RDt);
                pLeft = dir < 0;
            }
            else { float fr = (pGround ? 1700 : 350) * RDt; pvx = Math.Abs(pvx) <= fr ? 0 : pvx - Math.Sign(pvx) * fr; }

            // jumping: a little grace after leaving a ledge, and a jump pressed just before landing still counts
            pCoyote = pGround ? 0.09f : pCoyote - RDt;
            pJumpBuf -= RDt;
            if (pJumpBuf > 0 && pCoyote > 0)
            {
                pvy = -(760 + Math.Abs(pvx) * 0.1f); pJumpBuf = 0; pCoyote = 0; pGround = false; rider = null;
                HatabaSound.Move("jump");
            }
            if (!jumpHeld && pvy < -260) pvy = -260;                                 // let go early = a shorter hop
            pvy = Math.Min(760, pvy + RGrav * RDt);

            MoveX(pvx * RDt + carryX);
            float prevBottom = py + RPH;
            pGround = false; rider = null;
            MoveY(pvy * RDt);
            if (pvy >= 0)
                foreach (var m in lv.Movers)
                    if (prevBottom <= m.Y + 6 && py + RPH >= m.Y && px + RPW > m.X + 2 && px < m.X + m.W - 2)
                    { py = m.Y - RPH; pvy = 0; pGround = true; rider = m; }
            if (pGround) runCombo = 0;

            if (py > RRows * RT + 60) { Die(); return; }
            if (lv.Check >= 0 && !runCheck && px > lv.Check * RT)
            { runCheck = true; HatabaSound.Mood(HatabaMood.Love); Text3("Checkpoint!", lv.Check * RT + 16, (lv.Top(lv.Check) - 3) * RT, Color.Gold); Sparks(lv.Check * RT + 16, (lv.Top(lv.Check) - 2) * RT, 12); }

            // tartar spikes
            for (int tx = (int)Math.Floor(px / RT); tx <= (int)Math.Floor((px + RPW - 1) / RT); tx++)
                for (int ty = (int)Math.Floor(py / RT); ty <= (int)Math.Floor((py + RPH - 1) / RT); ty++)
                    if (tx >= 0 && tx < lv.W && ty >= 0 && ty < RRows && lv.M[tx, ty] == 'x' && py + RPH > ty * RT + 14) Hurt();
            if (runPhase != "play") return;

            // toothbrushes and the mint shield
            foreach (var it in lv.Items)
            {
                if (it.Got) continue;
                if (it.Rise < 1) { it.Rise = Math.Min(1, it.Rise + 0.05f); continue; }
                float iy = it.Y;
                if (px < it.X + 9 && px + RPW > it.X - 9 && py < iy + 11 && py + RPH > iy - 11)
                {
                    it.Got = true;
                    if (it.Kind == 0) { GotBrush(it.X, iy); }
                    else
                    {
                        runScore += 200; Text3(pShield ? "+200" : "Mint shield!", it.X, iy - 20, Color.FromArgb(120, 240, 190));
                        pShield = true; HatabaSound.Mood(HatabaMood.Love); Sparks(it.X, iy, 14);
                    }
                }
            }

            StepMobs(prevBottom, jumpHeld);
            if (runPhase != "play") return;

            // the golden tooth
            var goal = new RectangleF(lv.Goal * RT, (lv.Top(lv.Goal) - 3) * RT, 2 * RT, 3 * RT);
            if (goal.IntersectsWith(new RectangleF(px, py, RPW, RPH)))
            {
                int secs = runFrames / 60, bonus = Math.Max(0, 200 - secs) * 5;
                runScore += 1000 + bonus; runPhase = "clear"; runPhaseT = 0; pvx = 0;
                Text3("+" + (1000 + bonus), px, py - 30, Color.Gold);
                HatabaSound.Mood(HatabaMood.Party);
            }

            // the camera follows him
            float target = px + RPW / 2 - viewW * 0.42f, maxCam = Math.Max(0, lv.W * RT - viewW);
            camX += (Math.Max(0, Math.Min(maxCam, target)) - camX) * 0.18f;
        }

        void MoveMovers()
        {
            if (lv == null) return;
            foreach (var m in lv.Movers)
            {
                float ox = m.X, oy = m.Y;
                m.Ph += RDt * m.Speed;
                float k = (float)(Math.Sin(m.Ph) * 0.5 + 0.5) * m.Range;
                if (m.Vertical) m.Y = m.Y0 - k; else m.X = m.X0 + k;
                m.Dx = m.X - ox; m.Dy = m.Y - oy;
            }
        }

        void MoveX(float dx)
        {
            px += dx;
            int y0 = (int)Math.Floor(py / RT), y1 = (int)Math.Floor((py + RPH - 0.01f) / RT);
            if (dx > 0)
            {
                int tx = (int)Math.Floor((px + RPW - 0.01f) / RT);
                for (int y = y0; y <= y1; y++) if (lv.Solid(tx, y)) { px = tx * RT - RPW; pvx = 0; break; }
            }
            else if (dx < 0)
            {
                int tx = (int)Math.Floor(px / RT);
                for (int y = y0; y <= y1; y++) if (lv.Solid(tx, y)) { px = (tx + 1) * RT; pvx = 0; break; }
            }
        }

        void MoveY(float dy)
        {
            py += dy;
            int x0 = (int)Math.Floor(px / RT), x1 = (int)Math.Floor((px + RPW - 0.01f) / RT);
            if (dy > 0)
            {
                int ty = (int)Math.Floor((py + RPH - 0.01f) / RT);
                for (int x = x0; x <= x1; x++) if (lv.Solid(x, ty)) { py = ty * RT - RPH; pvy = 0; pGround = true; break; }
            }
            else if (dy < 0)
            {
                int ty = (int)Math.Floor(py / RT), mid = (int)Math.Floor((px + RPW / 2) / RT), hit = -1;
                if (lv.Solid(mid, ty)) hit = mid; else for (int x = x0; x <= x1; x++) if (lv.Solid(x, ty)) { hit = x; break; }
                if (hit >= 0) { py = (ty + 1) * RT; pvy = 40; Bump(hit, ty); }
            }
        }

        /// <summary>He bonked a block from below: a gift box gives a toothbrush or a mint shield, and a bug standing on top flies off.</summary>
        void Bump(int x, int y)
        {
            if (x < 0 || x >= lv.W || y < 0 || y >= RRows) return;
            bumped[x * 100 + y] = 0;
            if (lv.M[x, y] == '?')
            {
                lv.M[x, y] = 'E'; int what; lv.Boxes.TryGetValue(x * 100 + y, out what);
                runScore += 20;
                if (what == 1) { lv.Items.Add(new RItem { Kind = 1, X = x * RT + RT / 2f, Y = (y - 1) * RT + RT / 2f, Rise = 0 }); HatabaSound.Mood(HatabaMood.Wave); }
                else { GotBrush(x * RT + RT / 2f, y * RT - 8); fx.Add(new RFx { Kind = 1, X = x * RT + RT / 2f, Y = y * RT - 10, Vy = -260, Life = 26 }); }
            }
            else HatabaSound.Move("default");
            foreach (var m in lv.Mobs)
                if (!m.Dead && m.Kind != 1 && Math.Abs(m.Y + m.H - y * RT) < 6 && m.X + m.W > x * RT && m.X < (x + 1) * RT)
                { m.Dead = true; m.Flipped = true; m.Vy = -380; m.DeadT = 0; runScore += 100; Text3("+100", m.X, m.Y - 10, Color.White); }
        }

        void StepMobs(float prevBottom, bool jumpHeld)
        {
            var me = new RectangleF(px + 2, py + 2, RPW - 4, RPH - 2);
            foreach (var m in lv.Mobs)
            {
                if (!m.Awake) { if (m.X < camX + viewW + 48) m.Awake = true; else continue; }
                if (m.Dead)
                {
                    m.DeadT++;
                    if (m.Flipped) { m.Vy += RGrav * RDt; m.Y += m.Vy * RDt; }
                    continue;
                }
                if (m.Kind == 1)
                {
                    m.Ph += RDt * 2.4f; m.X += m.Vx * RDt; m.Y = m.Y0 + (float)Math.Sin(m.Ph) * 36;
                    if (m.X < camX - 200) m.Dead = true;
                }
                else
                {
                    // walk, turn at walls and at the edge of whatever he's on
                    float nx = m.X + m.Vx * RDt;
                    if (MobHits(nx, m.Y, m)) m.Vx = -m.Vx; else m.X = nx;
                    if (m.Ground)
                    {
                        float fx0 = m.Vx > 0 ? m.X + m.W + 1 : m.X - 1;
                        if (!lv.Solid((int)Math.Floor(fx0 / RT), (int)Math.Floor((m.Y + m.H + 2) / RT))) m.Vx = -m.Vx;
                    }
                    m.Vy = Math.Min(700, m.Vy + RGrav * RDt);
                    float ny = m.Y + m.Vy * RDt; m.Ground = false;
                    if (MobHits(m.X, ny, m)) { if (m.Vy > 0) { m.Y = (float)Math.Floor((ny + m.H) / RT) * RT - m.H; m.Ground = true; } m.Vy = 0; }
                    else m.Y = ny;
                    if (m.Y > RRows * RT + 80) m.Dead = true;
                }
                var r = new RectangleF(m.X, m.Y, m.W, m.H);
                if (!r.IntersectsWith(me)) continue;
                bool stomp = m.Kind != 2 && pvy > 0 && prevBottom <= m.Y + m.H * 0.6f;
                if (stomp)
                {
                    m.Dead = true; m.DeadT = 0; m.Flipped = m.Kind == 1; m.Vy = 0;
                    runCombo++; int pts = 100 * (1 << Math.Min(3, runCombo - 1)); runScore += pts;
                    Text3("+" + pts, m.X, m.Y - 12, Color.White); Sparks(m.X + m.W / 2, m.Y, 6);
                    pvy = jumpHeld ? -640 : -380; py = m.Y - RPH;
                    HatabaSound.Mood(HatabaMood.Happy);
                }
                else Hurt();
                if (runPhase != "play") return;
            }
            lv.Mobs.RemoveAll(m => m.Dead && (m.Flipped ? m.Y > RRows * RT + 100 : m.DeadT > 30));
        }

        bool MobHits(float x, float y, RMob m)
        {
            int x0 = (int)Math.Floor(x / RT), x1 = (int)Math.Floor((x + m.W - 0.01f) / RT), y0 = (int)Math.Floor(y / RT), y1 = (int)Math.Floor((y + m.H - 0.01f) / RT);
            for (int tx = x0; tx <= x1; tx++) for (int ty = y0; ty <= y1; ty++) if (lv.Solid(tx, ty)) return true;
            return false;
        }

        void GotBrush(float x, float y)
        {
            runBrushes++; runScore += 10; HatabaSound.Move("peek");
            if (runBrushes % RBrushLife == 0) { runLives++; Text3("+1 life ♥", x, y - 24, Color.FromArgb(255, 120, 150)); HatabaSound.Mood(HatabaMood.Party); }
            Sparks(x, y, 4);
        }

        void Hurt()
        {
            if (runHurtT > 0 || runPhase != "play") return;
            if (pShield) { pShield = false; runHurtT = 90; HatabaSound.Mood(HatabaMood.Sweat); Text3("My mint shield!", px - 20, py - 26, Color.FromArgb(120, 240, 190)); return; }
            Die();
        }

        void Die()
        {
            if (runPhase != "play") return;
            runLives--; runPhase = "dying"; runPhaseT = 0; pvy = -480; pvx = 0; rider = null;
            HatabaSound.Sad();
        }

        void RunOver(bool won)
        {
            runPhase = won ? "won" : "over"; game = "run-end"; runPhaseT = 0;
            var S = Settings.Current; bool best = S != null && runScore > S.HatabaBestRun;
            if (best) { S.HatabaBestRun = runScore; S.Save(); }
            runBest = best;
            if (won) HatabaSound.Mood(HatabaMood.Party); else HatabaSound.Sad();
            AgainButtons(StartRun);
        }
        bool runBest;

        void Text3(string s, float x, float y, Color c) { fx.Add(new RFx { Kind = 0, X = x, Y = y, Vy = -40, Life = 60, Text = s, C = c }); }
        void Sparks(float x, float y, int n) { for (int i = 0; i < n; i++) { double a = rnd.NextDouble() * Math.PI * 2; float sp = 60 + rnd.Next(120); fx.Add(new RFx { Kind = 2, X = x, Y = y, Vx = (float)Math.Cos(a) * sp, Vy = (float)Math.Sin(a) * sp, Life = 22 + rnd.Next(12), C = Color.FromArgb(255, 240, 150) }); } }
        static readonly Color[] confetti = { Color.Gold, Color.FromArgb(255, 120, 150), Color.FromArgb(110, 200, 255), Color.FromArgb(120, 230, 150), Color.White };
        void Confetti(float x, float y, int n) { for (int i = 0; i < n; i++) fx.Add(new RFx { Kind = 3, X = x + rnd.Next(-120, 120), Y = y - rnd.Next(60), Vx = rnd.Next(-60, 60), Vy = -rnd.Next(80, 220), Life = 70, C = confetti[rnd.Next(confetti.Length)] }); }

        // ---------------------------------------------------------------- drawing
        static readonly Font rHud = new Font("Segoe UI Semibold", 13f), rBig = new Font("Segoe UI Semibold", 30f), rMid = new Font("Segoe UI", 14f),
                             rSmall = new Font("Segoe UI Semibold", 8f), rAr = new Font("Segoe UI", 15f, FontStyle.Bold), rArBig = new Font("Segoe UI", 40f, FontStyle.Bold);

        static void Palette(int theme, out Color top, out Color body, out Color dark, out Color dot)
        {
            if (theme == 1) { top = Color.FromArgb(150, 132, 172); body = Color.FromArgb(92, 78, 112); dark = Color.FromArgb(52, 43, 66); dot = Color.FromArgb(118, 103, 140); }
            else if (theme == 2) { top = Color.FromArgb(255, 246, 250); body = Color.FromArgb(246, 148, 188); dark = Color.FromArgb(206, 96, 146); dot = Color.FromArgb(255, 212, 228); }
            else { top = Color.FromArgb(255, 196, 208); body = Color.FromArgb(230, 118, 144); dark = Color.FromArgb(180, 74, 104); dot = Color.FromArgb(246, 158, 178); }
        }

        /// <summary>The ground, blocks and spikes of a level drawn once into one long picture; only the visible part is copied each frame.</summary>
        static Bitmap Bake(RLevel L)
        {
            var b = new Bitmap(L.W * RT, RRows * RT, PixelFormat.Format32bppPArgb);
            Color top, body, dark, dot; Palette(L.Index, out top, out body, out dark, out dot);
            using (var g = Graphics.FromImage(b))
            using (var bTop = new SolidBrush(top)) using (var bBody = new SolidBrush(body)) using (var bDot = new SolidBrush(dot))
            using (var pDark = new Pen(dark, 2)) using (var bDark = new SolidBrush(dark))
            using (var enamel = new SolidBrush(Color.FromArgb(250, 250, 244))) using (var enamelEdge = new Pen(Color.FromArgb(160, 162, 176), 2)) using (var groove = new Pen(Color.FromArgb(205, 205, 214), 2))
            using (var spike = new SolidBrush(Color.FromArgb(222, 196, 120))) using (var spikeEdge = new Pen(Color.FromArgb(140, 108, 56), 2))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int x = 0; x < L.W; x++)
                    for (int y = 0; y < RRows; y++)
                    {
                        char c = L.M[x, y]; float X = x * RT, Y = y * RT;
                        if (c == '#')
                        {
                            g.FillRectangle(bBody, X, Y, RT, RT);
                            if (((x * 7 + y * 13) % 5) == 0) g.FillEllipse(bDot, X + 8, Y + 12, 7, 5);
                            if (((x * 11 + y * 3) % 7) == 0) g.FillEllipse(bDot, X + 20, Y + 22, 5, 4);
                            bool openUp = y > 0 && L.M[x, y - 1] != '#' && !(L.Index == 1 && y <= 1), openDown = y < RRows - 1 && L.M[x, y + 1] != '#';
                            if (openUp)
                            {
                                g.FillRectangle(bTop, X, Y, RT, 9);
                                for (int k = 0; k < 4; k++) g.FillEllipse(bTop, X + k * 8 - 1, Y + 5, 10, 8);
                                g.DrawLine(pDark, X, Y + 1, X + RT, Y + 1);
                            }
                            if (openDown) { g.FillRectangle(bTop, X, Y + RT - 7, RT, 7); g.DrawLine(pDark, X, Y + RT - 1, X + RT, Y + RT - 1); }
                            if (x == 0 || L.M[x - 1, y] != '#') g.DrawLine(pDark, X + 1, Y, X + 1, Y + RT);
                            if (x == L.W - 1 || L.M[x + 1, y] != '#') g.DrawLine(pDark, X + RT - 1, Y, X + RT - 1, Y + RT);
                        }
                        else if (c == '=')
                        {
                            using (var p = Rounded(new RectangleF(X + 1, Y + 1, RT - 2, RT - 2), 7)) { g.FillPath(enamel, p); g.DrawPath(enamelEdge, p); }
                            g.DrawArc(groove, X + 8, Y + 8, RT - 16, 12, 20, 140);
                            g.FillEllipse(Brushes.White, X + 6, Y + 5, 8, 5);
                        }
                        else if (c == 'x')
                        {
                            for (int k = 0; k < 3; k++)
                            {
                                var tri = new[] { new PointF(X + k * 10.6f + 1, Y + RT), new PointF(X + k * 10.6f + 5.3f, Y + 12 + (k == 1 ? -4 : 0)), new PointF(X + k * 10.6f + 9.6f, Y + RT) };
                                g.FillPolygon(spike, tri); g.DrawPolygon(spikeEdge, tri);
                            }
                        }
                    }
            }
            return b;
        }

        static GraphicsPath Rounded(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        void PaintRun(Graphics g)
        {
            var a = board.ClientRectangle; if (lv == null || a.Width < 50 || a.Height < 100) return;
            const int hud = 44;
            float sc = (a.Height - hud) / (float)(RRows * RT);
            viewW = a.Width / sc;
            PaintSky(g, a, hud, sc);

            var st = g.Save();
            float cx = (float)Math.Round(camX * sc) / sc;
            g.TranslateTransform(0, hud); g.ScaleTransform(sc, sc); g.TranslateTransform(-cx, 0);
            g.SetClip(new RectangleF(cx, 0, viewW + 1, RRows * RT));

            // floss ropes behind everything
            using (var rope = new Pen(Color.FromArgb(150, 255, 255, 255), 1.5f))
                foreach (var m in lv.Movers) if (m.X + m.W > cx - 10 && m.X < cx + viewW + 10) { g.DrawLine(rope, m.X + 4, 0, m.X + 4, m.Y); g.DrawLine(rope, m.X + m.W - 4, 0, m.X + m.W - 4, m.Y); }

            if (bake != null)
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
                float sx = Math.Max(0, cx), sw = Math.Min(bake.Width - sx, viewW + 2);
                if (sw > 0) g.DrawImage(bake, new RectangleF(sx, 0, sw, RRows * RT), new RectangleF(sx, 0, sw, RRows * RT), GraphicsUnit.Pixel);
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int x0 = Math.Max(0, (int)(cx / RT) - 1), x1 = Math.Min(lv.W - 1, (int)((cx + viewW) / RT) + 1);
            for (int x = x0; x <= x1; x++)
                for (int y = 0; y < RRows; y++)
                {
                    char c = lv.M[x, y]; if (c != '?' && c != 'E') continue;
                    int bt; float lift = bumped.TryGetValue(x * 100 + y, out bt) ? (float)Math.Sin(bt / 10.0 * Math.PI) * 8 : 0;
                    PaintBox(g, x * RT, y * RT - lift, c == '?');
                }

            foreach (var m in lv.Movers) if (m.X + m.W > cx && m.X < cx + viewW) PaintMover(g, m);
            if (lv.Check >= 0) PaintCheck(g, lv.Check * RT, lv.Top(lv.Check) * RT, runCheck);
            PaintGoal(g, lv.Goal * RT, lv.Top(lv.Goal) * RT);
            foreach (var it in lv.Items) if (!it.Got && it.X > cx - 20 && it.X < cx + viewW + 20) PaintItem(g, it);
            foreach (var m in lv.Mobs) if (m.X + m.W > cx - 20 && m.X < cx + viewW + 20) PaintMob(g, m);
            PaintPlayer(g);
            foreach (var f in fx) PaintFx(g, f);
            g.Restore(st);

            PaintHud(g, a, hud);
            PaintOverlay(g, a, hud);
        }

        void PaintSky(Graphics g, Rectangle a, int hud, float sc)
        {
            int th = lv.Index;
            Color c1 = th == 1 ? Color.FromArgb(24, 18, 34) : th == 2 ? Color.FromArgb(255, 160, 196) : Color.FromArgb(108, 182, 255);
            Color c2 = th == 1 ? Color.FromArgb(62, 46, 74) : th == 2 ? Color.FromArgb(255, 222, 176) : Color.FromArgb(206, 236, 255);
            using (var sky = new LinearGradientBrush(new Rectangle(0, hud - 1, a.Width, a.Height - hud + 2), c1, c2, 90f)) g.FillRectangle(sky, 0, hud, a.Width, a.Height - hud);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float ground = a.Height - 2 * RT * sc;
            if (th == 0)
            {
                // far-off giant teeth for hills, and slow clouds
                float off = camX * sc * 0.25f;
                using (var far = new SolidBrush(Color.FromArgb(235, 246, 255)))
                using (var farEdge = new Pen(Color.FromArgb(190, 214, 236), 3))
                    for (int i = -1; i < a.Width / 360 + 2; i++)
                    {
                        float x = i * 360 - off % 360; var r = new RectangleF(x + 40, ground - 230 * sc / 1.7f, 200 * sc / 1.7f, 260 * sc / 1.7f);
                        using (var p = ToothPath(r)) { g.FillPath(far, p); g.DrawPath(farEdge, p); }
                    }
                float coff = camX * sc * 0.1f + runClock.ElapsedMilliseconds * 0.01f;
                using (var cl = new SolidBrush(Color.FromArgb(235, 255, 255, 255)))
                    for (int i = -1; i < a.Width / 420 + 2; i++)
                    {
                        float x = i * 420 - coff % 420, y = hud + 60 + (i & 1) * 50;
                        g.FillEllipse(cl, x, y, 120, 40); g.FillEllipse(cl, x + 30, y - 22, 70, 50); g.FillEllipse(cl, x + 70, y - 8, 70, 40);
                    }
            }
            else if (th == 1)
            {
                float off = camX * sc * 0.3f;
                using (var st = new SolidBrush(Color.FromArgb(46, 36, 58)))
                    for (int i = -1; i < a.Width / 90 + 2; i++)
                    {
                        float x = i * 90 - off % 90, h = 50 + ((i * 37 + 1000) % 5) * 22;
                        g.FillPolygon(st, new[] { new PointF(x, hud), new PointF(x + 44, hud + h), new PointF(x + 88, hud) });
                    }
                using (var glow = new SolidBrush(Color.FromArgb(120, 140, 255, 200)))
                    for (int i = 0; i < 30; i++)
                    {
                        float x = ((i * 173 + 50) - camX * sc * 0.5f) % (a.Width + 100); if (x < 0) x += a.Width + 100;
                        float y = hud + 100 + (i * 97) % Math.Max(1, (int)(ground - hud - 140));
                        float s = 3 + (float)Math.Sin(runClock.ElapsedMilliseconds / 400.0 + i) * 1.5f;
                        g.FillEllipse(glow, x, y, s, s);
                    }
            }
            else
            {
                using (var sun = new SolidBrush(Color.FromArgb(200, 255, 250, 220))) g.FillEllipse(sun, a.Width * 0.7f, hud + 40, 120, 120);
                float off = camX * sc * 0.25f;
                using (var pink = new SolidBrush(Color.FromArgb(255, 196, 220))) using (var white = new SolidBrush(Color.FromArgb(255, 250, 252)))
                    for (int i = -1; i < a.Width / 300 + 2; i++)
                    {
                        float x = i * 300 - off % 300, h = 220 + (i & 1) * 70;
                        var tri = new[] { new PointF(x, ground), new PointF(x + 150, ground - h), new PointF(x + 300, ground) };
                        g.FillPolygon(pink, tri);
                        g.FillPolygon(white, new[] { new PointF(x + 150 - 34, ground - h + 50), new PointF(x + 150, ground - h), new PointF(x + 150 + 34, ground - h + 50), new PointF(x + 150 + 12, ground - h + 40), new PointF(x + 150, ground - h + 54), new PointF(x + 150 - 12, ground - h + 40) });
                    }
            }
        }

        static void PaintBox(Graphics g, float x, float y, bool full)
        {
            using (var p = Rounded(new RectangleF(x + 1, y + 1, RT - 2, RT - 2), 5))
            using (var fill = new SolidBrush(full ? Color.FromArgb(250, 196, 58) : Color.FromArgb(168, 140, 112)))
            using (var edge = new Pen(full ? Color.FromArgb(176, 112, 20) : Color.FromArgb(110, 88, 66), 2))
            { g.FillPath(fill, p); g.DrawPath(edge, p); }
            if (full)
            {
                // a gift ribbon and a twinkling sparkle
                using (var rib = new SolidBrush(Color.FromArgb(230, 70, 110))) { g.FillRectangle(rib, x + RT / 2f - 3, y + 2, 6, RT - 4); }
                float s = 6 + (float)Math.Sin(Environment.TickCount / 180.0) * 2;
                float cx = x + RT / 2f, cy = y + RT / 2f;
                g.FillPolygon(Brushes.White, new[] { new PointF(cx, cy - s), new PointF(cx + 2, cy - 2), new PointF(cx + s, cy), new PointF(cx + 2, cy + 2), new PointF(cx, cy + s), new PointF(cx - 2, cy + 2), new PointF(cx - s, cy), new PointF(cx - 2, cy - 2) });
            }
            else using (var dot = new SolidBrush(Color.FromArgb(110, 88, 66))) { g.FillEllipse(dot, x + 5, y + 5, 4, 4); g.FillEllipse(dot, x + RT - 9, y + 5, 4, 4); g.FillEllipse(dot, x + 5, y + RT - 9, 4, 4); g.FillEllipse(dot, x + RT - 9, y + RT - 9, 4, 4); }
        }

        static void PaintMover(Graphics g, RMover m)
        {
            using (var p = Rounded(new RectangleF(m.X, m.Y, m.W, 12), 5))
            using (var fill = new SolidBrush(Color.FromArgb(250, 252, 255))) using (var edge = new Pen(Color.FromArgb(120, 190, 170), 2))
            { g.FillPath(fill, p); g.DrawPath(edge, p); }
            using (var stripe = new Pen(Color.FromArgb(120, 210, 180), 2)) for (float x = m.X + 8; x < m.X + m.W - 6; x += 10) g.DrawLine(stripe, x, m.Y + 3, x + 4, m.Y + 9);
        }

        static void PaintCheck(Graphics g, float x, float groundY, bool got)
        {
            // a rinse cup with a toothbrush; the brush turns gold once he passes
            var cup = new RectangleF(x + 6, groundY - 26, 20, 26);
            using (var c = new SolidBrush(Color.FromArgb(120, 200, 255))) using (var e = new Pen(Color.FromArgb(40, 110, 170), 2))
            { g.FillRectangle(c, cup); g.DrawRectangle(e, cup.X, cup.Y, cup.Width, cup.Height); }
            using (var h = new Pen(got ? Color.Gold : Color.FromArgb(240, 90, 120), 4)) g.DrawLine(h, x + 14, groundY - 20, x + 18, groundY - 58);
            using (var head = new SolidBrush(Color.White)) g.FillRectangle(head, x + 15, groundY - 66, 7, 10);
            if (got) using (var gl = new SolidBrush(Color.FromArgb(70, 255, 220, 120))) g.FillEllipse(gl, x - 4, groundY - 80, 40, 40);
        }

        void PaintGoal(Graphics g, float x, float groundY)
        {
            var ped = new RectangleF(x + 4, groundY - 18, RT * 2 - 8, 18);
            using (var pb = new SolidBrush(Color.FromArgb(120, 90, 170))) using (var pe = new Pen(Color.FromArgb(70, 50, 110), 2)) { g.FillRectangle(pb, ped); g.DrawRectangle(pe, ped.X, ped.Y, ped.Width, ped.Height); }
            float bob = (float)Math.Sin(runClock.ElapsedMilliseconds / 300.0) * 3;
            var r = new RectangleF(x + 6, groundY - 92 + bob, RT * 2 - 12, 70);
            using (var glow = new SolidBrush(Color.FromArgb(60, 255, 220, 100))) g.FillEllipse(glow, r.X - 16, r.Y - 14, r.Width + 32, r.Height + 28);
            using (var p = ToothPath(r))
            using (var gold = new LinearGradientBrush(r, Color.FromArgb(255, 236, 140), Color.FromArgb(220, 160, 30), 60f))
            using (var e = new Pen(Color.FromArgb(150, 100, 10), 2.5f)) { g.FillPath(gold, p); g.DrawPath(e, p); }
            g.FillEllipse(Brushes.White, r.X + 12, r.Y + 14, 10, 7);
            double tt = runClock.ElapsedMilliseconds / 250.0;
            for (int i = 0; i < 3; i++)
            {
                float sx = r.X + (float)(Math.Cos(tt + i * 2.1) * 34 + r.Width / 2), sy = r.Y + (float)(Math.Sin(tt * 1.3 + i * 2.1) * 30 + r.Height / 2), s = 4;
                g.FillPolygon(Brushes.White, new[] { new PointF(sx, sy - s), new PointF(sx + 1, sy - 1), new PointF(sx + s, sy), new PointF(sx + 1, sy + 1), new PointF(sx, sy + s), new PointF(sx - 1, sy + 1), new PointF(sx - s, sy), new PointF(sx - 1, sy - 1) });
            }
        }

        void PaintItem(Graphics g, RItem it)
        {
            float y = it.Y + (1 - it.Rise) * RT, x = it.X;
            if (it.Kind == 1)
            {
                // the mint shield: a round mint with a green swirl
                using (var glow = new SolidBrush(Color.FromArgb(70, 120, 240, 190))) g.FillEllipse(glow, x - 15, y - 15, 30, 30);
                g.FillEllipse(Brushes.White, x - 10, y - 10, 20, 20);
                using (var sw = new Pen(Color.FromArgb(40, 180, 120), 3)) { g.DrawArc(sw, x - 7, y - 7, 14, 14, 0, 200); g.DrawArc(sw, x - 3, y - 3, 6, 6, 180, 200); }
                using (var e = new Pen(Color.FromArgb(40, 150, 100), 1.5f)) g.DrawEllipse(e, x - 10, y - 10, 20, 20);
                return;
            }
            PaintBrushIcon(g, x, y + (float)Math.Sin(runClock.ElapsedMilliseconds / 260.0 + x) * 2, (float)Math.Abs(Math.Cos(runClock.ElapsedMilliseconds / 300.0 + x * 0.05)));
        }

        static readonly Color[] brushCols = { Color.FromArgb(70, 150, 255), Color.FromArgb(255, 110, 150), Color.FromArgb(90, 200, 130), Color.FromArgb(255, 190, 60) };
        static void PaintBrushIcon(Graphics g, float x, float y, float spin)
        {
            var st = g.Save();
            g.TranslateTransform(x, y); g.ScaleTransform(Math.Max(0.25f, spin), 1); g.RotateTransform(-30);
            using (var h = new SolidBrush(brushCols[(int)Math.Abs(x / RT) % brushCols.Length])) g.FillRectangle(h, -2.5f, -4, 5, 16);
            g.FillRectangle(Brushes.White, -3.5f, -13, 7, 9);
            using (var br = new Pen(Color.FromArgb(150, 200, 230), 1)) for (int k = 0; k < 3; k++) g.DrawLine(br, -3, -12 + k * 3, 3, -12 + k * 3);
            using (var e = new Pen(Color.FromArgb(40, 40, 60), 1)) g.DrawRectangle(e, -3.5f, -13, 7, 9);
            g.Restore(st);
        }

        void PaintMob(Graphics g, RMob m)
        {
            var st = g.Save();
            float cx = m.X + m.W / 2, cy = m.Y + m.H / 2;
            g.TranslateTransform(cx, cy);
            if (m.Dead && m.Flipped) g.ScaleTransform(1, -1);
            bool squash = m.Dead && !m.Flipped;
            if (squash) { g.TranslateTransform(0, m.H / 2 - 4); g.ScaleTransform(1.2f, 0.3f); }
            int t2 = runFrames;
            if (m.Kind == 0)
            {
                using (var body = new SolidBrush(Color.FromArgb(70, 170, 70))) g.FillEllipse(body, -13, -9, 26, 20);
                using (var leg = new Pen(Color.FromArgb(38, 30, 28), 2))
                    for (int k = -1; k <= 1; k++) { float o = ((t2 / 6 + k) & 1) == 0 ? 3 : -3; g.DrawLine(leg, k * 7, 4, k * 7 + o, 10); }
                float ex = m.Vx < 0 ? -2 : 2;
                g.FillEllipse(Brushes.White, -8 + ex, -6, 7, 7); g.FillEllipse(Brushes.White, 1 + ex, -6, 7, 7);
                g.FillEllipse(Brushes.Black, -6 + ex * 1.5f, -4, 3, 3); g.FillEllipse(Brushes.Black, 3 + ex * 1.5f, -4, 3, 3);
                using (var ant = new Pen(Color.FromArgb(38, 30, 28), 2)) { g.DrawLine(ant, -4, -8, -7, -14); g.DrawLine(ant, 4, -8, 7, -14); }
            }
            else if (m.Kind == 1)
            {
                // a flying sugar cube with a frown
                float flap = ((t2 / 4) & 1) == 0 ? -6 : 2;
                using (var wing = new SolidBrush(Color.FromArgb(200, 255, 255, 255))) { g.FillEllipse(wing, -20, -10 + flap, 12, 8); g.FillEllipse(wing, 8, -10 + flap, 12, 8); }
                using (var p = Rounded(new RectangleF(-11, -11, 22, 22), 4))
                using (var f = new SolidBrush(Color.FromArgb(255, 236, 244))) using (var e = new Pen(Color.FromArgb(220, 120, 160), 2)) { g.FillPath(f, p); g.DrawPath(e, p); }
                using (var grain = new SolidBrush(Color.FromArgb(240, 180, 205))) { g.FillRectangle(grain, -7, 5, 2, 2); g.FillRectangle(grain, 4, 6, 2, 2); g.FillRectangle(grain, -2, -8, 2, 2); }
                g.FillEllipse(Brushes.Black, -6, -4, 4, 4); g.FillEllipse(Brushes.Black, 2, -4, 4, 4);
                using (var brow = new Pen(Color.Black, 1.5f)) { g.DrawLine(brow, -7, -7, -2, -5); g.DrawLine(brow, 7, -7, 2, -5); g.DrawArc(brow, -4, 3, 8, 5, 200, 140); }
            }
            else
            {
                // spiky plaque: don't jump on him
                using (var sp = new SolidBrush(Color.FromArgb(150, 120, 50)))
                    for (int k = 0; k < 7; k++)
                    {
                        double an = Math.PI + k * Math.PI / 6 + (t2 % 20 < 10 ? 0.05 : -0.05);
                        g.FillPolygon(sp, new[] { new PointF((float)Math.Cos(an - 0.25) * 10, (float)Math.Sin(an - 0.25) * 9 + 2), new PointF((float)Math.Cos(an) * 18, (float)Math.Sin(an) * 16 + 2), new PointF((float)Math.Cos(an + 0.25) * 10, (float)Math.Sin(an + 0.25) * 9 + 2) });
                    }
                using (var body = new SolidBrush(Color.FromArgb(214, 190, 100))) g.FillEllipse(body, -13, -8, 26, 19);
                g.FillEllipse(Brushes.White, -7, -3, 6, 6); g.FillEllipse(Brushes.White, 1, -3, 6, 6);
                g.FillEllipse(Brushes.DarkRed, -5, -1, 3, 3); g.FillEllipse(Brushes.DarkRed, 3, -1, 3, 3);
            }
            g.Restore(st);
        }

        void PaintPlayer(Graphics g)
        {
            if (runHurtT > 0 && (runHurtT / 4) % 2 == 0) return;
            string face = runPhase == "dying" ? "sad" : runPhase == "clear" || runPhase == "won" ? "party" : !pGround ? "shock" : null;
            bool moving = Math.Abs(pvx) > 20 && pGround;
            float bob = runPhase == "clear" ? (runPhaseT / 6) % 2 * 2 : moving ? (runFrames / (Math.Abs(pvx) > 220 ? 3 : 5)) % 2 : 0;
            var r = new RectangleF(px + RPW / 2 - HatabaArt.CW / 2f, py + RPH + 2 - HatabaArt.CH, HatabaArt.CW, HatabaArt.CH);
            if (pShield) using (var sh = new SolidBrush(Color.FromArgb(60 + (int)(Math.Sin(runFrames / 6.0) * 25), 120, 240, 190))) g.FillEllipse(sh, px - 10, py - 12, RPW + 20, RPH + 18);
            HatabaArt.Draw(g, r, HatabaMood.Happy, runFrames % 180 < 6, new PointF(pLeft ? -1 : 1, 0), bob, 0, false, HatabaWardrobe.Now(), pLeft, face, false);
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }

        void PaintFx(Graphics g, RFx f)
        {
            int alpha = Math.Max(0, Math.Min(255, 255 - f.T * 255 / Math.Max(1, f.Life)));
            if (f.Kind == 0)
                using (var b = new SolidBrush(Color.FromArgb(alpha, f.C))) using (var sh = new SolidBrush(Color.FromArgb(alpha / 2, 0, 0, 0)))
                { g.DrawString(f.Text, rSmall, sh, f.X + 1, f.Y + 1); g.DrawString(f.Text, rSmall, b, f.X, f.Y); }
            else if (f.Kind == 1) PaintBrushIcon(g, f.X, f.Y, 1);
            else using (var b = new SolidBrush(Color.FromArgb(alpha, f.C))) { float s = f.Kind == 3 ? 4 : 3; g.FillRectangle(b, f.X - s / 2, f.Y - s / 2, s, f.Kind == 3 ? s * 1.6f : s); }
        }

        void PaintHud(Graphics g, Rectangle a, int hud)
        {
            using (var bar = new SolidBrush(Color.FromArgb(28, 22, 40))) g.FillRectangle(bar, 0, 0, a.Width, hud);
            using (var line = new Pen(Theme.Gold, 2)) g.DrawLine(line, 0, hud - 1, a.Width, hud - 1);
            Rtl(g, "سوبر حطبة", rAr, Theme.Gold, new RectangleF(12, 8, 120, 30));
            using (var w = new SolidBrush(Color.White)) using (var dim = new SolidBrush(Color.FromArgb(190, 190, 210)))
            {
                g.DrawString("Super Hataba", rHud, dim, 124, 11);
                g.DrawString((runLevel + 1) + "/3  " + runNames[runLevel], rHud, w, 260, 11);
                g.DrawString("Score " + runScore.ToString("000000"), rHud, w, a.Width - 470, 11);
                PaintBrushIcon(g, a.Width - 300, 24, 1);
                g.DrawString("× " + runBrushes, rHud, w, a.Width - 288, 11);
                using (var heart = new SolidBrush(Color.FromArgb(255, 110, 140))) g.DrawString("♥", rHud, heart, a.Width - 210, 11);
                g.DrawString("× " + Math.Max(0, runLives), rHud, w, a.Width - 190, 11);
                if (pShield) using (var mint = new SolidBrush(Color.FromArgb(120, 240, 190))) g.DrawString("mint", rHud, mint, a.Width - 140, 11);
                g.DrawString((runFrames / 60) + " s", rHud, dim, a.Width - 70, 11);
            }
        }

        void PaintOverlay(Graphics g, Rectangle a, int hud)
        {
            string big = null, small = null; bool title = false;
            if (runPhase == "intro") { title = runLevel == 0; big = "Level " + (runLevel + 1) + " · " + runNames[runLevel]; small = "♥ × " + runLives + "      ← → move · Space jump (hold = higher) · Shift run · P pause · Esc menu"; }
            else if (runPaused) { big = "Paused"; small = "P or Enter to carry on · Esc for the menu"; }
            else if (runPhase == "clear") { big = runLevel < 2 ? "Level clear! ✨" : "The golden tooth! ✨"; small = "Score " + runScore; }
            else if (runPhase == "won") { title = true; big = "You cleaned all three levels! 🎉"; small = "Final score " + runScore + (runBest ? "  ·  new best!" : "") + "   ·   🪥 " + runBrushes; }
            else if (runPhase == "over") { big = "Game over"; small = "Score " + runScore + (runBest ? "  ·  new best!" : "") + "   ·   reached level " + (runLevel + 1); }
            if (big == null) return;
            int top = hud + 40, h = title ? 260 : 150;
            var box = new RectangleF(a.Width / 2f - 330, top + 30, 660, h);
            using (var bg = new SolidBrush(Color.FromArgb(200, 18, 14, 28))) using (var p = Rounded(box, 18)) using (var e = new Pen(Theme.Gold, 2)) { g.FillPath(bg, p); g.DrawPath(e, p); }
            float y = box.Y + 18;
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                if (title)
                {
                    Rtl(g, "سوبر حطبة", rArBig, Theme.Gold, new RectangleF(box.X, y, box.Width, 74), StringAlignment.Center);
                    using (var w = new SolidBrush(Color.White)) g.DrawString("Super Hataba", rMid, w, new RectangleF(box.X, y + 72, box.Width, 30), sf);
                    y += 112;
                }
                using (var w = new SolidBrush(Color.White)) g.DrawString(big, rBig, w, new RectangleF(box.X, y, box.Width, 56), sf);
                using (var d = new SolidBrush(Color.FromArgb(200, 200, 220))) g.DrawString(small, rMid, d, new RectangleF(box.X + 20, y + 58, box.Width - 40, 60), sf);
            }
        }
    }
}
