using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using ManaOdyssey.Core;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// THE GRIMOIRE: every affinity a mage can be born with, by rarity, and the way to each one's tree. Opened from the
    /// Mana tab's Affinity tree button and from the Magic Tree's own Grimoire button.
    ///
    /// The user, 2026-10-24: "we need a sort of a magic menu when in a skill tree to view all possible affinities, and
    /// select which tree to unlock, as later on pawns could have the ability/trait to unlock multiple affinities, we
    /// will need to classify each magic in rarities determined by the strongests ones". Their calls the same day: the
    /// special class is PRIMORDIAL, the variants are DIVERGENT, a divergent one star above its parent; on the first
    /// pass, the divergents "seperate magics ... so they can each one have their node", in columns ("I prefered the
    /// column layout"); then "I'm happy with how you did it, you can now integrate it in rimworld".
    ///
    /// The look was agreed in AManaOdyssey-Dev/VfxForge/studio/magic_tree.html (its Grimoire), and this is that page
    /// drawn by hand in the game: its layout, its numbers, its motion. A LOOK CHANGE IS MADE TWICE. Its pieces are
    /// baked from the page's own drawings (<see cref="GrimoireTex"/>); each affinity's medallion is its own small cast
    /// circle (<see cref="GrimoireArt"/>). What a mage is attuned to is on <see cref="CompManaCore"/>.
    ///
    /// Drawn as <see cref="Window_MagicTree"/> is drawn (a 1920 x 1080 stage scaled by hand, images snapped together,
    /// drawing on Repaint, input apart, what eases moved once a frame), and made to cost little: every word it shows
    /// is made into its UPPERCASE lines when it opens (or the screen's scale changes), not each frame; nothing is
    /// allocated a frame; the pictures are made a few a frame and let go when it closes; what it costs a frame is
    /// measured (<see cref="DrawMs"/>, shown in dev mode).
    /// </summary>
    public class Window_Grimoire : Window
    {
        // -- the page's numbers ---------------------------------------------------------------------
        private const float DesignW = 1920f, DesignH = 1080f;
        private const float ColTop = 170f, HeadH = 106f, RowH = 112f, LaneX = 126f, LaneW = 288f;
        private static readonly float[] ColX = { 64f, 502f, 940f };
        private const float BigNode = 80f, SmallNode = 60f, SlotW = 92f;
        private const float PanelW = 456f, PanelH = 900f, PanelRight = 54f, PanelTop = 108f;
        private const float ManaX = 730f, ManaY = 30f, ManaNode = 100f;
        private const float KeyTop = 800f;

        private const int IdNone = 0, IdClose = 1, IdMana = 2, IdAct = 3, IdAct2 = 4, IdPanel = 5, IdSlots = 6, IdNode = 100, IdKin = 300;

        private static readonly Color Cream = C(236, 229, 216), Muted = C(165, 164, 166), Gold = C(217, 184, 120), GoldHi = C(246, 226, 172),
            Ink = C(59, 67, 84), Navy = C(13, 20, 54);
        private static readonly Color[] Rarity = { C(124, 192, 255), C(124, 192, 255), C(124, 192, 255), C(124, 192, 255), C(185, 140, 242), C(232, 196, 126), C(226, 214, 255) };

        private static Color C(int r, int g, int b, float a = 1f) => new Color(r / 255f, g / 255f, b / 255f, a);

        private static Color Fade(Color c, float a) => new Color(c.r, c.g, c.b, c.a * a);

        /// <summary>The Grimoire that is open, if one is (for the dev report and the test bench).</summary>
        public static Window_Grimoire Current { get; private set; }

        /// <summary>What drawing it cost, a frame, in milliseconds: an average over the last second, and the worst since it opened.</summary>
        public float DrawMs { get; private set; }
        public float WorstDrawMs { get; private set; }

        private readonly Pawn pawn;
        private readonly CompManaCore core;
        private readonly string fromTree;           // the tree it was opened over, or null
        private readonly GrimoireTex tex;
        private readonly TreeTex tree;

        private float s = 1f, SW = DesignW, SH = DesignH, dx, dy, ui = 1f;
        private Vector2 mouse;
        private float now, lastUpdate, openedAt;
        private float A = 1f;

        // -- What is on it, worked out once ---------------------------------------------------------
        private sealed class Spot
        {
            public AffinityBook.Entry e;
            public int index;
            public float cx, cy, size;
            public bool big, pinned;
            public float d;                             // its opening delay
            public string[] lines;
            public float grow = 1f, attunedAt = -10f;
        }

        private sealed class Family
        {
            public Spot parent;
            public readonly List<Spot> kids = new List<Spot>();
            public float x, y;
        }

        private sealed class Column
        {
            public string kind, note, divergent;
            public int stars;
            public float x, d, kindW, dvW;
            public readonly List<Family> fams = new List<Family>();
        }

        private readonly List<Spot> spots = new List<Spot>();
        private readonly List<Column> columns = new List<Column>();
        private Spot manaSpot;
        private string[] keyMain, keySmall;
        private string title, sub, manaTitle, manaLine, manaChip, keyLabel, hintText, attunedOne, attunedMany, devLine, unattunedLabel;

        private string SlotsLabel => core.Unattuned ? unattunedLabel : core.AffinitySlots > 1 ? attunedMany : attunedOne;
        private float builtS = -1f, builtUi = -1f;

        // -- What is chosen -------------------------------------------------------------------------
        private Spot picked, hover, lastClick;
        private float pickedAt = -10f, lastClickAt = -10f;
        private int hot;
        private float scroll, scrollMax;
        private Color glowFrom, glowTo;
        private float glowAt = -10f;
        private float slotsAt = -10f, toastAt = -10f;
        private string toastA, toastB;
        private readonly float[] moteX, moteY, moteS, moteV, moteP, moteD;

        // the frame's measure
        private readonly Stopwatch watch = new Stopwatch();
        private float msSum;
        private int msN;
        private float msSince;

        public static void Open(Pawn pawn, string fromTree = null)
        {
            if (pawn?.TryGetComp<CompManaCore>() == null) return;
            // A texture that is not there has been named in the log by UiTex.Load.
            if (!GrimoireTex.Get().Ready || !TreeTex.Get().Ready || !ManaTabTex.Ready) return;
            Find.WindowStack.Add(new Window_Grimoire(pawn, fromTree));
        }

        private Window_Grimoire(Pawn pawn, string fromTree)
        {
            this.pawn = pawn;
            this.fromTree = fromTree;
            core = pawn.TryGetComp<CompManaCore>();
            tex = GrimoireTex.Get();
            tree = TreeTex.Get();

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

            const int motes = 46;
            moteX = new float[motes]; moteY = new float[motes]; moteS = new float[motes];
            moteV = new float[motes]; moteP = new float[motes]; moteD = new float[motes];
            for (int i = 0; i < motes; i++)
            {
                moteX[i] = Hash(i, 21); moteY[i] = Hash(i, 22);
                moteS[i] = 1.4f + Hash(i, 23) * 3.4f;
                moteV[i] = 0.012f + Hash(i, 24) * 0.026f;
                moteP[i] = Hash(i, 25) * 6.28f;
                moteD[i] = 0.3f + Hash(i, 26) * 0.7f;
            }
            Layout();
        }

        public override Vector2 InitialSize => new Vector2(UI.screenWidth, UI.screenHeight);

        protected override float Margin => 0f;

        public override void PreOpen()
        {
            base.PreOpen();
            Current = this;
            GrimoireArt.Acquire();
            // The pictures are made a few a frame, in the order the page shows them.
            foreach (Spot sp in spots) GrimoireArt.For(sp.e.key);
            now = lastUpdate = openedAt = RealTime.LastRealTime;
            Measure();
            // It opens on the affinity of the tree it was opened over, or on the one the mage was born with.
            Pick(SpotOf(fromTree) ?? SpotOf(core.Affinity) ?? manaSpot, quiet: true);
        }

        public override void PostClose()
        {
            base.PostClose();
            if (Current == this) Current = null;
            GrimoireArt.Release();
        }

        private Spot SpotOf(string key)
        {
            if (key == null) return null;
            foreach (Spot sp in spots) if (sp.e.key == key) return sp;
            return null;
        }

        private static float Hash(int a, int b)
        {
            unchecked
            {
                uint h = (uint)a * 374761393u + (uint)b * 668265263u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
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

        private static float Toward(float v, float to, float rate, float dt) => Mathf.Lerp(v, to, 1f - Mathf.Exp(-rate * dt));

        /// <summary>An affinity's night: its hue, its own saturation held low, at a lightness.</summary>
        private static Color Night(Color c, float l)
        {
            Color.RGBToHSV(c, out float h, out _, out _);
            float mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), mn = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
            float sat = Mathf.Min(0.62f, (mx > 0f ? (mx - mn) / mx : 0f) * 0.8f);
            // HSL to RGB
            float q = l < 0.5f ? l * (1f + sat) : l + sat - l * sat, p = 2f * l - q;
            return new Color(Hue(p, q, h + 1f / 3f), Hue(p, q, h), Hue(p, q, h - 1f / 3f));
        }

        private static float Hue(float p, float q, float t)
        {
            if (t < 0f) t += 1f;
            if (t > 1f) t -= 1f;
            if (t < 1f / 6f) return p + (q - p) * 6f * t;
            if (t < 0.5f) return q;
            if (t < 2f / 3f) return p + (q - p) * (2f / 3f - t) * 6f;
            return p;
        }

        // -- Where everything stands ----------------------------------------------------------------

        private void Layout()
        {
            manaSpot = new Spot { e = AffinityBook.Mana, cx = ManaX + ManaNode / 2f, cy = ManaY + 10f + ManaNode / 2f, size = ManaNode, pinned = true, big = true };
            manaSpot.index = spots.Count;
            spots.Add(manaSpot);
            Affinities.Kind[] kinds = { Affinities.Kind.Primary, Affinities.Kind.Secondary, Affinities.Kind.Primordial };
            for (int ci = 0; ci < 3; ci++)
            {
                var col = new Column { x = ColX[ci], d = 0.05f + ci * 0.08f };
                columns.Add(col);
                int ri = 0;
                foreach (AffinityBook.Entry e in AffinityBook.All)
                {
                    if (e.raw || e.parent != null || e.kind != kinds[ci]) continue;
                    col.stars = e.stars;
                    float fy = ColTop + HeadH + ri * RowH, d = 0.14f + ci * 0.08f + ri * 0.05f;
                    var fam = new Family { x = col.x, y = fy };
                    fam.parent = new Spot { e = e, cx = col.x + 8f + BigNode / 2f, cy = fy + 6f + BigNode / 2f, size = BigNode, big = true, d = d };
                    fam.parent.index = spots.Count;
                    spots.Add(fam.parent);
                    for (int i = 0; i < e.divergents.Count && i < 3; i++)
                    {
                        var k = new Spot { e = e.divergents[i], cx = col.x + 148f + i * SlotW + SmallNode / 2f, cy = fy + 14f + SmallNode / 2f, size = SmallNode, d = d + 0.07f + i * 0.035f };
                        k.index = spots.Count;
                        spots.Add(k);
                        fam.kids.Add(k);
                    }
                    col.fams.Add(fam);
                    ri++;
                }
            }
        }

        /// <summary>Every word it shows, in UPPERCASE where it is shown so, broken into its lines: once, and again when the scale changes.</summary>
        private void BuildWords()
        {
            if (builtS == s && builtUi == ui) return;
            builtS = s;
            builtUi = ui;
            title = "MO_Grimoire_Title".Translate().ToString().ToUpperInvariant();
            sub = "MO_Grimoire_Sub".Translate(pawn.LabelShortCap.Named("PAWN")).ToString().ToUpperInvariant();
            manaTitle = AffinityBook.Mana.label.ToUpperInvariant();
            manaLine = "MO_Grimoire_ManaLine".Translate(AffinityBook.Mana.spells.Named("N")).ToString().ToUpperInvariant();
            manaChip = "MO_Grimoire_AlwaysAttuned".Translate().ToString().ToUpperInvariant();
            keyLabel = "MO_Grimoire_KeyLabel".Translate().ToString().ToUpperInvariant();
            hintText = "MO_Grimoire_Hint".Translate().ToString().ToUpperInvariant();
            attunedOne = "MO_Grimoire_AttunedOne".Translate().ToString().ToUpperInvariant();
            attunedMany = "MO_Grimoire_AttunedMany".Translate().ToString().ToUpperInvariant();
            unattunedLabel = "MO_Grimoire_UnattunedSlots".Translate().ToString().ToUpperInvariant();
            keyMain = new string[7];
            keySmall = new string[7];
            for (int n = 3; n <= 6; n++)
            {
                keyMain[n] = ("MO_Grimoire_Key" + n).Translate().ToString().ToUpperInvariant();
                string small = "MO_Grimoire_Key" + n + "Small";
                keySmall[n] = small.CanTranslate() ? small.Translate().ToString().ToUpperInvariant() : null;
            }
            Affinities.Kind[] kinds = { Affinities.Kind.Primary, Affinities.Kind.Secondary, Affinities.Kind.Primordial };
            for (int ci = 0; ci < columns.Count; ci++)
            {
                Column col = columns[ci];
                col.kind = Affinities.KindLabel(kinds[ci]).ToUpperInvariant();
                col.note = ("MO_Grimoire_Note_" + kinds[ci]).Translate().ToString().ToUpperInvariant();
                col.divergent = Affinities.KindLabel(Affinities.Kind.Divergent).ToUpperInvariant();
                col.kindW = UiText.DisplayWidthUpper(col.kind, 36f * s) / s;
                col.dvW = UiText.WidthUpper(col.divergent, 14f * s) / s;
            }
            foreach (Spot sp in spots)
            {
                if (sp.pinned) continue;
                // the page's captions: 112 wide at 15 under an affinity, 92 wide at 12.5 under a divergent one
                sp.lines = UiText.Wrap(sp.e.label.ToUpperInvariant(), sp.big ? 15f : 12.5f, sp.big ? 112f : 92f).ToArray();
            }
            page = null;
        }

        private void Measure()
        {
            float w = UI.screenWidth, h = UI.screenHeight;
            s = Mathf.Max(0.05f, Mathf.Min(w / DesignW, h / DesignH));
            SW = w / s;
            SH = h / s;
            dx = (SW - DesignW) / 2f;
            dy = (SH - DesignH) / 2f;
        }

        // -- Once a frame ---------------------------------------------------------------------------

        public override void WindowUpdate()
        {
            base.WindowUpdate();
            float t = RealTime.LastRealTime;
            float dt = Mathf.Clamp(t - lastUpdate, 0f, 0.1f);
            lastUpdate = now = t;
            if (pawn == null || pawn.Destroyed || pawn.Dead)
            {
                Close();
                return;
            }
            windowRect = new Rect(0f, 0f, UI.screenWidth, UI.screenHeight);
            Measure();
            // what it has not read yet (font sizes, textures) and the pictures, a few milliseconds' worth a frame
            UiLoad.Work(6.0);
            GrimoireArt.Work(3.0);
            foreach (Spot sp in spots)
                sp.grow = Toward(sp.grow, sp == picked && !sp.pinned ? 1.1f : sp == hover ? 1.08f : 1f, 20f, dt);
            if (t - msSince >= 1f && msN > 0)
            {
                DrawMs = msSum / msN;
                msSum = 0f;
                msN = 0;
                msSince = t;
            }
        }

        // -- The window -----------------------------------------------------------------------------

        public override void DoWindowContents(Rect inRect)
        {
            Measure();
            Event ev = Event.current;
            mouse = ev.mousePosition / s;
            ui = Mathf.Max(0.01f, Mathf.Abs(GUI.matrix.m00));
            Matrix4x4 keep = GUI.matrix;
            if (ev.rawType == EventType.MouseUp && ev.type != EventType.MouseUp && ev.button == 0) hot = IdNone;
            try
            {
                if (ev.type == EventType.Repaint)
                {
                    watch.Restart();
                    UiLoad.Deferring = true;
                    try { Draw(); }
                    finally { UiLoad.Deferring = false; }
                    watch.Stop();
                    float ms = (float)watch.Elapsed.TotalMilliseconds;
                    msSum += ms;
                    msN++;
                    if (now - openedAt > 2f) WorstDrawMs = Mathf.Max(WorstDrawMs, ms);
                    if (Prefs.DevMode) DevButtons();
                }
                else
                {
                    if (Prefs.DevMode) DevButtons();
                    if (ev.type != EventType.Layout && ev.type != EventType.Used) Handle(ev);
                }
            }
            catch (Exception e)
            {
                Log.Error($"{ManaOdysseyMod.LogPrefix} the Grimoire could not be drawn and was closed: {e}");
                Close(false);
            }
            finally
            {
                GUI.matrix = keep;
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
            }
        }

        // DEV. The game's plain buttons, and what drawing costs.
        private void DevButtons()
        {
            GUI.color = Color.white;
            Text.Font = GameFont.Tiny;
            float x = 74f * s, y = (SH - 30f) * s - 24f;
            if (Widgets.ButtonText(new Rect(x, y, 84f, 24f), "+1 slot")) { core.DevAddSlot(); page = null; }
            if (Widgets.ButtonText(new Rect(x + 88f, y, 110f, 24f), "Reset attunement")) { core.DevResetAttunement(); page = null; }
            if (Widgets.ButtonText(new Rect(x + 202f, y, 84f, 24f), "Opening")) openedAt = now;
            if (Event.current.type == EventType.Repaint)
            {
                GrimoireArt.Held(out int textures, out long bytes);
                devLine = $"draw {DrawMs:0.00} ms (worst {WorstDrawMs:0.00}) · pictures {textures}, {bytes / 1048576f:0.0} MB, made in {GrimoireArt.DecodeMs:0} ms · to read {UiLoad.Waiting}, to make {GrimoireArt.Waiting}";
                Widgets.Label(new Rect(x + 296f, y + 4f, 600f, 24f), devLine);
            }
            Text.Font = GameFont.Small;
        }

        // -- Drawing: the tools ---------------------------------------------------------------------

        private void Img(Texture2D t, float x, float y, float w, float h, Color c)
        {
            c.a *= A;
            if (c.a <= 0.003f || t == null) return;
            GUI.color = c;
            GUI.DrawTexture(new Rect(x * s, y * s, w * s, h * s), t);
        }

        private void Img(Lod t, float x, float y, float w, float h, Color c) => Img(t.At(w * s * ui), x, y, w, h, c);

        private void ImgUV(Texture2D t, float x, float y, float w, float h, Rect uv, Color c)
        {
            c.a *= A;
            if (c.a <= 0.003f || t == null) return;
            GUI.color = c;
            GUI.DrawTextureWithTexCoords(new Rect(x * s, y * s, w * s, h * s), t, uv);
        }

        private float Snap(float gui) => Mathf.Round(gui * ui) / ui;

        /// <summary>A band in three slices, its ends a quarter of the file each (as the tree's).</summary>
        private void Pill(Texture2D tx, float x, float y, float w, float h, float madeW, Color c)
        {
            c.a *= A;
            if (c.a <= 0.003f || tx == null) return;
            GUI.color = c;
            float cap = Mathf.Max(1f / ui, Snap(madeW / 4f * s));
            float x0 = Snap(x * s), x1 = Snap((x + w) * s), y0 = Snap(y * s), hh = Snap(h * s);
            if (x1 - x0 < cap * 2f) cap = (x1 - x0) / 2f;
            GUI.DrawTextureWithTexCoords(new Rect(x0, y0, cap, hh), tx, new Rect(0f, 0f, 0.25f, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(x0 + cap, y0, x1 - x0 - cap * 2f, hh), tx, new Rect(0.25f, 0f, 0.5f, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(x1 - cap, y0, cap, hh), tx, new Rect(0.75f, 0f, 0.25f, 1f));
        }

        private void Pill(Lod t, float x, float y, float w, float h, float madeW, Color c) => Pill(t.At(madeW * s * ui), x, y, w, h, madeW, c);

        /// <summary>A texture round a point, in GUI units, its middle and size on whole pixels (the tree's Spot). Turned, it is not snapped.</summary>
        private void Spot1(Texture t, Vector2 g, float w, float h, Color c, float turn = 0f)
        {
            c.a *= A;
            if (c.a <= 0.003f || t == null) return;
            GUI.color = c;
            if (turn != 0f)
            {
                Matrix4x4 keep = GUI.matrix;
                GUIUtility.RotateAroundPivot(turn, g);
                GUI.DrawTexture(new Rect(g.x - w / 2f, g.y - h / 2f, w, h), t);
                GUI.matrix = keep;
                return;
            }
            float hw = Mathf.Max(1f, Mathf.Round(w * ui / 2f)) / ui, hh = Mathf.Max(1f, Mathf.Round(h * ui / 2f)) / ui;
            float cx = Mathf.Round(g.x * ui) / ui, cy = Mathf.Round(g.y * ui) / ui;
            GUI.DrawTexture(new Rect(cx - hw, cy - hh, hw * 2f, hh * 2f), t);
        }

        private void Spot1(Lod t, Vector2 g, float size, Color c, float turn = 0f) => Spot1(t.At(size * ui), g, size, size, c, turn);

        /// <summary>As above, the bake picked for `pickSize` (GUI units) and not for the size it is drawn at now.</summary>
        private void Spot1(Lod t, Vector2 g, float size, float pickSize, Color c, float turn = 0f) => Spot1(t.At(pickSize * ui), g, size, size, c, turn);

        private void Seg(Vector2 a, Vector2 b, float thick, Texture2D t, Color c)
        {
            c.a *= A;
            float ddx = b.x - a.x, ddy = b.y - a.y, len = Mathf.Sqrt(ddx * ddx + ddy * ddy);
            if (c.a <= 0.003f || len < 0.01f || t == null) return;
            GUI.color = c;
            Matrix4x4 keep = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(ddy, ddx) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - thick / 2f, len, thick), t);
            GUI.matrix = keep;
        }

        /// <summary>A line already in UPPERCASE.</summary>
        private void Up(string str, float x, float y, float w, float h, float px, Color c, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            c.a *= A;
            if (c.a <= 0.003f || str == null) return;
            GUI.color = Color.white;
            UiText.LabelUpper(new Rect(x * s, y * s, w * s, h * s), str, px * s, c, anchor);
        }

        /// <summary>A line as it is written.</summary>
        private void Txt(string str, float x, float y, float w, float h, float px, Color c, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            c.a *= A;
            if (c.a <= 0.003f || str == null) return;
            GUI.color = Color.white;
            UiText.Label(new Rect(x * s, y * s, w * s, h * s), str, px * s, c, anchor);
        }

        /// <summary>A title in the display face, already in UPPERCASE.</summary>
        private void Big(string str, float x, float y, float w, float h, float px, Color c, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            c.a *= A;
            if (c.a <= 0.003f || str == null) return;
            GUI.color = Color.white;
            UiText.DisplayUpper(new Rect(x * s, y * s, w * s, h * s), str, px * s, c, anchor);
        }

        private float WU(string upper, float px) => UiText.WidthUpper(upper, px * s) / s;

        /// <summary>n stars from (x, y) on, `em` stage pixels each, as the page's .gst: gold, opal for six.</summary>
        private float Stars(int n, float x, float cy, float em)
        {
            Lod t = n >= 6 ? tex.StarOpal : tex.Star;
            float step = em * 1.12f, box = em * GrimoireTex.StarBox;
            Texture2D tx = t.At(box * s * ui);
            for (int i = 0; i < n; i++)
                Spot1(tx, new Vector2((x + i * step + em / 2f) * s, cy * s), box * s, box * s, Color.white);
            return n > 0 ? n * step - em * 0.12f : 0f;
        }

        private bool Over(float x, float y, float w, float h) => mouse.x >= x && mouse.x < x + w && mouse.y >= y && mouse.y < y + h;

        // -- Drawing --------------------------------------------------------------------------------

        private float Age => now - openedAt;

        /// <summary>The opening: what comes in at `d` seconds pops (scale) and fades up (alpha, lift).</summary>
        private float In(float d, out float pop, out float lift)
        {
            float u = Mathf.Clamp01((Age - d) / 0.5f);
            pop = Bez(0.2f, 1.5f, 0.4f, 1f, u);
            float e = u * u * (3f - 2f * u);
            lift = 8f * (1f - e);
            return e;
        }

        private void Draw()
        {
            BuildWords();
            A = 1f;
            hover = null;
            int at = ControlAt(mouse);
            if (at >= IdNode && at < IdNode + spots.Count) hover = spots[at - IdNode];
            else if (at == IdMana) hover = manaSpot;

            DrawSky();
            DrawHead();
            DrawColumns();
            DrawKey();
            DrawPanel();
            DrawToast();
            DrawHint();
        }

        private void DrawSky()
        {
            Img(tex.Sky.Full, 0f, 0f, SW, SH, Color.white);
            // the light behind the panel, in the colour of what is picked: the one before it fades as it comes
            float k = Mathf.Clamp01((now - glowAt) / 0.9f);
            const float gx = 980f, gy = -160f, gs = 1400f;
            if (k < 1f) Img(tex.Bloom, SW - DesignW + gx, gy + dy, gs, gs, Fade(glowFrom, 0.26f * (1f - k)));
            Img(tex.Bloom, SW - DesignW + gx, gy + dy, gs, gs, Fade(glowTo, 0.26f * k));
            // the astrolabe, turning, faint
            float wheel = 1100f;
            Spot1(tex.Wheel.At(wheel * s * ui), new Vector2((300f + wheel / 2f) * s, (160f + dy + wheel / 2f) * s), wheel * s, wheel * s,
                new Color(1f, 1f, 1f, 0.07f), Age * 1.5f + 0.01f);
            // diamonds of light going up, in the colour of what is picked
            Color mc = Color.Lerp(picked != null ? picked.e.color : GoldHi, Color.white, 0.35f);
            float t = Age * 1000f;
            for (int i = 0; i < moteX.Length; i++)
            {
                float y = Mathf.Repeat(moteY[i] - t * 0.001f * moteV[i], 1f), x = moteX[i] + Mathf.Sin(t * 0.0004f + moteP[i]) * 0.01f;
                float a = (0.18f + 0.4f * (0.5f + 0.5f * Mathf.Sin(t * 0.0012f + moteP[i]))) * moteD[i];
                float w = moteS[i] * 1.6f * 16f / 14f, h = moteS[i] * 3.4f * 34f / 32f;
                Img(tree.Mote, x * SW - w / 2f, y * SH - h / 2f, w, h, Fade(mc, a));
            }
            // the frame's four corners
            Texture2D corner = ManaTabTex.Corner;
            Color cc = new Color(1f, 1f, 1f, 0.9f);
            ImgUV(corner, 18f, 18f, 64f, 64f, new Rect(0f, 0f, 1f, 1f), cc);
            ImgUV(corner, SW - 82f, 18f, 64f, 64f, new Rect(1f, 0f, -1f, 1f), cc);
            ImgUV(corner, 18f, SH - 82f, 64f, 64f, new Rect(0f, 1f, 1f, -1f), cc);
            ImgUV(corner, SW - 82f, SH - 82f, 64f, 64f, new Rect(1f, 1f, -1f, -1f), cc);
        }

        private Rect CloseRect => new Rect(SW - 60f - 62f, 46f, 62f, 62f);

        private Rect SlotsRect(out float numW, out float smallW)
        {
            numW = WU(SlotsNumber, 22f);
            smallW = WU(SlotsLabel, 14f);
            float w = 18f + core.AffinitySlots * 27f + numW + 12f + smallW + 24f;
            return new Rect(SW - 60f - 62f - 18f - w, 50f, w, 54f);
        }

        private string slotsNumber, rollTip;

        /// <summary>A slot is free: clicking the slots rolls an affinity into it.</summary>
        private bool CanRoll => core.IsMage && core.AttunedCount < core.AffinitySlots;
        private int slotsA = -1, slotsB = -1;

        private string SlotsNumber
        {
            get
            {
                if (slotsA != core.AttunedCount || slotsB != core.AffinitySlots)
                {
                    slotsA = core.AttunedCount;
                    slotsB = core.AffinitySlots;
                    slotsNumber = slotsA + " / " + slotsB;
                }
                return slotsNumber;
            }
        }

        private void DrawHead()
        {
            Img(tex.Crest, 64f + 43f - 48.2f, 44f + 43f - 48.2f, 96.4f, 96.4f, Color.white);
            Big(title, 170f, 44f, 760f, 58f, 54f, GoldHi, TextAnchor.MiddleLeft);
            Up(sub, 170f, 104f, 560f, 26f, 19f, Cream);

            // raw mana, pinned first
            float age = Age;
            DrawMedal(manaSpot, new Vector2(manaSpot.cx * s, manaSpot.cy * s), manaSpot.size, manaSpot.size, 1f, age);
            float tx = ManaX + ManaNode + 18f;
            Big(manaTitle, tx, 46f, 420f, 34f, 32f, manaSpot == hover ? Color.white : GoldHi, TextAnchor.MiddleLeft);
            Up(manaLine, tx, 82f, 420f, 18f, 15f, Muted);
            float cw = WU(manaChip, 13.5f) + 26f;
            Pill(tree.Chip, tx, 108f, cw, 26f, 52f, Color.white);
            Up(manaChip, tx, 108f, cw, 26f, 13.5f, Cream, TextAnchor.MiddleCenter);

            // the slots: how many affinities the mage is attuned to, of how many they can be
            Rect r = SlotsRect(out float numW, out float smallW);
            float bu = (now - slotsAt) / 0.45f, bump = bu >= 0f && bu < 1f ? 1f + 0.12f * Mathf.Sin(Mathf.Clamp01(bu) * Mathf.PI) * (1f - bu) * 1.6f : 1f;
            {
                float cx = r.center.x, cy = r.center.y, w = r.width * bump, h = r.height * bump, x = cx - w / 2f, y = cy - h / 2f;
                // A free slot: the pill breathes gold and a click rolls it.
                bool roll = CanRoll, overRoll = roll && ControlAt(mouse) == IdSlots;
                Color pc = !roll ? Color.white : overRoll ? GoldHi : Color.Lerp(Color.white, GoldHi, 0.5f - 0.5f * Mathf.Cos(now * 3f));
                Pill(tree.Purse, x, y + (overRoll ? -2f : 0f), w, h, 108f * bump, pc);
                if (overRoll) TooltipHandler.TipRegion(new Rect(r.x * s, r.y * s, r.width * s, r.height * s), rollTip ?? (rollTip = "MO_Grimoire_RollTip".Translate(pawn.LabelShortCap.Named("PAWN"))));
                float px = x + 18f * bump;
                for (int i = 0; i < core.AffinitySlots; i++)
                {
                    Spot1(i < core.AttunedCount ? tex.SlotOn : tex.Slot, new Vector2((px + 10.5f * bump) * s, cy * s), 40f * bump * s, Color.white);
                    px += 27f * bump;
                }
                Up(SlotsNumber, px, y, numW * bump + 4f, h, 22f * bump, Cream);
                Up(SlotsLabel, px + (numW + 12f) * bump, y + 2f * bump, smallW * bump + 4f, h, 14f * bump, Muted);
            }

            // the way out
            Rect close = CloseRect;
            bool overClose = hot == IdClose || ControlAt(mouse) == IdClose;
            float cs = 108f * (overClose ? 1.07f : 1f);
            Img(overClose ? tree.CloseHover : tree.Close, close.center.x - cs / 2f, close.center.y - cs / 2f, cs, cs, Color.white);
        }

        private void DrawColumns()
        {
            float age = Age;
            for (int ci = 0; ci < columns.Count; ci++)
            {
                Column col = columns[ci];
                float x = col.x, y0 = ColTop + dy;
                Color rc = Rarity[col.stars], lane = Rarity[Mathf.Min(6, col.stars + 1)];

                // its head: the class, its stars, a word on it, its rule, and over the lane the divergents' rarity
                float a = In(col.d, out _, out float lift);
                A = a;
                Big(col.kind, x, y0 + lift, col.kindW + 8f, 38f, 36f, rc, TextAnchor.MiddleLeft);
                Stars(col.stars, x + col.kindW + 14f, y0 + 19f + lift, 21f);
                Up(col.note, x, y0 + 42f + lift, 400f, 18f, 14f, Muted);
                Img(tex.Rule, x, y0 + 70f, 400f, 2f, Fade(rc, 0.7f));
                Up(col.divergent, x + 132f, y0 + 80f + lift, col.dvW + 4f, 18f, 14f, lane);
                Stars(col.stars + 1, x + 132f + col.dvW + 9f, y0 + 89f + lift, 13f);

                // the divergents' lane
                float laneH = col.fams.Count * RowH;
                Img(tex.Lane, x + LaneX, y0 + 104f, LaneW, laneH, Fade(lane, 0.07f));
                ImgUV(tex.Dash, x + LaneX, y0 + 104f, 1f, laneH, new Rect(0f, 0f, 1f, laneH / 8f), Fade(lane, 0.32f));
                A = 1f;

                foreach (Family f in col.fams)
                {
                    float fy = f.y + dy;
                    AffinityBook.Entry pe = f.parent.e;
                    float pa = In(f.parent.d, out _, out _);
                    A = pa;
                    Img(tex.Plate, f.x - 6f, fy, 108f, 120f, Fade(pe.color, 0.2f));
                    // the link from it to its three, gold, brighter when one of them is under the mouse or picked
                    bool on = (picked != null && (picked == f.parent || f.kids.Contains(picked))) || (hover != null && (hover == f.parent || f.kids.Contains(hover)));
                    if (f.kids.Count > 0) DrawFork(f.x, fy, Fade(on ? GoldHi : Gold, on ? 0.85f : 0.34f));   // Death has none
                    A = 1f;
                    DrawNode(f.parent, f.x + 48f, fy + 46f, age);
                    for (int i = 0; i < f.kids.Count; i++) DrawNode(f.kids[i], f.x + 178f + i * SlotW, fy + 44f, age);
                }
            }
            A = 1f;
        }

        // The page's link: M88 46 C106 46 104 4 122 4 H362, and a short drop to each divergent.
        private void DrawFork(float x, float y, Color c)
        {
            float thick = Mathf.Max(3f * s, 2.4f / ui);
            Texture2D line = tree.Line;
            Vector2 prev = new Vector2((x + 88f) * s, (y + 46f) * s);
            for (int i = 1; i <= 8; i++)
            {
                float t = i / 8f, u = 1f - t;
                float px = u * u * u * 88f + 3f * u * u * t * 106f + 3f * u * t * t * 104f + t * t * t * 122f;
                float py = u * u * u * 46f + 3f * u * u * t * 46f + 3f * u * t * t * 4f + t * t * t * 4f;
                var p = new Vector2((x + px) * s, (y + py) * s);
                Seg(prev, p, thick, line, c);
                prev = p;
            }
            Seg(prev, new Vector2((x + 362f) * s, (y + 4f) * s), thick, line, c);
            for (int i = 0; i < 3; i++)
            {
                float lx = x + 178f + i * SlotW;
                Seg(new Vector2(lx * s, (y + 4f) * s), new Vector2(lx * s, (y + 13f) * s), thick, line, c);
            }
        }

        private void DrawNode(Spot sp, float cx, float cy, float age)
        {
            float a = In(sp.d, out float pop, out float lift);
            if (a <= 0f) return;
            A = Mathf.Clamp01(pop);
            float size = sp.size * Mathf.Max(0f, pop) * sp.grow;
            DrawMedal(sp, new Vector2(cx * s, cy * s), size, sp.size, 1f, age);

            // its name and its stars under it
            A = a;
            float top = cy + sp.size / 2f + 4f + lift, px = sp.big ? 15f : 12.5f, lineH = sp.big ? 16f : 13f, w = sp.big ? 112f : 92f;
            bool on = core.IsAttuned(sp.e.key);
            Color nc = on ? GoldHi : sp == hover || sp == picked ? Color.white : Cream;
            string[] lines = sp.lines;
            if (lines != null)
                for (int j = 0; j < lines.Length; j++)
                    Up(lines[j], cx - w / 2f, top + j * lineH, w, lineH, px, nc, TextAnchor.MiddleCenter);
            float em = sp.big ? 12f : 10.5f, sw = sp.e.stars * em * 1.12f - em * 0.12f;
            Stars(sp.e.stars, cx - sw / 2f, top + (lines?.Length ?? 1) * lineH + 3f + em / 2f, em);
            A = 1f;
        }

        /// <summary>
        /// A medallion, as the page's .gm: its halo (gold and breathing when attuned), its disc in its night, its
        /// picture's glow, its picture (turning when picked), its rarity's ring, its badge when attuned, the pick
        /// ring when picked, and a burst when it has just been attuned. `g` in GUI units, `size` in stage pixels.
        /// `rest` is the size it comes to rest at: its bakes are picked for that one, not for every size it pops,
        /// grows or is hovered through (one bake of each piece a medallion, not five).
        /// </summary>
        private void DrawMedal(Spot sp, Vector2 g, float size, float rest, float alpha, float age, bool inPanel = false)
        {
            if (size <= 0.5f) return;
            AffinityBook.Entry e = sp.e;
            float k = size * s, kr = rest * s;
            bool on = core.IsAttuned(e.key), sel = sp == picked && !inPanel;
            float keepA = A;
            A *= alpha;

            if (on)
            {
                float w = 0.5f - 0.5f * Mathf.Cos(age * Mathf.PI * 2f / 3f);
                Spot1(tex.Halo, g, k * GrimoireTex.HaloBox * Mathf.Lerp(1f, 1.06f, w), kr * GrimoireTex.HaloBox, Fade(GoldHi, Mathf.Lerp(0.6f, 0.3f, w)));
            }
            else Spot1(tex.Halo, g, k * GrimoireTex.HaloBox, kr * GrimoireTex.HaloBox, Fade(e.color, 0.294f));
            if (sel)
            {
                const float PickBox = 1.36f * 156f / 148f;
                Spot1(tree.Pick, g, k * PickBox, kr * PickBox, Color.white, age * 40f + 0.01f);
            }
            float since = now - sp.attunedAt;
            if (since >= 0f && since < 0.9f)
            {
                float u = Bez(0.1f, 0.7f, 0.2f, 1f, since / 0.9f);
                // one bake for the whole burst: the one for its middle size
                Spot1(tree.Burst, g, k * 2.37f * Mathf.Lerp(0.6f, 3.1f, u), kr * 2.37f * 1.85f, new Color(1f, 1f, 1f, 1f - u));
            }

            Spot1(tex.Disc, g, k * GrimoireTex.DiscBox, kr * GrimoireTex.DiscBox, Night(e.color, 0.2f));
            // its picture, once a size of it is made (asked here, made a few a frame by GrimoireArt.Work)
            GrimoireArt art = GrimoireArt.For(e.key);
            Texture2D pic = art.At(kr * 0.76f * ui);
            if (pic != null)
            {
                float turn = sel || inPanel ? age * 9f + 0.01f : 0f, aw = k * 0.76f;
                if (art.Glow != null) Spot1(art.Glow, g, aw * art.GlowK, aw * art.GlowK, new Color(1f, 1f, 1f, 0.85f), turn);
                Spot1(pic, g, aw, aw, Color.white, turn);
            }
            Spot1(tex.RingOf(e.stars), g, k * GrimoireTex.RingBox, kr * GrimoireTex.RingBox, Color.white);
            if (on)
            {
                float bs = k * 0.3f, bk = bs * 1.6f;
                Spot1(tex.Badge, new Vector2(g.x + k * 0.52f - bs / 2f, g.y + k * 0.52f - bs / 2f), bk, kr * 0.3f * 1.6f, Color.white);
            }
            if (since >= 0f && since < 0.9f)
            {
                float e2 = Bez(0.1f, 0.7f, 0.3f, 1f, since / 0.9f);
                for (int j = 0; j < 14; j++)
                {
                    float ang = j / 14f * Mathf.PI * 2f + Hash(sp.index * 31 + j, 7) * 0.4f, r = (60f + Hash(sp.index * 57 + j, 9) * 60f) * s;
                    var p = new Vector2(g.x + Mathf.Cos(ang) * r * e2, g.y + (Mathf.Sin(ang) * r - 20f * s) * e2);
                    float sc = Mathf.Lerp(1.2f, 0.2f, e2) * s;
                    Spot1(tree.Spark.At(14.4f * s * ui), p, 12f * sc, 18f * sc, new Color(1f, 1f, 1f, 1f - e2), ang * Mathf.Rad2Deg + 90f);
                }
            }
            A = keepA;
        }

        private void DrawKey()
        {
            float x = 64f, y = KeyTop + dy;
            A = In(0.5f, out _, out _);
            Up(keyLabel, x, y, 410f, 16f, 13.5f, Muted);
            for (int n = 3; n <= 6; n++)
            {
                float ry = y + 22f + (n - 3) * 42f, cy = ry + 21f;
                A = In(0.5f + n * 0.05f, out _, out _);
                var g = new Vector2((x + 16f) * s, cy * s);
                Spot1(tex.Disc, g, 32f * s * GrimoireTex.DiscBox, Navy);
                Spot1(tex.RingOf(n), g, 32f * s * GrimoireTex.RingBox, Color.white);
                Stars(n, x + 46f, cy, 15f);
                if (keySmall[n] != null)
                {
                    Up(keyMain[n], x + 164f, cy - 16f, 246f, 16f, 14f, Cream);
                    Up(keySmall[n], x + 164f, cy, 246f, 14f, 12f, Muted);
                }
                else Up(keyMain[n], x + 164f, cy - 8f, 246f, 16f, 14f, Cream);
            }
            A = 1f;
        }

        // -- The panel: what is known of the affinity picked --------------------------------------

        /// <summary>The panel's words and places, worked out when what they say changes and not every frame.</summary>
        private sealed class Page
        {
            public Spot sp;
            public bool on, free, raw, attuneNow;
            public int count, slots;
            public float s, ui;
            public string chipA, chipB, name, rank, state, act, act2, kinLabel;
            public float chipAW, chipBW, rankW;
            public List<string> desc, stateLines;
            public readonly List<string> rowLabel = new List<string>(), rowValue = new List<string>();
            public readonly List<string> chips = new List<string>();
            public readonly List<Vector2> chipAt = new List<Vector2>();
            public readonly List<float> chipW = new List<float>();
            public readonly List<Spot> kin = new List<Spot>();
            public readonly List<string> kinName = new List<string>();
            public float contentH, scrollBottom, stateTop, stateH, pathsTop, kinTop;
            public bool stateOk;
        }

        private Page page;

        private Vector2 PanelOrigin => new Vector2(SW - PanelRight - PanelW, PanelTop + dy);

        private Page Panel()
        {
            Spot sp = picked;
            if (sp == null) return null;
            AffinityBook.Entry e = sp.e;
            bool on = core.IsAttuned(e.key);
            int count = core.AttunedCount, slots = core.AffinitySlots;
            Page p = page;
            if (p != null && p.sp == sp && p.on == on && p.count == count && p.slots == slots && p.s == s && p.ui == ui) return p;

            p = page = new Page { sp = sp, on = on, count = count, slots = slots, s = s, ui = ui, raw = e.raw };
            p.free = count < slots;
            p.attuneNow = false;     // a free slot is rolled from the slots at the top (CanRoll), never chosen here
            string who = pawn.LabelShortCap;
            p.chipA = (e.raw ? "MO_Grimoire_EveryMage".Translate().ToString() : e.parent != null ? Affinities.KindLabel(Affinities.Kind.Divergent) : Affinities.KindLabel(e.kind)).ToUpperInvariant();
            p.chipB = (e.raw ? "MO_Grimoire_NotRolled".Translate().ToString()
                : e.parent != null ? "MO_Grimoire_Of".Translate(Affinities.Label(e.parent).ToLowerInvariant().Named("PARENT")).ToString() : e.role).ToUpperInvariant();
            p.chipAW = WU(p.chipA, 13.5f) + 38f;
            p.chipBW = WU(p.chipB, 13.5f) + 38f;
            p.name = e.label.ToUpperInvariant();
            p.rank = (e.raw ? "MO_Grimoire_EveryMageHasIt".Translate().ToString() : "MO_Grimoire_Odds".Translate(Affinities.OddsOf(e.key).ToString("N0", CultureInfo.InvariantCulture).Named("N")).ToString()).ToUpperInvariant();
            p.rankW = WU(p.rank, 15f);
            p.desc = UiText.Wrap(Capital(e.line), 18.5f * s, 380f * s);
            if (!e.raw)
            {
                p.rowLabel.Add("MO_Grimoire_Role".Translate().ToString().ToUpperInvariant());
                p.rowValue.Add(e.role);
            }
            p.rowLabel.Add("MO_Grimoire_Spells".Translate().ToString().ToUpperInvariant());
            p.rowValue.Add("MO_Grimoire_SpellsIn".Translate(e.spells.Named("N"), e.paths.Count.Named("PATHS")));

            // the content of the list, from its top: the description, the rows, the paths in chips, its kin
            float y = p.desc.Count * 26f + 4f + p.rowLabel.Count * 47f;
            p.pathsTop = y + 10f;
            float cx = 2f, cyy = p.pathsTop;
            foreach (string path in e.paths)
            {
                string label = ("MO_Path_" + path).CanTranslate() ? ("MO_Path_" + path).Translate().ToString() : path;
                string up = label.ToUpperInvariant();
                float w = WU(up, 13.5f) + 26f;
                if (cx > 2f && cx + w > 378f) { cx = 2f; cyy += 34f; }
                p.chips.Add(up);
                p.chipAt.Add(new Vector2(cx, cyy));
                p.chipW.Add(w);
                cx += w + 8f;
            }
            y = e.paths.Count > 0 ? cyy + 26f : y;
            if (e.raw)
                p.kinLabel = null;
            else
            {
                Spot parent = e.parent != null ? SpotOf(e.parent) : null;
                if (parent != null) p.kin.Add(parent);
                AffinityBook.Entry family = e.parent != null ? AffinityBook.Get(e.parent) : e;
                foreach (AffinityBook.Entry d in family.divergents)
                    if (d != e) { Spot ds = SpotOf(d.key); if (ds != null) p.kin.Add(ds); }
                p.kinLabel = (e.parent != null ? "MO_Grimoire_KinOf" : "MO_Grimoire_KinDivergents").Translate().ToString().ToUpperInvariant();
                foreach (Spot k in p.kin) p.kinName.Add(k.e.label.ToUpperInvariant());
            }
            p.kinTop = y + 12f;
            p.contentH = p.kin.Count > 0 ? p.kinTop + 16f + 6f + 64f + 8f : y + 8f;

            // its state and the buttons, from the bottom up
            p.stateOk = e.raw || on;
            p.state = (e.raw ? "MO_Grimoire_StateEvery".Translate().ToString()
                : on ? "MO_Grimoire_StateAttuned".Translate(who.Named("PAWN")).ToString()
                : core.Unattuned ? "MO_Grimoire_StateUnattuned".Translate(who.Named("PAWN")).ToString()
                : p.free ? "MO_Grimoire_StateFree".Translate(who.Named("PAWN")).ToString()
                : "MO_Grimoire_StateSealed".Translate(who.Named("PAWN")).ToString()).ToUpperInvariant();
            p.stateLines = UiText.Wrap(p.state, 16.5f * s, 328f * s);
            if (p.stateOk) p.stateH = p.stateLines.Count * 21f + 4f;
            else p.stateH = Mathf.Max(48f, p.stateLines.Count * 21f + 22f);
            p.act = (p.attuneNow ? "MO_Grimoire_Attune" : e.key == fromTree ? "MO_Grimoire_BackToTree" : on ? "MO_Grimoire_OpenTree" : "MO_Grimoire_ReadTree").Translate().ToString().ToUpperInvariant();
            p.act2 = p.attuneNow ? "MO_Grimoire_ReadTree".Translate().ToString().ToUpperInvariant() : null;
            float stateBottom = p.act2 != null ? 726f : 782f;
            p.stateTop = stateBottom - p.stateH;
            p.scrollBottom = p.stateTop - 10f;
            return p;
        }

        private static string Capital(string str) => string.IsNullOrEmpty(str) ? str : char.ToUpperInvariant(str[0]) + str.Substring(1);

        private void DrawPanel()
        {
            Page p = Panel();
            if (p == null) return;
            Vector2 o = PanelOrigin;
            float x = o.x, y = o.y;
            float u = Mathf.Clamp01((now - pickedAt) / 0.42f);

            // Each piece comes up into place in turn when another affinity is picked.
            float Rise(int index, out float alpha)
            {
                float v = Mathf.Clamp01((now - pickedAt - 0.04f * index) / 0.42f), ee = v * v * (3f - 2f * v);
                alpha = ee;
                return 8f * (1f - ee);
            }

            A = 1f;
            Img(tree.Cloud, x - 60f, y + 40f, PanelW + 120f, PanelH + 40f, new Color(0f, 0f, 0f, 0.5f));
            Img(tree.Panel, x, y, PanelW, PanelH, Color.white);

            float lift = Rise(0, out float a);
            A = a;
            float c0 = x + (PanelW - p.chipAW - 10f - p.chipBW) / 2f;
            Pill(tree.Chip, c0, y + 92f + lift, p.chipAW, 26f, 52f, Color.white);
            Up(p.chipA, c0, y + 92f + lift, p.chipAW, 26f, 13.5f, Cream, TextAnchor.MiddleCenter);
            Pill(tree.Chip, c0 + p.chipAW + 10f, y + 92f + lift, p.chipBW, 26f, 52f, Color.white);
            Up(p.chipB, c0 + p.chipAW + 10f, y + 92f + lift, p.chipBW, 26f, 13.5f, Cream, TextAnchor.MiddleCenter);

            lift = Rise(1, out a);
            A = a;
            DrawMedal(p.sp, new Vector2((x + PanelW / 2f) * s, (y + 196f + lift) * s), 136f, 136f, 1f, Age, inPanel: true);

            lift = Rise(2, out a);
            A = a;
            Big(p.name, x + 38f, y + 270f + lift, 380f, 46f, 44f, GoldHi);

            lift = Rise(3, out a);
            A = a;
            {
                int n = p.sp.e.stars;
                float sw = n > 0 ? n * 22f * 1.12f - 22f * 0.12f + 12f : 0f, total = sw + p.rankW, rx = x + (PanelW - total) / 2f;
                Stars(n, rx, y + 331f + lift, 22f);
                Up(p.rank, rx + sw, y + 320f + lift, p.rankW + 4f, 22f, 15f, Muted);
            }

            lift = Rise(4, out a);
            A = a;
            Img(tree.Divider, x + 38f, y + 351f + lift, 380f, 20f, Color.white);

            // the list: it scrolls when it is longer than its place
            lift = Rise(5, out a);
            A = a;
            const float listTop = 380f;
            float viewH = p.scrollBottom - listTop;
            scrollMax = Mathf.Max(0f, p.contentH - viewH);
            scroll = Mathf.Clamp(scroll, 0f, scrollMax);
            var clip = new Rect(Snap((x + 30f) * s), Snap((y + listTop + lift) * s), Snap(396f * s), Snap(viewH * s));
            GUI.BeginGroup(clip);
            try
            {
                float gx = 8f, gy = -scroll;
                for (int i = 0; i < p.desc.Count; i++)
                    Txt(p.desc[i], gx, gy + i * 26f, 380f, 26f, 18.5f, Cream);
                gy += p.desc.Count * 26f + 4f;
                for (int i = 0; i < p.rowLabel.Count; i++)
                {
                    gy += 5f;
                    Img(tree.Row, gx, gy, 380f, 42f, Color.white);
                    Up(p.rowLabel[i], gx + 20f, gy, 180f, 37f, 18f, Muted);
                    Txt(p.rowValue[i], gx + 150f, gy, 210f, 37f, 18f, Cream, TextAnchor.MiddleRight);
                    gy += 42f;
                }
                for (int i = 0; i < p.chips.Count; i++)
                {
                    Vector2 cp = p.chipAt[i];
                    Pill(tree.Chip, gx + cp.x, cp.y - scroll, p.chipW[i], 26f, 52f, Color.white);
                    Up(p.chips[i], gx + cp.x, cp.y - scroll, p.chipW[i], 26f, 13.5f, Cream, TextAnchor.MiddleCenter);
                }
                if (p.kin.Count > 0)
                {
                    float ky = p.kinTop - scroll;
                    Up(p.kinLabel, gx - 4f, ky, 380f, 16f, 13.5f, Muted);
                    ky += 22f;
                    for (int i = 0; i < p.kin.Count; i++)
                    {
                        float kx = gx + i * 130f;
                        bool over = ControlAt(mouse) == IdKin + i;
                        // inside the group a GUI unit is still s stage pixels: the medallion's middle is in the group's frame
                        DrawMedal(p.kin[i], new Vector2((kx + 60f) * s, (ky + 23f) * s), 46f * (over ? 1.08f : 1f), 46f, 1f, Age, inPanel: false);
                        Up(p.kinName[i], kx, ky + 51f, 120f, 13f, 11.5f, over ? Cream : Muted, TextAnchor.MiddleCenter);
                    }
                }
            }
            finally
            {
                GUI.EndGroup();
            }
            if (scrollMax > 0.5f)
            {
                Color veil = C(11, 16, 38);
                if (scroll > 0.5f) Img(tree.Fade, x + 30f, y + listTop + lift, 396f, 22f, veil);
                if (scroll < scrollMax - 0.5f) ImgUV(tree.Fade, x + 30f, y + p.scrollBottom + lift - 30f, 396f, 30f, new Rect(0f, 1f, 1f, -1f), veil);
            }

            // its state, and the buttons
            A = 1f;
            float sy = y + p.stateTop;
            if (p.stateOk)
            {
                float top = sy + (p.stateH - p.stateLines.Count * 21f) / 2f;
                for (int i = 0; i < p.stateLines.Count; i++)
                {
                    string line = p.stateLines[i];
                    float lw = WU(line, 16.5f), lx = x + (PanelW - lw) / 2f, ly = top + i * 21f;
                    Up(line, lx, ly, lw + 4f, 21f, 16.5f, GoldHi);
                    if (i == 0)
                    {
                        Spot1(tex.SlotOn, new Vector2((lx - 16f) * s, (ly + 10.5f) * s), 24f * s, Color.white);
                        Spot1(tex.SlotOn, new Vector2((lx + lw + 16f) * s, (ly + 10.5f) * s), 24f * s, Color.white);
                    }
                }
            }
            else
            {
                Img(tree.Needs, x + 38f, sy, 380f, p.stateH, Color.white);
                float top = sy + (p.stateH - p.stateLines.Count * 21f) / 2f;
                for (int i = 0; i < p.stateLines.Count; i++)
                    Up(p.stateLines[i], x + 64f, top + i * 21f, 328f, 21f, 16.5f, Cream, TextAnchor.MiddleCenter);
            }
            int at = ControlAt(mouse);
            if (p.act2 != null)
            {
                bool over = at == IdAct2;
                Pill(over ? tex.GhostHover : tex.Ghost, x + 38f, y + 736f, 380f, 46f, 92f, Color.white);
                Up(p.act2, x + 38f, y + 736f, 380f, 46f, 17f, over ? Color.white : Cream, TextAnchor.MiddleCenter);
            }
            {
                bool over = at == IdAct, down = over && hot == IdAct;
                float by = y + 794f + (down ? 1f : over ? -2f : 0f);
                Img(over ? tree.LearnHover : tree.Learn, x + 38f, by, 380f, 72f, Color.white);
                Up(p.act, x + 38f, by, 380f, 72f, 25f, Ink, TextAnchor.MiddleCenter);
                float gu = (Age % 3.4f) / 3.4f;
                if (gu > 0.55f)
                {
                    float gk = (gu - 0.55f) / 0.45f, gxm = Mathf.Lerp(40f, 340f, gk * gk * (3f - 2f * gk));
                    Img(ManaTabTex.Sheen, x + 38f + gxm - 34f, by + 6f, 68f, 60f, new Color(1f, 1f, 1f, 0.55f * Mathf.Sin(gk * Mathf.PI)));
                }
            }
            A = 1f;
        }

        private void DrawToast()
        {
            float u = (now - toastAt) / 2.3f;
            if (u < 0f || u >= 1f || toastB == null) return;
            float a, lift;
            if (u < 0.12f) { float k = u / 0.12f; k = k * k * (3f - 2f * k); a = k; lift = -30f * (1f - k); }
            else if (u < 0.78f) { a = 1f; lift = 0f; }
            else { float k = (u - 0.78f) / 0.22f; k = k * k * (3f - 2f * k); a = 1f - k; lift = -14f * k; }
            A = a;
            float w = Mathf.Max(WU(toastA, 17f), UiText.DisplayWidthUpper(toastB, 40f * s) / s) + 180f, x = (SW - w) / 2f, y = 150f + lift;
            Img(tree.Toast, x, y, w, 90f, Color.white);
            Img(tree.Cloud, SW / 2f - 220f, y + 20f, 440f, 70f, Fade(picked?.e.color ?? GoldHi, 0.16f));
            Up(toastA, x, y + 12f, w, 22f, 17f, Gold, TextAnchor.MiddleCenter);
            Big(toastB, x, y + 32f, w, 46f, 40f, Color.white);
            A = 1f;
        }

        private string[] hintLines;

        /// <summary>Under the primordials, level with the rarity key: seven secondaries reach the foot of the stage.</summary>
        private void DrawHint()
        {
            if (hintLines == null) hintLines = UiText.Wrap(hintText, 14f, 400f).ToArray();
            // under the primordials, however many there are (Death made them five)
            float y = Mathf.Max(808f, ColTop + HeadH + (columns.Count > 2 ? columns[2].fams.Count : 4) * RowH + 84f);
            for (int i = 0; i < hintLines.Length; i++) Up(hintLines[i], ColX[2], dy + y + i * 22f, 400f, 22f, 14f, Muted);
        }

        // -- Input ----------------------------------------------------------------------------------

        private int ControlAt(Vector2 at)
        {
            Vector2 keep = mouse;
            mouse = at;
            try
            {
                Rect close = CloseRect;
                if (Over(close.x, close.y, close.width, close.height)) return IdClose;
                if (CanRoll)
                {
                    Rect sr = SlotsRect(out _, out _);
                    if (Over(sr.x, sr.y, sr.width, sr.height)) return IdSlots;
                }
                Vector2 o = PanelOrigin;
                if (picked != null && Over(o.x, o.y + 40f, PanelW, PanelH - 40f))
                {
                    Page p = page;
                    if (Over(o.x + 38f, o.y + 794f, 380f, 72f)) return IdAct;
                    if (p?.act2 != null && Over(o.x + 38f, o.y + 736f, 380f, 46f)) return IdAct2;
                    if (p != null && p.kin.Count > 0)
                    {
                        float ky = o.y + 380f + p.kinTop - scroll + 22f;
                        if (ky >= o.y + 380f && ky + 64f <= o.y + p.scrollBottom + 30f)
                            for (int i = 0; i < p.kin.Count; i++)
                                if (Over(o.x + 38f + i * 130f, ky, 120f, 64f)) return IdKin + i;
                    }
                    return IdPanel;
                }
                if (Over(ManaX, ManaY, 440f, 120f)) return IdMana;
                for (int i = 0; i < spots.Count; i++)
                {
                    Spot sp = spots[i];
                    if (sp.pinned) continue;
                    float cy = sp.cy + dy, r = sp.size / 2f * 1.06f, ddx = mouse.x - sp.cx, ddy = mouse.y - cy;
                    if (ddx * ddx + ddy * ddy <= r * r) return IdNode + i;
                }
                return IdNone;
            }
            finally
            {
                mouse = keep;
            }
        }

        private void Handle(Event ev)
        {
            switch (ev.type)
            {
                case EventType.MouseDown when ev.button == 0:
                    hot = ControlAt(mouse);
                    ev.Use();
                    break;
                case EventType.MouseUp when ev.button == 0:
                {
                    int was = hot;
                    hot = IdNone;
                    if (was != IdNone && ControlAt(mouse) == was) Click(was);
                    ev.Use();
                    break;
                }
                case EventType.ScrollWheel:
                    if (ControlAt(mouse) >= IdAct)
                    {
                        scroll = Mathf.Clamp(scroll + Mathf.Clamp(ev.delta.y, -6f, 6f) * 16f, 0f, scrollMax);
                        ev.Use();
                    }
                    break;
            }
        }

        private void Click(int id)
        {
            if (id == IdClose) Close();
            else if (id == IdMana) Choose(manaSpot);
            else if (id >= IdNode && id < IdNode + spots.Count) Choose(spots[id - IdNode]);
            else if (id >= IdKin && id < IdKin + 3 && page != null && id - IdKin < page.kin.Count) Choose(page.kin[id - IdKin]);
            else if (id == IdAct && page != null)
            {
                if (page.attuneNow) Attune(page.sp);
                else OpenTree(page.sp.e);
            }
            else if (id == IdAct2 && page != null) OpenTree(page.sp.e);
            else if (id == IdSlots) Roll();
        }

        // The free slot's roll: the affinity it gives is picked, lit as it is attuned, and named in the toast.
        private void Roll()
        {
            string k = core.AttuneRandom();
            Spot sp = k != null ? SpotOf(k) : null;
            if (sp == null)
            {
                if (k == null) SoundDefOf.ClickReject.PlayOneShotOnCamera();
                slotsAt = now;
                return;
            }
            Pick(sp, quiet: true);
            sp.attunedAt = now;
            slotsAt = now;
            page = null;
            toastAt = now;
            toastA = "MO_Grimoire_ToastRolled".Translate().ToString().ToUpperInvariant();
            toastB = sp.e.label.ToUpperInvariant();
            SoundDefOf.Quest_Accepted.PlayOneShotOnCamera();
        }

        // Once on an affinity: it is picked. Twice: its tree.
        private void Choose(Spot sp)
        {
            float t = Time.realtimeSinceStartup;
            if (sp != null && sp == lastClick && t - lastClickAt < 0.38f) OpenTree(sp.e);
            else Pick(sp);
            lastClick = sp;
            lastClickAt = t;
        }

        private void Pick(Spot sp, bool quiet = false)
        {
            if (sp == null) return;
            if (sp != picked && !quiet) SoundDefOf.Tick_High.PlayOneShotOnCamera();
            glowFrom = picked != null ? picked.e.color : sp.e.color;
            glowTo = sp.e.color;
            glowAt = quiet ? now - 1f : now;
            picked = sp;
            pickedAt = quiet ? now - 1f : now;
            scroll = 0f;
            page = null;
        }

        private void Attune(Spot sp)
        {
            if (!core.Attune(sp.e.key))
            {
                SoundDefOf.ClickReject.PlayOneShotOnCamera();
                return;
            }
            sp.attunedAt = now;
            slotsAt = now;
            page = null;
            toastAt = now;
            toastA = "MO_Grimoire_ToastAttuned".Translate().ToString().ToUpperInvariant();
            toastB = sp.e.label.ToUpperInvariant();
            SoundDefOf.Quest_Accepted.PlayOneShotOnCamera();
        }

        /// <summary>To an affinity's tree: the tree under it (if another) closes and that one opens. Not attuned, it is read, not learned.</summary>
        private void OpenTree(AffinityBook.Entry e)
        {
            Close();
            if (e.key == fromTree) return;
            Find.WindowStack.TryRemove(typeof(Window_MagicTree), doCloseSound: false);
            Window_MagicTree.Open(pawn, e.key);
        }
    }
}
