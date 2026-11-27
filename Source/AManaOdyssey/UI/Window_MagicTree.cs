using System;
using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Forge;
using ManaOdyssey.Core;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// THE MAGIC TREE: the screen a mage's spells and passives are learned on, raw mana's or an affinity's. Opened from
    /// the Mana tab (<see cref="ITab_ManaCore"/>) and from the Grimoire (<see cref="Window_Grimoire"/>).
    ///
    /// The user's brief: "this UI needs to be very detached from Rimworld esthetic and classic UI ... a pretty gacha
    /// inspired window modal, with a navigator, a navigatable space with a tree to unlock all the skills, considering
    /// the higher the tier is (god emperor etc) the higher it is in the tree, the tree is one big tree mixing all
    /// branches. It needs to be very pretty and animated ... really make it look like another game."
    ///
    /// The look was agreed in a browser page first, AManaOdyssey-Dev/VfxForge/studio/magic_tree.html, and this is that
    /// page drawn by hand in the game: its layout, its numbers, its motion. A LOOK CHANGE IS MADE TWICE, there and here.
    /// Since 2026-10-24 the trees are AUTHORED DATA read by both (<see cref="MagicTree"/>, <see cref="MagicTreeDef"/>):
    /// spells are SQUARE, passives ROUND (small along the links, named notables, keystones), the links are straight and
    /// climb, the tiers are lines named at both ends, and an affinity's tree is in its own colours (<see cref="TreeLook"/>).
    /// What the mage has learned and their spell points are on <see cref="CompManaCore"/>.
    ///
    /// How it is drawn:
    ///  - a full-screen window with no background of the game's. The page's 1920 x 1080 STAGE is scaled to the screen;
    ///    a screen of another shape gets a wider or taller stage, never bars.
    ///  - every rect is scaled by hand (<see cref="s"/>), not with GUI.matrix, so text is still drawn pixel-exact by
    ///    <see cref="UiText"/> and what RimWorld 1.7 does to GUI images is known: it snaps an unrotated image to whole
    ///    pixels, position and size apart, so the parts of a node are snapped here, together (<see cref="Spot"/>); it
    ///    has no mipmaps, so every texture is a <see cref="Lod"/>.
    ///  - nothing here is a RimWorld widget (but the dev buttons). Drawing is done on Repaint, input in
    ///    <see cref="Handle"/>, and what moves is moved once a frame in <see cref="WindowUpdate"/>: OnGUI runs several
    ///    times a frame. What it has not read yet is read a little a frame (<see cref="UiLoad"/>).
    ///  - a link, a tier's line, is a line of short turned quads (<see cref="Seg"/>).
    /// </summary>
    public class Window_MagicTree : Window
    {
        // -- magic_tree.html's numbers ---------------------------------------------------------
        private const float DesignW = 1920f, DesignH = 1080f;
        private const float ViewCy = 570f, CxWide = 1230f, CxPanel = 985f;
        private const float ZoomMin = 0.3f, ZoomMax = 1.5f;
        private const float PanelW = 456f, PanelH = 900f, PanelRight = 54f, PanelTop = 108f, PanelSlide = 620f;
        private const float NavX = 74f, NavY = 214f, NavW = 380f, NavItemH = 74f;
        private const float RailX = 470f, RailY = 250f;
        private const float FarZoom = 0.56f;
        /// <summary>How large the Grimoire's soft light (a white Halo) is drawn for the page's halo box: its gradient ends sooner.</summary>
        private const float HaloScale = 1.41f;

        private const int IdNone = 0, IdClose = 1, IdPurse = 2, IdPanel = 3, IdTabA = 4, IdTabB = 5, IdLearn = 6, IdView = 7, IdGrimoire = 8, IdForge = 9, IdHide = 10, IdNav = 100, IdRail = 200, IdAff = 300;

        private static readonly Color Cream = C(236, 229, 216), Muted = C(165, 164, 166), Gold = C(217, 184, 120), GoldHi = C(246, 226, 172),
            Ink = C(59, 67, 84), Night = C(6, 9, 26), LockedGlyph = new Color(0.55f, 0.58f, 0.65f, 0.5f);

        private static Color C(int r, int g, int b, float a = 1f) => new Color(r / 255f, g / 255f, b / 255f, a);

        private static Color Fade(Color c, float a) => new Color(c.r, c.g, c.b, c.a * a);

        private readonly Pawn pawn;
        private readonly CompManaCore core;
        private readonly MagicTree tree;
        private readonly TreeTex tex;
        private readonly TreeLook look;
        private readonly PanelSet panelTex;
        private readonly Func<MagicTree.Node, int> shownLevel;

        // The stage: GUI units a stage pixel, its size in stage pixels, how far its middle is from the page's.
        private float s = 1f, SW = DesignW, SH = DesignH, dx, dy, ui = 1f;
        private Vector2 mouse;                  // in stage pixels
        private float now, lastUpdate, openedAt;
        private float A = 1f;                   // what is being drawn is this much there

        // The camera: the point of the tree in the middle of the view, and the zoom. How far it may go is the tree's.
        private float camX, camY, camZ = 0.5f;
        private readonly float camXMin, camXMax, camYMin, camYMax;
        private bool flying;
        private float flyAt, flyDur;
        private Vector3 flyFrom, flyTo;
        private Vector2 vel;                    // tree pixels a second: it glides on a little when let go
        private float vcx = CxWide;
        private bool dragging, dragMoved;
        private Vector2 dragStart, dragCam, dragLast;
        private float dragLastAt;

        // What is chosen.
        private MagicTree.Node picked, shown, hover, lastPick;
        private float lastPickAt = -10f, pickedAt = -10f;
        private string pathOn;                  // null: the whole tree
        private bool tabB;
        private float tabAt = -10f;
        private float panelFrom, panelTo, panelFadeFrom, panelAt = -10f;
        private float scroll, scrollMax;
        private int hot;                        // the control the mouse went down on
        private string hint;                    // what the line at the foot says this frame

        // What eases, a value a node.
        private readonly float[] grow, pickA, landed;
        private readonly float[] navK;
        private float nameA = 1f, dimK;

        // A node being learned: the light runs up its links first.
        private MagicTree.Node learning;
        private bool learnFirst;
        private float fillAt = -10f, landAt = -10f;
        private readonly List<MagicTree.Link> filling = new List<MagicTree.Link>();
        private float purseAt = -10f, toastAt = -10f;
        private string toastA, toastB;

        // Made once.
        private string[][] nameLines;
        private readonly string[] tierNames = new string[MagicTree.TierCount];
        private float bandHalf;
        private readonly float[] moteX, moteY, moteS, moteV, moteP, moteD, moteF;
        private PanelText panel;

        /// <summary>
        /// A tree: raw mana's by default, or an affinity's (from the Grimoire, <see cref="Window_Grimoire"/>), each in its
        /// own colours. A mage who is not attuned to it can read it, not learn from it (SEALED).
        /// </summary>
        public static void Open(Pawn pawn, string affinity = AffinityBook.ManaKey) => Open(pawn, affinity, false);

        // `quick`: switched to from another tree (the selector), so it skips the opening and starts where the opening ends.
        private static void Open(Pawn pawn, string affinity, bool quick)
        {
            if (pawn?.TryGetComp<CompManaCore>() == null) return;
            // A texture that is not there has been named in the log by UiTex.Load.
            if (!TreeTex.Get().Ready || !ManaTabTex.Ready) return;
            if (MagicTree.For(affinity) is MagicTree t && t.nodes.Count == 0) return;
            pawn.TryGetComp<CompManaCore>().Notify_TreeOpened(affinity);
            Find.WindowStack.Add(new Window_MagicTree(pawn, affinity) { quick = quick });
        }

        private bool quick;
        private readonly bool raw;
        /// <summary>The trees the selector switches between (2026-11-17, the user: "a selector ... similar to the spell
        /// forge to quickly switch affinity trees"): raw mana's and the mage's affinities'. Shown with two or more.</summary>
        private readonly List<string> own;
        private readonly string[] ownLabels;
        private const float AffSize = 50f, AffStep = 68f, AffY = 77f, PickBox = 156f / 148f;
        private string treeTitle, treeSub, coreName;

        private Window_MagicTree(Pawn pawn, string affinity)
        {
            this.pawn = pawn;
            core = pawn.TryGetComp<CompManaCore>();
            tree = MagicTree.For(affinity);
            raw = affinity == AffinityBook.ManaKey;
            tex = TreeTex.Get();
            look = TreeLook.For(affinity);
            panelTex = tex.PanelFor(raw ? null : affinity);
            shownLevel = ShownLevel;
            own = core.IsMage ? Spellforge.Own(pawn) : new List<string>();
            ownLabels = own.Select(k => Spellforge.AffinityWord(k).ToUpperInvariant()).ToArray();

            layer = WindowLayer.Dialog;
            doWindowBackground = false;
            drawShadow = false;
            doCloseX = false;
            doCloseButton = false;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            absorbInputAroundWindow = true;
            forcePause = true;                  // it hides the whole colony: nothing goes on behind it
            preventCameraMotion = true;
            onlyOneOfTypeAllowed = true;
            draggable = false;
            resizeable = false;
            soundAppear = SoundDefOf.TabOpen;
            soundClose = SoundDefOf.TabClose;

            int n = tree.nodes.Count;
            grow = new float[n];
            pickA = new float[n];
            landed = new float[n];
            for (int i = 0; i < n; i++) { grow[i] = 1f; landed[i] = -10f; }
            navK = new float[tree.navPaths.Count + 1];
            navK[0] = 1f;

            // The camera keeps to the tree (the page's bounds were ±1250 and -3700..520 for trees of about ±1000).
            Rect b = tree.bounds;
            camXMin = b.xMin - 250f; camXMax = b.xMax + 250f;
            camYMin = b.yMin - 200f; camYMax = tree.root.y + 184f;
            bandHalf = Mathf.Max(1080f, Mathf.Max(-b.xMin, b.xMax) + 150f);

            // Raw mana's sky has gems going up it; an affinity's its own light, as embers go up from a fire.
            int motes = look.embers ? 64 : 34;
            moteX = new float[motes]; moteY = new float[motes]; moteS = new float[motes];
            moteV = new float[motes]; moteP = new float[motes]; moteD = new float[motes]; moteF = new float[motes];
            for (int i = 0; i < motes; i++)
            {
                moteX[i] = Hash(i, 11); moteY[i] = Hash(i, 12);
                moteS[i] = look.embers ? Hash(i, 13) : 2f + Hash(i, 13) * 5f;
                moteV[i] = look.embers ? 0.035f + Hash(i, 14) * 0.09f : 0.012f + Hash(i, 14) * 0.03f;
                moteP[i] = Hash(i, 15) * 6.28f;
                moteD[i] = look.embers ? 0.35f + Hash(i, 16) * 0.65f : 0.3f + Hash(i, 16) * 0.7f;
                moteF[i] = 0.6f + Hash(i, 17) * 1.4f;
            }
        }

        public override Vector2 InitialSize => new Vector2(UI.screenWidth, UI.screenHeight);

        protected override float Margin => 0f;

        public override void PreOpen()
        {
            base.PreOpen();
            // An affinity's tree grows out of its own emblem (the Grimoire's pictures); raw mana's out of the mage's
            // live core, whose atlases start decoding now, a few a frame, and not all on the frame it is first drawn.
            if (UsesArt) { GrimoireArt.Acquire(); GrimoireArt.For(tree.affinity); }
            if (raw) VfxTextures.Warm(DefDatabase<VfxDef>.GetNamedSilentFail("MO_ManaCore"));
            now = lastUpdate = RealTime.LastRealTime;
            Measure();
            vcx = CxWide + dx;
            if (!quick) PlayOpening();
            else { openedAt = now - 10f; camX = 0f; camY = tree.root.y - 516f; camZ = 0.72f; }
        }

        public override void PostClose()
        {
            base.PostClose();
            if (UsesArt) GrimoireArt.Release();
        }

        // The Grimoire's emblems: the affinity's own in the head, and the selector's.
        private bool UsesArt => !raw || ShowSwitch;

        private bool ShowSwitch => own.Count > 1;

        /// <summary>The mage is not attuned to this tree's affinity: it can be read, not learned.</summary>
        private bool Sealed => !core.IsAttuned(tree.affinity);

        // The opening: the tree is drawn from the core up, and the view rises to it.
        private void PlayOpening()
        {
            openedAt = now;
            camX = 0f; camY = tree.root.y - 76f; camZ = 0.5f;
            FlyTo(0f, tree.root.y - 516f, 0.72f, 1.7f);
        }

        public override void OnCancelKeyPressed()
        {
            // Escape lets go of the node first, and closes the tree the second time.
            if (picked != null)
            {
                Select(null);
                Event.current.Use();
                return;
            }
            base.OnCancelKeyPressed();
        }

        // -- The stage -----------------------------------------------------------------------------

        private void Measure()
        {
            float w = UI.screenWidth, h = UI.screenHeight;
            s = Mathf.Max(0.05f, Mathf.Min(w / DesignW, h / DesignH));
            SW = w / s;
            SH = h / s;
            dx = (SW - DesignW) / 2f;
            dy = (SH - DesignH) / 2f;
        }

        private float Vcy => ViewCy + dy;

        private float VcxTo => (picked != null ? CxPanel : CxWide) + dx;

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

        /// <summary>CSS's cubic-bezier(x1, y1, x2, y2), at x.</summary>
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

        private static float EaseInOut(float u) => u < 0.5f ? 4f * u * u * u : 1f - Mathf.Pow(-2f * u + 2f, 3f) / 2f;

        private static float Toward(float v, float to, float rate, float dt) => Mathf.Lerp(v, to, 1f - Mathf.Exp(-rate * dt));

        // -- Once a frame --------------------------------------------------------------------------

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

            if (flying)
            {
                float u = flyDur <= 0f ? 1f : Mathf.Clamp01((t - flyAt) / flyDur), k = EaseInOut(u);
                camX = Mathf.Lerp(flyFrom.x, flyTo.x, k);
                camY = Mathf.Lerp(flyFrom.y, flyTo.y, k);
                camZ = flyFrom.z * Mathf.Pow(flyTo.z / flyFrom.z, k);
                if (u >= 1f) flying = false;
            }
            else if (!dragging && vel.sqrMagnitude > 9f)
            {
                camX += vel.x * dt;
                camY += vel.y * dt;
                vel *= Mathf.Pow(0.92f, dt * 60f);
            }
            ClampCam();
            vcx = Toward(vcx, VcxTo, 9f, dt);

            // (what the mouse is over, `hover`, is found while drawing: it takes measuring text, which is the GUI's)
            for (int i = 0; i < grow.Length; i++)
            {
                MagicTree.Node n = tree.nodes[i];
                grow[i] = Toward(grow[i], n == picked ? 1.12f : n == hover ? 1.09f : 1f, 20f, dt);
                pickA[i] = Toward(pickA[i], n == picked ? 1f : 0f, 12f, dt);
            }
            nameA = Toward(nameA, camZ < FarZoom || 18f * camZ * s * Prefs.UIScale < 9.5f ? 0f : 1f, 12f, dt);
            dimK = Toward(dimK, pathOn != null ? 1f : 0f, 9f, dt);
            for (int i = 0; i < navK.Length; i++)
                navK[i] = Toward(navK[i], (i == 0 ? pathOn == null : tree.navPaths[i - 1] == pathOn) ? 1f : 0f, 13f, dt);

            if (learning != null && t >= landAt) Land();
            UiLoad.Work(6.0);
            if (UsesArt) GrimoireArt.Work(3.0);
        }

        private void ClampCam()
        {
            camZ = Mathf.Clamp(camZ, ZoomMin, ZoomMax);
            camX = Mathf.Clamp(camX, camXMin, camXMax);
            camY = Mathf.Clamp(camY, camYMin, camYMax);
        }

        private void FlyTo(float x, float y, float z, float seconds)
        {
            flying = true;
            flyAt = now;
            flyDur = seconds;
            flyFrom = new Vector3(camX, camY, camZ);
            flyTo = new Vector3(Mathf.Clamp(x, camXMin, camXMax), Mathf.Clamp(y, camYMin, camYMax), Mathf.Clamp(z, ZoomMin, ZoomMax));
            vel = Vector2.zero;
        }

        // -- The window ----------------------------------------------------------------------------

        public override void DoWindowContents(Rect inRect)
        {
            Measure();
            Event ev = Event.current;
            mouse = ev.mousePosition / s;
            ui = Mathf.Max(0.01f, Mathf.Abs(GUI.matrix.m00));
            Matrix4x4 keep = GUI.matrix;
            // The button was let go where something else took the event: whatever was held is let go with it.
            if (ev.rawType == EventType.MouseUp && ev.type != EventType.MouseUp && ev.button == 0)
            {
                dragging = false;
                hot = IdNone;
            }
            try
            {
                if (ev.type == EventType.Repaint)
                {
                    // what it has not read yet is read a little a frame (UiLoad), not all in its first frame
                    UiLoad.Deferring = true;
                    try { Draw(); }
                    finally { UiLoad.Deferring = false; }
                    if (Prefs.DevMode) DevButtons();
                }
                else
                {
                    // The game's own buttons take their clicks first.
                    if (Prefs.DevMode) DevButtons();
                    if (ev.type != EventType.Layout && ev.type != EventType.Used) Handle(ev);
                }
            }
            catch (Exception e)
            {
                // Said once, and the tree shuts: an error in a draw would otherwise be logged every frame.
                Log.Error($"{ManaOdysseyMod.LogPrefix} the Magic Tree could not be drawn and was closed: {e}");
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

        // DEV. The game's plain buttons: tools, not part of the screen.
        private void DevButtons()
        {
            GUI.color = Color.white;
            Text.Font = GameFont.Tiny;
            float x = NavX * s, y = (SH - 30f) * s - 24f;
            if (Widgets.ButtonText(new Rect(x, y, 84f, 24f), "+10 points")) core.DevAddPoints(10);
            if (Widgets.ButtonText(new Rect(x + 88f, y, 84f, 24f), "Learn all")) { core.DevLearnAll(tree); panel = null; }
            if (Widgets.ButtonText(new Rect(x + 176f, y, 84f, 24f), "Forget all")) { core.DevForgetAll(); panel = null; }
            if (Widgets.ButtonText(new Rect(x + 264f, y, 84f, 24f), "Opening")) { Select(null); pathOn = null; PlayOpening(); }
            Text.Font = GameFont.Small;
        }

        // -- Drawing: the tools --------------------------------------------------------------------

        // Every tool skips a texture that is null: one not read yet is (UiLoad), for the frames it takes.

        /// <summary>A texture on the stage. w is the width of the whole texture as it was made.</summary>
        private void Img(Lod t, float x, float y, float w, float h, Color c) => Img(t.At(w * s * ui), x, y, w, h, c);

        private void Img(Texture2D t, float x, float y, float w, float h, Color c)
        {
            c.a *= A;
            if (c.a <= 0.003f || t == null) return;
            GUI.color = c;
            GUI.DrawTexture(new Rect(x * s, y * s, w * s, h * s), t);
        }

        private void ImgUV(Texture2D t, float x, float y, float w, float h, Rect uv, Color c)
        {
            c.a *= A;
            if (c.a <= 0.003f || t == null) return;
            GUI.color = c;
            GUI.DrawTextureWithTexCoords(new Rect(x * s, y * s, w * s, h * s), t, uv);
        }

        private float Snap(float gui) => Mathf.Round(gui * ui) / ui;

        /// <summary>
        /// A band drawn in three slices: its ends are a quarter of the file each, the middle is stretched.
        /// madeW is the file's own width on the stage. The slices are set on whole pixels so that they meet.
        /// </summary>
        private void Pill(Lod t, float x, float y, float w, float h, float madeW, Color c)
        {
            c.a *= A;
            Texture2D tx = t.At(madeW * s * ui);
            if (c.a <= 0.003f || tx == null) return;
            GUI.color = c;
            float cap = Mathf.Max(1f / ui, Snap(madeW / 4f * s));
            float x0 = Snap(x * s), x1 = Snap((x + w) * s), y0 = Snap(y * s), hh = Snap(h * s);
            if (x1 - x0 < cap * 2f) cap = (x1 - x0) / 2f;
            GUI.DrawTextureWithTexCoords(new Rect(x0, y0, cap, hh), tx, new Rect(0f, 0f, 0.25f, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(x0 + cap, y0, x1 - x0 - cap * 2f, hh), tx, new Rect(0.25f, 0f, 0.5f, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(x1 - cap, y0, cap, hh), tx, new Rect(0.75f, 0f, 0.25f, 1f));
        }

        /// <summary>
        /// A texture round a point, in GUI units. Its middle and its size are set on whole pixels (an even
        /// number of them), so that the pieces of a node, drawn one over another, stay round one centre
        /// where RimWorld 1.7 would have snapped each of them its own way. Turned, it is not snapped (nor is it there).
        /// </summary>
        private void Spot(Texture t, Vector2 g, float w, float h, Color c, float turn = 0f)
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

        private void Spot(Lod t, Vector2 g, float size, Color c, float turn = 0f) => Spot(t?.At(size * ui), g, size, size, c, turn);

        /// <summary>A stretch of a line between two points, in GUI units. `thick` is the height of the quad: twice what shows of <c>Line</c>.</summary>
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

        private void Txt(string str, float x, float y, float w, float h, float px, Color c, TextAnchor anchor = TextAnchor.MiddleLeft, bool caps = false)
        {
            c.a *= A;
            if (c.a <= 0.003f) return;
            GUI.color = Color.white;
            UiText.Label(new Rect(x * s, y * s, w * s, h * s), str, px * s, c, anchor, caps);
        }

        private void Big(string str, float x, float y, float w, float h, float px, Color c, TextAnchor anchor = TextAnchor.MiddleCenter, float tracking = UiText.DisplayTracking)
        {
            c.a *= A;
            if (c.a <= 0.003f) return;
            GUI.color = Color.white;
            UiText.DisplayLine(new Rect(x * s, y * s, w * s, h * s), str, px * s, c, anchor, tracking);
        }

        /// <summary>How wide a line is, in stage pixels.</summary>
        private float TW(string str, float px, bool caps = false) => UiText.Width(str, px * s, caps) / s;

        private bool Over(float x, float y, float w, float h) => mouse.x >= x && mouse.x < x + w && mouse.y >= y && mouse.y < y + h;

        // -- Drawing: the tree ---------------------------------------------------------------------

        private Vector2 G(float wx, float wy) => new Vector2((vcx + (wx - camX) * camZ) * s, (Vcy + (wy - camY) * camZ) * s);

        private Vector2 G(Vector2 w) => G(w.x, w.y);

        // A node's sizes, in pixels of the tree (magic_tree.html's .node CSS): its body, the light round it, the ring
        // that turns round it when it is picked, the disc it stands on.
        private static float BodyOf(MagicTree.Node n) => n.IsSpell ? (n.crown ? 148f : 108f) : n.Keystone ? 132f : n.Notable ? 100f : 80f;

        private static float HaloOf(MagicTree.Node n) => n.IsSpell ? (n.crown ? 180f : 140f) : n.Keystone ? 168f : n.Notable ? 132f : 100f;

        private static float PickOf(MagicTree.Node n) => n.IsSpell ? (n.crown ? 192f : 148f) : n.Keystone ? 176f : n.Notable ? 140f : 120f;

        private static float DiscOf(MagicTree.Node n) => n.IsSpell ? (n.crown ? 128f : 88f) : n.Keystone ? 110f : n.Notable ? 84f : 62f;

        private void Draw()
        {
            hint = null;
            A = 1f;
            float age = now - openedAt;
            hover = !dragging && ControlAt(mouse) == IdView ? NodeAt(mouse) : null;
            DrawSky(age);
            DrawTree(age);
            DrawChrome(age);
            DrawPanel(age);
            DrawToast();
            DrawHint();
        }

        private void DrawSky(float age)
        {
            Img(look.Sky(tex), 0f, 0f, SW, SH, Color.white);
            // It is far away: it moves a little when the tree is moved, and less than the tree.
            float px = -camX * 0.06f, py = -camY * 0.06f, t = 4000f + age * 1000f;
            foreach (float[] c in look.clouds)
            {
                float r = c[2];
                float x = c[0] * SW + Mathf.Sin(t * c[7] * 1.3f + r) * 90f + px, y = c[1] * SH + Mathf.Cos(t * c[7] + r) * 60f + py;
                Img(tex.Cloud, x - r, y - r, r * 2f, r * 2f, new Color(c[3] / 255f, c[4] / 255f, c[5] / 255f, c[6]));
            }
            if (look.embers)
            {
                // Its own light going up, as embers from a fire: quicker than mana's gems, swaying, flickering, and
                // cooler (fainter) as it rises.
                Lod soft = GrimoireTex.Get().Halo;
                for (int i = 0; i < moteX.Length; i++)
                {
                    float y = Mathf.Repeat(moteY[i] - t * 0.001f * moteV[i], 1f), f = moteF[i];
                    float sway = Mathf.Sin(t * 0.0011f * f + moteP[i]) * 0.012f + Mathf.Sin(t * 0.0027f * f + moteP[i] * 2.3f) * 0.004f;
                    float X = Mathf.Repeat((moteX[i] + sway) * SW + px * 2.2f * moteD[i], SW), Y = Mathf.Repeat(y * SH + py * 2.2f * moteD[i], SH);
                    float flick = 0.62f + 0.38f * Mathf.Sin(t * 0.009f * f + moteP[i]) * Mathf.Sin(t * 0.0041f * f + moteP[i] * 1.7f);
                    float a = Mathf.Max(0f, flick * Mathf.Min(1f, 0.08f + Y / SH * 1.4f) * moteD[i]);
                    float r = (10f + moteS[i] * 22f) * 1.5f;
                    Img(soft, X - r / 2f, Y - r / 2f, r, r, Fade(Color.Lerp(look.pool, look.flash, 0.5f), a * 0.85f));
                }
                return;
            }
            // Gems going up.
            for (int i = 0; i < moteX.Length; i++)
            {
                float y = Mathf.Repeat(moteY[i] - t * 0.001f * moteV[i], 1f), x = moteX[i] + Mathf.Sin(t * 0.0004f + moteP[i]) * 0.012f;
                float X = Mathf.Repeat(x * SW + px * 2.2f * moteD[i], SW), Y = Mathf.Repeat(y * SH + py * 2.2f * moteD[i], SH);
                float a = (0.25f + 0.5f * (0.5f + 0.5f * Mathf.Sin(t * 0.0012f + moteP[i]))) * moteD[i];
                float w = moteS[i] * 1.6f * 16f / 14f, h = moteS[i] * 3.4f * 34f / 32f;
                Img(tex.Mote, X - w / 2f, Y - h / 2f, w, h, C(170, 236, 255, a));
            }
        }

        private void BuildOnce()
        {
            if (nameLines != null) return;
            // A node's name, broken as the page breaks it: a spell's 160 wide at 18 (the God spell's 260 at 22), a
            // notable's 160 at 16, a keystone's 240 at 18. A small passive has none.
            nameLines = new string[tree.nodes.Count][];
            foreach (MagicTree.Node n in tree.nodes)
            {
                if (n.IsSpell) nameLines[n.index] = UiText.Wrap(n.spell.label ?? n.spell.defName, n.crown ? 22f : 18f, n.crown ? 260f : 160f, caps: true).ToArray();
                else if (n.Notable && !n.label.NullOrEmpty()) nameLines[n.index] = UiText.Wrap(n.label, n.Keystone ? 18f : 16f, n.Keystone ? 240f : 160f, caps: true).ToArray();
                else nameLines[n.index] = new string[0];
            }
            for (int i = 0; i < MagicTree.TierCount; i++) tierNames[i] = Dev.CompDevMagic.TierLabel((SpellTier)i);
        }

        private float DimOf(string path, float low) => pathOn == null || path == pathOn ? 1f : Mathf.Lerp(1f, low, dimK);

        /// <summary>The level a node is SHOWN at: the one being learned stays as it was until its light arrives.</summary>
        private int ShownLevel(MagicTree.Node n)
        {
            int l = core.LevelOf(tree, n);
            return n == learning ? l - 1 : l;
        }

        // 0 out of reach, 1 can be learned, 2 learned.
        // A node the core is too young for is drawn locked, though it is within reach (its panel says which core it needs).
        private int StateOf(MagicTree.Node n) => ShownLevel(n) > 0 ? 2 : n == learning || (tree.Open(shownLevel, n) && core.Stage >= MagicTree.StageFor(n)) ? 1 : 0;

        private void DrawTree(float age)
        {
            BuildOnce();
            float q = camZ * s;

            // The tiers: a line under each, and its name at both ends, beyond the tree.
            Color bandColor = Fade(GoldHi, 0.16f), nameColor = Fade(GoldHi, 0.34f);
            for (int i = 0; i < MagicTree.TierCount; i++)
            {
                float y = tree.LineY(i);
                Seg(G(-bandHalf, y), G(bandHalf, y), Mathf.Max(3.2f * q, 2.2f / ui), tex.Line, bandColor);
                float px = 30f * q, h = 40f * q;
                Vector2 l = G(-bandHalf - 24f, y), r = G(bandHalf + 24f, y);
                var left = new Rect(l.x - 420f * q, l.y - h / 2f, 420f * q, h);
                var right = new Rect(r.x, r.y - h / 2f, 420f * q, h);
                Color c = Fade(nameColor, A);
                GUI.color = Color.white;
                if (px * ui >= 19.5f)
                {
                    UiText.DisplayLine(left, tierNames[i], px, c, TextAnchor.MiddleRight, 0.16f);
                    UiText.DisplayLine(right, tierNames[i], px, c, TextAnchor.MiddleLeft, 0.16f);
                }
                else if (px * 0.72f * ui >= 9.5f)
                {
                    UiText.Label(left, tierNames[i], px * 0.72f, c, TextAnchor.MiddleRight, caps: true);
                    UiText.Label(right, tierNames[i], px * 0.72f, c, TextAnchor.MiddleLeft, caps: true);
                }
            }

            // The links, straight. What is not lit first, so that light is never under a dull link.
            float fillK = learning != null ? Bez(0.3f, 0f, 0.2f, 1f, (now - fillAt) / 0.55f) : 0f;
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (MagicTree.Link l in tree.links)
                {
                    float drawn = Bez(0.3f, 0f, 0.2f, 1f, (age - 0.05f - l.to.tier * 0.13f) / 0.6f);     // the opening draws it from its foot
                    if (drawn <= 0f) continue;
                    float dim = DimOf(l.path, 0.12f);
                    bool lit = (l.from == null || ShownLevel(l.from) > 0) && ShownLevel(l.to) > 0;
                    float light = lit ? 1f : filling.Contains(l) ? fillK : 0f;
                    if (pass == 0)
                    {
                        if (light >= 1f) continue;
                        Part(l, light * drawn, drawn, 6f * q, tex.Line, Fade(look.linkOff, dim), false);
                    }
                    else if (light > 0f)
                    {
                        float upTo = Mathf.Min(light, drawn);
                        Part(l, 0f, upTo, 15f * q, tex.Glow, new Color(1f, 1f, 1f, 0.5f * dim), true);
                        Part(l, 0f, upTo, 8f * q, tex.Line, new Color(1f, 1f, 1f, dim), true);
                        // Mana going up it, a bead at a time.
                        if (lit && drawn >= 1f && q * ui > 0.3f)
                        {
                            float size = Mathf.Max(9f * q, 4f / ui);
                            for (float d = Mathf.Repeat(age * 22f, 33f); d < l.length; d += 33f)
                                Spot(tex.Dot, G(Vector2.Lerp(l.a, l.b, d / l.length)), size, size, Fade(look.flow, 0.85f * dim));
                        }
                    }
                }
            }

            DrawRoot(age, q);
            foreach (MagicTree.Node n in tree.nodes)
                if (n != picked) DrawNode(n, age, q);
            if (picked != null) DrawNode(picked, age, q);
            A = 1f;
        }

        /// <summary>A link from share f0 to share f1 of its length. `lit`: in the light's colours, by height (in pieces, as it climbs).</summary>
        private void Part(MagicTree.Link l, float f0, float f1, float thick, Texture2D t, Color c, bool lit)
        {
            if (f1 <= f0) return;
            thick = Mathf.Max(thick, (t == tex.Glow ? 5f : 2.4f) / ui);
            int pieces = lit ? Mathf.Clamp(Mathf.CeilToInt(l.length * (f1 - f0) / 90f), 1, 40) : 1;
            for (int i = 0; i < pieces; i++)
            {
                float u0 = Mathf.Lerp(f0, f1, i / (float)pieces), u1 = Mathf.Lerp(f0, f1, (i + 1) / (float)pieces);
                Vector2 p0 = Vector2.Lerp(l.a, l.b, u0), p1 = Vector2.Lerp(l.a, l.b, u1);
                Color col = c;
                if (lit)
                {
                    Color light = look.LitAt((p0.y + p1.y) / 2f);
                    col = new Color(light.r, light.g, light.b, c.a);
                }
                Seg(G(p0), G(p1), thick, t, col);
            }
        }

        // The root: the mage's own core, alive, which the whole tree grows out of; an affinity's emblem in its tree.
        private void DrawRoot(float age, float q)
        {
            Vector2 g = G(tree.root);
            A = Mathf.Clamp01(age / 0.4f);
            Spot(tex.RootRing.At(196f * q * ui), g, 196f * q, 196f * q, Color.white, age * 9f + 0.01f);
            if (!raw)
            {
                // An affinity's tree: its own small cast circle turning over a light of its colours.
                GrimoireTex gt = GrimoireTex.Get();
                if (gt.Ready)
                {
                    Spot(gt.Halo, g, 190f * q, Fade(look.pool, 0.45f));
                    Spot(gt.Disc, g, 116f * q * 1.3f, Color.Lerp(look.pool, Color.black, 0.55f));
                }
                GrimoireArt art = GrimoireArt.For(tree.affinity);
                float aw = 132f * q;
                Texture2D pic = art.At(aw * ui);
                if (pic != null)
                {
                    if (art.Glow != null) Spot(art.Glow, g, aw * art.GlowK, aw * art.GlowK, new Color(1f, 1f, 1f, 0.85f), -age * 4f - 0.01f);
                    Spot(pic, g, aw, aw, Color.white, -age * 4f - 0.01f);
                }
            }
            VfxDef def = raw ? DefDatabase<VfxDef>.GetNamedSilentFail("MO_ManaCore") : null;
            if (def != null)
            {
                int stage = core.StageAndThrough(out float through), band = CoreStage.Band(stage);
                VfxGui.Draw(def, g, 50f * q, age, CoreStage.BandLevel[band], 7u, CoreColors.ForStage(stage, through), CoreColors.Reference, A);
            }
            if (nameA > 0.01f)
            {
                Color c = Fade(GoldHi, A * nameA);
                GUI.color = Color.white;
                var r = new Rect(g.x - 150f * q, g.y + 92f * q, 300f * q, 26f * q);
                if (22f * q * ui >= 19.5f) UiText.DisplayLine(r, CoreName, 22f * q, c);
                else UiText.Label(r, CoreName, 16f * q, c, TextAnchor.MiddleCenter, caps: true);
            }
            A = 1f;
        }

        /// <summary>The first colour of a node's disc (the disc is grey: it is coloured with it).</summary>
        private Color DiscColour(MagicTree.Node n, int state)
        {
            if (n.Keystone) return state == 2 ? look.discKeyLit : state == 1 ? look.discKey : look.discOff;
            return state == 2 ? look.discLit : state == 1 ? look.disc : look.discOff;
        }

        /// <summary>
        /// A node's face: its disc, its picture (a spell's) or its sign (a passive's), its frame or ring. `k` is GUI
        /// units for a pixel of its body. The tree and the panel both draw it.
        /// </summary>
        private void DrawFace(MagicTree.Node n, Vector2 g, float k, int state)
        {
            float body = BodyOf(n);
            Spot(n.IsSpell ? tex.DiscSquare : tex.DiscRound, g, DiscOf(n) * k * TreeTex.DiscBox, DiscColour(n, state));
            if (n.IsSpell)
            {
                Color ic = state == 2 ? Color.white : state == 1 ? new Color(1f, 1f, 1f, 0.82f) : new Color(0.62f, 0.66f, 0.75f, 0.34f);
                float iw = DiscOf(n) * 0.74f * k;
                if (SpellIcons.IsTile(n.spell))
                {
                    // a painted tile fills the frame's window, just under its gold (TileShare of the frame's texture)
                    float tw = body * k * TreeTex.FrameBox * TreeTex.TileShare;
                    Spot(SpellIcons.Coloured(n.spell, tw * ui), g, tw, tw, ic);
                }
                else
                {
                    Lod icon = SpellIcons.Baked(n.spell);
                    if (icon != null) Spot(icon, g, iw, ic);
                    else Spot(Dev.DevMagicIcons.For(n.spell), g, iw * 0.92f, iw * 0.92f, ic);
                }
                int t = Mathf.Clamp(n.tier, 0, MagicTree.TierCount - 1);
                Lod frame = state == 2 ? tex.FrameLit[t] : state == 0 ? tex.FrameLocked[t] : tex.Frame[t];
                Spot(frame, g, body * k * TreeTex.FrameBox, new Color(1f, 1f, 1f, state == 0 ? 0.8f : 1f));
                return;
            }
            // A passive's sign: the first thing it raises, each colour of it a mask in this tree's colour.
            if (n.effects != null && n.effects.Count > 0)
            {
                int stat = (int)n.effects[0].stat;
                float gw = body * k * (n.Keystone ? TreeTex.KeyGlyphShare : TreeTex.GlyphShare);
                for (int c = 0; c < 4; c++)
                {
                    Lod mask = tex.Glyph[stat, c];
                    if (mask != null) Spot(mask, g, gw, state == 0 ? LockedGlyph : look.glyph[c]);
                }
            }
            int size = Mathf.Clamp((int)n.passive, 1, 3);
            Lod ring = state == 2 ? tex.RoundLit[size] : state == 0 ? tex.RoundLocked[size] : tex.Round[size];
            float rw = body * k * TreeTex.RoundBox;
            Spot(ring, g, rw, new Color(1f, 1f, 1f, state == 0 ? 0.8f : 1f));
            if (n.Keystone)
            {
                Color tint = state == 0 ? new Color(0.42f, 0.43f, 0.46f, 0.8f) : state == 2 ? Color.Lerp(look.keyGem, Color.white, 0.18f) : look.keyGem;
                Spot(tex.KeystoneTint, g, rw, tint);
            }
        }

        private void DrawNode(MagicTree.Node n, float age, float q)
        {
            int i = n.index;
            float body = BodyOf(n);
            Vector2 g = G(n.x, n.y);
            float reach = body * q * 3.2f;
            if (g.x < -reach || g.y < -reach || g.x > SW * s + reach || g.y > SH * s + reach) return;

            // The opening: it pops in, the low tiers first.
            float iu = Mathf.Clamp01((age - (0.25f + n.tier * 0.13f + Hash(i, 3) * 0.1f)) / 0.5f);
            if (iu <= 0f) return;
            float pop = Bez(0.2f, 1.5f, 0.4f, 1f, iu);
            float dim = DimOf(n.path, 0.22f);
            float a0 = Mathf.Clamp01(pop) * dim;

            int level = ShownLevel(n), state = StateOf(n);
            // It is learned: it flashes, swells back to its size, throws a ring of light and a handful of sparks.
            float since = now - landed[i];
            bool lands = since >= 0f && since < 0.9f;
            float swell = lands ? Mathf.LerpUnclamped(0.82f, 1f, Bez(0.2f, 1.7f, 0.4f, 1f, since / 0.7f)) : 1f;
            float k = q * pop * grow[i] * swell;                // GUI units for a pixel of the node's body

            A = a0;
            Lod halo = GrimoireTex.Get().Halo;
            if (state == 2)
            {
                float w = 0.5f - 0.5f * Mathf.Cos(age * Mathf.PI * 2f / 3.2f);
                Spot(halo, g, HaloOf(n) * HaloScale * k * Mathf.Lerp(1f, 1.06f, w), Fade(look.haloLit, Mathf.Lerp(0.85f, 0.5f, w)));
            }
            else if (state == 1)
            {
                float w = 0.5f - 0.5f * Mathf.Cos(age * Mathf.PI * 2f / 1.7f);
                Spot(halo, g, HaloOf(n) * HaloScale * k * Mathf.Lerp(1f, 1.16f, w), Fade(look.haloOpen, Mathf.Lerp(0.9f, 0.35f, w)));
            }
            if (pickA[i] > 0.01f)
            {
                float box = PickOf(n) * q * 156f / 148f;
                Spot(tex.Pick.At(box * ui), g, box, box, new Color(1f, 1f, 1f, pickA[i]), age * 40f + 0.01f);
            }
            if (lands)
            {
                float e = Bez(0.1f, 0.7f, 0.2f, 1f, since / 0.9f), bw = 256f * body / 108f * q * Mathf.Lerp(0.6f, 3.1f, e);
                if (look.raw) Spot(tex.Burst, g, bw, new Color(1f, 1f, 1f, 1f - e));
                else
                {
                    // the page's burstAff: a ring of its flash in a glow of its colour
                    Spot(halo, g, bw, Fade(look.pool, 0.9f * (1f - e)));
                    Spot(halo, g, bw * 0.55f, Fade(look.flash, 1f - e));
                }
            }

            DrawFace(n, g, k, state);
            if (lands && since < 0.7f)
            {
                float v = 1f - since / 0.7f;
                Spot(tex.Cloud, g, 150f * body / 108f * k, 150f * body / 108f * k, new Color(1f, 1f, 1f, v * v * 0.9f));
            }
            if (state == 0 && n.IsSpell)
            {
                float off = (body / 2f - 19f) * k;
                Spot(tex.Lock, new Vector2(g.x + off, g.y + off), 34f * k, Color.white);
            }

            // Under it: a spell's levels, and its name.
            float rise = 8f * (1f - iu) * q;
            A = a0 * iu;
            if (n.IsSpell && state == 2)
            {
                float py = g.y + (n.crown ? 86.5f : 64.5f) * q + rise;
                for (int p = 0; p < MagicTree.MaxLevel; p++)
                    Spot(p < level ? tex.PipOn : tex.Pip, new Vector2(g.x + (p - (MagicTree.MaxLevel - 1) / 2f) * 13f * q, py), 28f * q, Color.white);
            }
            string[] lines = nameLines[i];
            if (nameA > 0.01f && lines.Length > 0)
            {
                A = a0 * iu * nameA;
                float px, lineH, top, wide;
                Color col;
                if (n.IsSpell)
                {
                    px = (n.crown ? 22f : 18f) * q; lineH = (n.crown ? 24f : 20f) * q; top = g.y + (n.crown ? 102f : 78f) * q + rise; wide = (n.crown ? 260f : 160f) * q;
                    col = state == 0 ? Muted : Cream;
                }
                else if (n.Keystone)
                {
                    px = 18f * q; lineH = 21f * q; top = g.y + 86f * q + rise; wide = 240f * q;
                    col = state == 0 ? Muted : GoldHi;
                }
                else
                {
                    px = 16f * q; lineH = 20f * q; top = g.y + 60f * q + rise; wide = 160f * q;
                    col = state == 0 ? Muted : GoldHi;
                }
                for (int j = 0; j < lines.Length; j++)
                    NameLine(lines[j], g.x, top + j * lineH, wide, lineH, px, col, q);
                if (n.Keystone)
                    NameLine(KeystoneWord, g.x, top + lines.Length * lineH, wide, 16f * q, 12.5f * q, Fade(Gold, 0.85f), q);
            }

            if (lands)
            {
                A = dim;
                float e = Bez(0.1f, 0.7f, 0.3f, 1f, since / 0.9f);
                for (int j = 0; j < 14; j++)
                {
                    float ang = j / 14f * Mathf.PI * 2f + Hash(i * 31 + j, level) * 0.4f, r = 90f + Hash(i * 57 + j, level + 9) * 80f;
                    var at = new Vector2(g.x + Mathf.Cos(ang) * r * e * q, g.y + (Mathf.Sin(ang) * r - 30f) * e * q);
                    float sc = Mathf.Lerp(1.2f, 0.2f, e) * q;
                    if (look.raw) Spot(tex.Spark.At(14.4f * q * ui), at, 12f * sc, 18f * sc, new Color(1f, 1f, 1f, 1f - e), ang * Mathf.Rad2Deg + 90f);
                    else Spot(tex.Dot, at, 10f * sc, 16f * sc, Fade(Color.Lerp(look.flash, look.pool, 0.4f), 1f - e), ang * Mathf.Rad2Deg + 90f);
                }
            }
            A = 1f;
        }

        /// <summary>A line of a node's name, a soft dark under it to be read against the links that run behind it.</summary>
        private void NameLine(string line, float cx, float top, float wide, float lineH, float px, Color col, float q)
        {
            var r = new Rect(cx - wide / 2f, top, wide, lineH);
            float tw = Mathf.Min(wide, UiText.Width(line, px, caps: true));
            Texture2D shade = tex.NameShade;
            if (shade != null)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.6f * A);
                GUI.DrawTexture(new Rect(cx - tw / 2f - 16f * q, r.y - 3f * q, tw + 32f * q, lineH + 6f * q), shade);
                GUI.color = Color.white;
            }
            UiText.Label(r, line, px, Fade(col, A), TextAnchor.MiddleCenter, caps: true);
        }

        private MagicTree.Node NodeAt(Vector2 at)
        {
            if (at.x < 590f) return null;               // under the navigator's dark: it cannot be seen there
            float wx = camX + (at.x - vcx) / camZ, wy = camY + (at.y - Vcy) / camZ, age = now - openedAt;
            for (int i = tree.nodes.Count - 1; i >= 0; i--)
            {
                MagicTree.Node n = tree.nodes[i];
                if (age < 0.25f + n.tier * 0.13f + 0.3f) continue;
                float r = BodyOf(n) / 2f * 1.06f, ddx = wx - n.x, ddy = wy - n.y;
                if (ddx * ddx + ddy * ddy <= r * r) return n;
            }
            return null;
        }

        // -- Drawing: what stays put ---------------------------------------------------------------

        private float RailStopY(float tier) => RailY + dy + 572f - tier * 95f;

        private Rect PurseRect(out float numW, out float labelW)
        {
            numW = TW(core.SpellPoints.ToString(), 26f);
            labelW = TW("MO_Tree_Points".Translate(), 14f, caps: true);
            float w = 10f + 36f + 12f + numW + 16f + labelW + 24f;
            return new Rect(SW - 60f - 62f - 18f - w, 50f, w, 54f);
        }

        private Rect CloseRect => new Rect(SW - 60f - 62f, 46f, 62f, 62f);

        private string grimoireWord, sealedWord, keystoneWord, forgeWord, forgeTip, buttonWord, shownWord, hiddenWord;
        private string GrimoireWord => grimoireWord ?? (grimoireWord = "MO_Tree_Grimoire".Translate());
        private string SealedWord => sealedWord ?? (sealedWord = "MO_Tree_SealedTag".Translate());
        private string KeystoneWord => keystoneWord ?? (keystoneWord = "MO_Tree_Keystone".Translate());
        private string ForgeWord => forgeWord ?? (forgeWord = "MO_ForgeUI_TreePill".Translate());

        private Rect GrimoireRect
        {
            get
            {
                Rect purse = PurseRect(out _, out _);
                float w = 56f + TW(GrimoireWord, 19f, true) + 22f;
                return new Rect(purse.x - 18f - w, 50f, w, 54f);
            }
        }

        /// <summary>The way to the Spellforge, left of the Grimoire's: only a mage forges.</summary>
        private bool CanForge => core.IsMage;

        private Rect ForgeRect
        {
            get
            {
                Rect gr = GrimoireRect;
                float w = 56f + TW(ForgeWord, 19f, true) + 22f;
                return new Rect(gr.x - 18f - w, 50f, w, 54f);
            }
        }

        private Rect SealedRect
        {
            get
            {
                Rect left = CanForge ? ForgeRect : GrimoireRect;
                float w = 50f + TW(SealedWord, 15f, true) + 22f;
                return new Rect(left.x - 18f - w, 50f, w, 54f);
            }
        }

        /// <summary>The middle of the selector's i-th medallion, left of the leftmost pill.</summary>
        private float AffX(int i)
        {
            Rect left = Sealed ? SealedRect : CanForge ? ForgeRect : GrimoireRect;
            return left.x - 26f - AffSize / 2f - (own.Count - 1 - i) * AffStep;
        }

        private string TreeTitle => treeTitle ?? (treeTitle = (raw ? "MO_Mana_MagicTree" : "MO_Mana_AffinityTree").Translate());

        private string TreeSub
        {
            get
            {
                if (treeSub != null) return treeSub;
                if (raw) return treeSub = "MO_Tree_Sub".Translate(pawn.LabelShortCap.Named("PAWN"));
                Affinities.Info? a = Affinities.Get(tree.affinity);
                string kind = a.HasValue ? Affinities.KindText(a.Value) : "";
                return treeSub = "MO_Tree_SubAffinity".Translate(pawn.LabelShortCap.Named("PAWN"), Affinities.Label(tree.affinity).Named("AFFINITY"), kind.Named("KIND"));
            }
        }

        private string CoreName => coreName ?? (coreName = raw ? "MO_Tree_Core".Translate().ToString()
            : "MO_Tree_CoreAffinity".Translate(Affinities.Label(tree.affinity).Named("AFFINITY")).ToString());

        private static string PathLabel(string path)
        {
            string key = "MO_Path_" + path;
            return key.CanTranslate() ? key.Translate().ToString() : path;
        }

        private void DrawChrome(float age)
        {
            // The dark the fixed pieces stand on, and the frame's four corners.
            Img(look.ShadeL(tex), 0f, 0f, 700f, SH, look.raw ? Color.white : look.night);
            Color night = look.raw ? Night : look.night;
            Img(tex.Fade, 0f, 0f, SW, 190f, Fade(night, 0.85f));
            ImgUV(tex.Fade, 0f, SH - 130f, SW, 130f, new Rect(0f, 1f, 1f, -1f), Fade(night, 0.7f));
            Texture2D corner = ManaTabTex.Corner;
            Color cc = new Color(1f, 1f, 1f, 0.9f);
            ImgUV(corner, 18f, 18f, 64f, 64f, new Rect(0f, 0f, 1f, 1f), cc);
            ImgUV(corner, SW - 82f, 18f, 64f, 64f, new Rect(1f, 0f, -1f, 1f), cc);
            ImgUV(corner, 18f, SH - 82f, 64f, 64f, new Rect(0f, 1f, 1f, -1f), cc);
            ImgUV(corner, SW - 82f, SH - 82f, 64f, 64f, new Rect(1f, 1f, -1f, -1f), cc);

            // The head: raw mana's crest, or the affinity's own emblem in a ring of gold (the page's crest).
            if (raw) Img(tex.Crest, 61f, 41f, 92f, 92f, Color.white);
            else
            {
                var c = new Vector2(107f * s, 87f * s);
                Spot(tex.DiscRound, c, 74f * TreeTex.DiscBox * s, look.night);
                Texture2D emblem = GrimoireArt.For(tree.affinity).At(60f * s * ui);
                if (emblem != null) Spot(emblem, c, 60f * s, 60f * s, Color.white);
                Spot(tex.Round[2], c, 88f * TreeTex.RoundBox * s, Color.white);
            }
            float tw = (age % 5.5f) / 5.5f;
            if (tw > 0.7f)
            {
                float up = tw < 0.8f ? (tw - 0.7f) / 0.1f : 1f - (tw - 0.8f) / 0.2f;
                float size = 60f * Mathf.Lerp(0.4f, 1f, up) * s;
                Spot(ManaTabTex.Glint, new Vector2(108f * s, 62f * s), size, size, new Color(1f, 1f, 1f, up), 25f * up + 0.01f);
            }
            Big(TreeTitle, 170f, 44f, 760f, 58f, 54f, GoldHi, TextAnchor.MiddleLeft);
            Txt(TreeSub, 170f, 104f, 900f, 26f, 19f, Cream, TextAnchor.MiddleLeft, caps: true);

            // The purse: the spell points the mage has to spend.
            Rect purse = PurseRect(out float numW, out float labelW);
            float bu = (now - purseAt) / 0.45f, bump = bu >= 0f && bu < 1f ? 1f + 0.12f * Mathf.Sin(Mathf.Clamp01(bu) * Mathf.PI) * (1f - bu) * 1.6f : 1f;
            {
                float cx = purse.center.x, cy = purse.center.y, w = purse.width * bump, h = purse.height * bump;
                float x = cx - w / 2f, y = cy - h / 2f;
                Pill(tex.Purse, x, y, w, h, 108f * bump, Color.white);
                Img(tex.Gem, x + 10f * bump, cy - 18f * bump, 36f * bump, 36f * bump, Color.white);
                Txt(core.SpellPoints.ToString(), x + 58f * bump, y, numW * bump + 4f, h, 26f * bump, Cream);
                Txt("MO_Tree_Points".Translate(), x + (58f + numW + 16f) * bump, y + 2f * bump, labelW * bump + 4f, h, 14f * bump, Muted, TextAnchor.MiddleLeft, caps: true);
            }
            if (Over(purse.x, purse.y, purse.width, purse.height) && ControlAt(mouse) == IdPurse)
                hint = core.NextCastPointAt == int.MaxValue ? "MO_Tree_PointsTipNoCasting".Translate()     // the player's settings: no point from casting
                    : "MO_Tree_PointsTip".Translate(pawn.LabelShortCap.Named("PAWN"), core.SpellsCast.Named("CAST"), core.NextCastPointAt.Named("NEXT"));

            // The way to the Grimoire: every affinity, and the tree of each.
            {
                Rect gr = GrimoireRect;
                bool over = ControlAt(mouse) == IdGrimoire;
                GrimoireTex gt = GrimoireTex.Get();
                float lift = over ? -2f : 0f;
                Pill(tex.Purse, gr.x, gr.y + lift, gr.width, gr.height, 108f, over ? GoldHi : Color.white);
                if (gt.Ready) Img(gt.Book, gr.x + 12f, gr.y + lift + 10f, 34f, 34f, Color.white);
                Txt(GrimoireWord, gr.x + 56f, gr.y + lift, gr.width - 70f, gr.height, 19f, Cream, TextAnchor.MiddleLeft, caps: true);
                if (over) hint = "MO_Tree_GrimoireTip".Translate();
            }
            // The way to the Spellforge: a spell of the mage's own.
            if (CanForge)
            {
                Rect fr = ForgeRect;
                bool over = ControlAt(mouse) == IdForge;
                float lift = over ? -2f : 0f;
                Pill(tex.Purse, fr.x, fr.y + lift, fr.width, fr.height, 108f, over ? GoldHi : Color.white);
                Img(ManaTabTex.SectionStar, fr.x + 12f, fr.y + lift + 10f, 34f, 34f, Color.white);
                Txt(ForgeWord, fr.x + 56f, fr.y + lift, fr.width - 70f, fr.height, 19f, Cream, TextAnchor.MiddleLeft, caps: true);
                if (over) hint = forgeTip ?? (forgeTip = "MO_ForgeUI_TreeTip".Translate(pawn.LabelShortCap.Named("PAWN")));
            }
            // A tree the mage is not attuned to: read, not learned.
            if (Sealed)
            {
                Rect sr = SealedRect;
                Pill(tex.Purse, sr.x, sr.y, sr.width, sr.height, 108f, Color.white);
                Img(tex.Lock, sr.x + 10f, sr.y + 10f, 34f, 34f, Color.white);
                Txt(SealedWord, sr.x + 50f, sr.y, sr.width - 64f, sr.height, 15f, Muted, TextAnchor.MiddleLeft, caps: true);
                if (Over(sr.x, sr.y, sr.width, sr.height)) hint = "MO_Tree_SealedTip".Translate(pawn.LabelShortCap.Named("PAWN"));
            }

            // The selector: the mage's own trees, the one shown marked; a click switches to another.
            if (ShowSwitch)
            {
                int at = ControlAt(mouse);
                for (int i = 0; i < own.Count; i++)
                {
                    bool mine = own[i] == tree.affinity, over = at == IdAff + i;
                    float cx = AffX(i);
                    DrawMedal(own[i], new Vector2(cx * s, AffY * s), AffSize * (mine ? 1.1f : over ? 1.06f : 1f) * s, mine, age);
                    if (mine || over) Txt(ownLabels[i], cx - 70f, 106f, 140f, 18f, 12.5f, mine ? GoldHi : Muted, TextAnchor.MiddleCenter, caps: true);
                    if (over && !mine) hint = "MO_Tree_SwitchTip".Translate(Affinities.Label(own[i]).Named("AFFINITY"));
                }
            }

            // The way out.
            Rect close = CloseRect;
            bool overClose = ControlAt(mouse) == IdClose;
            float cs = 108f * (overClose ? 1.07f : 1f);
            Img(overClose ? tex.CloseHover : tex.Close, close.center.x - cs / 2f, close.center.y - cs / 2f, cs, cs, Color.white);

            DrawNav();
            DrawRail();
        }

        /// <summary>An affinity's medallion, as the Spellforge's: its halo, the pick ring when it is the tree shown, its disc, its emblem (turning when shown), its rarity's ring. `k` in GUI units.</summary>
        private void DrawMedal(string key, Vector2 g, float k, bool chosen, float age)
        {
            AffinityBook.Entry e = AffinityBook.Get(key) ?? AffinityBook.Mana;
            GrimoireTex gt = GrimoireTex.Get();
            float w = 0.5f - 0.5f * Mathf.Cos(age * Mathf.PI * 2f / 3f);
            Spot(gt.Halo, g, k * GrimoireTex.HaloBox * (chosen ? Mathf.Lerp(1f, 1.06f, w) : 1f), Fade(e.color, 0.42f * (chosen ? Mathf.Lerp(1f, 0.5f, w) : 0.55f)));
            if (chosen) Spot(tex.Pick, g, k * 1.36f * PickBox, Color.white, age * 40f + 0.01f);
            Spot(gt.Disc, g, k * GrimoireTex.DiscBox, Window_Spellforge.Night(e.color, 0.2f));
            GrimoireArt art = GrimoireArt.For(key);
            float pk = k * 0.76f, turn = chosen ? age * 9f + 0.01f : 0f;
            Texture2D pic = art.At(pk * ui);
            if (pic != null)
            {
                if (art.Glow != null) Spot(art.Glow, g, pk * art.GlowK, pk * art.GlowK, new Color(1f, 1f, 1f, 0.85f), turn);
                Spot(pic, g, pk, pk, Color.white, turn);
            }
            Spot(gt.RingOf(e.stars), g, k * GrimoireTex.RingBox, Color.white);
        }

        // The navigator: the whole tree, then a path at a time. The one chosen is large.
        private void DrawNav()
        {
            int at = ControlAt(mouse);
            for (int i = 0; i < navK.Length; i++)
            {
                string path = i == 0 ? null : tree.navPaths[i - 1];
                float y0 = NavY + dy + i * NavItemH, k = navK[i];
                bool over = at == IdNav + i;
                Color label = Color.Lerp(over ? Cream : Muted, Color.white, k), small = Color.Lerp(over ? Cream : Muted, Cream, k);

                if (k < 0.99f) Img(tex.NavDot, NavX + 18.5f - 32f, y0 + 36.5f - 32f, 64f, 64f, new Color(1f, 1f, 1f, 1f - k));
                if (k > 0.01f)
                {
                    float d = 64f * Mathf.Lerp(0.6f, 1f, k);
                    Img(tex.NavDotOn, NavX + 18.5f - d / 2f, y0 + 34.5f - d / 2f, d, d, new Color(1f, 1f, 1f, k));
                    // the chosen name has the tree's light behind it
                    Img(tex.Cloud, NavX + 20f, y0 - 30f, 420f, 130f, Fade(look.pool, 0.10f * k));
                }
                float px = Mathf.Lerp(30f, 44f, k), lineH = Mathf.Lerp(34f, 46f, k), top = y0 + (NavItemH - lineH - 18f) / 2f;
                Txt(i == 0 ? "MO_Tree_All".Translate().ToString() : PathLabel(path), NavX + 50f, top, NavW - 50f, lineH, px, label, TextAnchor.MiddleLeft, caps: true);
                int of = path == null ? tree.nodes.Count : tree.byPath[path].Count, got = tree.Learned(core, path);
                Txt("MO_Tree_Learned".Translate(got.Named("GOT"), of.Named("OF")), NavX + 50f, top + lineH, NavW - 50f, 18f, 15f, Fade(small, 0.8f), TextAnchor.MiddleLeft, caps: true);
                if (k > 0.01f)
                {
                    float barY = top + lineH + 18f + 6f;    // 6 px under the count line, as on the page
                    Img(BaseContent.WhiteTex, NavX + 50f, barY, 190f, 3f, Fade(Cream, 0.12f * k));
                    if (got > 0) Img(tex.GoldBar, NavX + 50f, barY, 190f * got / Mathf.Max(1, of), 3f, new Color(1f, 1f, 1f, k));
                }
                if (over && path != null)
                {
                    string note = "MO_PathNote_" + path;
                    if (note.CanTranslate()) hint = note.Translate();
                }
            }
        }

        // The tier rail: how high in the tree the view is.
        private void DrawRail()
        {
            Img(tex.RailLine, RailX + 9f, RailY + dy, 2f, 600f, Color.white);
            float tier = Mathf.Clamp(-camY / tree.tierHeight, 0f, MagicTree.TierCount - 1);
            int at = ControlAt(mouse);
            for (int i = 0; i < MagicTree.TierCount; i++)
            {
                float top = RailStopY(i);
                bool on = Mathf.RoundToInt(tier) == i, over = at == IdRail + i;
                Img(on ? tex.RailStopOn : tex.RailStop, RailX + 10f - 20f, top + 14f - 20f, 40f, 40f, Color.white);
                Txt(tierNames[i] ?? "", RailX + 29f, top, 110f, 28f, 14f, on ? GoldHi : over ? Cream : Muted, TextAnchor.MiddleLeft, caps: true);
            }
            Img(tex.RailHere, RailX + 10f - 24f, RailStopY(tier) + 14f - 24f, 48f, 48f, Color.white);
        }

        // -- The panel: what is known of the node that is picked -----------------------------------

        /// <summary>The panel's words, worked out when what they say changes and not every frame.</summary>
        private sealed class PanelText
        {
            public MagicTree.Node node;
            public int level, points, state;
            public bool tabB, sealedTree;
            public float s, ui;
            public string tier, path, name, levelLine, act, cost;
            public bool can, max, hideable;
            public List<string> desc, needs;
            public float hideY;             // the Button row (show or hide the spell's button), from the panel's top
            public readonly List<string> rowLabel = new List<string>(), rowValue = new List<string>();
            public int rowNow = -1;
            public float needsH, scrollTop, scrollBottom, contentH;
        }

        private float PanelK
        {
            get
            {
                float u = Mathf.Clamp01((now - panelAt) / 0.5f);
                return Mathf.LerpUnclamped(panelFrom, panelTo, Bez(0.2f, 1.1f, 0.3f, 1f, u));
            }
        }

        private float PanelFade => Mathf.Lerp(panelFadeFrom, panelTo, Mathf.Clamp01((now - panelAt) / 0.3f));

        private Vector2 PanelOrigin => new Vector2(SW - PanelRight - PanelW + (1f - PanelK) * PanelSlide, PanelTop + dy);

        private static string TitleCase(string str)
        {
            if (string.IsNullOrEmpty(str)) return str;
            char[] c = str.ToCharArray();
            bool start = true;
            for (int i = 0; i < c.Length; i++)
            {
                if (start && char.IsLetter(c[i])) c[i] = char.ToUpper(c[i]);
                start = c[i] == ' ' || c[i] == '-';
            }
            return new string(c);
        }

        /// <summary>What a passive's effect is called, and where it holds: "mana cost · Ward".</summary>
        private static string EffectLabel(PassiveEffect e)
        {
            string stat = ("MO_Stat_" + e.stat).Translate();
            if (!e.path.NullOrEmpty()) return stat + "  ·  " + PathLabel(e.path);
            if (!e.notPath.NullOrEmpty()) return stat + "  ·  " + "MO_Tree_ScopeBut".Translate(PathLabel(e.notPath).Named("PATH"));
            return stat;
        }

        /// <summary>How much: "+12%", or a count ("+1") for Kept.</summary>
        private static string EffectAmount(PassiveEffect e) =>
            (e.value > 0f ? "+" : e.value < 0f ? "-" : "") + Mathf.Abs(e.value).ToString("0.#")
            + (e.stat == PassiveStat.Kept || e.stat == PassiveStat.Bandwidth || e.stat == PassiveStat.ControlGroups ? "" : "%");

        /// <summary>A small passive has no name: what it does is its name.</summary>
        private static string PassiveName(MagicTree.Node n)
        {
            if (n.Notable && !n.label.NullOrEmpty()) return TitleCase(n.label);
            var parts = new List<string>();
            if (n.effects != null) foreach (PassiveEffect e in n.effects) parts.Add(EffectAmount(e) + " " + EffectLabel(e));
            return string.Join(", ", parts);
        }

        private PanelText Panel()
        {
            MagicTree.Node n = shown;
            if (n == null) return null;
            int level = core.LevelOf(tree, n), points = core.SpellPoints;
            int state = level > 0 ? 2 : tree.Open(m => core.LevelOf(tree, m), n) ? 1 : 0;
            bool sealedNow = Sealed;
            PanelText p = panel;
            if (p != null && p.node == n && p.level == level && p.points == points && p.state == state && p.tabB == tabB && p.s == s && p.ui == ui && p.sealedTree == sealedNow)
                return p;

            p = panel = new PanelText { node = n, level = level, points = points, state = state, tabB = tabB, s = s, ui = ui, sealedTree = sealedNow };
            int cost = MagicTree.CostOf(n);
            p.max = level >= MagicTree.MaxLevelOf(n);
            int needStage = MagicTree.StageFor(n);
            p.can = !sealedNow && state != 0 && !p.max && points >= cost && core.Stage >= needStage;
            p.path = PathLabel(n.path);
            p.cost = cost.ToString();
            if (n.IsSpell)
            {
                SpellDef spell = n.spell;
                p.tier = Dev.CompDevMagic.TierLabel(spell.tier);
                p.name = spell.label ?? spell.defName;
                p.levelLine = level > 0
                    ? "MO_Tree_LevelOf".Translate(level.Named("N"), MagicTree.MaxLevel.Named("MAX")).ToString()
                    : (state == 0 ? "MO_Tree_NotReach" : "MO_Tree_NotLearned").Translate().ToString();
                p.act = (sealedNow ? "MO_Tree_SealedAct" : p.max ? "MO_Tree_Mastered" : level > 0 ? "MO_Tree_Raise" : "MO_Tree_Learn").Translate();
                if (tabB)
                {
                    // What every level does, what mastering it does, then what each level adds (SpellLevels).
                    bool planned = SpellLevels.Of(spell) != null;
                    p.desc = new List<string>();
                    if (planned)
                    {
                        p.desc.AddRange(UiText.Wrap("MO_Tree_LevelsLine".Translate(Mathf.RoundToInt(VfxLevels.ScaleStep * 100f).Named("PCT")), 18.5f * s, 372f * s));
                        p.desc.AddRange(UiText.Wrap(SpellLevels.MasteryLine(spell) ?? "", 18.5f * s, 372f * s));
                    }
                    // level 1 is the spell as learned: only the levels that add something have a row
                    int first = planned ? 2 : 1;
                    for (int l = first; l <= MagicTree.MaxLevel; l++)
                    {
                        p.rowLabel.Add("MO_Tree_LevelRow".Translate(l.Named("N")));
                        p.rowValue.Add(planned ? SpellLevels.Row(spell, l) : "MO_Tree_LevelEffect".Translate(VfxLevels.Scale(l).ToString("0.0").Named("X")).ToString());
                    }
                    p.rowNow = Mathf.Max(level, 1) - first;
                }
                else
                {
                    p.desc = UiText.Wrap(spell.description ?? "", 18.5f * s, 372f * s);
                    SpellCast cast = spell.cast;
                    if (cast != null)
                    {
                        // This mage's own numbers: their passives counted.
                        p.rowLabel.Add("MO_Tree_Mana".Translate());
                        p.rowValue.Add(ManaCastUtility.ManaCostOf(pawn, spell).ToString("0"));
                        if (cast.Held)
                        {
                            p.rowLabel.Add("MO_Tree_Held".Translate());
                            p.rowValue.Add("MO_Tree_ASecond".Translate(ManaCastUtility.ManaHeldOf(pawn, spell).ToString("0.#").Named("N")));
                        }
                        p.rowLabel.Add("MO_Tree_CastTime".Translate());
                        p.rowValue.Add("MO_Tree_Seconds".Translate(ManaCastUtility.CastTime(pawn, spell).ToString("0.#").Named("N")));
                        float cooldown = ManaCastUtility.Cooldown(pawn, spell);
                        if (cooldown > 0f)
                        {
                            p.rowLabel.Add("MO_Tree_Cooldown".Translate());
                            p.rowValue.Add("MO_Tree_Seconds".Translate(cooldown.ToString("0.#").Named("N")));
                        }
                        string aim = ("MO_Tree_Aim_" + cast.aim).Translate();
                        float range = cast.fixedRange ? spell.range : spell.range * ManaCastUtility.PassiveFactor(pawn, spell, PassiveStat.Range);
                        p.rowLabel.Add("MO_Tree_Aimed".Translate());
                        p.rowValue.Add(cast.aim != SpellAim.Self && spell.range > 0f
                            ? "MO_Tree_Cells".Translate(aim.Named("AIM"), range.ToString("0.#").Named("N")).ToString()
                            : aim);
                    }
                }
            }
            else
            {
                p.tier = (n.Keystone ? "MO_Tree_Keystone" : n.Notable ? "MO_Tree_Notable" : "MO_Tree_Passive").Translate();
                p.name = n.Notable && !n.label.NullOrEmpty() ? TitleCase(n.label) : "MO_Tree_PassiveName".Translate().ToString();
                p.levelLine = (level > 0 ? "MO_Tree_PassiveLearned" : state == 0 ? "MO_Tree_NotReach" : "MO_Tree_NotLearned").Translate();
                p.act = (sealedNow ? "MO_Tree_SealedAct" : p.max ? "MO_Tree_PassiveLearnedAct" : "MO_Tree_Learn").Translate();
                if (n.Keystone) p.desc = UiText.Wrap("MO_Tree_KeystoneLine".Translate(), 18.5f * s, 372f * s);
                if (n.effects != null)
                    foreach (PassiveEffect e in n.effects)
                    {
                        p.rowLabel.Add(EffectLabel(e));
                        p.rowValue.Add(EffectAmount(e));
                    }
            }

            string needs = null;
            if (sealedNow)
                needs = "MO_Tree_Sealed".Translate(pawn.LabelShortCap.Named("PAWN"), Affinities.Label(tree.affinity).ToLowerInvariant().Named("AFFINITY"));
            else if (state == 0)
            {
                var names = new List<string>();
                foreach (MagicTree.Node b in n.below)
                {
                    string name = b.IsSpell ? TitleCase(b.spell.label) : b.Notable && !b.label.NullOrEmpty() ? TitleCase(b.label) : "MO_Tree_PassiveUnder".Translate().ToString();
                    if (!names.Contains(name)) names.Add(name);
                }
                needs = "MO_Tree_Needs".Translate(string.Join("MO_Tree_Or".Translate(), names).Named("SPELLS"));
            }
            else if (!p.max && core.Stage < needStage)
                needs = "MO_Tree_NeedsCore".Translate(CoreStage.Label(needStage).Named("STAGE"), CoreStage.Label(core.Stage).Named("NOW"));
            else if (!p.max && points < cost)
                needs = "MO_Tree_NeedsPoints".Translate(cost.Named("COST"), pawn.LabelShortCap.Named("PAWN"), points.Named("HAVE"));
            p.needs = needs != null ? UiText.Wrap(needs, 16.5f * s, 328f * s) : null;
            p.needsH = p.needs != null ? Mathf.Max(48f, p.needs.Count * 21f + 22f) : 0f;

            // A learned spell with a button: a row to hide that button or show it again, over what it needs.
            p.hideable = n.IsSpell && level > 0 && n.spell.cast != null && !sealedNow && pawn.TryGetComp<CompManaCast>() != null;
            float bottom = p.needs != null ? 782f - p.needsH - 10f : 782f;
            if (p.hideable) { p.hideY = bottom - 42f; bottom = p.hideY - 8f; }

            // From the panel's top: where the list is (a passive has no tabs: it starts where they would), and how long.
            p.scrollTop = n.IsSpell ? 459f : 400f;
            p.scrollBottom = bottom;
            p.contentH = (p.desc != null ? p.desc.Count * 26f + 4f : 0f) + p.rowLabel.Count * 47f + 14f;
            return p;
        }

        private void DrawPanel(float age)
        {
            float k = PanelK, fade = PanelFade;
            PanelText p = fade > 0.003f ? Panel() : null;
            if (p == null) return;
            Vector2 o = PanelOrigin;
            float x = o.x, y = o.y;
            A = fade;

            // its shadow on the tree, then the panel
            Img(tex.Cloud, x - 60f, y + 40f, PanelW + 120f, PanelH + 40f, new Color(0f, 0f, 0f, 0.5f));
            Img(panelTex.Panel, x, y, PanelW, PanelH, Color.white);

            // Each piece comes up into place in turn when another node is picked.
            float Rise(int index, out float alpha)
            {
                float u = Mathf.Clamp01((now - pickedAt - 0.04f * index) / 0.42f), e = u * u * (3f - 2f * u);
                alpha = e;
                return 8f * (1f - e);
            }

            MagicTree.Node n = p.node;
            float lift = Rise(0, out float a);
            A = fade * a;
            float w1 = TW(p.tier, 13.5f, true) + 38f, w2 = TW(p.path, 13.5f, true) + 38f, cx0 = x + (PanelW - w1 - 10f - w2) / 2f;
            Pill(panelTex.Chip, cx0, y + 92f + lift, w1, 26f, 52f, Color.white);
            Txt(p.tier, cx0, y + 92f + lift, w1, 26f, 13.5f, Cream, TextAnchor.MiddleCenter, caps: true);
            Pill(panelTex.Chip, cx0 + w1 + 10f, y + 92f + lift, w2, 26f, 52f, Color.white);
            Txt(p.path, cx0 + w1 + 10f, y + 92f + lift, w2, 26f, 13.5f, Cream, TextAnchor.MiddleCenter, caps: true);

            // The medallion: the node's own face, large.
            lift = Rise(1, out a);
            A = fade * a;
            {
                var g = new Vector2((x + PanelW / 2f) * s, (y + 205f + lift) * s);
                // the drawn frames fill their whole box (2026-11-15): a medal this size keeps it clear of the chips and the name
                float km = (n.IsSpell ? 114f : 128f) / BodyOf(n) * s;
                if (p.state == 2) Spot(GrimoireTex.Get().Halo, g, HaloOf(n) * HaloScale * km, Fade(look.haloLit, 0.7f));
                DrawFace(n, g, km, p.state);
            }

            lift = Rise(2, out a);
            A = fade * a;
            Big(p.name, x + 38f, y + 286f + lift, 380f, 46f, 44f, GoldHi);
            lift = Rise(3, out a);
            A = fade * a;
            Txt(p.levelLine, x + 38f, y + 335f + lift, 380f, 22f, 18f, p.level > 0 ? Cream : Muted, TextAnchor.MiddleCenter, caps: true);
            lift = Rise(4, out a);
            A = fade * a;
            Img(panelTex.Divider, x + 58f, y + 367f + lift, 340f, 18f, Color.white);

            // A spell's two tabs: the spell, its levels.
            if (n.IsSpell)
            {
                lift = Rise(5, out a);
                A = fade * a;
                float ty = y + 395f + lift;
                Img(panelTex.Tabs, x + 38f, ty, 380f, 50f, Color.white);
                float slide = Bez(0.3f, 1.3f, 0.4f, 1f, (now - tabAt) / 0.32f);
                float thumb = Mathf.LerpUnclamped(tabB ? 0f : 184f, tabB ? 184f : 0f, slide);
                Img(panelTex.TabsThumb, x + 42f + thumb, ty + 4f, 188f, 42f, Color.white);
                Txt("MO_Tree_TabSpell".Translate(), x + 38f, ty, 190f, 50f, 18f, tabB ? Cream : Ink, TextAnchor.MiddleCenter, caps: true);
                Txt("MO_Tree_TabLevels".Translate(), x + 228f, ty, 190f, 50f, 18f, tabB ? Ink : Cream, TextAnchor.MiddleCenter, caps: true);
            }

            // The list: it scrolls when it is longer than its place.
            lift = Rise(6, out a);
            A = fade * a;
            float viewH = p.scrollBottom - p.scrollTop;
            scrollMax = Mathf.Max(0f, p.contentH - viewH);
            scroll = Mathf.Clamp(scroll, 0f, scrollMax);
            var clip = new Rect(Snap((x + 30f) * s), Snap((y + p.scrollTop + lift) * s), Snap(396f * s), Snap(viewH * s));
            GUI.BeginGroup(clip);
            try
            {
                // inside the group the stage starts at its corner
                float gx = 8f, gy = -scroll;
                if (p.desc != null)
                {
                    for (int i = 0; i < p.desc.Count; i++)
                        Txt(p.desc[i], gx + 4f, gy + i * 26f, 372f, 26f, 18.5f, Cream);
                    gy += p.desc.Count * 26f + 4f;
                }
                for (int i = 0; i < p.rowLabel.Count; i++)
                {
                    gy += 5f;
                    bool at = i == p.rowNow;
                    Img(at ? panelTex.RowNow : panelTex.Row, gx, gy, 380f, 42f, Color.white);
                    Txt(p.rowLabel[i], gx + 20f, gy, n.IsSpell ? 180f : 260f, 37f, n.IsSpell ? 18f : 16f, at ? Cream : Muted, TextAnchor.MiddleLeft, caps: true);
                    Txt(p.rowValue[i], gx + 150f, gy, 210f, 37f, 18f, Cream, TextAnchor.MiddleRight);
                    gy += 42f;
                }
            }
            finally
            {
                GUI.EndGroup();
            }
            // More above or below: the list goes into the panel's own dark instead of being cut by a line.
            if (scrollMax > 0.5f)
            {
                Color veil = look.raw ? C(11, 16, 38) : look.night;
                if (scroll > 0.5f) Img(tex.Fade, x + 30f, y + p.scrollTop + lift, 396f, 22f, veil);
                if (scroll < scrollMax - 0.5f) ImgUV(tex.Fade, x + 30f, y + p.scrollBottom + lift - 30f, 396f, 30f, new Rect(0f, 1f, 1f, -1f), veil);
            }

            // What it still needs, and the button.
            A = fade;
            if (p.needs != null)
            {
                float ny = y + 782f - p.needsH;
                Img(panelTex.Needs, x + 38f, ny, 380f, p.needsH, Color.white);
                float top = ny + (p.needsH - p.needs.Count * 21f) / 2f;
                for (int i = 0; i < p.needs.Count; i++)
                    Txt(p.needs[i], x + 64f, top + i * 21f, 328f, 21f, 16.5f, Cream, TextAnchor.MiddleCenter);
            }
            if (p.hideable)
            {
                bool hid = pawn.TryGetComp<CompManaCast>().hidden.Contains(n.spell), over = ControlAt(mouse) == IdHide;
                float hy = y + p.hideY;
                Img(over ? panelTex.RowNow : panelTex.Row, x + 38f, hy, 380f, 42f, Color.white);
                Txt(buttonWord ?? (buttonWord = "MO_Tree_ButtonRow".Translate()), x + 58f, hy, 200f, 37f, 18f, over ? Cream : Muted, TextAnchor.MiddleLeft, caps: true);
                Txt(hid ? hiddenWord ?? (hiddenWord = "MO_Tree_ButtonHidden".Translate()) : shownWord ?? (shownWord = "MO_Tree_ButtonShown".Translate()),
                    x + 188f, hy, 210f, 37f, 18f, hid ? Muted : Cream, TextAnchor.MiddleRight);
                if (over) hint = (hid ? "MO_Tree_ButtonShowTip" : "MO_Tree_ButtonHideTip").Translate(pawn.LabelShortCap.Named("PAWN"));
            }
            {
                bool over = p.can && ControlAt(mouse) == IdLearn, down = over && hot == IdLearn;
                float by = y + 794f + (down ? 1f : over ? -2f : 0f);
                Img(p.can ? over ? panelTex.LearnHover : panelTex.Learn : panelTex.LearnOff, x + 38f, by, 380f, 72f, Color.white);
                Color ink = p.can ? Ink : Muted;
                bool noCost = p.max || p.sealedTree;
                float lw = TW(p.act, 25f, true), cw = TW(p.cost, 21f), pill = noCost ? 0f : 6f + 26f + 6f + cw + 14f;
                float total = lw + (noCost ? 0f : 14f + pill), lx = x + 38f + (380f - total) / 2f;
                Txt(p.act, lx, by, lw + 4f, 72f, 25f, ink, TextAnchor.MiddleLeft, caps: true);
                if (!noCost)
                {
                    float px0 = lx + lw + 14f;
                    Pill(p.can ? tex.Cost : tex.CostOff, px0, by + 20f, pill, 32f, 64f, Color.white);
                    Img(tex.Gem, px0 + 6f, by + 23f, 26f, 26f, Color.white);
                    Txt(p.cost, px0 + 38f, by + 20f, cw + 4f, 32f, 21f, ink);
                }
                // a glint crosses it now and then, when it can be pressed
                float gu = (age % 3.4f) / 3.4f;
                if (p.can && gu > 0.55f)
                {
                    float gk = (gu - 0.55f) / 0.45f, gxm = Mathf.Lerp(40f, 340f, gk * gk * (3f - 2f * gk));
                    Img(ManaTabTex.Sheen, x + 38f + gxm - 34f, by + 6f, 68f, 60f, new Color(1f, 1f, 1f, 0.55f * Mathf.Sin(gk * Mathf.PI)));
                }
            }

            if (k > 0.98f && fade > 0.98f) PanelSheen(x, y, age);
            A = 1f;
        }

        /// <summary>
        /// A light that crosses the panel now and then, cut to its own outline, pointed top included. IMGUI
        /// clips to rectangles only, so the tilted band is drawn in narrow columns, each from the outline down
        /// (as the Mana tab's is), and only while it crosses.
        /// </summary>
        private void PanelSheen(float x, float y, float age)
        {
            float u = (age % 8f) / 8f;
            if (u < 0.62f) return;
            float k = (u - 0.62f) / 0.38f, e = k < 0.5f ? 2f * k * k : 1f - 2f * (1f - k) * (1f - k);
            const float tilt = 18f, half = 91f;
            float bandH = PanelH * 1.4f;
            var c = new Vector2(x + Mathf.Lerp(-0.4f, 1.5f, e) * PanelW, y + PanelH / 2f);
            float slant = Mathf.Tan(tilt * Mathf.Deg2Rad) * bandH / 2f, step = Mathf.Max(2f, 2f / (s * ui));
            float x0 = Mathf.Max(x, c.x - half - slant - 4f), x1 = Mathf.Min(x + PanelW, c.x + half + slant + 4f);
            GUI.color = new Color(1f, 1f, 1f, 0.075f * Mathf.Sin(k * Mathf.PI) * A);
            for (float cx = x + Mathf.Floor((x0 - x) / step) * step; cx < x1; cx += step)
            {
                float top = y + ITab_ManaCore.SilhouetteTop(cx - x + step / 2f, PanelW) + 0.5f;
                var column = new Rect(cx * s, top * s, step * s, (y + PanelH - 4f - top) * s);
                GUI.BeginGroup(column);
                try
                {
                    var pivot = new Vector2(c.x * s - column.x, c.y * s - column.y);
                    Matrix4x4 m = GUI.matrix;
                    GUIUtility.RotateAroundPivot(tilt, pivot);
                    GUI.DrawTexture(new Rect(pivot.x - half * s, pivot.y - bandH * s / 2f, half * 2f * s, bandH * s), ManaTabTex.Sheen);
                    GUI.matrix = m;
                }
                finally
                {
                    GUI.EndGroup();
                }
            }
        }

        // -- What comes and goes -------------------------------------------------------------------

        private void DrawToast()
        {
            float u = (now - toastAt) / 2.3f;
            if (u < 0f || u >= 1f || toastB == null) return;
            float a, lift;
            if (u < 0.12f) { float k = u / 0.12f; k = k * k * (3f - 2f * k); a = k; lift = -30f * (1f - k); }
            else if (u < 0.78f) { a = 1f; lift = 0f; }
            else { float k = (u - 0.78f) / 0.22f; k = k * k * (3f - 2f * k); a = 1f - k; lift = -14f * k; }
            A = a;
            float w = Mathf.Max(TW(toastA, 17f, true), UiText.DisplayWidth(toastB, 40f * s) / s) + 180f, x = (SW - w) / 2f, y = 150f + lift;
            Img(tex.Toast, x, y, w, 90f, Color.white);
            Img(tex.Cloud, SW / 2f - 220f, y + 20f, 440f, 70f, Fade(look.pool, 0.16f));
            Txt(toastA, x, y + 12f, w, 22f, 17f, Gold, TextAnchor.MiddleCenter, caps: true);
            Big(toastB, x, y + 32f, w, 46f, 40f, Color.white);
            A = 1f;
        }

        private void DrawHint()
        {
            string say = hint ?? "MO_Tree_Hint".Translate().ToString();
            float w = Mathf.Min(SW - 200f, TW(say, 14f, true) + 48f);
            Pill(tex.Hint, (SW - w) / 2f, SH - 44f, w, 28f, 56f, Color.white);
            Txt(say, (SW - w) / 2f + 20f, SH - 44f, w - 40f, 28f, 14f, hint != null ? Cream : Muted, TextAnchor.MiddleCenter, caps: true);
        }

        // -- Input ---------------------------------------------------------------------------------

        /// <summary>What is under that point of the stage. What lies over the tree is asked first.</summary>
        private int ControlAt(Vector2 at)
        {
            Vector2 keep = mouse;
            mouse = at;
            try
            {
                Rect close = CloseRect;
                if (Over(close.x, close.y, close.width, close.height)) return IdClose;
                Rect purse = PurseRect(out _, out _);
                if (Over(purse.x, purse.y, purse.width, purse.height)) return IdPurse;
                Rect gr = GrimoireRect;
                if (Over(gr.x, gr.y, gr.width, gr.height)) return IdGrimoire;
                if (CanForge)
                {
                    Rect fr = ForgeRect;
                    if (Over(fr.x, fr.y, fr.width, fr.height)) return IdForge;
                }
                if (ShowSwitch)
                    for (int i = 0; i < own.Count; i++)
                        if (Over(AffX(i) - AffSize / 2f, AffY - AffSize / 2f, AffSize, AffSize)) return IdAff + i;
                if (panelTo > 0.5f && shown != null)
                {
                    Vector2 o = PanelOrigin;
                    if (Over(o.x, o.y + 40f, PanelW, PanelH - 40f))
                    {
                        if (shown.IsSpell && Over(o.x + 38f, o.y + 395f, 190f, 50f)) return IdTabA;
                        if (shown.IsSpell && Over(o.x + 228f, o.y + 395f, 190f, 50f)) return IdTabB;
                        if (Over(o.x + 38f, o.y + 794f, 380f, 72f)) return IdLearn;
                        if (panel != null && panel.hideable && panel.node == shown && Over(o.x + 38f, o.y + panel.hideY, 380f, 42f)) return IdHide;
                        return IdPanel;
                    }
                }
                for (int i = 0; i < navK.Length; i++)
                    if (Over(NavX, NavY + dy + i * NavItemH, NavW, NavItemH)) return IdNav + i;
                for (int i = 0; i < MagicTree.TierCount; i++)
                    if (Over(RailX, RailStopY(i), 120f, 28f)) return IdRail + i;
                return IdView;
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
                    if (hot == IdView)
                    {
                        dragging = true;
                        dragMoved = false;
                        dragStart = dragLast = mouse;
                        dragCam = new Vector2(camX, camY);
                        dragLastAt = Time.realtimeSinceStartup;
                        flying = false;
                        vel = Vector2.zero;
                    }
                    ev.Use();
                    break;

                case EventType.MouseDrag when ev.button == 0 && dragging:
                {
                    if (!dragMoved && (mouse - dragStart).magnitude > 5f) dragMoved = true;
                    if (dragMoved)
                    {
                        camX = dragCam.x - (mouse.x - dragStart.x) / camZ;
                        camY = dragCam.y - (mouse.y - dragStart.y) / camZ;
                        ClampCam();
                        float t = Time.realtimeSinceStartup, dt = Mathf.Max(0.008f, t - dragLastAt);
                        // a flick does not throw the tree across the sky
                        vel = Vector2.ClampMagnitude(-(mouse - dragLast) / camZ / dt, 1300f);
                        dragLast = mouse;
                        dragLastAt = t;
                    }
                    ev.Use();
                    break;
                }

                case EventType.MouseUp when ev.button == 0:
                {
                    int was = hot;
                    hot = IdNone;
                    if (dragging)
                    {
                        dragging = false;
                        if (Time.realtimeSinceStartup - dragLastAt > 0.08f) vel = Vector2.zero;
                        if (!dragMoved) Pick(NodeAt(mouse));
                    }
                    else if (was != IdNone && ControlAt(mouse) == was) Click(was);
                    ev.Use();
                    break;
                }

                case EventType.ScrollWheel:
                {
                    int at = ControlAt(mouse);
                    float turn = Mathf.Clamp(ev.delta.y, -6f, 6f);
                    if (at == IdPanel || at == IdTabA || at == IdTabB || at == IdLearn)
                        scroll = Mathf.Clamp(scroll + turn * 16f, 0f, scrollMax);
                    else
                    {
                        // about the point under the cursor
                        flying = false;
                        float wx = camX + (mouse.x - vcx) / camZ, wy = camY + (mouse.y - Vcy) / camZ;
                        camZ = Mathf.Clamp(camZ * Mathf.Exp(-turn * 0.0433f), ZoomMin, ZoomMax);
                        camX = wx - (mouse.x - vcx) / camZ;
                        camY = wy - (mouse.y - Vcy) / camZ;
                        ClampCam();
                    }
                    ev.Use();
                    break;
                }
            }
        }

        // A node is picked when the button is let go without the tree having been dragged. Twice on the same one: closer.
        private void Pick(MagicTree.Node n)
        {
            float t = Time.realtimeSinceStartup;
            if (n != null && n == lastPick && t - lastPickAt < 0.38f) FlyTo(n.x, n.y + 10f, 1.15f, 0.75f);
            else Select(n);
            lastPick = n;
            lastPickAt = t;
        }

        private void Select(MagicTree.Node n)
        {
            float k = PanelK, f = PanelFade;
            if (n != null)
            {
                if (n != picked) SoundDefOf.Tick_High.PlayOneShotOnCamera();
                shown = n;
                pickedAt = now;
                tabB = false;
                tabAt = -10f;
                scroll = 0f;
                FlyTo(n.x, n.y + 10f, Mathf.Clamp(camZ, 0.85f, 1.1f), 0.6f);
            }
            picked = n;
            panelFrom = k;
            panelFadeFrom = f;
            panelTo = n != null ? 1f : 0f;
            panelAt = now;
        }

        private void Click(int id)
        {
            if (id == IdClose)
            {
                Close();
            }
            else if (id == IdGrimoire)
            {
                Window_Grimoire.Open(pawn, tree.affinity);
            }
            else if (id == IdForge)
            {
                Window_Spellforge.Open(pawn);
            }
            else if (id == IdHide)
            {
                CompManaCast mc = pawn.TryGetComp<CompManaCast>();
                if (mc == null || shown?.IsSpell != true) return;
                (mc.ToggleHidden(shown.spell) ? SoundDefOf.Tick_Low : SoundDefOf.Tick_High).PlayOneShotOnCamera();
            }
            else if (id >= IdAff && id < IdAff + own.Count)
            {
                string to = own[id - IdAff];
                if (to == tree.affinity) return;
                Close(doCloseSound: false);
                Open(pawn, to, quick: true);
            }
            else if (id == IdTabA || id == IdTabB)
            {
                bool to = id == IdTabB;
                if (to == tabB) return;
                tabB = to;
                tabAt = now;
                scroll = 0f;
                SoundDefOf.RowTabSelect.PlayOneShotOnCamera();
            }
            else if (id == IdLearn)
            {
                Learn(shown);
            }
            else if (id >= IdRail && id < IdRail + MagicTree.TierCount)
            {
                FlyTo(camX * 0.3f, tree.LineY(id - IdRail) - tree.tierHeight / 2f, Mathf.Max(camZ, 0.7f), 0.75f);
                SoundDefOf.Tick_Tiny.PlayOneShotOnCamera();
            }
            else if (id >= IdNav && id < IdNav + navK.Length)
            {
                ChoosePath(id == IdNav ? null : tree.navPaths[id - IdNav - 1]);
                SoundDefOf.Click.PlayOneShotOnCamera();
            }
        }

        // A path is chosen: the others dim, and the view goes to it.
        private void ChoosePath(string path)
        {
            pathOn = path;
            List<MagicTree.Node> list = path == null ? tree.nodes : tree.byPath[path];
            if (list.Count == 0) return;
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = path == null ? tree.root.y : 0f;
            foreach (MagicTree.Node n in list)
            {
                x0 = Mathf.Min(x0, n.x); x1 = Mathf.Max(x1, n.x);
                y0 = Mathf.Min(y0, n.y); y1 = Mathf.Max(y1, n.y);
            }
            float room = (picked != null ? 760f : 1180f) + dx * 2f, tall = 780f + dy * 2f;
            float z = Mathf.Clamp(Mathf.Min(room / (x1 - x0 + 300f), tall / (y1 - y0 + 340f)), ZoomMin, 1.05f);
            FlyTo((x0 + x1) / 2f, (y0 + y1) / 2f + (path == null ? 0f : 60f), z, 0.9f);
        }

        // -- Learning ------------------------------------------------------------------------------

        private void Learn(MagicTree.Node n)
        {
            if (n == null) return;
            if (learning != null) Land();
            int before = core.LevelOf(tree, n);
            if (!core.Learn(tree, n))
            {
                SoundDefOf.ClickReject.PlayOneShotOnCamera();
                return;
            }
            purseAt = now;
            learning = n;
            learnFirst = before == 0;
            filling.Clear();
            // The mana runs up the links first, from what was already learned, and only then does the node light.
            if (learnFirst)
                foreach (MagicTree.Link l in tree.links)
                    if (l.to == n && (l.from == null || core.LevelOf(tree, l.from) > 0)) filling.Add(l);
            if (filling.Count > 0)
            {
                fillAt = now;
                landAt = now + 0.52f;
                SoundDefOf.Tick_Low.PlayOneShotOnCamera();
            }
            else Land();
        }

        private void Land()
        {
            MagicTree.Node n = learning;
            if (n == null) return;
            learning = null;
            filling.Clear();
            landed[n.index] = now;
            toastAt = now;
            if (n.IsSpell)
            {
                int lv = core.LevelOf(n.spell);
                toastA = learnFirst ? "MO_Tree_ToastLearned".Translate().ToString()
                    : SpellLevels.Of(n.spell) == null ? "MO_Tree_ToastLevel".Translate(lv.Named("N")).ToString()
                    : lv >= MagicTree.MaxLevel ? "MO_Tree_ToastMastered".Translate(SpellLevels.MasteryName(n.spell).Named("NAME")).ToString()
                    : "MO_Tree_ToastLevelWhat".Translate(lv.Named("N"), SpellLevels.Row(n.spell, lv).Named("WHAT")).ToString();
                toastB = n.spell.label ?? n.spell.defName;
            }
            else
            {
                toastA = (n.Keystone ? "MO_Tree_ToastKeystone" : "MO_Tree_ToastPassive").Translate();
                toastB = PassiveName(n);
            }
            (learnFirst ? SoundDefOf.Quest_Accepted : SoundDefOf.TinyBell).PlayOneShotOnCamera();
        }
    }
}
