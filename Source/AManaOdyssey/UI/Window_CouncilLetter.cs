using System;
using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Core;
using ManaOdyssey.Council;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// THE MAGIC COUNCIL'S LETTER: where the colony stands with the Council, opened from the stars' row in the letter
    /// column (<see cref="Letter_Notoriety"/>). The user, 2026-11-08: "Couldn't we make a custom UI letter for our mod ?
    /// like we did with the spell forge the skill trees etc"; on the page's pass 4, "great", then "integrate it in game".
    ///
    /// The look was agreed in AManaOdyssey-Dev/VfxForge/studio/council_letter.html and this is that page drawn by hand: its
    /// layout in its own pixels (the letter at (530, 70) on a 1920 x 1080 stage, scaled to the screen by hand so text stays
    /// pixel-exact), its motion (the letter rises, the stars pop, the seal is stamped). A LOOK CHANGE IS MADE TWICE. Its
    /// pieces are baked from the page's own painting (tools/bake_council.mjs, <see cref="CouncilTex"/>); its words are the
    /// game's (<see cref="GameComponent_Notoriety"/>), read when it opens (the game is paused while it is open).
    /// Where it differs from the page: real portraits, cut round row by row (a GUI image cannot be masked); the NEXT box
    /// grows upward when its text needs a third line; the tinted boxes have square corners; MAGIC COUNCIL is baked
    /// (English only).
    /// </summary>
    public class Window_CouncilLetter : Window
    {
        private const float DesignW = 1920f, DesignH = 1080f, LX = 530f, LY = 70f, LW = 860f, LH = 940f;
        // How much larger than what they are drawn round each piece was baked (council_bake.html).
        private const float CrestBox = 136f / 104f, SealBox = 150f / 110f, FaceBox = 60f, GlowBox = 88f;
        private const float NextBottom = 848f, FaceR = 27f;

        private static readonly Color Ink = C(0x23, 0x26, 0x2e), InkSoft = C(0x57, 0x5a, 0x63), GoldDeep = C(0x7d, 0x5f, 0x22),
            GoldHi = C(0xf4, 0xdc, 0x93), Crimson = C(0x9b, 0x2b, 0x2b), Slate = C(0x3f, 0x6b, 0x5c), RawMana = C(0x4a, 0xba, 0xff),
            Sub = C(0xf3, 0xec, 0xdd, 0.62f), Box = C(120, 90, 40, 0.07f), BoxTop = C(155, 43, 43, 0.07f), Rule = C(125, 95, 34);

        private static Color C(int r, int g, int b, float a = 1f) => new Color(r / 255f, g / 255f, b / 255f, a);

        private static Color Fade(Color c, float a) => new Color(c.r, c.g, c.b, c.a * a);

        private sealed class Mage
        {
            public Pawn pawn;
            public string name, what, share;
            public float stars, nameW;
            public Color color;
        }

        private sealed class Note
        {
            public string badge, when;
            public bool up;
            public float badgeW;
            public List<string> lines;
        }

        // A member of the Council on its page: the five generals and the three elders, the dead among them.
        private sealed class Member
        {
            public Pawn pawn;
            public string name, what, staff, tag;
            public float nameW, tagW;
            public Color color, tagColor;
            public bool dead;
        }

        private readonly CouncilTex tex = CouncilTex.Get();

        // -- What it says, worked out when it opens -------------------------------------------------
        private int stars;
        private string sub, rank, count, wantedHead, latelyHead, warrant, nextK, nextR, fade, closeWord, noneWanted, nothingLately;
        private float warrantW, nextColW, nextX, nextH, nextLH, nextPx, doesPx, doesLH, wantedHeadW, latelyHeadW;
        private List<string> does, next;
        private readonly List<Mage> mages = new List<Mage>();
        private readonly List<Note> notes = new List<Note>();

        // -- The Council's page, popped over the letter by its button (the user, 2026-11-14: "a secondary modal that pops up
        // displaying the whole magic council status") -------------------------------------------------------------------
        private bool statusOpen, disbanded;
        private float statusAt;
        private string councilWord, backWord, statusSub, statusHead, statusCount, statusRule, eldersHead, generalsHead;
        private float eldersHeadW, generalsHeadW;
        private readonly List<Member> elders = new List<Member>(), generals = new List<Member>();

        // -- Where it is ------------------------------------------------------------------------------
        private float s = 1f, SW = DesignW, SH = DesignH, dx, dy, ui = 1f;
        private float lx, ly, A = 1f;
        private Vector2 mouse;
        private float now, lastUpdate, openedAt, firstAt, closeGrow = 1f, councilGrow = 1f, backGrow = 1f, bribeGrow = 1f;
        private bool overClose, overCouncil, overBack, overBribe;
        // Three buttons on the letter's foot since the bribe (2026-11-24): THE COUNCIL, BRIBE, CLOSE.
        private const float CloseX = 660f, CouncilX = 200f, BribeX = 430f, BackX = 430f;
        private string bribeWord;

        public static void Open()
        {
            GameComponent_Notoriety n = GameComponent_Notoriety.Self;
            if (n == null) return;
            // A texture that is not there has been named in the log by Lod: the plain box says the same words.
            if (!CouncilTex.Get().Ready)
            {
                Find.WindowStack.Add(new Dialog_MessageBox(n.Explain(true)));
                return;
            }
            Find.WindowStack.Add(new Window_CouncilLetter(n));
        }

        private Window_CouncilLetter(GameComponent_Notoriety n)
        {
            layer = WindowLayer.Dialog;
            doWindowBackground = false;
            drawShadow = false;
            doCloseX = false;
            doCloseButton = false;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            absorbInputAroundWindow = true;
            forcePause = true;
            preventCameraMotion = true;
            onlyOneOfTypeAllowed = true;
            draggable = false;
            resizeable = false;
            soundAppear = SoundDefOf.TabOpen;
            soundClose = SoundDefOf.TabClose;
            Build(n);
        }

        public override Vector2 InitialSize => new Vector2(UI.screenWidth, UI.screenHeight);

        protected override float Margin => 0f;

        public override void PreOpen()
        {
            base.PreOpen();
            now = lastUpdate = openedAt = firstAt = RealTime.LastRealTime;
            Measure();
        }

        // -- The words --------------------------------------------------------------------------------

        private static string Up(TaggedString t) => t.Resolve().ToUpperInvariant();

        private void Build(GameComponent_Notoriety n)
        {
            stars = n.Stars;
            int at = Mathf.Max(1, stars);
            sub = Up("MO_Letter_Notice".Translate((Faction.OfPlayer?.Name ?? "").Named("COLONY")));
            rank = GameComponent_Notoriety.RankName(at).ToUpperInvariant();
            count = Up("MO_Letter_Count".Translate(stars.Named("N")));
            does = Fit(CouncilEvents.Does(at), 18f, 640f, out doesPx);
            doesLH = doesPx * 1.5f;
            wantedHead = Up("MO_Stars_Wanted".Translate());
            latelyHead = Up("MO_Stars_Lately".Translate());
            wantedHeadW = UiText.Width(wantedHead, 13f);
            latelyHeadW = UiText.Width(latelyHead, 13f);
            warrant = Up("MO_Letter_Warrant".Translate());
            warrantW = UiText.Width(warrant, 11f);
            noneWanted = "MO_Letter_NoneWanted".Translate();
            nothingLately = "MO_Letter_NothingLately".Translate();
            closeWord = Up("MO_Letter_Close".Translate());
            councilWord = Up("MO_Letter_Council".Translate());
            bribeWord = Up("MO_Letter_Bribe".Translate(n.BribeFee().ToString("N0").Named("FEE")));

            foreach (KeyValuePair<Pawn, float> kv in n.Wanted())
            {
                if (mages.Count == 3) break;
                CompManaCore core = kv.Key.TryGetComp<CompManaCore>();
                string aff = core?.Affinity;
                Affinities.Info? info = aff == null ? null : Affinities.Get(aff);
                string label = aff == null ? "MO_Grimoire_RawMana".Translate().Resolve().CapitalizeFirst() : Affinities.Label(aff);
                var m = new Mage
                {
                    pawn = kv.Key,
                    name = kv.Key.LabelShortCap,
                    what = "MO_Letter_What".Translate(label.Named("AFFINITY"), ((core?.Stage ?? 0) + 1).Named("N")),
                    share = kv.Value.ToString("0.0"),
                    stars = kv.Value,
                    color = info?.color ?? RawMana,
                };
                m.nameW = UiText.Width(m.name, 19f);
                mages.Add(m);
            }

            foreach (StarNote sn in n.Notes)
            {
                var note = new Note { lines = UiText.Wrap((sn.text ?? "").StripTags(), 14.5f, 286f), when = Ago(sn.tick), up = sn.delta > 0f };
                if (sn.delta != 0f)
                {
                    note.badge = (sn.delta > 0f ? "+" : "-") + Mathf.Abs(sn.delta).ToString("0.##");
                    note.badgeW = UiText.Width(note.badge, 13f);
                }
                notes.Add(note);
            }

            string p;
            if (stars < GameComponent_Notoriety.MaxStars)
            {
                nextK = Up("MO_Letter_Next".Translate());
                nextR = GameComponent_Notoriety.RankName(stars + 1).ToUpperInvariant();
                p = CouncilEvents.Does(stars + 1);
            }
            else
            {
                nextK = Up("MO_Letter_Last".Translate());
                nextR = GameComponent_Notoriety.RankName(GameComponent_Notoriety.MaxStars).ToUpperInvariant();
                p = "MO_Letter_NothingPast".Translate();
            }
            nextColW = Mathf.Max(UiText.Width(nextK, 12f), UiText.DisplayWidthUpper(nextR, 26f, 0f));
            nextX = 70f + 18f + nextColW + 18f;
            next = Fit(p, 14.5f, 660f - 18f - nextX, out nextPx);
            nextLH = nextPx * 1.4f;
            nextH = Mathf.Max(70f, 28f + next.Count * nextLH);

            var tail = new List<string>();
            if (GameComponent_Notoriety.AtWar) tail.Add("MO_Stars_AtWar".Translate(GameComponent_Notoriety.WarFloor.Named("N")));
            float days = n.FadesInDays();
            if (days >= 0f) tail.Add("MO_Stars_Fades".Translate(days.ToString("0.#").Named("DAYS")));
            fade = string.Join("   ", tail);
        }

        /// <summary>The text in at most two lines: wrapped at `px`, or a little smaller when that takes three.</summary>
        private static List<string> Fit(string text, float px, float width, out float used)
        {
            used = px;
            List<string> lines = UiText.Wrap(text, px, width);
            if (lines.Count <= 2) return lines;
            used = px * 0.88f;
            return UiText.Wrap(text, used, width);
        }

        private static string Ago(int tick)
        {
            int days = (Find.TickManager.TicksGame - tick) / GenDate.TicksPerDay;
            return days < 1 ? "MO_Letter_Today".Translate().Resolve()
                : days == 1 ? "MO_Letter_DayAgo".Translate().Resolve()
                : "MO_Letter_DaysAgo".Translate(days.Named("N")).Resolve().StripTags();   // a number says "{N} days" in colour
        }

        // -- Once a frame -----------------------------------------------------------------------------

        private void Measure()
        {
            float w = UI.screenWidth, h = UI.screenHeight;
            s = Mathf.Max(0.05f, Mathf.Min(w / DesignW, h / DesignH));
            SW = w / s;
            SH = h / s;
            dx = (SW - DesignW) / 2f;
            dy = (SH - DesignH) / 2f;
        }

        public override void WindowUpdate()
        {
            base.WindowUpdate();
            float t = RealTime.LastRealTime, dt = Mathf.Clamp(t - lastUpdate, 0f, 0.1f);
            lastUpdate = now = t;
            windowRect = new Rect(0f, 0f, UI.screenWidth, UI.screenHeight);
            Measure();
            UiLoad.Work(6.0);
            // It rises once its pictures are read (the paper takes a frame or two), or after a second whatever happens.
            if (UiLoad.Waiting > 0 && t - firstAt < 1f) openedAt = t;
            float k = 1f - Mathf.Exp(-25f * dt);
            closeGrow = Mathf.Lerp(closeGrow, overClose ? 1.04f : 1f, k);
            councilGrow = Mathf.Lerp(councilGrow, overCouncil ? 1.04f : 1f, k);
            bribeGrow = Mathf.Lerp(bribeGrow, overBribe ? 1.04f : 1f, k);
            backGrow = Mathf.Lerp(backGrow, overBack ? 1.04f : 1f, k);
        }

        public override void DoWindowContents(Rect inRect)
        {
            Measure();
            Event ev = Event.current;
            mouse = ev.mousePosition / s;
            ui = Mathf.Max(0.01f, Mathf.Abs(GUI.matrix.m00));
            try
            {
                if (ev.type == EventType.Repaint)
                {
                    UiLoad.Deferring = true;
                    try { Draw(); }
                    finally { UiLoad.Deferring = false; }
                }
                else if (ev.type == EventType.MouseDown && ev.button == 0)
                {
                    bool inLetter = mouse.x >= lx && mouse.x < lx + LW && mouse.y >= ly && mouse.y < ly + LH;
                    if (statusOpen)
                    {
                        if (Over(BackX) || !inLetter) CloseStatus();
                    }
                    else if (Over(CouncilX)) OpenStatus();
                    else if (Over(BribeX)) ClickBribe();
                    else if (Over(CloseX) || !inLetter) Close();
                    ev.Use();
                }
            }
            catch (Exception e)
            {
                Log.Error($"{ManaOdysseyMod.LogPrefix} the Council's letter could not be drawn and was closed: {e}");
                Close(false);
            }
            finally
            {
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
            }
        }

        // A button of the sheet, its middle at cx, on its foot (the letter and the Council's page share the place).
        private bool Over(float cx) => mouse.x >= lx + cx - 100f && mouse.x < lx + cx + 100f && mouse.y >= ly + 884f && mouse.y < ly + 924f;

        private void Button(float cx, string word, bool over, float grow)
        {
            Img(over ? tex.CloseHover : tex.Close, R(cx - 102f * grow, 904f - 22f * grow, 204f * grow, 44f * grow), Color.white);
            Txt(word, cx - 100f, 904f, 200f, 16f * grow, GoldHi, TextAnchor.MiddleCenter);
        }

        // The bribe: refused with its reason, or asked once more before the silver goes (a star off, the letter closes).
        private void ClickBribe()
        {
            GameComponent_Notoriety n = GameComponent_Notoriety.Self;
            if (n == null) return;
            string why = n.CannotBribe();
            if (why != null) { Messages.Message(why, MessageTypeDefOf.RejectInput, false); return; }
            int fee = n.BribeFee();
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                "MO_Bribe_Confirm".Translate(fee.ToString("N0").Named("FEE"), GameComponent_Notoriety.BribeDays.ToString("0").Named("DAYS")),
                () => { if (n.Bribe()) Close(); }));
        }

        /// <summary>Escape lets go of the Council's page first, and closes the letter the second time.</summary>
        public override void OnCancelKeyPressed()
        {
            if (statusOpen) { CloseStatus(); Event.current?.Use(); return; }
            base.OnCancelKeyPressed();
        }

        // -- Drawing: the tools (letter pixels, from its top left) ------------------------------------

        private Rect R(float x, float y, float w, float h) => new Rect((lx + x) * s, (ly + y) * s, w * s, h * s);

        private void Img(Lod t, Rect r, Color c)
        {
            c.a *= A;
            if (c.a <= 0.003f) return;
            Texture2D tx = t.At(r.width * ui);
            if (tx == null) return;
            GUI.color = c;
            GUI.DrawTexture(r, tx);
        }

        private void Fill(float x, float y, float w, float h, Color c)
        {
            c.a *= A;
            if (c.a <= 0.003f) return;
            GUI.color = c;
            GUI.DrawTexture(R(x, y, w, h), BaseContent.WhiteTex);
        }

        private void Gold(float x, float y, float w, float h, float a = 1f) => Img(tex.Gold, R(x, y, w, h), new Color(1f, 1f, 1f, a));

        /// <summary>A piece round a point, `size` across, its middle and size on whole screen pixels; popped or turned, not snapped.</summary>
        private void Spot(Lod t, float cx, float cy, float size, Color c, float scale = 1f, float turn = 0f)
        {
            c.a *= A;
            if (c.a <= 0.003f || scale <= 0.001f) return;
            Texture2D tx = t.At(size * s * ui);          // picked by the size it rests at, not the sizes it pops through
            if (tx == null) return;
            GUI.color = c;
            var g = new Vector2((lx + cx) * s, (ly + cy) * s);
            float h = size * scale * s / 2f;
            if (turn == 0f && scale == 1f)
            {
                h = Mathf.Max(1f, Mathf.Round(h * ui)) / ui;
                g = new Vector2(Mathf.Round(g.x * ui) / ui, Mathf.Round(g.y * ui) / ui);
                GUI.DrawTexture(new Rect(g.x - h, g.y - h, h * 2f, h * 2f), tx);
                return;
            }
            Matrix4x4 keep = GUI.matrix;
            if (turn != 0f) GUIUtility.RotateAroundPivot(turn, g);
            GUI.DrawTexture(new Rect(g.x - h, g.y - h, h * 2f, h * 2f), tx);
            GUI.matrix = keep;
        }

        /// <summary>Printed in a flat colour through the stamp's patchy ink (the page's .ink mask, 96 px a tile).</summary>
        private void Inked(float x, float y, float w, float h, Color c)
        {
            c.a *= A;
            Texture2D t = tex.Ink.Full;
            if (c.a <= 0.003f || t == null) return;
            GUI.color = c;
            GUI.DrawTextureWithTexCoords(R(x, y, w, h), t, new Rect(0f, 0f, Mathf.Min(1f, w / 96f), Mathf.Min(1f, h / 96f)));
        }

        /// <summary>One line, its capitals centred on `cy`.</summary>
        private void Txt(string str, float x, float cy, float w, float px, Color c, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            c.a *= A;
            if (c.a <= 0.003f || str.NullOrEmpty()) return;
            GUI.color = Color.white;
            UiText.Label(R(x, cy - px, w, px * 2f), str, px * s, c, anchor);
        }

        private void Display(string upper, float x, float cy, float w, float px, Color c, TextAnchor anchor)
        {
            c.a *= A;
            if (c.a <= 0.003f) return;
            GUI.color = Color.white;
            UiText.DisplayUpper(R(x, cy - px, w, px * 2f), upper, px * s, c, anchor, 0f);
        }

        private static float Bez(float x1, float y1, float x2, float y2, float x)
        {
            if (x <= 0f) return 0f;
            if (x >= 1f) return 1f;
            float lo = 0f, hi = 1f, t = x;
            for (int i = 0; i < 14; i++)
            {
                t = (lo + hi) * 0.5f;
                float u = 1f - t;
                if (3f * u * u * t * x1 + 3f * u * t * t * x2 + t * t * t < x) lo = t;
                else hi = t;
            }
            float v = 1f - t;
            return 3f * v * v * t * y1 + 3f * v * t * t * y2 + t * t * t;
        }

        // -- Drawing ----------------------------------------------------------------------------------

        private void Draw()
        {
            float age = now - openedAt;
            A = Mathf.Clamp01(age / 0.25f);
            Img(tex.Dim, new Rect(0f, 0f, SW * s, SH * s), Color.white);

            // the letter rises (the page's: .5 s, cubic-bezier(.2,.9,.3,1.05), 28 px)
            float e = Bez(0.2f, 0.9f, 0.3f, 1.05f, Mathf.Clamp01(age / 0.5f));
            A = Mathf.Clamp01(e);
            lx = dx + LX;
            ly = dy + LY + 28f * (1f - e);
            overClose = !statusOpen && Over(CloseX);
            overCouncil = !statusOpen && Over(CouncilX);
            overBribe = !statusOpen && Over(BribeX);

            Img(tex.Shadow, R(-160f, -160f, 1180f, 1260f), Color.white);
            Img(tex.Sheet, R(0f, 0f, LW, LH), Color.white);
            Txt(sub, 0f, 88f, LW, 13f, Sub, TextAnchor.MiddleCenter);

            Head();
            Wanted();
            Lately();
            Next();
            Txt(fade, 0f, 866f, LW, 13f, InkSoft, TextAnchor.MiddleCenter);
            Button(CouncilX, councilWord, overCouncil, councilGrow);
            Button(BribeX, bribeWord, overBribe, bribeGrow);
            Button(CloseX, closeWord, overClose, closeGrow);

            Gilt();
            Spot(tex.Crest, 430f, 150f, 104f * CrestBox, Color.white);
            // the seal, stamped at .9 s (.35 s, cubic-bezier(.4,1.8,.6,1), from 1.6 times its size)
            float st = Bez(0.4f, 1.8f, 0.6f, 1f, Mathf.Clamp01((age - 0.9f) / 0.35f));
            Spot(tex.Seal, 739f, 813f, 110f * SealBox, Fade(Color.white, Mathf.Clamp01(st)), 1.6f - 0.6f * st);
            if (statusOpen) DrawStatus();
        }

        // The gold leaf over everything printed: the frame, the band's edge, the corners, the title, the divider.
        private void Gilt(float dividerY = 432f)
        {
            Gold(10f, 10f, 840f, 1.5f); Gold(10f, 928.5f, 840f, 1.5f); Gold(10f, 10f, 1.5f, 920f); Gold(848.5f, 10f, 1.5f, 920f);
            Gold(15f, 15f, 830f, 1f, 0.5f); Gold(15f, 924f, 830f, 1f, 0.5f); Gold(15f, 15f, 1f, 910f, 0.5f); Gold(844f, 15f, 1f, 910f, 0.5f);
            Gold(0f, 147f, LW, 3f); Gold(0f, 141f, LW, 1f, 0.5f);
            const float cs = 110f, ch = 110f * 441f / 512f, r = LW - 24f - cs, b = LH - 24f - ch;
            Img(tex.CornerTL, R(24f, 24f, cs, ch), Color.white);
            Img(tex.CornerTR, R(r, 24f, cs, ch), Color.white);
            Img(tex.CornerBL, R(24f, b, cs, ch), Color.white);
            Img(tex.CornerBR, R(r, b, cs, ch), Color.white);
            Img(tex.Title, R(170f, 14f, 520f, 70f), Color.white);
            Img(tex.Divider, R(80f, dividerY, 700f, 40f), Color.white);
        }

        // The stars, the rank, what the Council does at it.
        private void Head()
        {
            float age = now - openedAt, keep = A;
            float breathe = 1f - 0.55f * (0.5f - 0.5f * Mathf.Cos(age * Mathf.PI * 2f / 3.2f));
            for (int i = 0; i < GameComponent_Notoriety.MaxStars; i++)
            {
                // each pops in turn (.45 s, cubic-bezier(.3,1.6,.5,1), from nothing turned -40)
                float pop = Bez(0.3f, 1.6f, 0.5f, 1f, Mathf.Clamp01((age - 0.35f - i * 0.09f) / 0.45f));
                float cx = 250f + i * 72f, turn = -40f * (1f - pop);
                A = keep * Mathf.Clamp01(pop);
                if (i < stars) Spot(tex.StarGlow, cx, 234f, GlowBox, Fade(GoldHi, 0.55f * breathe), pop);
                Spot(i < stars ? tex.Star : tex.StarDim, cx, 234f, 60f, Color.white, pop, turn);
            }
            A = keep;
            Display(rank, 0f, 309f, LW, 66f, Ink, TextAnchor.MiddleCenter);
            Txt(count, 0f, 357f, LW, 14f, GoldDeep, TextAnchor.MiddleCenter);
            for (int i = 0; i < does.Count; i++)
                Txt(does[i], 110f, 376f + doesLH * (i + 0.5f), 640f, doesPx, InkSoft, TextAnchor.MiddleCenter);
        }

        private void ColumnHead(string head, float headW, float x, float y = 480f)
        {
            Txt(head, x, y, 340f, 13f, GoldDeep);
            float from = x + headW + 10f;
            Img(tex.Fade, R(from, y - 0.5f, x + 340f - from, 1f), Fade(Rule, 0.5f));
        }

        private void Wanted()
        {
            ColumnHead(wantedHead, wantedHeadW, 70f);
            if (mages.Count == 0) Txt(noneWanted, 70f, 515f, 340f, 14.5f, InkSoft);
            for (int i = 0; i < mages.Count; i++)
            {
                Mage m = mages[i];
                float T = 501f + i * 86f;
                Fill(70f, T, 340f, 78f, i == 0 ? BoxTop : Box);
                Face(m.pawn, 108f, T + 39f);
                Txt(m.name, 150f, T + 18f, 250f, 19f, Ink);
                if (i == 0 && stars >= 3)
                {
                    float tx = 150f + m.nameW + 6f, tw = warrantW + 12f;
                    Inked(tx, T + 9f, tw, 18f, Crimson);
                    Txt(warrant, tx, T + 18f, tw, 11f, Color.white, TextAnchor.MiddleCenter);
                }
                Spot(tex.Dot, 154.5f, T + 39f, 9f, m.color);
                Txt(m.what, 165f, T + 39f, 240f, 13f, InkSoft);
                int whole = Mathf.FloorToInt(m.stars + 1e-4f);
                for (int k = 0; k < GameComponent_Notoriety.MaxStars; k++)
                {
                    bool lit = k < m.stars;
                    Spot(lit ? tex.Star : tex.StarDim, 157.5f + k * 17f, T + 61f, 15f, Fade(Color.white, lit && k >= whole ? 0.55f : 1f));
                }
                Txt(m.share, 258f, T + 61f, 60f, 13f, Crimson);
            }
        }

        /// <summary>A mage's face: the dark disc, their portrait cut round in rows of one screen pixel, the gold ring over its edge.</summary>
        private void Face(Pawn p, float cx, float cy)
        {
            Spot(tex.FaceDisc, cx, cy, FaceBox, Color.white);
            RenderTexture rt = p == null || p.Destroyed ? null : PortraitsCache.Get(p, new Vector2(128f, 128f), Rot4.South, new Vector3(0f, 0f, 0.2f), 1.75f,
                    healthStateOverride: PawnHealthState.Mobile);   // a downed mage still faces the reader
            if (rt != null && A > 0.003f)
            {
                GUI.color = new Color(1f, 1f, 1f, A);
                float px = 1f / ui, gx = (lx + cx) * s, R0 = FaceR * s;
                float top = Mathf.Round(((ly + cy) * s - R0) * ui) / ui, gy = top + R0;
                int rows = Mathf.CeilToInt(2f * R0 * ui);
                for (int i = 0; i < rows; i++)
                {
                    float y0 = top + i * px, dyc = y0 + px / 2f - gy;
                    if (Mathf.Abs(dyc) >= R0) continue;
                    float hw = Mathf.Sqrt(R0 * R0 - dyc * dyc);
                    GUI.DrawTextureWithTexCoords(new Rect(gx - hw, y0, hw * 2f, px), rt,
                        new Rect((R0 - hw) / (2f * R0), 1f - (y0 + px - top) / (2f * R0), hw / R0, px / (2f * R0)));
                }
            }
            Spot(tex.FaceRing, cx, cy, FaceBox, Color.white);
        }

        private void Lately()
        {
            ColumnHead(latelyHead, latelyHeadW, 450f);
            if (notes.Count == 0) Txt(nothingLately, 450f, 515f, 340f, 14.5f, InkSoft);
            float y = 501f, limit = NextBottom - nextH - 8f;
            for (int i = 0; i < notes.Count; i++)
            {
                Note n = notes[i];
                float h = 31.2f + n.lines.Count * 19.6f;
                if (y + h > limit) break;
                if (i > 0)
                {
                    Img(tex.Fade, R(450f, y, 340f, 1f), Fade(Rule, 0.27f));
                    Fill(450f, y, 340f, 1f, Fade(Rule, 0.08f));
                }
                if (n.badge != null)
                {
                    float bw = Mathf.Max(44f, n.badgeW + 12f);
                    Inked(450f, y + 7f, bw, 21f, n.up ? Crimson : Slate);
                    Txt(n.badge, 450f, y + 17.5f, bw, 13f, Color.white, TextAnchor.MiddleCenter);
                }
                for (int j = 0; j < n.lines.Count; j++) Txt(n.lines[j], 504f, y + 14.8f + j * 19.6f, 286f, 14.5f, Ink);
                Txt(n.when, 504f, y + 15.6f + n.lines.Count * 19.6f, 286f, 12f, InkSoft);
                y += h;
            }
        }

        private void Next()
        {
            float top = NextBottom - nextH, col = top + (nextH - 44f) / 2f;
            Fill(70f, top, 590f, nextH, Box);
            Txt(nextK, 88f, col + 7.6f, nextColW + 4f, 12f, GoldDeep);
            Display(nextR, 88f, col + 29.7f, nextColW + 4f, 26f, Crimson, TextAnchor.MiddleLeft);
            float first = top + nextH / 2f - next.Count * nextLH / 2f + nextLH / 2f;
            for (int i = 0; i < next.Count; i++) Txt(next[i], nextX, first + i * nextLH, 660f - 18f - nextX, nextPx, InkSoft);
        }

        // -- The Council's page --------------------------------------------------------------------------

        private void OpenStatus()
        {
            statusOpen = true;
            statusAt = now;
            overBack = false;
            SoundDefOf.TabOpen.PlayOneShotOnCamera();
            disbanded = GameComponent_MagicCouncil.Disbanded;
            statusSub = Up("MO_Status_Sub".Translate());
            statusHead = Up((disbanded ? "MO_Status_Disbanded" : "MO_Status_Active").Translate());
            statusCount = Up("MO_Status_Count".Translate(GameComponent_MagicCouncil.EldersLeft.Named("ELDERS"), GameComponent_MagicCouncil.GeneralsLeft.Named("GENERALS")));
            statusRule = "MO_Status_Rule".Translate();
            eldersHead = Up("MO_Status_Elders".Translate());
            generalsHead = Up("MO_Status_Generals".Translate());
            eldersHeadW = UiText.Width(eldersHead, 13f);
            generalsHeadW = UiText.Width(generalsHead, 13f);
            backWord = Up("MO_Status_Back".Translate());
            Rows(elders, GameComponent_MagicCouncil.Elders, GameComponent_MagicCouncil.ElderNames, GameComponent_MagicCouncil.ElderCount);
            Rows(generals, GameComponent_MagicCouncil.Generals, GameComponent_MagicCouncil.GeneralNames, GameComponent_MagicCouncil.GeneralCount);
        }

        private void CloseStatus()
        {
            statusOpen = false;
            SoundDefOf.TabClose.PlayOneShotOnCamera();
        }

        // Every seat of a rank: a member the game discarded after their death is only their kept name, dead.
        private void Rows(List<Member> rows, IReadOnlyList<Pawn> roster, IReadOnlyList<string> names, int seats)
        {
            rows.Clear();
            var gone = new List<string>();
            foreach (string n in names)
                if (!roster.Any(r => r.LabelShortCap == n)) gone.Add(n);
            for (int i = 0; i < seats; i++)
            {
                Pawn p = i < roster.Count ? roster[i] : null;
                var m = new Member { pawn = p, dead = GameComponent_MagicCouncil.Dead(p), what = "", staff = "", color = RawMana };
                if (p == null) m.name = i - roster.Count < gone.Count ? gone[i - roster.Count] : "MO_Status_Unknown".Translate().Resolve();
                else
                {
                    CompManaCore core = p.TryGetComp<CompManaCore>();
                    string aff = core?.Affinity;
                    string label = aff == null ? "MO_Grimoire_RawMana".Translate().Resolve().CapitalizeFirst() : Affinities.Label(aff);
                    m.name = p.LabelShortCap;
                    m.what = "MO_Letter_What".Translate(label.Named("AFFINITY"), ((core?.Stage ?? 0) + 1).Named("N"));
                    m.color = (aff == null ? null : Affinities.Get(aff))?.color ?? RawMana;
                    m.staff = p.equipment?.Primary?.LabelCap ?? "";
                }
                bool held = p != null && !m.dead && p.IsPrisonerOfColony;
                if (m.dead) { m.tag = Up("MO_Status_Dead".Translate()); m.tagColor = Crimson; }
                else if (GameComponent_MagicCouncil.Left(p)) { m.tag = Up("MO_Status_Left".Translate()); m.tagColor = Slate; }
                else if (held) { m.tag = Up("MO_Status_Captive".Translate()); m.tagColor = Slate; }
                m.nameW = UiText.Width(m.name, 19f);
                if (m.tag != null) m.tagW = UiText.Width(m.tag, 11f);
                rows.Add(m);
            }
        }

        // The page pops over the letter (the letter's own rise, a little quicker), the letter darkened under it.
        private void DrawStatus()
        {
            float age = now - statusAt, keepX = lx, keepY = ly;
            A = Mathf.Clamp01(age / 0.2f);
            Img(tex.Dim, new Rect(0f, 0f, SW * s, SH * s), Color.white);
            float e = Bez(0.2f, 0.9f, 0.3f, 1.05f, Mathf.Clamp01(age / 0.4f));
            A = Mathf.Clamp01(e);
            ly = dy + LY + 28f * (1f - e);
            overBack = Over(BackX);

            Img(tex.Shadow, R(-160f, -160f, 1180f, 1260f), Color.white);
            Img(tex.Sheet, R(0f, 0f, LW, LH), Color.white);
            Txt(statusSub, 0f, 88f, LW, 13f, Sub, TextAnchor.MiddleCenter);
            Display(statusHead, 0f, 252f, LW, 58f, disbanded ? Crimson : Ink, TextAnchor.MiddleCenter);
            Txt(statusCount, 0f, 302f, LW, 14f, GoldDeep, TextAnchor.MiddleCenter);
            Txt(statusRule, 0f, 328f, LW, 14.5f, InkSoft, TextAnchor.MiddleCenter);
            ColumnHead(eldersHead, eldersHeadW, 70f, 408f);
            ColumnHead(generalsHead, generalsHeadW, 450f, 408f);
            for (int i = 0; i < elders.Count; i++) Seat(elders[i], 70f, 429f + i * 86f);
            for (int i = 0; i < generals.Count; i++) Seat(generals[i], 450f, 429f + i * 86f);
            Button(BackX, backWord, overBack, backGrow);
            Gilt(350f);
            Spot(tex.Crest, 430f, 150f, 104f * CrestBox, Color.white);

            lx = keepX;
            ly = keepY;
        }

        private void Seat(Member m, float x, float T)
        {
            Fill(x, T, 340f, 78f, Box);
            float keep = A;
            if (m.dead) A = keep * 0.4f;
            Face(m.pawn, x + 38f, T + 39f);
            A = keep;
            Txt(m.name, x + 80f, T + 18f, 250f, 19f, m.dead ? InkSoft : Ink);
            if (m.tag != null)
            {
                float tx = x + 80f + m.nameW + 6f, tw = m.tagW + 12f;
                Inked(tx, T + 9f, tw, 18f, m.tagColor);
                Txt(m.tag, tx, T + 18f, tw, 11f, Color.white, TextAnchor.MiddleCenter);
            }
            if (m.what.Length > 0)
            {
                Spot(tex.Dot, x + 84.5f, T + 39f, 9f, Fade(m.color, m.dead ? 0.5f : 1f));
                Txt(m.what, x + 95f, T + 39f, 240f, 13f, InkSoft);
            }
            Txt(m.staff, x + 80f, T + 61f, 250f, 13f, InkSoft);
        }
    }

    /// <summary>
    /// The Council letter's textures, from UI/Council/: BAKED by AManaOdyssey-Dev/VfxForge/tools/bake_council.mjs out of
    /// studio/council_art.js, the pieces the preview page paints. Each read when first drawn (<see cref="Lod"/>), kept in
    /// an object for the reason <see cref="TreeTex"/> is.
    /// </summary>
    internal sealed class CouncilTex
    {
        private static CouncilTex instance;

        public static CouncilTex Get() => instance ?? (instance = new CouncilTex());

        public readonly Lod Sheet, Shadow, Dim, Gold, Title, CornerTL, CornerTR, CornerBL, CornerBR, Divider, Crest, Seal,
            Star, StarDim, StarGlow, FaceDisc, FaceRing, Dot, Close, CloseHover, Ink, Fade;

        public bool Ready { get; private set; } = true;

        private Lod L(string name)
        {
            var l = new Lod("Council", name);
            if (!l.Valid) Ready = false;
            return l;
        }

        private CouncilTex()
        {
            Sheet = L("Sheet"); Shadow = L("Shadow"); Dim = L("Dim"); Gold = L("Gold"); Title = L("Title");
            CornerTL = L("CornerTL"); CornerTR = L("CornerTR"); CornerBL = L("CornerBL"); CornerBR = L("CornerBR");
            Divider = L("Divider"); Crest = L("Crest"); Seal = L("Seal"); Star = L("Star"); StarDim = L("StarDim");
            StarGlow = L("StarGlow"); FaceDisc = L("FaceDisc"); FaceRing = L("FaceRing"); Dot = L("Dot");
            Close = L("Close"); CloseHover = L("CloseHover"); Ink = L("Ink"); Fade = L("Fade");
        }
    }
}
