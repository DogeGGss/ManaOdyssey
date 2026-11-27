using System;
using System.Collections.Generic;
using System.Diagnostics;
using ManaOdyssey.Core;
using ManaOdyssey.Forge;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// THE SPELLFORGE: where a mage makes a spell of their own (<see cref="Spellforge"/>): a chain of one to three links,
    /// each with its affinity, its form, its look, its dials and its rider; two links of different natures react where
    /// they meet; inscribing it writes it into the mage's spellbook (<see cref="GameComponent_Spellforge"/>). Opened from
    /// the Magic Tree's SPELLFORGE pill.
    ///
    /// The look was agreed in AManaOdyssey-Dev/VfxForge/studio/spellforge.html (approved by the user as the game's own
    /// interface), and this is that page drawn by hand in the game: its layout, its numbers, its motion. A LOOK CHANGE IS
    /// MADE TWICE. Drawn as <see cref="Window_Grimoire"/> is drawn: the page's 1920 x 1080 stage scaled by hand (a screen
    /// of another shape gets a wider or taller stage: the left column stays left, the panel right, the rehearsal and the
    /// chain in the middle), drawing on Repaint, input apart, what eases moved once a frame, out of the Magic Tree's and
    /// the Grimoire's own pieces. The window wears the colours of the spell's FIRST link (<see cref="TreeLook"/>).
    ///
    /// The rehearsal is <see cref="SpellRehearsal"/>, shown the SpellDef the recipe makes (<see cref="SpellComposer"/>)
    /// once a frame at most and only when the recipe has changed; that Def is never put in the database.
    ///
    /// Where it differs from the page (the GUI's limits, or the tree's habits): the rehearsal's corners are square (a GUI
    /// clips to rectangles; the corner ornaments cover them); looks wrap in rows of six; the spellbook row shows about six
    /// and scrolls with the wheel; tips are said in the hint line at the foot; the panel keeps its scroll on a dial click;
    /// there is no reframe button; an affinity's crest is its Grimoire emblem in a gold ring; a name too long for the panel
    /// shrinks to one line; a look with no baked icon shows its tier's cast circle (only raw mana's are baked).
    ///
    /// What can be clicked is registered while it is drawn (<see cref="Reg"/>) and found from the last frame's list
    /// (<see cref="ControlAt"/>), so where a thing is lives in one place. Every word is made when what it says changes
    /// (<see cref="Build"/>), not each frame.
    /// </summary>
    public class Window_Spellforge : Window
    {
        // -- spellforge.html's numbers ---------------------------------------------------------------
        private const float DesignW = 1920f, DesignH = 1080f;
        private const float PanelW = 456f, PanelH = 900f, PanelRight = 54f, PanelTop = 108f, ActY = 796f;
        private const float NavX = 74f, NavY = 236f, NavW = 360f, NavItemH = 68f;
        private const float RailX = 462f, RailY = 196f;
        private const float ScryX = 610f, ScryY = 150f, ScryW = 780f, ScryH = 610f;
        private const float ChainY = 796f, BookX = 70f, BookY = 142f, LinkW = 120f, JointW = 104f;
        /// <summary>How large the Grimoire's soft light is drawn for a page's halo box (its gradient ends sooner), as the tree's.</summary>
        private const float HaloScale = 1.41f;
        /// <summary>The pick ring's bake round the page's .pick box.</summary>
        private const float PickBox = 156f / 148f;
        private const int FormCount = 10, TierCount = 7, LooksARow = 6;

        private const int IdNone = 0, IdClose = 1, IdPurse = 2, IdPanel = 3, IdTabA = 4, IdTabB = 5, IdAct = 6, IdReplay = 7, IdPause = 8,
            IdDice = 9, IdAdd = 10, IdBookRow = 11, IdAff = 20, IdNav = 40, IdRail = 60, IdLink = 70, IdX = 75, IdJoint = 80, IdWord = 85,
            IdStyle = 90, IdRider = 100, IdFocus = 110, IdN = 120, IdSpeed = 130, IdDialFocus = 140, IdDialN = 141, IdDialSpeed = 142,
            IdLook = 200, IdBook = 400, IdMax = 1000;

        private static readonly Color Cream = C(236, 229, 216), Muted = C(165, 164, 166), Gold = C(217, 184, 120), GoldHi = C(246, 226, 172),
            Ink = C(59, 67, 84), NightRaw = C(6, 9, 26), Night92 = C(8, 11, 28, 0.92f), Shadow = C(4, 6, 16);
        private static readonly string[] Digits = { "0", "1", "2", "3" };

        private static Color C(int r, int g, int b, float a = 1f) => new Color(r / 255f, g / 255f, b / 255f, a);

        private static Color Fade(Color c, float a) => new Color(c.r, c.g, c.b, c.a * a);

        /// <summary>The Spellforge that is open, if one is (for the test bench).</summary>
        public static Window_Spellforge Current { get; private set; }

        /// <summary>What drawing it cost, a frame, in milliseconds: an average over the last second, and the worst since it opened.</summary>
        public float DrawMs { get; private set; }
        public float WorstDrawMs { get; private set; }

        private readonly Pawn pawn;
        private readonly CompManaCore core;
        private readonly TreeTex tex;
        private readonly GrimoireTex gtex;
        private readonly SpellRehearsal rehearsal = new SpellRehearsal();
        /// <summary>What the mage can forge with: raw mana and their affinities (the medallions at the top).</summary>
        private readonly List<string> own;

        // -- What is being shaped ----------------------------------------------------------------------
        private SpellRecipe recipe;
        private int sel;                                // the link being shaped
        private SpellRecipe lookedAt;                   // the spellbook's recipe opened (or just inscribed): unchanged, it is not inscribed again
        private List<SpellRecipe> book = new List<SpellRecipe>();
        private int version;                            // anything the words say has changed
        private bool dirty = true;                      // the rehearsal's spell must be made again
        private bool tabB;

        // -- The stage -----------------------------------------------------------------------------------
        private float s = 1f, SW = DesignW, SH = DesignH, dx, dy, ui = 1f;
        private Vector2 mouse;
        private float now, lastUpdate, openedAt;
        private float A = 1f;

        // -- Its colours: the first link's ---------------------------------------------------------------
        private TreeLook look;
        private PanelSet panelTex;
        private string themed;

        // -- What eases and what comes and goes ------------------------------------------------------------
        private int hot, hoverId;
        private string hint;
        private readonly float[] grow = new float[IdMax];
        private readonly float[] navK = new float[FormCount];
        private readonly float[] xK = new float[Spellforge.MaxLinks];
        private float tabAt = -10f, swapAt = -10f, chainAt = -10f, purseAt = -10f, toastAt = -10f, inscribedAt = -10f, flashAt = -10f, bookAt = -10f, diceTurn;
        private int bookEntering = -1, bookFirst;
        private string toastB;
        private float scroll, scrollMax, viewH;
        private Rect listRect;

        // -- What can be clicked: this frame's, and the last frame's -------------------------------------------
        private struct Hit
        {
            public Rect r;
            public int id;
        }

        private List<Hit> hits = new List<Hit>(), drawn = new List<Hit>();
        private bool grouped;
        private float groupX, groupY;
        private Rect groupClip;

        // Made in code, small: the left column's dark and the rehearsal's vignette (the page's two gradients).
        private Texture2D shadeStrip, vignette;

        // The frame's measure.
        private readonly Stopwatch watch = new Stopwatch();
        private float msSum, msSince;
        private int msN;
        private string devLine = "";

        // Words that never change while it is open.
        private readonly string title, sub, bookLabel, bookEmpty, tierHead, rehearsalWord, chainLabel, hintText, pointsLabel, toastA,
            tabShape, tabInfo, lookLabel, pointsTip, affTip, replayTip, pauseTip, removeTip, wordTip, diceTip, addName;
        private readonly string[] affLabels;

        public static void Open(Pawn pawn)
        {
            CompManaCore c = pawn?.TryGetComp<CompManaCore>();
            if (c == null || !c.IsMage) return;
            // A texture that is not there has been named in the log by UiTex.Load.
            if (!TreeTex.Get().Ready || !GrimoireTex.Get().Ready || !ManaTabTex.Ready) return;
            Find.WindowStack.Add(new Window_Spellforge(pawn));
        }

        private Window_Spellforge(Pawn pawn)
        {
            this.pawn = pawn;
            core = pawn.TryGetComp<CompManaCore>();
            tex = TreeTex.Get();
            gtex = GrimoireTex.Get();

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

            own = Spellforge.Own(pawn);
            recipe = Spellforge.Default(pawn);
            book = GameComponent_Spellforge.Get?.BookOf(pawn) ?? new List<SpellRecipe>();
            for (int i = 0; i < IdMax; i++) grow[i] = 1f;
            navK[(int)recipe.links[0].form] = 1f;

            string T(string key) => key.Translate().ToString().ToUpperInvariant();
            title = T("MO_ForgeUI_Title");
            sub = "MO_ForgeUI_Sub".Translate(pawn.LabelShortCap.Named("PAWN")).ToString().ToUpperInvariant();
            bookLabel = T("MO_ForgeUI_Spellbook");
            bookEmpty = T("MO_ForgeUI_BookEmpty");
            tierHead = T("MO_ForgeUI_Tier");
            rehearsalWord = T("MO_ForgeUI_Rehearsal");
            chainLabel = T("MO_ForgeUI_Chain");
            hintText = T("MO_ForgeUI_Hint");
            pointsLabel = T("MO_Tree_Points");
            toastA = T("MO_ForgeUI_Toast");
            tabShape = T("MO_ForgeUI_TabShape");
            tabInfo = T("MO_ForgeUI_TabInfo");
            lookLabel = T("MO_ForgeUI_Look");
            pointsTip = T("MO_ForgeUI_PointsTip");
            affTip = T("MO_ForgeUI_AffinityTip");
            replayTip = T("MO_ForgeUI_Replay");
            pauseTip = T("MO_ForgeUI_Pause");
            removeTip = T("MO_ForgeUI_RemoveTip");
            wordTip = T("MO_ForgeUI_WordTip");
            diceTip = T("MO_ForgeUI_DiceTip");
            addName = T("MO_ForgeUI_AddLink");
            affLabels = new string[own.Count];
            for (int i = 0; i < own.Count; i++) affLabels[i] = Spellforge.AffinityWord(own[i]).ToUpperInvariant();
            Theme();
        }

        public override Vector2 InitialSize => new Vector2(UI.screenWidth, UI.screenHeight);

        protected override float Margin => 0f;

        public override void PreOpen()
        {
            base.PreOpen();
            Current = this;
            GrimoireArt.Acquire();
            // The medallions' pictures are made a few a frame, in the order the page shows them.
            foreach (string k in own) GrimoireArt.For(k);
            now = lastUpdate = openedAt = chainAt = RealTime.LastRealTime;
            Measure();
        }

        public override void PostClose()
        {
            base.PostClose();
            if (Current == this) Current = null;
            GrimoireArt.Release();
            rehearsal.Release();
            if (shadeStrip != null) UnityEngine.Object.Destroy(shadeStrip);
            if (vignette != null) UnityEngine.Object.Destroy(vignette);
            shadeStrip = vignette = null;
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

        private static float Toward(float v, float to, float rate, float dt) => Mathf.Lerp(v, to, 1f - Mathf.Exp(-rate * dt));

        private static float Smooth(float u) => u * u * (3f - 2f * u);

        /// <summary>An affinity's night: its hue, its own saturation held low, at a lightness (the Grimoire's disc).</summary>
        internal static Color Night(Color c, float l)
        {
            Color.RGBToHSV(c, out float h, out _, out _);
            float mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), mn = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
            float sat = Mathf.Min(0.62f, (mx > 0f ? (mx - mn) / mx : 0f) * 0.8f);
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

        private static Color AffColor(string key) => (AffinityBook.Get(key) ?? AffinityBook.Mana).color;

        private void Measure()
        {
            float w = UI.screenWidth, h = UI.screenHeight;
            s = Mathf.Max(0.05f, Mathf.Min(w / DesignW, h / DesignH));
            SW = w / s;
            SH = h / s;
            dx = (SW - DesignW) / 2f;
            dy = (SH - DesignH) / 2f;
        }

        // -- What the player does: the page's changed() and its callers -------------------------------------------

        /// <summary>The window wears the colours of the spell's first link: its sky, its crest, its panel.</summary>
        private void Theme()
        {
            string a = recipe.links[0].affinity;
            if (a == themed) return;
            themed = a;
            look = TreeLook.For(a);
            panelTex = tex.PanelFor(a == AffinityBook.ManaKey ? null : a);
        }

        private void Changed(bool swap, bool restage = true, bool chainEnter = false)
        {
            version++;
            if (restage) dirty = true;
            if (swap)
            {
                swapAt = now;
                scroll = 0f;
            }
            if (chainEnter) chainAt = now;
            Theme();
        }

        private SpellLink Link => recipe.links[sel];

        private void SelectLink(int i)
        {
            if (i == sel || i < 0 || i >= recipe.Count) return;
            sel = i;
            SoundDefOf.Tick_High.PlayOneShotOnCamera();
            Changed(true, restage: false);
        }

        private void ChooseAffinity(string a)
        {
            if (a == Link.affinity) return;
            Spellforge.ChooseAffinity(recipe, sel, a);
            SoundDefOf.Click.PlayOneShotOnCamera();
            Changed(true);
        }

        private void ChooseForm(Form f)
        {
            if (!Spellforge.ChooseForm(recipe, sel, f)) return;
            SoundDefOf.Click.PlayOneShotOnCamera();
            Changed(true);
        }

        private void ChooseLook(SpellDef d)
        {
            if (d == null || Link.look == d.defName) return;
            Link.look = d.defName;
            SoundDefOf.Tick_Tiny.PlayOneShotOnCamera();
            Changed(false);
        }

        private void ChooseTier(int t)
        {
            if (t == recipe.tier) return;
            recipe.tier = t;
            SoundDefOf.Tick_Tiny.PlayOneShotOnCamera();
            Changed(false);
        }

        private void SetDial(int id)
        {
            SpellLink l = Link;
            if (id >= IdStyle && id < IdStyle + 10) l.style = id - IdStyle;
            else if (id >= IdRider && id < IdRider + 10) l.rider = id - IdRider;
            else if (id >= IdFocus && id < IdFocus + 10) l.focus = id - IdFocus - 2;
            else if (id >= IdN && id < IdN + 10) l.n = id - IdN;
            else if (id >= IdSpeed && id < IdSpeed + 10) recipe.speed = id - IdSpeed - 2;
            SoundDefOf.Tick_Tiny.PlayOneShotOnCamera();
            Changed(false);
        }

        private void AddLink()
        {
            if (!Spellforge.AddLink(recipe, pawn)) return;
            sel = recipe.Count - 1;
            SoundDefOf.Click.PlayOneShotOnCamera();
            Changed(true, chainEnter: true);
        }

        private void RemoveLink(int i)
        {
            if (!Spellforge.RemoveLink(recipe, i)) return;
            sel = Mathf.Min(sel, recipe.Count - 1);
            SoundDefOf.Click.PlayOneShotOnCamera();
            Changed(true);
        }

        private void OpenFromBook(int k)
        {
            if (k < 0 || k >= book.Count) return;
            recipe = book[k].Copy();
            recipe.id = -1;                             // the window's own copy: never the Def of the one in the book
            lookedAt = book[k];
            sel = Mathf.Min(sel, recipe.Count - 1);
            SoundDefOf.Tick_High.PlayOneShotOnCamera();
            Changed(true, chainEnter: true);
        }

        private void Inscribe()
        {
            bool same = lookedAt != null && recipe.SameAs(lookedAt);
            GameComponent_Spellforge forge = GameComponent_Spellforge.Get;
            SpellDef def = same || forge == null || GameComponent_Spellforge.CannotInscribe(recipe, pawn) != null ? null : forge.Inscribe(recipe, pawn);
            if (def == null)
            {
                SoundDefOf.ClickReject.PlayOneShotOnCamera();
                return;
            }
            book = forge.BookOf(pawn);
            lookedAt = book.Count > 0 ? book[book.Count - 1] : null;
            bookEntering = book.Count - 1;
            bookFirst = int.MaxValue;                   // the new one in sight
            bookAt = purseAt = toastAt = inscribedAt = flashAt = now;
            toastB = Spellforge.NameOf(recipe).ToUpperInvariant();
            version++;
            rehearsal.Restart();
            rehearsal.Paused = false;
            SoundDefOf.Quest_Accepted.PlayOneShotOnCamera();
        }

        // -- Once a frame ------------------------------------------------------------------------------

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
            if (dirty) Restage();
            rehearsal.Update(dt);
            // what it has not read yet (font sizes, textures) and the medallions' pictures, a few milliseconds a frame
            UiLoad.Work(6.0);
            GrimoireArt.Work(3.0);
            Ease(dt);
            if (t - msSince >= 1f && msN > 0)
            {
                DrawMs = msSum / msN;
                msSum = 0f;
                msN = 0;
                msSince = t;
                if (Prefs.DevMode) devLine = $"draw {DrawMs:0.00} ms (worst {WorstDrawMs:0.00}) · to read {UiLoad.Waiting}, pictures to make {GrimoireArt.Waiting}";
            }
        }

        // The spell the recipe makes, shown in the rehearsal: made again only when the recipe changed.
        private void Restage()
        {
            dirty = false;
            SpellDef spell = null;
            try { spell = SpellComposer.Compose(recipe); }
            catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} the Spellforge could not make its rehearsal: {e}", 0x4d4f5346); }
            if (spell != null) rehearsal.Show(spell, pawn, restart: true);
        }

        private void Ease(float dt)
        {
            for (int i = 0; i < IdMax; i++)
            {
                float to = GrowTo(i), v = grow[i];
                if (v == to) continue;
                v = Toward(v, to, 20f, dt);
                grow[i] = Mathf.Abs(v - to) < 0.0005f ? to : v;
            }
            int form = (int)Link.form;
            for (int f = 0; f < FormCount; f++) navK[f] = Toward(navK[f], f == form ? 1f : 0f, 13f, dt);
            for (int i = 0; i < xK.Length; i++) xK[i] = Toward(xK[i], hoverId == IdLink + i || hoverId == IdX + i ? 1f : 0f, 12f, dt);
            diceTurn = Toward(diceTurn, hoverId == IdDice ? 90f : 0f, 10f, dt);
        }

        // The page's transitions: what grows under the mouse, and the affinity of the link being shaped.
        private float GrowTo(int id)
        {
            if (id >= IdAff && id < IdAff + own.Count) return own[id - IdAff] == Link.affinity ? 1.12f : id == hoverId ? 1.08f : 1f;
            if (id != hoverId) return 1f;
            if (id >= IdBook) return 1.1f;
            if (id >= IdLook) return 1.08f;
            if ((id >= IdLink && id < IdLink + Spellforge.MaxLinks) || id == IdAdd) return 1.06f;
            if (id == IdReplay || id == IdPause) return 1.08f;
            return 1f;
        }

        // -- The window --------------------------------------------------------------------------------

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
                    // The game's own buttons take their clicks first.
                    if (Prefs.DevMode) DevButtons();
                    if (ev.type != EventType.Layout && ev.type != EventType.Used) Handle(ev);
                }
            }
            catch (Exception e)
            {
                // Said once, and it shuts: an error in a draw would otherwise be logged every frame.
                Log.Error($"{ManaOdysseyMod.LogPrefix} the Spellforge could not be drawn and was closed: {e}");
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
            float x = NavX * s, y = (SH - 30f) * s - 24f;
            if (Widgets.ButtonText(new Rect(x, y, 84f, 24f), "+10 points")) { core.DevAddPoints(10); purseAt = now; }
            if (Widgets.ButtonText(new Rect(x + 88f, y, 84f, 24f), "Opening")) openedAt = chainAt = now;
            if (Event.current.type == EventType.Repaint) Widgets.Label(new Rect(x + 182f, y + 4f, 520f, 24f), devLine);
            Text.Font = GameFont.Small;
        }

        // -- Drawing: the tools (the Grimoire's) -----------------------------------------------------------
        // Every tool skips a texture that is null: one not read yet is (UiLoad), for the frames it takes.

        private Vector2 G(float x, float y) => new Vector2(x * s, y * s);

        private void Img(Texture2D t, float x, float y, float w, float h, Color c)
        {
            c.a *= A;
            if (c.a <= 0.003f || t == null) return;
            GUI.color = c;
            GUI.DrawTexture(new Rect(x * s, y * s, w * s, h * s), t);
        }

        private void Img(Lod t, float x, float y, float w, float h, Color c) => Img(t?.At(w * s * ui), x, y, w, h, c);

        private void ImgUV(Texture2D t, float x, float y, float w, float h, Rect uv, Color c)
        {
            c.a *= A;
            if (c.a <= 0.003f || t == null) return;
            GUI.color = c;
            GUI.DrawTextureWithTexCoords(new Rect(x * s, y * s, w * s, h * s), t, uv);
        }

        private float Snap(float gui) => Mathf.Round(gui * ui) / ui;

        /// <summary>A plain rectangle of colour, on whole pixels and at least one wide (the page's lines and edges).</summary>
        private void Band(float x, float y, float w, float h, Color c)
        {
            c.a *= A;
            if (c.a <= 0.003f) return;
            float x0 = Snap(x * s), y0 = Snap(y * s);
            float x1 = Mathf.Max(Snap((x + w) * s), x0 + 1f / ui), y1 = Mathf.Max(Snap((y + h) * s), y0 + 1f / ui);
            GUI.color = c;
            GUI.DrawTexture(new Rect(x0, y0, x1 - x0, y1 - y0), BaseContent.WhiteTex);
        }

        /// <summary>A band in three slices, its ends a quarter of the file each (as the tree's). madeW is the file's width on the stage.</summary>
        private void Pill(Lod t, float x, float y, float w, float h, float madeW, Color c)
        {
            c.a *= A;
            Texture2D tx = t?.At(madeW * s * ui);
            if (c.a <= 0.003f || tx == null) return;
            GUI.color = c;
            float cap = Mathf.Max(1f / ui, Snap(madeW / 4f * s));
            float x0 = Snap(x * s), x1 = Snap((x + w) * s), y0 = Snap(y * s), hh = Snap(h * s);
            if (x1 - x0 < cap * 2f) cap = (x1 - x0) / 2f;
            GUI.DrawTextureWithTexCoords(new Rect(x0, y0, cap, hh), tx, new Rect(0f, 0f, 0.25f, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(x0 + cap, y0, x1 - x0 - cap * 2f, hh), tx, new Rect(0.25f, 0f, 0.5f, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(x1 - cap, y0, cap, hh), tx, new Rect(0.75f, 0f, 0.25f, 1f));
        }

        /// <summary>A texture round a point, in GUI units, its middle and size on whole pixels (the tree's Spot). Turned, it is not snapped.</summary>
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

        /// <summary>As above, the bake picked for `pick` (GUI units) and not for the size it is drawn at now (it pops or grows through others).</summary>
        private void Spot(Lod t, Vector2 g, float size, float pick, Color c, float turn = 0f) => Spot(t?.At(pick * ui), g, size, size, c, turn);

        /// <summary>A stretch of a line between two points, in GUI units. `thick` is the quad's height (twice what shows of the tree's Line).</summary>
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
        private void Big(string str, float x, float y, float w, float h, float px, Color c, TextAnchor anchor = TextAnchor.MiddleCenter, float tracking = UiText.DisplayTracking)
        {
            c.a *= A;
            if (c.a <= 0.003f || str == null) return;
            GUI.color = Color.white;
            UiText.DisplayUpper(new Rect(x * s, y * s, w * s, h * s), str, px * s, c, anchor, tracking);
        }

        private float WU(string upper, float px) => UiText.WidthUpper(upper, px * s) / s;

        private float TW(string str, float px) => UiText.Width(str, px * s) / s;

        private float DW(string upper, float px) => UiText.DisplayWidthUpper(upper, px * s) / s;

        /// <summary>
        /// Something that can be clicked, where it is drawn this frame (stage pixels). Inside the panel's list it is
        /// given in the list's own frame, and only what shows of it counts.
        /// </summary>
        private void Reg(float x, float y, float w, float h, int id)
        {
            var r = new Rect(x, y, w, h);
            if (grouped)
            {
                r.x += groupX;
                r.y += groupY;
                float x0 = Mathf.Max(r.xMin, groupClip.xMin), y0 = Mathf.Max(r.yMin, groupClip.yMin);
                float x1 = Mathf.Min(r.xMax, groupClip.xMax), y1 = Mathf.Min(r.yMax, groupClip.yMax);
                if (x1 <= x0 || y1 <= y0) return;
                r = Rect.MinMaxRect(x0, y0, x1, y1);
            }
            hits.Add(new Hit { r = r, id = id });
        }

        /// <summary>What is under a point of the stage: the last frame's drawing says (what was drawn last is on top).</summary>
        private int ControlAt(Vector2 at)
        {
            for (int i = drawn.Count - 1; i >= 0; i--)
                if (drawn[i].r.Contains(at)) return drawn[i].id;
            return IdNone;
        }

        private float Age => now - openedAt;

        /// <summary>The opening's fadeUp: what comes in at `d` seconds fades up from 8 below.</summary>
        private float In(float d, out float lift)
        {
            float e = Smooth(Mathf.Clamp01((Age - d) / 0.5f));
            lift = 8f * (1f - e);
            return e;
        }

        /// <summary>A spell's picture: its baked icon, or its tier's cast circle where it has none.</summary>
        private void Icon(SpellDef spell, Vector2 g, float size, float pick, Color c)
        {
            if (spell == null) return;
            if (SpellIcons.IsTile(spell))
            {
                // a painted tile is a filled square: drawn as the square inside the round it sits in
                float tw = size * 0.72f;
                Spot(SpellIcons.Coloured(spell, pick * 0.72f * ui), g, tw, tw, c);
                return;
            }
            Lod icon = SpellIcons.Baked(spell);
            if (icon != null) Spot(icon, g, size, pick, c);
            else Spot(Dev.DevMagicIcons.For(spell), g, size * 0.92f, size * 0.92f, c);
        }

        /// <summary>An affinity's small cast circle and its glow (its medallion's picture), as the chain's corner badge.</summary>
        private void Emblem(string key, Vector2 g, float size, float pick, Color c, float turn = 0f)
        {
            GrimoireArt art = GrimoireArt.For(key);
            Texture2D pic = art.At(pick * ui);
            if (pic == null) return;
            if (art.Glow != null) Spot(art.Glow, g, size * art.GlowK, size * art.GlowK, Fade(c, 0.85f), turn);
            Spot(pic, g, size, size, c, turn);
        }

        // -- What it says: made when it changes -------------------------------------------------------------

        private abstract class Block
        {
            public float h;
        }

        /// <summary>The looks of the link: its affinity's own spells of its form, in rows of six.</summary>
        private sealed class LookBlock : Block
        {
            public string name;
            public List<SpellDef> looks;
            public string[] tips;
            public int on = -1;
        }

        /// <summary>Chips to choose one of (style, rider), laid out as the page wraps them.</summary>
        private sealed class ChoiceBlock : Block
        {
            public string label;
            public string[] items;
            public float[] w;
            public Vector2[] at;
            public int on, id;
            public List<string> note;
            public float noteY;
        }

        /// <summary>A dial: its power moved from one end to the other, never added to.</summary>
        private sealed class DialBlock : Block
        {
            public string label, value, lo, hi, tip;
            public bool caps;
            public float loW, hiW;
            public int count, on, mid = -1, id, area;
        }

        /// <summary>A line of the description, in pieces: a reaction's name in its own colour.</summary>
        private sealed class Rich
        {
            public readonly List<string> text = new List<string>();
            public readonly List<float> x = new List<float>(), w = new List<float>();
            public readonly List<Color> c = new List<Color>();
        }

        private sealed class RowText
        {
            public string key, value;
            public float valueW;
            public List<string> lines;
            public Reactions.Kind kind;
            public int link;
        }

        private sealed class Built
        {
            public int version, points;
            public float s, ui;
            public int known;
            public bool same, can, canAdd;
            public string pointsStr, navHead, chainNote, plevel, chipA, chipB, chipC, act, cost;
            public float pointsW, pointsLabelW, bookLabelW, chainLabelW, rehearsalW, chipAW, chipBW, chipCW, actW, costW;
            public readonly string[] tiers = new string[TierCount];
            public readonly float[] tierW = new float[TierCount];
            public readonly string[] navLabel = new string[FormCount], navCount = new string[FormCount], navTip = new string[FormCount];
            public readonly bool[] navOk = new bool[FormCount];
            public readonly string[] linkName = new string[Spellforge.MaxLinks], linkTip = new string[Spellforge.MaxLinks];
            public readonly string[][] linkTr = new string[Spellforge.MaxLinks][];
            public readonly Reactions.Kind[] joint = new Reactions.Kind[Spellforge.MaxLinks];
            public readonly string[] jointName = new string[Spellforge.MaxLinks], jointTip = new string[Spellforge.MaxLinks];
            public string[] addTr;
            public string[] bookTip;
            public readonly string[] words = new string[3];
            public readonly float[] wordX = new float[3], wordW = new float[3];
            public float fs, nameW;
            public List<string> needs;
            public float needsH;
            public readonly List<Block> shape = new List<Block>();
            public float shapeH;
            public readonly List<Rich> desc = new List<Rich>();
            public readonly List<RowText> rows = new List<RowText>();
            public float infoH;
        }

        private Built b;
        private string tagNote;
        private float tagNoteW, tagDist = -1f;
        private Form tagForm;
        private readonly Dictionary<(Reactions.Kind, string, string), string[]> bannerWords = new Dictionary<(Reactions.Kind, string, string), string[]>();

        private static string Pos(int i) => ("MO_ForgeUI_Pos_" + Mathf.Min(i, 2)).Translate();

        private static string FormOf(SpellLink l) =>
            "MO_ForgeUI_FormOf".Translate(Spellforge.Label(l.form).Named("FORM"), Spellforge.AffinityWord(l.affinity).Named("AFFINITY"));

        /// <summary>Every word the window shows, in UPPERCASE where it is shown so, and their places: once, and again when what they say changes.</summary>
        private void Build()
        {
            int points = core.SpellPoints;
            if (b != null && b.version == version && b.points == points && b.s == s && b.ui == ui) return;
            var n = new Built { version = version, points = points, s = s, ui = ui };
            SpellRecipe R = recipe;
            SpellLink l = R.links[sel];
            int count = R.Count;
            tagNote = null;                             // its width is measured again

            n.known = Spellforge.Known(pawn);
            n.same = lookedAt != null && R.SameAs(lookedAt);
            string why = n.same ? null : GameComponent_Spellforge.CannotInscribe(R, pawn);
            n.can = !n.same && why == null;
            n.pointsStr = points.ToString();
            n.pointsW = TW(n.pointsStr, 26f);
            n.pointsLabelW = WU(pointsLabel, 14f);
            n.bookLabelW = WU(bookLabel, 14f);
            n.chainLabelW = WU(chainLabel, 15f);
            n.rehearsalW = WU(rehearsalWord, 15f);
            for (int t = 0; t < TierCount; t++)
            {
                n.tiers[t] = Dev.CompDevMagic.TierLabel((SpellTier)t).ToUpperInvariant();
                n.tierW[t] = WU(n.tiers[t], 14f);
            }

            // The navigator: the forms of the link being shaped.
            n.navHead = (sel == 0 ? "MO_ForgeUI_NavHeadFirst".Translate((sel + 1).Named("I"))
                : "MO_ForgeUI_NavHead".Translate((sel + 1).Named("I"), Pos(sel).Named("POS"))).ToString().ToUpperInvariant();
            for (int f = 0; f < FormCount; f++)
            {
                var form = (Form)f;
                int looks = Spellforge.LooksOf(l.affinity, form).Count;
                if (looks == 0) continue;   // the affinity has no spell of this shape to borrow a look from: not listed (label stays null)
                bool ok = Spellforge.FormAllowed(form, sel, count);
                string note = sel > 0 ? Spellforge.Then(form) : Spellforge.Note(form);
                n.navOk[f] = ok && looks > 0;
                n.navLabel[f] = Spellforge.Label(form).ToUpperInvariant();
                n.navCount[f] = (!ok ? (form == Form.Aura ? "MO_ForgeUI_OnlyLast" : "MO_ForgeUI_OnlyFirst").Translate().ToString()
                    : looks > 1 ? "MO_ForgeUI_NavLooks".Translate(note.Named("NOTE"), looks.Named("N")).ToString()
                    : "MO_ForgeUI_NavLook".Translate(note.Named("NOTE")).ToString()).ToUpperInvariant();
                n.navTip[f] = !ok ? (form == Form.Aura ? "MO_ForgeUI_OnlyLastTip" : "MO_ForgeUI_OnlyFirstTip").Translate().ToString().ToUpperInvariant() : null;
            }

            // The chain.
            for (int i = 0; i < count; i++)
            {
                SpellLink li = R.links[i];
                n.linkName[i] = Spellforge.Label(li.form).ToUpperInvariant();
                string line = "MO_ForgeUI_LinkLine".Translate((i + 1).Named("I"), Pos(i).Named("POS"), Spellforge.AffinityWord(li.affinity).Named("AFFINITY")).ToString().ToUpperInvariant();
                n.linkTr[i] = UiText.Wrap(line, 11.5f * s, LinkW * s).ToArray();
                SpellDef lk = li.Look;
                n.linkTip[i] = lk != null ? "MO_ForgeUI_LinkTip".Translate(FormOf(li).CapitalizeFirst().Named("FORM"), (lk.label ?? lk.defName).Named("LOOK")).ToString().ToUpperInvariant() : null;
                Reactions.Kind x = Spellforge.ReactionAt(R, i);
                n.joint[i] = x;
                if (x != Reactions.Kind.None)
                {
                    n.jointName[i] = Spellforge.ReactionName(x).ToUpperInvariant();
                    n.jointTip[i] = "MO_ForgeUI_ReactionTip".Translate(Spellforge.ReactionName(x).Named("REACTION"), Spellforge.ReactionText(x).Named("TEXT")).ToString().ToUpperInvariant();
                }
            }
            n.canAdd = Spellforge.CanAddLink(R);
            if (n.canAdd)
                n.addTr = UiText.Wrap("MO_ForgeUI_AddLine".Translate((count + 1).Named("I"), Pos(count).Named("POS")).ToString().ToUpperInvariant(), 11.5f * s, LinkW * s).ToArray();
            n.chainNote = (count > 1 ? "MO_ForgeUI_ChainNote" : "MO_ForgeUI_ChainNoteOne").Translate().ToString().ToUpperInvariant();

            // The spellbook's words: what each is, said under the mouse.
            n.bookTip = new string[book.Count];
            string then = " " + "MO_ForgeUI_ThenWord".Translate().ToString() + " ";
            for (int k = 0; k < book.Count; k++)
            {
                SpellRecipe r = book[k];
                var parts = new List<string>();
                foreach (SpellLink bl in r.links) parts.Add(FormOf(bl));
                n.bookTip[k] = "MO_ForgeUI_BookTip".Translate(Spellforge.NameOf(r).Named("NAME"), Dev.CompDevMagic.TierLabel((SpellTier)Mathf.Clamp(r.tier, 0, 6)).ToLowerInvariant().Named("TIER"),
                    string.Join(then, parts).Named("LINKS")).ToString().ToUpperInvariant();
            }

            // The panel: its chips, its name, its line, its button.
            n.chipA = n.tiers[Mathf.Clamp(R.tier, 0, 6)];
            n.chipB = "MO_ForgeUI_LinkOf".Translate((sel + 1).Named("I"), count.Named("N")).ToString().ToUpperInvariant();
            n.chipC = "MO_ForgeUI_FormAffinity".Translate(Spellforge.Label(l.form).Named("FORM"), Spellforge.AffinityWord(l.affinity).Named("AFFINITY")).ToString().ToUpperInvariant();
            n.chipAW = WU(n.chipA, 13.5f) + 38f;
            n.chipBW = WU(n.chipB, 13.5f) + 38f;
            n.chipCW = WU(n.chipC, 13.5f) + 38f;

            string[] words = Spellforge.WordsOf(R);
            string name = string.Join(" ", words);
            n.fs = Mathf.Clamp(380f / (0.45f * Mathf.Max(1, name.Length)), 26f, 42f);
            for (int k = 0; k < 3; k++) n.words[k] = words[k].ToUpperInvariant();
            MeasureName(n);
            // longer than the panel (the page would wrap it): smaller, on one line
            if (n.nameW + 36f > 380f)
            {
                n.fs *= 380f / (n.nameW + 36f);
                MeasureName(n);
            }

            if (n.same) n.plevel = "MO_ForgeUI_InBook".Translate().ToString().ToUpperInvariant();
            else
            {
                string links = count > 1 ? "MO_ForgeUI_Links".Translate(count.Named("N")).ToString() : "MO_ForgeUI_OneLink".Translate().ToString();
                var rx = new List<string>();
                for (int i = 1; i < count; i++)
                    if (n.joint[i] != Reactions.Kind.None) rx.Add(Spellforge.ReactionName(n.joint[i]));
                n.plevel = (rx.Count > 0 ? links + " · " + string.Join(", ", rx) : links).ToUpperInvariant();
            }
            if (why != null)
            {
                n.needs = UiText.Wrap(why, 16f * s, 328f * s);
                n.needsH = Mathf.Max(48f, n.needs.Count * 21f + 22f);
            }
            n.act = (n.same ? "MO_ForgeUI_Inscribed" : "MO_ForgeUI_Inscribe").Translate().ToString().ToUpperInvariant();
            n.actW = WU(n.act, 25f);
            n.cost = Spellforge.Cost(R).ToString();
            n.costW = TW(n.cost, 21f);

            BuildShape(n, l);
            BuildInfo(n, R);
            b = n;
        }

        private void MeasureName(Built n)
        {
            string prefix = "";
            for (int k = 0; k < 3; k++)
            {
                n.wordX[k] = k == 0 ? 0f : DW(prefix, n.fs);
                n.wordW[k] = DW(n.words[k], n.fs);
                prefix += n.words[k] + " ";
            }
            n.nameW = n.wordX[2] + n.wordW[2];
        }

        // The page's SHAPE THE LINK: its look, its style, its focus, its own dial, its rider, the cast's speed.
        private void BuildShape(Built n, SpellLink l)
        {
            var lb = new LookBlock { looks = Spellforge.LooksOf(l.affinity, l.form) };
            SpellDef current = l.Look;
            lb.name = (current?.label ?? "-").ToUpperInvariant();
            lb.tips = new string[lb.looks.Count];
            for (int k = 0; k < lb.looks.Count; k++)
            {
                SpellDef d = lb.looks[k];
                if (d == current) lb.on = k;
                lb.tips[k] = "MO_ForgeUI_LookTip".Translate((d.label ?? d.defName).Named("NAME"), Dev.CompDevMagic.TierLabel(d.tier).Named("TIER")).ToString().ToUpperInvariant();
            }
            int rows = Mathf.Max(1, (lb.looks.Count + LooksARow - 1) / LooksARow);
            lb.h = 20f + 4f + 5f + rows * 54f + (rows - 1) * 9f + 3f;
            n.shape.Add(lb);

            int styles = Spellforge.StyleCount(l, sel);
            if (styles > 0)
            {
                var items = new string[styles];
                for (int k = 0; k < styles; k++) items[k] = Spellforge.StyleLabel(l, k);
                n.shape.Add(Choices((l.form == Form.Aura ? "MO_ForgeUI_Gives" : "MO_ForgeUI_Style").Translate(), items, l.style, IdStyle, null));
            }
            if (l.form != Form.Aura)
                n.shape.Add(Dial("MO_ForgeUI_Focus".Translate(), ("MO_ForgeUI_Focus_" + (l.focus + 2)).Translate(), true, "MO_ForgeUI_FocusLo".Translate(),
                    "MO_ForgeUI_FocusHi".Translate(), 5, l.focus + 2, 2, IdFocus, IdDialFocus, "MO_ForgeUI_FocusTip".Translate()));
            Spellforge.Dial D = Spellforge.DialOf(l, sel);
            string tip = l.form == Form.Bolt || l.form == Form.Burst || l.form == Form.Rain || l.form == Form.Strike ? "MO_ForgeUI_MoreTip".Translate().ToString()
                : l.form == Form.Aura ? "MO_ForgeUI_ShorterTip".Translate().ToString() : null;
            n.shape.Add(Dial(D.label, Spellforge.WithUnit(Spellforge.CountOf(l, sel), D.unit), false, D.lo, D.hi, D.values.Length,
                Mathf.Clamp(l.n, 0, D.values.Length - 1), -1, IdN, IdDialN, tip));
            if (l.form != Form.Aura)
            {
                var riders = new string[3];
                for (int k = 0; k < 3; k++) riders[k] = Spellforge.RiderLabel(l.affinity, k);
                string note = l.rider > 0 ? "MO_ForgeUI_RiderNote".Translate(Spellforge.RiderLabel(l.affinity, l.rider).CapitalizeFirst().Named("NAME"),
                    Spellforge.RiderText(l.affinity, l.rider).Named("TEXT")).ToString() : null;
                n.shape.Add(Choices("MO_ForgeUI_Rider".Translate(), riders, l.rider, IdRider, note));
            }
            if (sel == 0)
                n.shape.Add(Dial("MO_ForgeUI_Cast".Translate(), ("MO_ForgeUI_Speed_" + (recipe.speed + 2)).Translate(), true, "MO_ForgeUI_SpeedLo".Translate(),
                    "MO_ForgeUI_SpeedHi".Translate(), 5, recipe.speed + 2, 2, IdSpeed, IdDialSpeed, "MO_ForgeUI_SpeedTip".Translate()));

            // the list's padding (2) and the first dial's margin (2), the dials' 11 between, the last one's and the padding's 16 under
            float h = 4f;
            foreach (Block bl in n.shape) h += bl.h + 11f;
            n.shapeH = h + 16f;
        }

        private ChoiceBlock Choices(string label, string[] items, int on, int id, string note)
        {
            var c = new ChoiceBlock { label = label.ToUpperInvariant(), items = new string[items.Length], w = new float[items.Length], at = new Vector2[items.Length], on = on, id = id };
            float x = 0f, y = 22f;
            for (int k = 0; k < items.Length; k++)
            {
                c.items[k] = items[k].ToUpperInvariant();
                float w = WU(c.items[k], 14f) + 46f;
                if (x > 0f && x + w > 372f) { x = 0f; y += 38f; }
                c.at[k] = new Vector2(x, y);
                c.w[k] = w;
                x += w + 8f;
            }
            float bottom = y + 30f;
            if (note != null)
            {
                c.note = UiText.Wrap(note, 13f * s, 372f * s);
                c.noteY = bottom + 3f;
                bottom += 3f + c.note.Count * 17f;
            }
            c.h = bottom;
            return c;
        }

        private DialBlock Dial(string label, string value, bool caps, string lo, string hi, int count, int on, int mid, int id, int area, string tip)
        {
            var d = new DialBlock
            {
                label = label.ToUpperInvariant(), value = caps ? value.ToUpperInvariant() : value, caps = caps, lo = lo.ToUpperInvariant(), hi = hi.ToUpperInvariant(),
                count = count, on = on, mid = mid, id = id, area = area, tip = tip?.ToUpperInvariant(), h = 20f + 4f + 28f,
            };
            d.loW = Mathf.Max(54f, WU(d.lo, 12f));
            d.hiW = Mathf.Max(54f, WU(d.hi, 12f));
            return d;
        }

        // The page's WHAT IT DOES: the spell in a sentence, a reaction's name in its colour, then its numbers.
        private void BuildInfo(Built n, SpellRecipe R)
        {
            var names = new List<string>();
            var colors = new List<Color>();
            for (int i = 1; i < R.Count; i++)
            {
                Reactions.Kind x = Spellforge.ReactionAt(R, i);
                if (x == Reactions.Kind.None) continue;
                names.Add(Spellforge.ReactionName(x).ToUpperInvariant());
                colors.Add(Reactions.ColorOf(x));
            }
            foreach (string line in UiText.Wrap(Spellforge.Describe(R), 16f * s, 368f * s))
            {
                var rich = new Rich();
                int from = 0;
                float x = 0f;
                while (from < line.Length)
                {
                    int at = -1, which = -1;
                    for (int k = 0; k < names.Count; k++)
                    {
                        int i = line.IndexOf(names[k], from, StringComparison.Ordinal);
                        if (i >= 0 && (at < 0 || i < at)) { at = i; which = k; }
                    }
                    int end = at < 0 ? line.Length : at;
                    if (end > from) x = Piece(rich, line.Substring(from, end - from), x, Cream);
                    if (at < 0) break;
                    x = Piece(rich, names[which], x, colors[which]);
                    from = at + names[which].Length;
                }
                n.desc.Add(rich);
            }
            foreach (Spellforge.Row r in Spellforge.Rows(R))
            {
                var t = new RowText { key = r.key.ToUpperInvariant(), kind = r.reaction, link = r.link };
                if (r.reaction != Reactions.Kind.None) t.lines = UiText.Wrap(r.value, 13.5f * s, 220f * s);
                else
                {
                    t.value = r.value;
                    t.valueW = TW(r.value, r.link >= 0 ? 14.5f : 17f);
                }
                n.rows.Add(t);
            }
            n.infoH = 2f + n.desc.Count * 23f + 6f + n.rows.Count * 47f + 16f;
        }

        private float Piece(Rich rich, string text, float x, Color c)
        {
            float w = TW(text, 16f);
            rich.text.Add(text);
            rich.x.Add(x);
            rich.w.Add(w);
            rich.c.Add(c);
            return x + w;
        }

        /// <summary>The rehearsal's tag: where the dummy stands, said again only when it moves.</summary>
        private string TagNote()
        {
            float d = rehearsal.Distance;
            Form f = recipe.links[0].form;
            if (tagNote != null && d == tagDist && f == tagForm) return tagNote;
            tagDist = d;
            tagForm = f;
            string cells = d.ToString("0.#");
            tagNote = (f == Form.Aura ? "MO_ForgeUI_OnMage".Translate().ToString()
                : f == Form.Dash ? "MO_ForgeUI_DashCells".Translate(cells.Named("N")).ToString()
                : d < 2f ? "MO_ForgeUI_OnDummyNear".Translate().ToString()
                : "MO_ForgeUI_OnDummy".Translate(cells.Named("N")).ToString()).ToUpperInvariant();
            tagNoteW = WU(tagNote, 13f);
            return tagNote;
        }

        /// <summary>A reaction banner's two lines: its name, and "fire + ice · ×1.5, steam" (made once a pair).</summary>
        private string[] BannerWords(SpellRehearsal.Banner bn)
        {
            var key = (bn.kind, bn.a, bn.b);
            if (bannerWords.TryGetValue(key, out string[] w)) return w;
            w = new[]
            {
                Spellforge.ReactionName(bn.kind).ToUpperInvariant(),
                (Spellforge.AffinityWord(bn.a) + " + " + Spellforge.AffinityWord(bn.b) + " · " + Spellforge.ReactionShort(bn.kind)).ToUpperInvariant(),
            };
            bannerWords[key] = w;
            return w;
        }

        // -- Drawing -------------------------------------------------------------------------------------

        private void Draw()
        {
            Build();
            A = 1f;
            hint = null;
            hits.Clear();
            hoverId = ControlAt(mouse);
            float age = Age;

            DrawSky(age);
            DrawHead(age);
            DrawBook();
            DrawTop(age);
            DrawNav();
            DrawRail();
            DrawScry(age);
            DrawChain(age);
            DrawPanel(age);
            DrawToast();
            DrawHint();
            A = 1f;
            // this frame's drawing is where the next clicks are found
            List<Hit> t = drawn;
            drawn = hits;
            hits = t;
        }

        // The sky in the first link's colours, its clouds, its motes going up; the left column's dark and the top's.
        private void DrawSky(float age)
        {
            Img(look.Sky(tex), 0f, 0f, SW, SH, Color.white);
            float t = 4000f + age * 1000f;
            foreach (float[] c in look.clouds)
            {
                float r = c[2];
                float x = c[0] * SW + Mathf.Sin(t * c[7] * 1.3f + r) * 90f, y = c[1] * SH + Mathf.Cos(t * c[7] + r) * 60f;
                Img(tex.Cloud, x - r, y - r, r * 2f, r * 2f, new Color(c[3] / 255f, c[4] / 255f, c[5] / 255f, c[6]));
            }
            if (look.embers)
            {
                // An affinity's own light going up, as embers from a fire: swaying, flickering, fainter as it rises.
                Lod soft = gtex.Halo;
                Color mc = Color.Lerp(look.pool, look.flash, 0.5f);
                for (int i = 0; i < 56; i++)
                {
                    float mv = 0.035f + Hash(i, 14) * 0.09f, mp = Hash(i, 15) * 6.28f, md = 0.35f + Hash(i, 16) * 0.65f, mf = 0.6f + Hash(i, 17) * 1.4f;
                    float y = Mathf.Repeat(Hash(i, 12) - t * 0.001f * mv, 1f);
                    float sway = Mathf.Sin(t * 0.0011f * mf + mp) * 0.012f;
                    float X = Mathf.Repeat((Hash(i, 11) + sway) * SW, SW), Y = y * SH;
                    float flick = 0.62f + 0.38f * Mathf.Sin(t * 0.009f * mf + mp) * Mathf.Sin(t * 0.0041f * mf + mp * 1.7f);
                    float a = Mathf.Max(0f, flick * Mathf.Min(1f, 0.08f + Y / SH * 1.4f) * md);
                    float r = (10f + Hash(i, 13) * 22f) * 1.5f;
                    Img(soft, X - r / 2f, Y - r / 2f, r, r, Fade(mc, a * 0.85f));
                }
            }
            else
            {
                // Raw mana's gems going up.
                for (int i = 0; i < 34; i++)
                {
                    float ms = 2f + Hash(i, 13) * 5f, mv = 0.012f + Hash(i, 14) * 0.03f, mp = Hash(i, 15) * 6.28f, md = 0.3f + Hash(i, 16) * 0.7f;
                    float y = Mathf.Repeat(Hash(i, 12) - t * 0.001f * mv, 1f), x = Hash(i, 11) + Mathf.Sin(t * 0.0004f + mp) * 0.012f;
                    float X = Mathf.Repeat(x * SW, SW), Y = y * SH;
                    float a = (0.25f + 0.5f * (0.5f + 0.5f * Mathf.Sin(t * 0.0012f + mp))) * md;
                    float w = ms * 1.6f * 16f / 14f, h = ms * 3.4f * 34f / 32f;
                    Img(tex.Mote, X - w / 2f, Y - h / 2f, w, h, C(170, 236, 255, a));
                }
            }

            // #shadeL and #shadeT, in the first link's night
            Color night = look.raw ? NightRaw : look.night;
            Img(ShadeStrip, 0f, 0f, 640f, SH, night);
            Img(tex.Fade, 0f, 0f, SW, 200f, Fade(night, look.raw ? 0.85f : 0.92f));
            Texture2D corner = ManaTabTex.Corner;
            Color cc = new Color(1f, 1f, 1f, 0.9f);
            ImgUV(corner, 18f, 18f, 64f, 64f, new Rect(0f, 0f, 1f, 1f), cc);
            ImgUV(corner, SW - 82f, 18f, 64f, 64f, new Rect(1f, 0f, -1f, 1f), cc);
            ImgUV(corner, 18f, SH - 82f, 64f, 64f, new Rect(0f, 1f, 1f, -1f), cc);
            ImgUV(corner, SW - 82f, SH - 82f, 64f, 64f, new Rect(1f, 1f, -1f, -1f), cc);
        }

        /// <summary>The page's #shadeL: .9 at the left, .6 at 480, nothing at 640 (white, coloured with the night).</summary>
        private Texture2D ShadeStrip
        {
            get
            {
                if (shadeStrip != null) return shadeStrip;
                const int n = 128;
                shadeStrip = new Texture2D(n, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MO_ForgeShade" };
                var px = new Color32[n];
                for (int i = 0; i < n; i++)
                {
                    float x = (i + 0.5f) / n * 640f;
                    float a = x < 480f ? Mathf.Lerp(0.9f, 0.6f, x / 480f) : Mathf.Lerp(0.6f, 0f, (x - 480f) / 160f);
                    px[i] = new Color(1f, 1f, 1f, a);
                }
                shadeStrip.SetPixels32(px);
                shadeStrip.Apply(false, true);
                return shadeStrip;
            }
        }

        /// <summary>The rehearsal's vignette: radial-gradient(ellipse 78% 74%, transparent 58%, rgba(4, 6, 16, .62)).</summary>
        private Texture2D Vignette
        {
            get
            {
                if (vignette != null) return vignette;
                const int n = 64;
                vignette = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MO_ForgeVignette" };
                var px = new Color32[n * n];
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        float u = ((i + 0.5f) / n - 0.5f) / 0.78f, v = ((j + 0.5f) / n - 0.5f) / 0.74f;
                        float a = Mathf.Clamp01((Mathf.Sqrt(u * u + v * v) - 0.58f) / 0.42f) * 0.62f;
                        px[j * n + i] = new Color(Shadow.r, Shadow.g, Shadow.b, a);
                    }
                vignette.SetPixels32(px);
                vignette.Apply(false, true);
                return vignette;
            }
        }

        // The head: the crest (raw mana's, or the first link's emblem in a ring of gold), SPELLFORGE, who forges.
        private void DrawHead(float age)
        {
            if (look.raw) Img(tex.Crest, 61f, 41f, 92f, 92f, Color.white);
            else
            {
                Vector2 c = G(107f, 87f);
                Spot(tex.DiscRound, c, 74f * TreeTex.DiscBox * s, look.night);
                Emblem(themed, c, 60f * s, 60f * s, Color.white);
                Spot(tex.Round[2], c, 88f * TreeTex.RoundBox * s, Color.white);
            }
            float tw = (age % 5.5f) / 5.5f;
            if (tw > 0.7f)
            {
                float up = tw < 0.8f ? (tw - 0.7f) / 0.1f : 1f - (tw - 0.8f) / 0.2f;
                float size = 60f * Mathf.Lerp(0.4f, 1f, up) * s;
                Spot(ManaTabTex.Glint, G(108f, 62f), size, size, new Color(1f, 1f, 1f, up), 25f * up + 0.01f);
            }
            Big(title, 170f, 44f, 760f, 58f, 54f, GoldHi, TextAnchor.MiddleLeft);
            Up(sub, 170f, 104f, 900f, 26f, 19f, Cream);
        }

        // The spellbook: what the mage has inscribed. One of them clicked is opened again, looked at.
        private void DrawBook()
        {
            Up(bookLabel, BookX, BookY, b.bookLabelW + 4f, 56f, 14f, Muted);
            float x0 = BookX + b.bookLabelW + 4f + 12f;
            if (book.Count == 0)
            {
                Up(bookEmpty, x0, BookY, 520f, 56f, 14f, Fade(Muted, 0.7f));
                return;
            }
            // as many as there is room for before the rehearsal; the wheel brings the others
            int fit = Mathf.Max(1, Mathf.FloorToInt((ScryX - 20f - x0 + 12f) / 64f));
            bookFirst = Mathf.Clamp(bookFirst, 0, Mathf.Max(0, book.Count - fit));
            Reg(x0, BookY, fit * 64f, 56f, IdBookRow);
            for (int k = bookFirst; k < book.Count && k < bookFirst + fit; k++)
                DrawBookEntry(k, x0 + (k - bookFirst) * 64f + 26f, BookY + 28f);
        }

        private void DrawBookEntry(int k, float cx, float cy)
        {
            SpellRecipe R = book[k];
            SpellLink l0 = R.links[0];
            int id = IdBook + k;
            float pop = k == bookEntering ? Bez(0.2f, 1.5f, 0.4f, 1f, Mathf.Clamp01((now - bookAt) / 0.5f)) : 1f;
            float g0 = grow[id] * Mathf.Max(0f, pop), keep = A;
            A = keep * Mathf.Clamp01(pop);
            bool on = b.same && R == lookedAt;
            Vector2 c = G(cx, cy);
            int t = Mathf.Clamp(R.tier, 0, TierCount - 1);
            Spot(tex.DiscSquare, c, 38f * TreeTex.DiscBox * g0 * s, 38f * TreeTex.DiscBox * s, TreeLook.For(l0.affinity).discLit);
            Icon(l0.Look, c, 32f * g0 * s, 32f * s, Color.white);
            Spot(on ? tex.FrameLit[t] : tex.Frame[t], c, 52f * TreeTex.FrameBox * g0 * s, 52f * TreeTex.FrameBox * s, Color.white);
            if (R.Count > 1)
            {
                Pill(tex.Purse, cx + 10f, cy + 10f, 20f, 20f, 40f, Color.white);
                Up(Digits[Mathf.Min(R.Count, 3)], cx + 10f, cy + 10f, 20f, 20f, 11f, GoldHi, TextAnchor.MiddleCenter);
            }
            A = keep;
            Reg(cx - 26f, cy - 26f, 52f, 52f, id);
            if (hoverId == id && k < b.bookTip.Length) hint = b.bookTip[k];
        }

        // The top right: the mage's affinities (the link's own marked), the spell points, the way out.
        private Rect PurseRect()
        {
            float w = 10f + 36f + 12f + b.pointsW + 16f + b.pointsLabelW + 24f;
            return new Rect(SW - 60f - 62f - 18f - w, 50f, w, 54f);
        }

        private void DrawTop(float age)
        {
            Rect purse = PurseRect();
            float bu = (now - purseAt) / 0.45f, bump = bu >= 0f && bu < 1f ? 1f + 0.12f * Mathf.Sin(Mathf.Clamp01(bu) * Mathf.PI) * (1f - bu) * 1.6f : 1f;
            {
                float cx = purse.center.x, cy = purse.center.y, w = purse.width * bump, h = purse.height * bump, x = cx - w / 2f, y = cy - h / 2f;
                Pill(tex.Purse, x, y, w, h, 108f * bump, Color.white);
                Img(tex.Gem, x + 10f * bump, cy - 18f * bump, 36f * bump, 36f * bump, Color.white);
                Txt(b.pointsStr, x + 58f * bump, y, b.pointsW * bump + 4f, h, 26f * bump, Cream);
                Up(pointsLabel, x + (58f + b.pointsW + 16f) * bump, y + 2f * bump, b.pointsLabelW * bump + 4f, h, 14f * bump, Muted);
            }
            Reg(purse.x, purse.y, purse.width, purse.height, IdPurse);
            if (hoverId == IdPurse) hint = pointsTip;

            string linkAff = Link.affinity;
            int n = own.Count;
            for (int i = 0; i < n; i++)
            {
                float cx = purse.x - 18f - 6f - 28f - (n - 1 - i) * 70f, cy = 77f;
                int id = IdAff + i;
                bool mine = own[i] == linkAff, over = hoverId == id;
                DrawMedal(own[i], G(cx, cy), 56f * grow[id], 56f, mine, age);
                if (mine || over) Up(affLabels[i], cx - 70f, 115f, 140f, 16f, 12.5f, mine ? GoldHi : Muted, TextAnchor.MiddleCenter);
                Reg(cx - 28f, cy - 28f, 56f, 56f, id);
                if (over) hint = affTip;
            }

            var close = new Rect(SW - 60f - 62f, 46f, 62f, 62f);
            bool overClose = hoverId == IdClose;
            float cs = 108f * (overClose ? 1.07f : 1f);
            Img(overClose ? tex.CloseHover : tex.Close, close.center.x - cs / 2f, close.center.y - cs / 2f, cs, cs, Color.white);
            Reg(close.x, close.y, close.width, close.height, IdClose);
        }

        /// <summary>An affinity's medallion, as the Grimoire's .gm: its halo, the pick ring when it is the link's, its disc, its picture (turning when it is the link's), its rarity's ring.</summary>
        private void DrawMedal(string key, Vector2 g, float size, float rest, bool chosen, float age)
        {
            AffinityBook.Entry e = AffinityBook.Get(key) ?? AffinityBook.Mana;
            float k = size * s, kr = rest * s;
            float w = 0.5f - 0.5f * Mathf.Cos(age * Mathf.PI * 2f / 3f);
            Spot(gtex.Halo, g, k * GrimoireTex.HaloBox * (chosen ? Mathf.Lerp(1f, 1.06f, w) : 1f), kr * GrimoireTex.HaloBox,
                Fade(e.color, 0.42f * (chosen ? Mathf.Lerp(1f, 0.5f, w) : 0.55f)));
            if (chosen) Spot(tex.Pick, g, k * 1.36f * PickBox, kr * 1.36f * PickBox, Color.white, age * 40f + 0.01f);
            Spot(gtex.Disc, g, k * GrimoireTex.DiscBox, kr * GrimoireTex.DiscBox, Night(e.color, 0.2f));
            Emblem(key, g, k * 0.76f, kr * 0.76f, Color.white, chosen ? age * 9f + 0.01f : 0f);
            Spot(gtex.RingOf(e.stars), g, k * GrimoireTex.RingBox, kr * GrimoireTex.RingBox, Color.white);
        }

        // The navigator: the forms of the link being shaped. The one it has is large.
        private void DrawNav()
        {
            A = 1f;
            Up(b.navHead, NavX + 2f, 212f + dy, 420f, 16f, 13f, Gold);
            for (int f = 0, row = 0; f < FormCount; f++)
            {
                if (b.navLabel[f] == null) continue;    // a form the affinity has no look for is not listed
                float a = In(0.18f + row * 0.045f, out float lift);
                float y0 = NavY + dy + row++ * NavItemH, k = navK[f];
                bool ok = b.navOk[f];
                int id = IdNav + f;
                bool over = hoverId == id;
                A = a * (ok ? 1f : 0.32f);
                float y = y0 + lift;
                Color label = Color.Lerp(over && ok ? Cream : Muted, Color.white, k), small = Color.Lerp(over && ok ? Cream : Muted, Cream, k);
                if (k < 0.99f) Img(tex.NavDot, NavX + 18.5f - 32f, y + 28.5f - 32f, 64f, 64f, new Color(1f, 1f, 1f, 1f - k));
                if (k > 0.01f)
                {
                    float d = 64f * Mathf.Lerp(0.6f, 1f, k);
                    Img(tex.NavDotOn, NavX + 18.5f - d / 2f, y + 28.5f - d / 2f, d, d, new Color(1f, 1f, 1f, k));
                    // the chosen name has the light of the spell's colours behind it
                    Img(tex.Cloud, NavX + 20f, y - 30f, 420f, 128f, Fade(look.pool, 0.10f * k));
                }
                float px = Mathf.Lerp(27f, 40f, k), lineH = Mathf.Lerp(31f, 42f, k), top = y + (NavItemH - lineH - 17f) / 2f;
                Up(b.navLabel[f], NavX + 50f, top, NavW - 50f, lineH, px, label);
                Up(b.navCount[f], NavX + 50f, top + lineH, NavW - 50f, 17f, 14f, Fade(small, 0.8f));
                Reg(NavX, y0, NavW, NavItemH, id);
                if (over && b.navTip[f] != null) hint = b.navTip[f];
            }
            A = 1f;
        }

        // The tier rail: the spell's tier. Above what the mage knows, locked.
        private void DrawRail()
        {
            float y0 = RailY + dy;
            A = 1f;
            Up(tierHead, RailX, y0 - 30f, 120f, 16f, 12.5f, Gold);
            A = In(0.3f, out float ll);
            Img(tex.RailLine, RailX + 9f, y0 + 6f + ll, 2f, 548f, Color.white);
            for (int t = 0; t < TierCount; t++)
            {
                float a = In(0.3f + t * 0.05f, out float lift);
                float top = y0 + 516f - 84f * t, y = top + lift;
                bool on = t == recipe.tier, locked = t > b.known, over = hoverId == IdRail + t;
                A = a * (locked ? 0.42f : 1f);
                float d = on ? 58f : 40f;
                Img(on ? tex.RailStopOn : tex.RailStop, RailX + 10f - d / 2f, y + 14f - d / 2f, d, d, Color.white);
                Up(b.tiers[t], RailX + 29f, y, 110f, 28f, 14f, on ? GoldHi : over ? Cream : Muted);
                if (locked) Spot(tex.Lock, G(RailX + 29f + b.tierW[t] + 8f + 6.5f, y + 14f), 17f * s, Color.white);
                Reg(RailX, top, 120f, 28f, IdRail + t);
            }
            A = 1f;
        }

        // -- The rehearsal ------------------------------------------------------------------------------

        private void DrawScry(float age)
        {
            float x0 = ScryX + dx, y0 = ScryY + dy;
            // the opening: it comes up out of the dark and to its size (scryIn)
            float e = Bez(0.2f, 1f, 0.3f, 1f, Mathf.Clamp01((age - 0.15f) / 0.8f)), op = Mathf.Clamp01(e), sc = Mathf.LerpUnclamped(0.94f, 1f, e);
            float w = ScryW * sc, h = ScryH * sc, x = x0 + (ScryW - w) / 2f, y = y0 + (ScryH - h) / 2f;
            A = op;
            // its light in the spell's colour and its shadow, then its three rings (the page's box-shadows)
            Img(tex.Cloud, x - 130f, y - 130f, w + 260f, h + 260f, Fade(look.pool, 0.32f));
            Img(tex.Cloud, x - 40f, y + 10f, w + 80f, h + 80f, new Color(0f, 0f, 0f, 0.6f));
            Ring(x, y, w, h, 7f, 8.5f, C(217, 184, 120, 0.28f));
            Ring(x, y, w, h, 1.5f, 7f, C(8, 11, 28, 0.7f));
            Ring(x, y, w, h, 0f, 1.5f, C(217, 184, 120, 0.6f));
            Band(x, y, w, h, Color.black);
            GUI.color = Color.white;
            rehearsal.Draw(new Rect(x * s, y * s, w * s, h * s));
            A = 1f;
            if (op < 1f) Band(x, y, w, h, new Color(0f, 0f, 0f, 1f - op));
            A = op;
            Img(Vignette, x, y, w, h, Color.white);
            // inscribed: a flash of its light over it
            float fu = (now - flashAt) / 0.9f;
            if (fu >= 0f && fu < 1f)
            {
                float fa = 0.9f * (1f - fu);
                Img(tex.Cloud, x + w * 0.5f - w * 0.7f, y + h * 0.5f - h * 0.7f, w * 1.4f, h * 1.4f, Fade(look.pool, fa * 0.6f));
                Img(tex.Cloud, x + w * 0.5f - w * 0.35f, y + h * 0.5f - h * 0.35f, w * 0.7f, h * 0.7f, Fade(look.flash, fa));
            }
            A = 1f;

            Texture2D corner = ManaTabTex.Corner;
            Color cc = new Color(1f, 1f, 1f, 0.95f);
            ImgUV(corner, x0 - 10f, y0 - 10f, 46f, 46f, new Rect(0f, 0f, 1f, 1f), cc);
            ImgUV(corner, x0 + ScryW - 36f, y0 - 10f, 46f, 46f, new Rect(1f, 0f, -1f, 1f), cc);
            ImgUV(corner, x0 - 10f, y0 + ScryH - 36f, 46f, 46f, new Rect(0f, 1f, 1f, -1f), cc);
            ImgUV(corner, x0 + ScryW - 36f, y0 + ScryH - 36f, 46f, 46f, new Rect(1f, 1f, -1f, -1f), cc);

            DrawBanners(x0, y0);
            DrawTag(x0, y0);
            DrawControls(x0, y0, age);
        }

        /// <summary>A ring round a rectangle, from `from` to `to` outside it (one of the page's spread box-shadows).</summary>
        private void Ring(float x, float y, float w, float h, float from, float to, Color c)
        {
            float t = to - from;
            Band(x - to, y - to, w + to * 2f, t, c);
            Band(x - to, y + h + from, w + to * 2f, t, c);
            Band(x - to, y - from, t, h + from * 2f, c);
            Band(x + w + from, y - from, t, h + from * 2f, c);
        }

        // REHEARSAL · ON A TRAINING DUMMY, N CELLS AWAY, on the frame's top edge.
        private void DrawTag(float x0, float y0)
        {
            string note = TagNote();
            float tw = 22f + 7f + 12f + b.rehearsalW + 12f + tagNoteW + 12f + 7f + 22f, tx = x0 + ScryW / 2f - tw / 2f, ty = y0 - 19f;
            Pill(tex.Purse, tx, ty, tw, 38f, 76f, Color.white);
            float dia = 64f * 7f / 21f * s;
            Spot(tex.NavDotOn, G(tx + 22f + 3.5f, y0), dia, Color.white);
            Spot(tex.NavDotOn, G(tx + tw - 22f - 3.5f, y0), dia, Color.white);
            Up(rehearsalWord, tx + 41f, ty, b.rehearsalW + 4f, 38f, 15f, GoldHi);
            Up(note, tx + 41f + b.rehearsalW + 12f, ty, tagNoteW + 4f, 38f, 13f, Muted);
        }

        // Cast it again, hold it still: two round buttons on the frame's foot (the page's third, to frame it again, is the studio's).
        private void DrawControls(float x0, float y0, float age)
        {
            float cy = y0 + ScryH;
            for (int k = 0; k < 2; k++)
            {
                int id = IdReplay + k;
                float cx = x0 + ScryW / 2f + (k == 0 ? -29f : 29f), g0 = grow[id];
                bool over = hoverId == id, on = k == 1 && rehearsal.Paused;
                Vector2 c = G(cx, cy);
                if (over) Spot(gtex.Halo, c, 80f * g0 * s, 80f * s, Fade(GoldHi, 0.28f));
                Spot(tex.DiscRound, c, 46f * TreeTex.DiscBox * g0 * s, 46f * TreeTex.DiscBox * s, Night92);
                Spot(over || on ? tex.RoundLit[1] : tex.Round[1], c, 56.5f * TreeTex.RoundBox * g0 * s, 56.5f * TreeTex.RoundBox * s, new Color(1f, 1f, 1f, over || on ? 1f : 0.75f));
                float u = 20f / 24f * g0;          // the icons' 24-unit box, drawn 20 wide
                if (k == 0) DrawReplayIcon(cx, cy, u);
                else
                {
                    Band(cx - 5f * u - 1.5f * u, cy - 8.5f * u, 3f * u, 17f * u, GoldHi);
                    Band(cx + 5f * u - 1.5f * u, cy - 8.5f * u, 3f * u, 17f * u, GoldHi);
                }
                Reg(cx - 23f, cy - 23f, 46f, 46f, id);
                if (over) hint = k == 0 ? replayTip : pauseTip;
            }
        }

        // The page's arrow round: an arc of radius 8 from (7.5, -3.5) the long way round to (8, 3), its head at its start.
        private void DrawReplayIcon(float cx, float cy, float u)
        {
            float a0 = Mathf.Atan2(-3.5f, 7.5f), a1 = Mathf.Atan2(3f, 8f) - Mathf.PI * 2f, r = 8f * u;
            float thick = Mathf.Max(4.4f * u * s, 2.4f / ui);
            Vector2 prev = G(cx + Mathf.Cos(a0) * r, cy + Mathf.Sin(a0) * r);
            for (int i = 1; i <= 18; i++)
            {
                float a = Mathf.Lerp(a0, a1, i / 18f);
                Vector2 p = G(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r);
                Seg(prev, p, thick, tex.Line, GoldHi);
                prev = p;
            }
            Spot(tex.Mote.At(11f * u * s * ui), G(cx + 7f * u, cy - 5.3f * u), 6f * u * s, 11f * u * s, GoldHi, 90f);
        }

        // A reaction, named over where it happens as it happens (the page's #react and its keyframes).
        private void DrawBanners(float x0, float y0)
        {
            List<SpellRehearsal.Banner> list = rehearsal.Banners;
            for (int i = 0; i < list.Count; i++)
            {
                SpellRehearsal.Banner bn = list[i];
                float u = bn.age / 1.7f;
                if (u < 0f || u >= 1f || bn.kind == Reactions.Kind.None) continue;
                float op, ty, sc;
                if (u < 0.14f)
                {
                    float e = Bez(0.2f, 1.4f, 0.3f, 1f, u / 0.14f);
                    op = e;
                    ty = Mathf.LerpUnclamped(-0.78f, -1f, e);
                    sc = Mathf.LerpUnclamped(0.55f, 1.14f, e);
                }
                else if (u < 0.24f)
                {
                    op = 1f;
                    ty = -1f;
                    sc = Mathf.LerpUnclamped(1.14f, 1f, Bez(0.2f, 1.4f, 0.3f, 1f, (u - 0.14f) / 0.1f));
                }
                else
                {
                    ty = Mathf.LerpUnclamped(-1f, -1.28f, Bez(0.2f, 1.4f, 0.3f, 1f, (u - 0.24f) / 0.76f));
                    sc = 1f;
                    op = u < 0.74f ? 1f : 1f - Bez(0.2f, 1.4f, 0.3f, 1f, (u - 0.74f) / 0.26f);
                }
                string[] words = BannerWords(bn);
                Vector2 at = bn.at / s;
                float px = Mathf.Clamp(at.x, x0 + 90f, x0 + 690f), top = Mathf.Clamp(at.y - 46f, y0 + 80f, y0 + 550f);
                float nameW = DW(words[0], 46f) * 1.03f, W = Mathf.Max(nameW, WU(words[1], 13f)) + 68f, H = 87f;
                float w = W * sc, h = H * sc, bx = px - w / 2f, by = top + ty * H + H / 2f - h / 2f;
                Color rc = Reactions.ColorOf(bn.kind);
                A = Mathf.Clamp01(op);
                Img(tex.Cloud, bx, by, w, h, new Color(Shadow.r, Shadow.g, Shadow.b, 0.62f));
                Img(tex.Cloud, px - nameW * sc * 0.6f, by, nameW * sc * 1.2f, 70f * sc, Fade(rc, 0.3f));
                Big(words[0], bx, by + 10f * sc, w, 46f * sc, 46f * sc, rc, TextAnchor.MiddleCenter, 0.07f);
                Up(words[1], bx, by + 59f * sc, w, 16f * sc, 13f * sc, Cream, TextAnchor.MiddleCenter);
            }
            A = 1f;
        }

        // -- The chain -------------------------------------------------------------------------------------

        private void DrawChain(float age)
        {
            float x0 = ScryX + dx, y0 = ChainY + dy;
            // its label, its note on the same baseline
            Up(chainLabel, x0 + 6f, y0, b.chainLabelW + 4f, 19f, 15f, Gold, TextAnchor.LowerLeft);
            Up(b.chainNote, x0 + 6f + b.chainLabelW + 14f, y0, ScryW - b.chainLabelW - 26f, 19f, 13.5f, Muted, TextAnchor.LowerLeft);
            float top = y0 + 37f;
            int count = recipe.Count;
            float total = count * LinkW + (count - 1) * JointW + (b.canAdd ? JointW + LinkW : 0f), x = x0 + (ScryW - total) / 2f;
            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    DrawJoint(i, x, top, age);
                    x += JointW;
                }
                DrawLink(i, x, top, age);
                x += LinkW;
            }
            if (b.canAdd)
            {
                // the dashed way to the next, and the next
                for (float d = 4f; d < 100f; d += 10f) Band(x + d, top + 48f - 1.2f, 2f, 2.4f, Fade(Gold, 0.32f));
                DrawAdd(x + JointW, top);
            }
        }

        private void DrawLink(int i, float x, float top, float age)
        {
            SpellLink l = recipe.links[i];
            int id = IdLink + i;
            bool on = i == sel;
            float pu = Mathf.Clamp01((now - chainAt) / 0.45f), pop = Bez(0.2f, 1.5f, 0.4f, 1f, pu), fade = Smooth(pu);
            float g0 = grow[id] * Mathf.Max(0f, pop), keep = A;
            A = keep * Mathf.Clamp01(pop);
            Vector2 c = G(x + LinkW / 2f, top + 48f);
            Color lc = AffColor(l.affinity);
            float br = 0.5f - 0.5f * Mathf.Cos(age * Mathf.PI * 2f / 3.2f);
            Spot(gtex.Halo, c, 124f * HaloScale * (on ? Mathf.Lerp(1f, 1.06f, br) : 1f) * g0 * s, 124f * HaloScale * s, Fade(lc, 0.55f * (on ? Mathf.Lerp(1f, 0.5f, br) : 0.3f)));
            if (on) Spot(tex.Pick, c, 124f * PickBox * g0 * s, 124f * PickBox * s, Color.white, age * 40f + 0.01f);
            Spot(tex.DiscSquare, c, 76f * TreeTex.DiscBox * g0 * s, 76f * TreeTex.DiscBox * s, TreeLook.For(l.affinity).discLit);
            Icon(l.Look, c, 71f * g0 * s, 71f * s, Color.white);
            int t = Mathf.Clamp(recipe.tier, 0, TierCount - 1);
            Spot(on ? tex.FrameLit[t] : tex.Frame[t], c, 96f * TreeTex.FrameBox * g0 * s, 96f * TreeTex.FrameBox * s, Color.white);
            // its affinity at its corner
            Emblem(l.affinity, new Vector2(c.x + 39f * g0 * s, c.y + 39f * g0 * s), 36f * g0 * s, 36f * s, Color.white);
            A = keep;

            // its name, where it stands and its affinity, under it
            A = keep * fade;
            float lift = 8f * (1f - fade);
            Up(b.linkName[i], x, top + 107f + lift, LinkW, 18f, 16f, on ? GoldHi : Muted, TextAnchor.MiddleCenter);
            string[] tr = b.linkTr[i];
            for (int j = 0; j < tr.Length; j++) Up(tr[j], x, top + 128f + j * 14f + lift, LinkW, 14f, 11.5f, Fade(Muted, 0.85f), TextAnchor.MiddleCenter);
            A = keep;
            Reg(x, top - 14f, LinkW, 142f + tr.Length * 14f, id);
            if (hoverId == id) hint = b.linkTip[i];

            // a link after the first can be taken off (the page's ×, there under the mouse)
            if (i > 0)
            {
                if (xK[i] > 0.01f)
                {
                    A = keep * xK[i];
                    Vector2 xc = G(x + 106f, top + 2f);
                    Spot(tex.DiscRound, xc, 24f * TreeTex.DiscBox * s, Night92);
                    Spot(tex.Round[1], xc, 29.8f * TreeTex.RoundBox * s, new Color(1f, 1f, 1f, 0.7f));
                    float d = 4.25f * s, thick = Mathf.Max(2f * s, 1f / ui);
                    Seg(new Vector2(xc.x - d, xc.y - d), new Vector2(xc.x + d, xc.y + d), thick, BaseContent.WhiteTex, GoldHi);
                    Seg(new Vector2(xc.x - d, xc.y + d), new Vector2(xc.x + d, xc.y - d), thick, BaseContent.WhiteTex, GoldHi);
                    A = keep;
                }
                Reg(x + 94f, top - 10f, 24f, 24f, IdX + i);
                if (hoverId == IdX + i) hint = removeTip;
            }
        }

        // Between two links: the way the spell goes on, flowing; where they react, the reaction.
        private void DrawJoint(int i, float x, float top, float age)
        {
            Reactions.Kind kind = b.joint[i];
            bool react = kind != Reactions.Kind.None;
            float y = top + 48f;
            Seg(G(x + 4f, y), G(x + 100f, y), Mathf.Max(4.8f * s, 2.4f / ui), tex.Line, Fade(Gold, 0.55f));
            Color flow = react ? Reactions.ColorOf(kind) : look.flash;
            for (float d = Mathf.Repeat(age * 20.7f, 29f); d < 96f; d += 29f)
                Spot(tex.Dot, G(x + 4f + d, y), 7f * s, 7f * s, Fade(flow, 0.85f));
            if (!react) return;

            float pu = Mathf.Clamp01((now - chainAt) / 0.5f), pop = Mathf.Max(0f, Bez(0.2f, 1.5f, 0.4f, 1f, pu)), keep = A;
            A = keep * Mathf.Clamp01(pop);
            Color rc = Reactions.ColorOf(kind);
            Vector2 c = G(x + JointW / 2f, y);
            float pulse = 0.5f - 0.5f * Mathf.Cos(age * Mathf.PI * 2f / 2.4f), k = pop * s;
            Spot(gtex.Halo, c, (108f + 28f * pulse) * HaloScale * k, 120f * HaloScale * s, Fade(rc, 0.55f + 0.25f * pulse));
            Spot(tex.DiscRound, c, 65f * TreeTex.DiscBox * k, 65f * TreeTex.DiscBox * s, C(6, 8, 20, 0.75f));
            Spot(tex.DiscRound, c, 56f * TreeTex.DiscBox * k, 56f * TreeTex.DiscBox * s, C(6, 8, 20, 0.94f));
            Spot(gtex.Halo, c, 56f * 1.25f * k, 56f * 1.25f * s, Fade(rc, 0.95f));
            Spot(tex.Round[1], c, 68.6f * TreeTex.RoundBox * k, 68.6f * TreeTex.RoundBox * s, new Color(1f, 1f, 1f, 0.75f + 0.2f * pulse));
            Spot(ManaTabTex.Glint, c, 29f * k, 29f * k, Color.white, age * 30f + 0.01f);
            Big(b.jointName[i], x - 40f, top + 84f, JointW + 80f, 22f, 19f, rc);
            A = keep;
            Reg(x + JointW / 2f - 28f, y - 28f, 56f, 56f, IdJoint + i);
            if (hoverId == IdJoint + i) hint = b.jointTip[i];
        }

        private void DrawAdd(float x, float top)
        {
            float g0 = grow[IdAdd];
            bool over = hoverId == IdAdd;
            Vector2 c = G(x + LinkW / 2f, top + 48f);
            if (over) Spot(gtex.Halo, c, 120f * g0 * s, 120f * s, Fade(GoldHi, 0.2f));
            Spot(tex.DiscSquare, c, 76f * TreeTex.DiscBox * g0 * s, 76f * TreeTex.DiscBox * s, C(8, 11, 28, 0.35f));
            Spot(over ? tex.FrameLit[0] : tex.Frame[0], c, 92.7f * TreeTex.FrameBox * g0 * s, 92.7f * TreeTex.FrameBox * s, new Color(1f, 1f, 1f, over ? 1f : 0.45f));
            float cx = x + LinkW / 2f, cy = top + 48f;
            Band(cx - 12f * g0, cy - 1.5f * g0, 24f * g0, 3f * g0, GoldHi);
            Band(cx - 1.5f * g0, cy - 12f * g0, 3f * g0, 24f * g0, GoldHi);
            Up(addName, x, top + 107f, LinkW, 18f, 16f, over ? Cream : Muted, TextAnchor.MiddleCenter);
            string[] tr = b.addTr;
            if (tr != null)
                for (int j = 0; j < tr.Length; j++) Up(tr[j], x, top + 128f + j * 14f, LinkW, 14f, 11.5f, Fade(Muted, 0.85f), TextAnchor.MiddleCenter);
            Reg(x, top, LinkW, 142f, IdAdd);
        }

        // -- The panel: the link being shaped -------------------------------------------------------------

        // Each piece comes up into place in turn when another link, affinity or form is shaped (the page's .swap).
        private float Rise(int index, out float alpha)
        {
            float u = Mathf.Clamp01((now - swapAt - 0.04f * index) / 0.42f), e = Smooth(u);
            alpha = e;
            return 8f * (1f - e);
        }

        private void DrawPanel(float age)
        {
            // the opening: it slides in from the right (panelIn)
            float e = Bez(0.2f, 1.1f, 0.3f, 1f, Mathf.Clamp01((Age - 0.25f) / 0.7f)), fade = Mathf.Clamp01(e);
            if (fade <= 0.003f) return;
            float x = SW - PanelRight - PanelW + 160f * (1f - e), y = PanelTop + dy;
            SpellLink l = Link;
            TreeLook ll = TreeLook.For(l.affinity);
            A = fade;
            Img(tex.Cloud, x - 60f, y + 40f, PanelW + 120f, PanelH + 40f, new Color(0f, 0f, 0f, 0.5f));
            Img(panelTex.Panel, x, y, PanelW, PanelH, Color.white);
            Reg(x, y + 40f, PanelW, PanelH - 40f, IdPanel);

            // tier · link i of n · form · affinity
            float lift = Rise(0, out float a);
            A = fade * a;
            {
                float total = b.chipAW + b.chipBW + b.chipCW + 20f, cx = x + (PanelW - total) / 2f, cy = y + 88f + lift;
                Chip(b.chipA, cx, cy, b.chipAW);
                Chip(b.chipB, cx + b.chipAW + 10f, cy, b.chipBW);
                Chip(b.chipC, cx + b.chipAW + b.chipBW + 20f, cy, b.chipCW);
            }

            lift = Rise(1, out a);
            A = fade * a;
            DrawForgeMedal(l, ll, G(x + PanelW / 2f, y + 177f + lift), age);

            // its three-word name, a word another on a click, and the dice that rolls one
            lift = Rise(2, out a);
            A = fade * a;
            float nh = b.fs * 1.08f, ny = y + 236f;
            {
                float nx = x + (PanelW - b.nameW - 36f) / 2f;
                for (int k = 0; k < 3; k++)
                {
                    int id = IdWord + k;
                    bool over = hoverId == id;
                    float wx = nx + b.wordX[k];
                    Big(b.words[k], wx, ny + lift, b.wordW[k] + 8f, nh, b.fs, over ? Color.white : GoldHi, TextAnchor.MiddleLeft);
                    if (over)
                        for (float d = 0f; d < b.wordW[k]; d += 5f) Band(wx + d, ny + lift + nh - 3f, 2f, 2f, C(246, 226, 172, 0.55f));
                    Reg(wx, ny, b.wordW[k], nh, id);
                    if (over) hint = wordTip;
                }
                bool overDice = hoverId == IdDice;
                float dcx = nx + b.nameW + 8f + 14f, dcy = ny + nh / 2f - 3f;
                DrawDice(dcx, dcy + lift, diceTurn, Fade(GoldHi, overDice ? 1f : 0.65f));
                Reg(dcx - 14f, dcy - 14f, 28f, 28f, IdDice);
                if (overDice) hint = diceTip;
            }

            lift = Rise(3, out a);
            A = fade * a;
            float py = ny + nh + 3f;
            Up(b.plevel, x + 38f, py + lift, 380f, 16.5f, 15f, Muted, TextAnchor.MiddleCenter);

            lift = Rise(4, out a);
            A = fade * a;
            float ry = py + 16.5f + 6f;
            Img(panelTex.Divider, x + 38f, ry + lift, 380f, 20f, Color.white);

            // SHAPE THE LINK · WHAT IT DOES
            lift = Rise(5, out a);
            A = fade * a;
            float ty = ry + 26f;
            {
                float tt = ty + lift;
                Img(panelTex.Tabs, x + 38f, tt, 380f, 50f, Color.white);
                float slide = Bez(0.3f, 1.3f, 0.4f, 1f, (now - tabAt) / 0.32f);
                float thumb = Mathf.LerpUnclamped(tabB ? 0f : 184f, tabB ? 184f : 0f, slide);
                Img(panelTex.TabsThumb, x + 42f + thumb, tt + 4f, 188f, 42f, Color.white);
                Up(tabShape, x + 38f, tt, 190f, 50f, 18f, tabB ? Cream : Ink, TextAnchor.MiddleCenter);
                Up(tabInfo, x + 228f, tt, 190f, 50f, 18f, tabB ? Ink : Cream, TextAnchor.MiddleCenter);
                Reg(x + 38f, ty, 190f, 50f, IdTabA);
                Reg(x + 228f, ty, 190f, 50f, IdTabB);
            }

            // the list: it scrolls when it is longer than its place
            lift = Rise(6, out a);
            A = fade * a;
            float st = ty + 60f, sb = b.needs != null ? y + ActY - 10f - b.needsH - 10f : y + ActY - 10f;
            viewH = Mathf.Max(10f, sb - st);
            scrollMax = Mathf.Max(0f, (tabB ? b.infoH : b.shapeH) - viewH);
            scroll = Mathf.Clamp(scroll, 0f, scrollMax);
            var clip = new Rect(Snap((x + 30f) * s), Snap((st + lift) * s), Snap(396f * s), Snap(viewH * s));
            listRect = new Rect(x + 30f, st, 396f, viewH);
            GUI.BeginGroup(clip);
            grouped = true;
            groupX = clip.x / s;
            groupY = clip.y / s;
            groupClip = new Rect(clip.x / s, clip.y / s, clip.width / s, clip.height / s);
            try
            {
                if (tabB) DrawInfo();
                else DrawShape(ll);
            }
            finally
            {
                GUI.EndGroup();
                grouped = false;
            }
            if (scrollMax > 0.5f)
            {
                Color veil = panelTex == tex.PanelFor(null) ? C(11, 16, 38) : look.night;
                if (scroll > 0.5f) Img(tex.Fade, x + 30f, st + lift, 396f, 22f, veil);
                if (scroll < scrollMax - 0.5f) ImgUV(tex.Fade, x + 30f, sb + lift - 30f, 396f, 30f, new Rect(0f, 1f, 1f, -1f), veil);
            }

            // why it cannot be inscribed, and INSCRIBE with its cost
            A = fade;
            if (b.needs != null)
            {
                float nby = y + ActY - 10f - b.needsH;
                Img(panelTex.Needs, x + 38f, nby, 380f, b.needsH, Color.white);
                float top = nby + (b.needsH - b.needs.Count * 21f) / 2f;
                for (int i = 0; i < b.needs.Count; i++)
                    Txt(b.needs[i], x + 64f, top + i * 21f, 328f, 21f, 16f, Cream, TextAnchor.MiddleCenter);
            }
            {
                bool over = b.can && hoverId == IdAct, down = over && hot == IdAct;
                float by = y + ActY + (down ? 1f : over ? -2f : 0f);
                Img(b.can ? over ? panelTex.LearnHover : panelTex.Learn : panelTex.LearnOff, x + 38f, by, 380f, 72f, Color.white);
                Color ink = b.can ? Ink : Muted;
                float pill = b.same ? 0f : 6f + 26f + 6f + b.costW + 14f, total = b.actW + (b.same ? 0f : 14f + pill), lx = x + 38f + (380f - total) / 2f;
                Up(b.act, lx, by, b.actW + 4f, 72f, 25f, ink);
                if (!b.same)
                {
                    float px0 = lx + b.actW + 14f;
                    Pill(b.can ? tex.Cost : tex.CostOff, px0, by + 20f, pill, 32f, 64f, Color.white);
                    Img(tex.Gem, px0 + 6f, by + 23f, 26f, 26f, Color.white);
                    Txt(b.cost, px0 + 38f, by + 20f, b.costW + 4f, 32f, 21f, ink);
                }
                // a glint crosses it now and then, when it can be pressed
                float gu = (age % 3.4f) / 3.4f;
                if (b.can && gu > 0.55f)
                {
                    float gk = (gu - 0.55f) / 0.45f, gxm = Mathf.Lerp(40f, 340f, Smooth(gk));
                    Img(ManaTabTex.Sheen, x + 38f + gxm - 34f, by + 6f, 68f, 60f, new Color(1f, 1f, 1f, 0.55f * Mathf.Sin(gk * Mathf.PI)));
                }
                Reg(x + 38f, y + ActY, 380f, 72f, IdAct);
            }
            if (e > 0.98f) PanelSheen(x, y, age);
            A = 1f;
        }

        private void Chip(string upper, float x, float y, float w)
        {
            Pill(panelTex.Chip, x, y, w, 26f, 52f, Color.white);
            Up(upper, x, y, w, 26f, 13.5f, Cream, TextAnchor.MiddleCenter);
        }

        /// <summary>The page's dice: a square of 20 in a box of 28, three pips; it turns a quarter under the mouse.</summary>
        private void DrawDice(float cx, float cy, float turn, Color col)
        {
            float ang = turn * Mathf.Deg2Rad, co = Mathf.Cos(ang), si = Mathf.Sin(ang);
            Vector2 P(float px, float py) => G(cx + px * co - py * si, cy + px * si + py * co);
            float thick = Mathf.Max(4f * s, 2.4f / ui);
            Texture2D line = tex.Line;
            Seg(P(-10f, -10f), P(10f, -10f), thick, line, col);
            Seg(P(10f, -10f), P(10f, 10f), thick, line, col);
            Seg(P(10f, 10f), P(-10f, 10f), thick, line, col);
            Seg(P(-10f, 10f), P(-10f, -10f), thick, line, col);
            Texture2D dot = tex.Dot;
            Spot(dot, P(-4.5f, -4.5f), 8f * s, 8f * s, col);
            Spot(dot, P(0f, 0f), 8f * s, 8f * s, col);
            Spot(dot, P(4.5f, 4.5f), 8f * s, 8f * s, col);
        }

        /// <summary>
        /// The panel's medallion: the link's look in the spell's tier's frame, on its affinity's disc, in its light. When
        /// the spell is inscribed it swells back to its size, throws a ring of light and a handful of sparks (the tree's).
        /// </summary>
        private void DrawForgeMedal(SpellLink l, TreeLook ll, Vector2 g, float age)
        {
            float since = now - inscribedAt;
            bool lands = since >= 0f && since < 0.9f;
            float swell = lands ? Mathf.LerpUnclamped(0.82f, 1f, Bez(0.2f, 1.7f, 0.4f, 1f, since / 0.7f)) : 1f, k = s * swell;
            int t = Mathf.Clamp(recipe.tier, 0, TierCount - 1);
            Spot(gtex.Halo, g, 172f * HaloScale * k, 172f * HaloScale * s, Fade(ll.pool, 0.45f));
            if (lands)
            {
                float e = Bez(0.1f, 0.7f, 0.2f, 1f, since / 0.9f), bw = 106f * 2.37f * Mathf.Lerp(0.6f, 3.1f, e) * s;
                if (ll.raw) Spot(tex.Burst, g, bw, 106f * 2.37f * 1.85f * s, new Color(1f, 1f, 1f, 1f - e));
                else
                {
                    Spot(gtex.Halo, g, bw, 106f * 2.37f * 1.85f * s, Fade(ll.pool, 0.9f * (1f - e)));
                    Spot(gtex.Halo, g, bw * 0.55f, 106f * 2.37f * s, Fade(ll.flash, 1f - e));
                }
            }
            // the drawn frames fill their whole box (2026-11-15): drawn at 0.83 so it stays clear of the chips and the name
            const float M = 0.83f;
            Spot(tex.DiscSquare, g, 84f * M * TreeTex.DiscBox * k, 84f * M * TreeTex.DiscBox * s, ll.discLit);
            Icon(l.Look, g, 64f * M * k, 64f * M * s, Color.white);
            Spot(tex.Frame[t], g, 106f * M * TreeTex.FrameBox * k, 106f * M * TreeTex.FrameBox * s, Color.white);
            if (!lands) return;
            if (since < 0.7f)
            {
                float v = 1f - since / 0.7f;
                Spot(tex.Cloud, g, 150f * k, 150f * k, new Color(1f, 1f, 1f, v * v * 0.9f));
            }
            float sp = Bez(0.1f, 0.7f, 0.3f, 1f, since / 0.9f);
            for (int j = 0; j < 16; j++)
            {
                float ang = j / 16f * Mathf.PI * 2f + Hash(j, 31) * 0.4f, r = 90f + Hash(j, 57) * 80f;
                var at = new Vector2(g.x + Mathf.Cos(ang) * r * sp * s, g.y + (Mathf.Sin(ang) * r - 30f) * sp * s);
                float sc = Mathf.Lerp(1.2f, 0.2f, sp) * s;
                if (ll.raw) Spot(tex.Spark.At(14.4f * s * ui), at, 12f * sc, 18f * sc, new Color(1f, 1f, 1f, 1f - sp), ang * Mathf.Rad2Deg + 90f);
                else Spot(tex.Dot, at, 10f * sc, 16f * sc, Fade(Color.Lerp(ll.flash, ll.pool, 0.4f), 1f - sp), ang * Mathf.Rad2Deg + 90f);
            }
        }

        // SHAPE THE LINK, in the list's own frame: x 12 is the dials' left edge (the page's .in, .scroll and .dial).
        private void DrawShape(TreeLook ll)
        {
            const float gx = 12f;
            float gy = 4f - scroll;
            foreach (Block bl in b.shape)
            {
                if (gy + bl.h > -60f && gy < viewH + 60f)
                {
                    if (bl is LookBlock lb) DrawLooks(lb, gx, gy, ll);
                    else if (bl is ChoiceBlock cb) DrawChoices(cb, gx, gy, ll);
                    else if (bl is DialBlock db) DrawDial(db, gx, gy);
                }
                gy += bl.h + 11f;
            }
        }

        private void DrawLooks(LookBlock lb, float gx, float gy, TreeLook ll)
        {
            Up(lookLabel, gx, gy, 200f, 20f, 14f, Muted);
            Up(lb.name, gx, gy, 372f, 20f, 15.5f, Cream, TextAnchor.MiddleRight);
            for (int k = 0; k < lb.looks.Count && k < 100; k++)
            {
                float cx = gx + 3f + (k % LooksARow) * 63f + 27f, cy = gy + 29f + (k / LooksARow) * 63f + 27f;
                int id = IdLook + k;
                bool on = k == lb.on;
                float g0 = grow[id];
                Vector2 c = G(cx, cy);
                SpellDef d = lb.looks[k];
                if (on) Spot(gtex.Halo, c, 70f * HaloScale * g0 * s, 70f * HaloScale * s, Fade(ll.pool, 0.45f));
                Spot(tex.DiscSquare, c, 42f * TreeTex.DiscBox * g0 * s, 42f * TreeTex.DiscBox * s, on ? ll.discLit : ll.disc);
                Icon(d, c, 36f * g0 * s, 36f * s, Color.white);
                int t = Mathf.Clamp((int)d.tier, 0, TierCount - 1);
                Spot(tex.Frame[t], c, 54f * TreeTex.FrameBox * g0 * s, 54f * TreeTex.FrameBox * s, new Color(1f, 1f, 1f, on ? 1f : 0.5f));
                Reg(cx - 27f, cy - 27f, 54f, 54f, id);
                if (hoverId == id) hint = lb.tips[k];
            }
        }

        private void DrawChoices(ChoiceBlock cb, float gx, float gy, TreeLook ll)
        {
            Up(cb.label, gx, gy, 372f, 20f, 14f, Muted);
            for (int k = 0; k < cb.items.Length; k++)
            {
                float cx = gx + cb.at[k].x, cy = gy + cb.at[k].y, w = cb.w[k];
                int id = cb.id + k;
                bool on = k == cb.on, over = hoverId == id;
                float a = on || over ? 1f : 0.78f;
                if (on) Img(tex.Cloud, cx - 14f, cy - 10f, w + 28f, 50f, Fade(ll.pool, 0.35f));
                Pill(panelTex.Chip, cx, cy, w, 30f, 60f, new Color(1f, 1f, 1f, a));
                Up(cb.items[k], cx, cy, w, 30f, 14f, Fade(on ? Color.white : over ? Cream : Muted, a), TextAnchor.MiddleCenter);
                Reg(cx, cy, w, 30f, id);
            }
            if (cb.note != null)
                for (int j = 0; j < cb.note.Count; j++) Txt(cb.note[j], gx, gy + cb.noteY + j * 17f, 372f, 17f, 13f, Muted);
        }

        private void DrawDial(DialBlock db, float gx, float gy)
        {
            Reg(gx, gy, 372f, 52f, db.area);
            if (db.tip != null && (hoverId == db.area || (hoverId >= db.id && hoverId < db.id + db.count))) hint = db.tip;
            Up(db.label, gx, gy, 200f, 20f, 14f, Muted);
            if (db.caps) Up(db.value, gx, gy, 372f, 20f, 15.5f, Cream, TextAnchor.MiddleRight);
            else Txt(db.value, gx, gy, 372f, 20f, 15.5f, Cream, TextAnchor.MiddleRight);
            float y = gy + 24f;
            Up(db.lo, gx, y, db.loW, 28f, 12f, Muted);
            Up(db.hi, gx + 372f - db.hiW, y, db.hiW, 28f, 12f, Muted, TextAnchor.MiddleRight);
            float sx = gx + db.loW + 12f, sw = 372f - db.loW - db.hiW - 24f;
            Img(gtex.Rule, sx + 9f, y + 13f, sw - 18f, 2f, Fade(Gold, 0.9f));
            float step = (sw - 6f - 13f) / Mathf.Max(1, db.count - 1);
            for (int i = 0; i < db.count; i++)
            {
                float cx = sx + 3f + 6.5f + i * step, cy = y + 14f;
                Vector2 c = G(cx, cy);
                bool on = i == db.on, lit = db.mid >= 0 && ((i > db.mid && i < db.on) || (i < db.mid && i > db.on)), over = hoverId == db.id + i;
                Spot(tex.RailStop, c, 52f * s, Color.white);
                if (lit || (over && !on)) Spot(tex.RailStopOn, c, 52f * s, new Color(1f, 1f, 1f, 0.32f));
                if (on) Spot(tex.NavDotOn, c, 57.4f * s, Color.white);
                Reg(cx - 15.5f, cy - 15.5f, 31f, 31f, db.id + i);
            }
        }

        // WHAT IT DOES, in the list's own frame: the spell in a sentence, then its numbers in rows.
        private void DrawInfo()
        {
            float gy = 2f - scroll;
            for (int j = 0; j < b.desc.Count; j++)
            {
                Rich r = b.desc[j];
                float ly = gy + j * 23f;
                if (ly < -30f || ly > viewH + 30f) continue;
                for (int q = 0; q < r.text.Count; q++) Txt(r.text[q], 14f + r.x[q], ly, r.w[q] + 6f, 23f, 16f, r.c[q]);
            }
            gy += b.desc.Count * 23f + 6f;
            foreach (RowText row in b.rows)
            {
                gy += 5f;
                if (gy > -50f && gy < viewH + 50f)
                {
                    Img(panelTex.Row, 10f, gy, 376f, 42f, Color.white);
                    if (row.kind != Reactions.Kind.None)
                    {
                        Big(row.key, 30f, gy, 150f, 37f, 21f, Reactions.ColorOf(row.kind), TextAnchor.MiddleLeft, 0.06f);
                        float top = gy + (37f - row.lines.Count * 15f) / 2f;
                        for (int q = 0; q < row.lines.Count; q++) Txt(row.lines[q], 146f, top + q * 15f, 220f, 15f, 13.5f, Cream, TextAnchor.MiddleRight);
                    }
                    else
                    {
                        bool link = row.link >= 0;
                        Up(row.key, 30f, gy, 336f - row.valueW - 10f, 37f, link ? 15f : 17f, link ? Cream : Muted);
                        Txt(row.value, 366f - row.valueW - 4f, gy, row.valueW + 4f, 37f, link ? 14.5f : 17f, Cream, TextAnchor.MiddleRight);
                    }
                }
                gy += 42f;
            }
        }

        /// <summary>
        /// A light that crosses the panel now and then, cut to its own outline (the tree's): IMGUI clips to rectangles
        /// only, so the tilted band is drawn in narrow columns, each from the outline down, and only while it crosses.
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

        // -- What comes and goes ---------------------------------------------------------------------------

        // SPELL INSCRIBED and its name, over the rehearsal.
        private void DrawToast()
        {
            float u = (now - toastAt) / 2.4f;
            if (u < 0f || u >= 1f || toastB == null) return;
            float a, lift;
            if (u < 0.12f) { float k = Smooth(u / 0.12f); a = k; lift = -30f * (1f - k); }
            else if (u < 0.78f) { a = 1f; lift = 0f; }
            else { float k = Smooth((u - 0.78f) / 0.22f); a = 1f - k; lift = -14f * k; }
            A = a;
            float cx = ScryX + ScryW / 2f + dx, w = Mathf.Max(WU(toastA, 17f), DW(toastB, 40f)) + 140f, x = cx - w / 2f, y = 236f + dy + lift;
            Img(tex.Toast, x, y, w, 90f, Color.white);
            Img(tex.Cloud, cx - 220f, y + 20f, 440f, 70f, Fade(look.pool, 0.16f));
            Up(toastA, x, y + 14f, w, 22f, 17f, Gold, TextAnchor.MiddleCenter);
            Big(toastB, x, y + 34f, w, 46f, 40f, Color.white);
            A = 1f;
        }

        // The line at the foot: what the mouse is over, else how the forge is used.
        private void DrawHint()
        {
            string say = hint ?? hintText;
            float w = Mathf.Min(SW - 200f, WU(say, 14f) + 48f), cx = ScryX + ScryW / 2f + dx;
            Pill(tex.Hint, cx - w / 2f, SH - 44f, w, 28f, 56f, Color.white);
            Up(say, cx - w / 2f + 20f, SH - 44f, w - 40f, 28f, 14f, hint != null ? Cream : Muted, TextAnchor.MiddleCenter);
        }

        // -- Input ----------------------------------------------------------------------------------------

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
                {
                    int at = ControlAt(mouse);
                    float turn = Mathf.Clamp(ev.delta.y, -6f, 6f);
                    if (listRect.Contains(mouse)) scroll = Mathf.Clamp(scroll + turn * 16f, 0f, scrollMax);
                    else if (at == IdBookRow || at >= IdBook) bookFirst = Mathf.Max(0, bookFirst + (turn > 0f ? 1 : -1));
                    ev.Use();
                    break;
                }
            }
        }

        private void Click(int id)
        {
            if (id == IdClose) Close();
            else if (id == IdAct) Inscribe();
            else if (id == IdTabA || id == IdTabB)
            {
                bool to = id == IdTabB;
                if (to == tabB) return;
                tabB = to;
                tabAt = now;
                scroll = 0f;
                SoundDefOf.RowTabSelect.PlayOneShotOnCamera();
            }
            else if (id == IdReplay)
            {
                rehearsal.Restart();
                rehearsal.Paused = false;
                SoundDefOf.Click.PlayOneShotOnCamera();
            }
            else if (id == IdPause)
            {
                rehearsal.Paused = !rehearsal.Paused;
                SoundDefOf.Click.PlayOneShotOnCamera();
            }
            else if (id == IdDice)
            {
                Spellforge.RollName(recipe);
                SoundDefOf.Tick_High.PlayOneShotOnCamera();
                Changed(false, restage: false);
            }
            else if (id >= IdWord && id < IdWord + 3)
            {
                Spellforge.NextWord(recipe, id - IdWord);
                SoundDefOf.Tick_Tiny.PlayOneShotOnCamera();
                Changed(false, restage: false);
            }
            else if (id == IdAdd) AddLink();
            else if (id >= IdX && id < IdX + Spellforge.MaxLinks) RemoveLink(id - IdX);
            else if (id >= IdLink && id < IdLink + Spellforge.MaxLinks) SelectLink(id - IdLink);
            else if (id >= IdAff && id < IdAff + own.Count) ChooseAffinity(own[id - IdAff]);
            else if (id >= IdNav && id < IdNav + FormCount) ChooseForm((Form)(id - IdNav));
            else if (id >= IdRail && id < IdRail + TierCount) ChooseTier(id - IdRail);
            else if (id >= IdBook && id < IdMax) OpenFromBook(id - IdBook);
            else if (id >= IdLook && id < IdBook)
            {
                List<SpellDef> looks = Spellforge.LooksOf(Link.affinity, Link.form);
                int k = id - IdLook;
                if (k < looks.Count) ChooseLook(looks[k]);
            }
            else if (id >= IdStyle && id < IdSpeed + 10) SetDial(id);
        }
    }
}
