using System.Collections.Generic;
using System.IO;
using ManaOdyssey.Core;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// The Mana tab: the pawn's mana core, alive (MO_ManaCore, a Forge effect,
    /// drawn by <see cref="VfxGui"/> in the core's stage colours) on an
    /// astrolabe, its stage and refinement, the pawn's attunement (mana,
    /// sensitivity, affinity, recovery), their magic traits, and the doors to
    /// the Affinity and Magic trees (not built yet).
    ///
    /// The look is Honkai Star Rail's Data Bank and Genshin's menus: navy
    /// cosmos, shiny gold, ornaments in bezier strokes, text in Google Sans
    /// (<see cref="UiText"/>): one weight, cream only, UPPERCASE for emphasis. Pass 1c: the tab's TOP ends in an arrow (asked
    /// for by the user; a fully bezier-shaped window, pass 2, was "weird").
    ///
    /// A tab's own window is a rectangle with a background, so the tab keeps
    /// that window under the picture (its top RISE + 24 below the apex) and
    /// draws the whole picture in a second, borderless window from
    /// ExtraOnGUI; the point rises above the tab rectangle, over the map.
    /// Textures in UI/ManaTab from AManaOdyssey-Dev/UI/gen_mana_tab.py, whose
    /// numbers are the ones below.
    /// </summary>
    public class ITab_ManaCore : ITab
    {
        // gen_mana_tab.py: TAB_W, TAB_H, RISE, FRAME_BAKED_TO, CORNER
        private const float W = 380f, FullH = 824f;
        private const float Rise = 64f;
        private const float FrameBakedTo = Rise + 60f;
        private const float CornerSize = 64f;
        private const float HeaderH = 100f;              // apex to the core's area: crest, title, name
        private const float CoreAreaFull = 280f;
        private const float CorePpc = 54f;
        private const int WindowId = 0x4D4F5441;         // "MOTA"

        private static readonly Color Cream = new Color(0.925f, 0.898f, 0.847f);
        private static readonly Color Muted = new Color(0.68f, 0.67f, 0.66f);
        private static readonly Color Gold = new Color(0.85f, 0.72f, 0.47f);

        private float openedAt = -1f;
        // Which page shows under the core: attunement and traits, or the casting stats (the core is drawn smaller there).
        private bool casting;
        private Pawn shownFor;
        private float pictureH = FullH;
        // A SHORT SCREEN (release tests, 2026-11-24: on 1366 x 768, on 1280 x 720 and at UI scale 1.5 on 1080p the title was
        // off the top of the screen and the tree buttons lay over all but one row): the core's area gives way down to
        // these, and when the picture is still taller than the room above the tab bar, the whole of it is drawn smaller.
        private const float MinCore = 120f, MinCastingCore = 80f;
        private float fit = 1f;
        // Where glints may twinkle this frame: x, y, size. Filled while drawing.
        private readonly List<Vector3> glints = new List<Vector3>(16);

        private static readonly Color GildDark = new Color(0.44f, 0.33f, 0.16f);
        private static readonly Color GildHi = new Color(1f, 0.94f, 0.78f);

        // The shine: one glint at a time, each in turn, and a sheen sweeping the panel now and then.
        private const float GlintEvery = 1.1f, GlintLife = 0.75f;
        private const float SheenEvery = 8f, SheenCross = 1.6f;

        public ITab_ManaCore()
        {
            size = new Vector2(W, FullH - Rise - 24f);
            labelKey = "MO_TabMana";
        }

        public override bool IsVisible
        {
            get
            {
                Pawn p = SelPawn;
                return p != null && p.RaceProps.Humanlike && p.Faction == Faction.OfPlayer && p.TryGetComp<CompManaCore>()?.IsMage == true;
            }
        }

        public override void OnOpen()
        {
            base.OnOpen();
            openedAt = -1f;
        }

        protected override void UpdateSize()
        {
            base.UpdateSize();
            // The whole picture, point included, must fit above the tab bar: on a short screen the core's area gives way.
            float room = PaneTopY - 30f - 6f;
            float least = casting ? FullH - (CastingCoreH - MinCastingCore) : FullH - (CoreAreaFull - MinCore) + TraitsExtra(SelPawn?.TryGetComp<CompManaCore>());
            pictureH = Mathf.Clamp(room, least, FullH);
            fit = Mathf.Clamp(room / pictureH, 0.4f, 1f);
            size = new Vector2(W * fit, (pictureH - Rise - 24f) * fit);
        }

        // The tab's own window: nothing in it, the picture covers it.
        protected override void FillTab() { }

        protected override void ExtraOnGUI()
        {
            if (!IsVisible) return;
            Rect own = TabRect;
            var rect = new Rect(own.x, own.yMax - pictureH, W, pictureH);
            Find.WindowStack.ImmediateWindow(WindowId, rect, WindowLayer.GameUI, DrawPicture,
                doBackground: false, absorbInputAroundWindow: false, shadowAlpha: 0f);
        }

        private void DrawPicture()
        {
            Pawn pawn = SelPawn;
            CompManaCore core = pawn?.TryGetComp<CompManaCore>();
            if (core == null || !ManaTabTex.Ready) return;
            if (pawn != shownFor) { shownFor = pawn; openedAt = -1f; }
            float now = Time.realtimeSinceStartup;
            if (openedAt < 0f) openedAt = now;
            float age = now - openedAt;
            float fade = Mathf.Clamp01(age / 0.25f);
            float H = pictureH;
            Matrix4x4 whole = GUI.matrix;

            try
            {
                // about its lower left corner, which stays on the tab bar: what is drawn stays inside the window's own rect
                if (fit < 1f) GUIUtility.ScaleAroundPivot(new Vector2(fit, fit), new Vector2(0f, H));
                // The background is baked at full height and drawn from its top: a short screen crops its foot.
                float v = H / FullH;
                GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, W, H), ManaTabTex.Background, new Rect(0f, 1f - v, 1f, v));
                DrawFrame(H);

                glints.Clear();
                glints.Add(new Vector3(W / 2f, 24f, 34f));                   // the crest's jewel
                glints.Add(new Vector3(14f, Rise + 14f, 20f));              // the shoulder gems
                glints.Add(new Vector3(W - 14f, Rise + 14f, 20f));
                glints.Add(new Vector3(19.5f, H - 19.5f, 20f));             // the bottom corner gems
                glints.Add(new Vector3(W - 19.5f, H - 19.5f, 20f));

                GUI.color = new Color(1f, 1f, 1f, fade);
                DrawHeader(pawn, core);

                // a second line of traits takes its room from the core: it lay under the tree buttons
                float coreH = Mathf.Max(MinCore, CoreAreaFull - (FullH - H) - TraitsExtra(core));
                // the Casting page's eight rows take their room from the core, and its Summons row, when shown, 32 more
                if (casting) coreH = Mathf.Clamp(CastingCoreH - (FullH - H), MinCastingCore, CastingCoreH) - (SummonLines(pawn, core).Count > 0 ? 32f : 0f);
                float y = HeaderH;
                int stage = core.StageAndThrough(out float through);
                DrawCore(new Rect(0f, y, W, coreH), stage, through, coreH / 300f, age, fade);
                y += coreH;

                DrawStageTitle(ref y, stage, fade);
                DrawRefinement(ref y, core, stage, through);
                DrawPages(ref y);
                if (casting) DrawCasting(ref y, pawn, H);
                else
                {
                    DrawAttunement(ref y, pawn, core);
                    DrawTraits(ref y, core);
                }
                DrawButtons(new Rect(28f, H - 18f - 84f, W - 56f, 84f));   // gen_mana_tab.py BTN_H; clear of the bottom corner scrolls
                DrawShine(H, age);
            }
            finally
            {
                GUI.matrix = whole;
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
            }
        }

        // -- Frame and header ---------------------------------------------------------

        private void DrawFrame(float H)
        {
            // The top (point, slopes, crest, shoulders) is baked into the background down to FrameBakedTo.
            Texture2D c = ManaTabTex.Corner;
            const float cs = CornerSize;
            GUI.DrawTextureWithTexCoords(new Rect(0f, H - cs, cs, cs), c, new Rect(0, 1, 1, -1));
            GUI.DrawTextureWithTexCoords(new Rect(W - cs, H - cs, cs, cs), c, new Rect(1, 1, -1, -1));
            GildedLine(new Rect(2.6f, FrameBakedTo, 1.9f, H - cs - FrameBakedTo), vertical: true);
            GildedLine(new Rect(W - 4.5f, FrameBakedTo, 1.9f, H - cs - FrameBakedTo), vertical: true);
            GildedLine(new Rect(cs, H - 4.5f, W - cs * 2, 1.9f), vertical: false);

            // The tab's own close button lies under the picture: this one stands in for it.
            var close = new Rect(W - 40f, 80f, 24f, 24f);
            GUI.color = Mouse.IsOver(close) ? Color.white : new Color(1f, 1f, 1f, 0.8f);
            GUI.DrawTexture(close, ManaTabTex.Close);
            GUI.color = Color.white;
            TooltipHandler.TipRegion(close, "CloseButton".Translate());
            if (Widgets.ButtonInvisible(close)) CloseTab();
        }

        // gen_mana_tab.py OGEE and SHOULDER_R: the top edge of the picture, for the sheen's clip.
        private static readonly Vector2[] Ogee = { new Vector2(0f, 0f), new Vector2(0.2f, 0.12f), new Vector2(0.45f, 0.82f), new Vector2(1f, 1f) };
        private const float ShoulderR = 16f;
        private static float[] edgeTable;

        /// <summary>
        /// The y of the picture's top edge at x (the ogee point, rounded shoulders), for a picture w wide. The
        /// Magic Tree's spell panel has the same top on another width (gen_magic_tree.py calls the tab's arrow_top).
        /// </summary>
        internal static float SilhouetteTop(float x, float w = W)
        {
            if (edgeTable == null)
            {
                // Sample the bezier finely, then read f at evenly spaced u.
                const int n = 2000;
                var us = new float[n + 1];
                var fs = new float[n + 1];
                for (int i = 0; i <= n; i++)
                {
                    float t = i / (float)n, u = 1f - t;
                    us[i] = u * u * u * Ogee[0].x + 3f * u * u * t * Ogee[1].x + 3f * u * t * t * Ogee[2].x + t * t * t * Ogee[3].x;
                    fs[i] = u * u * u * Ogee[0].y + 3f * u * u * t * Ogee[1].y + 3f * u * t * t * Ogee[2].y + t * t * t * Ogee[3].y;
                }
                edgeTable = new float[191];
                int j = 0;
                for (int k = 0; k <= 190; k++)
                {
                    float uk = k / 190f;
                    while (j < n - 1 && us[j + 1] < uk) j++;
                    float span = us[j + 1] - us[j];
                    float a = span > 1e-6f ? Mathf.Clamp01((uk - us[j]) / span) : 0f;
                    edgeTable[k] = Mathf.Lerp(fs[j], fs[j + 1], a);
                }
            }
            float d = Mathf.Abs(x - w / 2f) / (w / 2f) * 190f;
            int i0 = Mathf.Clamp(Mathf.FloorToInt(d), 0, 189);
            float y = Rise * Mathf.Lerp(edgeTable[i0], edgeTable[i0 + 1], Mathf.Clamp01(d - i0));
            // the rounded shoulders
            float side = Mathf.Min(x, w - x);
            if (side < ShoulderR)
            {
                float dx = ShoulderR - side;
                y = Mathf.Max(y, Rise + ShoulderR - Mathf.Sqrt(Mathf.Max(0f, ShoulderR * ShoulderR - dx * dx)));
            }
            return y;
        }

        /// <summary>A straight border line drawn like the baked gilding: dark under-edge, gold, a bright edge.</summary>
        private static void GildedLine(Rect r, bool vertical)
        {
            Color keep = GUI.color;
            Rect under = vertical ? new Rect(r.x + 0.55f, r.y, r.width + 0.6f, r.height) : new Rect(r.x, r.y + 0.7f, r.width, r.height + 0.6f);
            GUI.color = GildDark * keep;
            GUI.DrawTexture(under, BaseContent.WhiteTex);
            GUI.color = Gold * keep;
            GUI.DrawTexture(r, BaseContent.WhiteTex);
            GUI.color = new Color(GildHi.r, GildHi.g, GildHi.b, 0.85f * keep.a);
            GUI.DrawTexture(vertical ? new Rect(r.x, r.y, 0.7f, r.height) : new Rect(r.x, r.y, r.width, 0.7f), BaseContent.WhiteTex);
            GUI.color = keep;
        }

        /// <summary>
        /// The tab's shine, drawn over everything: glints twinkle one after another on
        /// the jewels and gems, and a soft sheen sweeps across the panel every few
        /// seconds (only under the shoulders, so it never shows on the map beside the point).
        /// </summary>
        private void DrawShine(float H, float age)
        {
            Color keep = GUI.color;
            // Glints: one starts every GlintEvery seconds, on the spots in a fixed shuffled order.
            if (glints.Count > 0)
            {
                int slot = Mathf.FloorToInt(age / GlintEvery);
                for (int back = 0; back < 2; back++)
                {
                    int n = slot - back;
                    if (n < 0) continue;
                    float u = (age - n * GlintEvery) / GlintLife;
                    if (u < 0f || u > 1f) continue;
                    Vector3 g = glints[(n * 7 + 3) % glints.Count];
                    float k = Mathf.Sin(u * Mathf.PI);
                    float size = g.z * (0.55f + 0.45f * k) * 1.6f;
                    GUI.color = new Color(1f, 1f, 1f, k * keep.a);
                    Matrix4x4 m = GUI.matrix;
                    GUIUtility.RotateAroundPivot(u * 25f, new Vector2(g.x, g.y));
                    GUI.DrawTexture(new Rect(g.x - size / 2f, g.y - size / 2f, size, size), ManaTabTex.Glint);
                    GUI.matrix = m;
                }
            }
            // Sheen: a tilted band of light crossing the WHOLE tab, point included, and
            // nothing outside it. IMGUI clips only to rectangles, so the band is drawn in
            // 2 px columns, each clipped from the silhouette's edge down; only the
            // columns the band crosses, and only while it crosses (1.6 s in 8).
            float t = (age % SheenEvery) / SheenCross;
            if (t < 1f && age > 1f)
            {
                const float tilt = 18f, half = 70f, step = 2f;
                float bandH = H * 1.3f;
                var c = new Vector2(Mathf.Lerp(-220f, W + 220f, t), H / 2f);
                float slant = Mathf.Tan(tilt * Mathf.Deg2Rad) * bandH / 2f;
                float x0 = Mathf.Max(0f, c.x - half - slant - 4f), x1 = Mathf.Min(W, c.x + half + slant + 4f);
                GUI.color = new Color(1f, 1f, 1f, 0.07f * Mathf.Sin(t * Mathf.PI) * keep.a);
                for (float cx = Mathf.Floor(x0 / step) * step; cx < x1; cx += step)
                {
                    float top = SilhouetteTop(cx + step / 2f) + 0.5f;
                    var column = new Rect(cx, top, step, H - top);
                    GUI.BeginGroup(column);
                    var pivot = new Vector2(c.x - column.x, c.y - column.y);
                    Matrix4x4 m = GUI.matrix;
                    GUIUtility.RotateAroundPivot(tilt, pivot);
                    GUI.DrawTexture(new Rect(pivot.x - half, pivot.y - bandH / 2f, half * 2f, bandH), ManaTabTex.Sheen);
                    GUI.matrix = m;
                    GUI.EndGroup();
                }
            }
            GUI.color = keep;
        }

        private void DrawHeader(Pawn pawn, CompManaCore core)
        {
            UiText.Title(new Rect(0f, 50f, W, 30f), "MO_Mana_Title".Translate(), UiText.Heading, Cream);
            UiText.Label(new Rect(0f, 78f, W, 20f), pawn.LabelShortCap, UiText.Small, Muted, TextAnchor.MiddleCenter);

            if (!Prefs.DevMode) return;
            // DEV: walk the core through its stages, roll it again.
            Text.Font = GameFont.Tiny;
            var minus = new Rect(14f, 100f, 24f, 20f);
            var plus = new Rect(40f, 100f, 24f, 20f);
            var roll = new Rect(66f, 100f, 40f, 20f);
            if (Widgets.ButtonText(minus, "-")) core.DevSetStage(core.Stage - 1);
            if (Widgets.ButtonText(plus, "+")) core.DevSetStage(core.Stage + 1);
            if (Widgets.ButtonText(roll, "MO_Mana_DevReroll".Translate())) core.DevReroll();
            TooltipHandler.TipRegion(new Rect(minus.x, minus.y, 92f, 20f), "MO_Mana_DevTip".Translate());
            Text.Font = GameFont.Small;
        }

        // -- The core -----------------------------------------------------------------------

        private void DrawCore(Rect area, int stage, float through, float s, float age, float fade)
        {
            Vector2 c = area.center;
            float astro = 300f * s;
            var astroRect = new Rect(c.x - astro / 2f, c.y - astro / 2f, astro, astro);
            Color keepColor = GUI.color;
            Matrix4x4 keep = GUI.matrix;
            // The outer ring turns, slowly: one turn in three minutes.
            GUIUtility.RotateAroundPivot(age * 2f, c);
            GUI.DrawTexture(astroRect, ManaTabTex.AstrolabeOuter);
            GUI.matrix = keep;
            GUI.DrawTexture(astroRect, ManaTabTex.Astrolabe);
            GUI.color = keepColor;

            VfxDef def = DefDatabase<VfxDef>.GetNamedSilentFail("MO_ManaCore");
            if (def == null) return;
            int band = CoreStage.Band(stage);
            float ppc = CorePpc * (s / 0.9333f) * (1f + 0.035f * band);
            VfxGui.Draw(def, c, ppc, age, CoreStage.BandLevel[band], 7u,
                CoreColors.ForStage(stage, through), CoreColors.Reference, fade);

            var hit = new Rect(c.x - 60f * s, c.y - 60f * s, 120f * s, 120f * s);
            TooltipHandler.TipRegion(hit, "MO_Core_Tip".Translate(CompManaCore.FullHoursADay.Named("HOURS"), CompManaCore.MeditationRegenFactor.Named("REGEN")));
        }

        private void DrawStageTitle(ref float y, int stage, float fade)
        {
            // The core shows its colour; the title does not repeat it.
            UiText.Title(new Rect(0f, y, W, 30f), "MO_Core_Title".Translate(CoreStage.Label(stage).Named("STAGE")), UiText.Heading, Cream);
            GUI.DrawTexture(new Rect(20f, y + 29f, 340f, 18f), ManaTabTex.Divider);
            glints.Add(new Vector3(W / 2f, y + 38f, 18f));
            y += 52f;
        }

        private void DrawRefinement(ref float y, CompManaCore core, int stage, float through)
        {
            bool peak = stage >= CoreStage.Count - 1 && through >= 1f;
            UiText.Label(new Rect(22f, y, 200f, 22f), "MO_Core_Refinement".Translate(), UiText.Small, Cream);
            string right = peak
                ? "MO_Core_Peak".Translate().ToString()
                : "MO_Core_StageOf".Translate((stage + 1).Named("N"), CoreStage.Count.Named("COUNT"), through.ToStringPercent("0").Named("PCT")).ToString();
            UiText.Label(new Rect(140f, y, W - 162f, 22f), right, UiText.Small, Cream, TextAnchor.MiddleRight);
            y += 22f;

            var bar = new Rect(20f, y, 340f, 18f);                      // gen_mana_tab.py BAR_W, BAR_H, BAR_IN
            glints.Add(new Vector3(bar.x + 12.5f, bar.center.y, 18f));
            glints.Add(new Vector3(bar.xMax - 12.5f, bar.center.y, 18f));
            var inner = new Rect(bar.x + 14f, bar.y + 6f, bar.width - 28f, bar.height - 12f);
            GUI.DrawTexture(bar, ManaTabTex.RefineFrame);
            if (through > 0f)
                GUI.DrawTextureWithTexCoords(new Rect(inner.x, inner.y, inner.width * through, inner.height), ManaTabTex.RefineFill, new Rect(0, 0, through, 1));
            y += 22f;

            float left = CoreStage.HoursFor(stage) * (1f - through) / Mathf.Max(0.05f, core.RefineRate);
            string line = core.Meditating
                ? "MO_Core_MeditatingNow".Translate(core.RefineRate.ToString("0.##").Named("RATE")).ToString()
                : "MO_Core_Meditated".Translate(core.Refined.ToString("0.#").Named("HOURS")).ToString();
            if (!peak) line += "  " + "MO_Core_Next".Translate(left.ToString("0.#").Named("HOURS")).ToString();
            UiText.Label(new Rect(22f, y, W - 44f, 18f), line, UiText.Tiny, Muted);
            y += 24f;
        }

        // -- Attunement rows -----------------------------------------------------------------

        private void DrawAttunement(ref float y, Pawn pawn, CompManaCore core)
        {
            CompManaCast cast = pawn.TryGetComp<CompManaCast>();
            if (cast != null)
                Row(ref y, "MO_Mana_RowMana".Translate(), Mathf.FloorToInt(cast.Mana) + " / " + Mathf.RoundToInt(cast.MaxMana), Cream,
                    "MO_Mana_RowManaTip".Translate());
            float sens = core.Sensitivity;
            Row(ref y, "MO_Mana_RowSensitivity".Translate(), CompManaCore.SensitivityLabel(sens) + "  " + sens.ToString("0.00"), Cream,
                "MO_Mana_RowSensitivityTip".Translate());
            Affinities.Info? aff = Affinities.Get(core.Affinity);
            if (aff.HasValue)
                Row(ref y, "MO_Mana_RowAffinity".Translate(), Affinities.Label(aff.Value.key) + "  ·  " + Affinities.KindText(aff.Value),
                    Cream, "MO_Mana_RowAffinityTip".Translate(), aff.Value.color);
            else
                Row(ref y, "MO_Mana_RowAffinity".Translate(), "MO_Mana_NoAffinity".Translate(), Muted, "MO_Mana_RowAffinityTip".Translate());
            Row(ref y, "MO_Mana_RowRecovery".Translate(), "MO_Mana_PerSecond".Translate(core.RegenPerSecond.ToString("0.##").Named("N")), Cream,
                "MO_Mana_RowRecoveryTip".Translate());
            y += 6f;
        }

        private const float CastingCoreH = 200f;       // the core's height on the Casting page, as on a short screen

        // The two pages under the core: the Magic Tree panel's pill switch (its bed and gold thumb), the thumb sliding
        // under the page shown, its name in ink on the gold, the other in cream.
        private static readonly Color Ink = new Color(59f / 255f, 67f / 255f, 84f / 255f);
        private float pageAt = -10f;

        private void DrawPages(ref float y)
        {
            const float w = 280f, h = 30f;
            var bed = new Rect((W - w) / 2f, y + 1f, w, h);
            Pill(bed, ManaTabTex.Tabs, 25f / 380f);                      // UI/MagicTree/Tabs.png: 380 x 50, caps half its height
            float half = (w - 8f) / 2f;
            float t = Mathf.Clamp01((Time.realtimeSinceStartup - pageAt) / 0.25f);
            t = 1f - (1f - t) * (1f - t) * (1f - t);
            float at = Mathf.Lerp(casting ? 0f : half, casting ? half : 0f, t);
            Pill(new Rect(bed.x + 4f + at, bed.y + 3f, half, h - 6f), ManaTabTex.TabsThumb, 21f / 188f);   // TabsThumb.png: 188 x 42
            var ra = new Rect(bed.x, bed.y, w / 2f, h);
            var rb = new Rect(bed.x + w / 2f, bed.y, w / 2f, h);
            if (casting && Mouse.IsOver(ra)) Widgets.DrawBoxSolid(ra.ContractedBy(6f, 6f), new Color(1f, 1f, 1f, 0.05f));
            if (!casting && Mouse.IsOver(rb)) Widgets.DrawBoxSolid(rb.ContractedBy(6f, 6f), new Color(1f, 1f, 1f, 0.05f));
            UiText.Label(ra, "MO_Mana_Attunement".Translate(), UiText.Small, casting ? Cream : Ink, TextAnchor.MiddleCenter, caps: true);
            UiText.Label(rb, "MO_Mana_Casting".Translate(), UiText.Small, casting ? Ink : Cream, TextAnchor.MiddleCenter, caps: true);
            if (Widgets.ButtonInvisible(ra) && casting) { casting = false; pageAt = Time.realtimeSinceStartup; }
            if (Widgets.ButtonInvisible(rb) && !casting) { casting = true; pageAt = Time.realtimeSinceStartup; }
            y += h + 6f;
        }

        // A pill in three pieces, so its round ends stay round at any width: each end as wide as half its height.
        private static void Pill(Rect r, Texture2D t, float capU)
        {
            if (t == null) return;
            float cap = r.height / 2f;
            GUI.DrawTextureWithTexCoords(new Rect(r.x, r.y, cap, r.height), t, new Rect(0f, 0f, capU, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(r.x + cap, r.y, r.width - cap * 2f, r.height), t, new Rect(capU, 0f, 1f - capU * 2f, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(r.xMax - cap, r.y, cap, r.height), t, new Rect(1f - capU, 0f, capU, 1f));
        }

        // -- The casting stats ------------------------------------------------------------------

        // Made when first drawn: the tab is built while Defs load, before the DefOf fields are filled.
        private static StatDef[] castingStats;
        private static StatDef[] CastingStats => castingStats ?? (castingStats = new[]
        {
            MagicStatDefOf.MO_CastSpeed, MagicStatDefOf.MO_SpellPotency, MagicStatDefOf.MO_MagicDamage, MagicStatDefOf.MO_CastRange,
            MagicStatDefOf.MO_ManaCostFactor, MagicStatDefOf.MO_CooldownFactor, MagicStatDefOf.MO_ManaReserve, MagicStatDefOf.MO_ManaRegen,
        });

        // A row a stat, its value as the info card writes it; the tooltip is the game's own breakdown (core, gear, hediffs).
        private void DrawCasting(ref float y, Pawn pawn, float H)
        {
            foreach (StatDef stat in CastingStats)
            {
                if (stat == null) continue;
                float v = MagicStatDefOf.Of(pawn, stat);
                StatDef st = stat;
                Row(ref y, stat.LabelCap, stat.ValueToString(v, ToStringNumberSense.Absolute), Cream, null,
                    lazyTip: () => st.description + "\n\n" + st.Worker.GetExplanationFull(StatRequest.For(pawn), ToStringNumberSense.Absolute, v),
                    tipId: st.shortHash);
            }
            // Summons (the user, 2026-11-16: "how can we see the summon limit ? we should add it to the mana tab"): what the
            // mage keeps now against what they may keep, all summon spells together; each spell's own in the tooltip.
            List<(string label, int now, int max)> lines = SummonLines(pawn, pawn.TryGetComp<CompManaCore>());
            if (lines.Count == 0) return;
            int now = 0, max = 0;
            foreach (var l in lines) { now += l.now; max += l.max; }
            Row(ref y, "MO_Mana_RowSummons".Translate(), now + " / " + max, Cream, null, lazyTip: () =>
            {
                var sb = new System.Text.StringBuilder("MO_Mana_RowSummonsTip".Translate().ToString()).Append("\n");
                foreach (var l in lines) sb.Append("\n").Append(l.label).Append(": ").Append(l.now).Append(" / ").Append(l.max);
                return sb.ToString();
            }, tipId: 0x53554D);
        }

        // Each summon spell the mage knows keeps its own number of what it makes (past it the oldest leaves): its base, more
        // with potency and the Kept bonuses (tree, level 5), as SpellEffect_Summon/_Spirit/_Spawn count it; and a Death
        // mage's soldiers (Arise) against their cap. Worked out at most twice a second.
        private List<(string label, int now, int max)> summonLines = new List<(string, int, int)>();
        private Pawn summonFor;
        private float summonAt = -10f;

        private List<(string label, int now, int max)> SummonLines(Pawn pawn, CompManaCore core)
        {
            float t = Time.realtimeSinceStartup;
            if (pawn == summonFor && t - summonAt < 0.5f) return summonLines;
            summonFor = pawn;
            summonAt = t;
            summonLines.Clear();
            if (core == null || !core.IsMage) return summonLines;
            CompManaCast cast = pawn.TryGetComp<CompManaCast>();
            bool soldiers = false;
            foreach (SpellDef s in core.KnownSpells())
            {
                if (s.cast?.effects == null) continue;
                foreach (SpellEffect e in s.cast.effects)
                {
                    ThingDef made;
                    int baseMax;
                    if (e is SpellEffect_Summon su && su.kind != null) { made = su.kind.race; baseMax = su.limit > 0 ? su.limit : su.count; }
                    else if (e is SpellEffect_Spirit sp && sp.thing != null && sp.limit > 0) { made = sp.thing; baseMax = sp.limit; }
                    else if (e is SpellEffect_Spawn sw && sw.thing != null && sw.limit > 0) { made = sw.thing; baseMax = sw.limit; }
                    else { if (e is SpellEffect_Raise r && r.bound) soldiers = true; continue; }
                    SpellContext ctx = ManaCastUtility.ContextFor(pawn, s);
                    int max = baseMax + SpellEffect_Spawn.ExtraCount(ctx.potency) + Mathf.RoundToInt(ctx.Passive(PassiveStat.Kept));
                    summonLines.Add((s.LabelCap.ToString(), cast?.KeptOf(made) ?? 0, max));
                    break;
                }
            }
            if (soldiers && CompDeathMagic.Of(pawn) is CompDeathMagic d)
                summonLines.Add(("MO_Mana_RowSoldiers".Translate().ToString(), d.SoldierCount, DeathMagic.SoldierCap(pawn)));
            return summonLines;
        }

        private void Section(ref float y, string title)
        {
            GUI.DrawTexture(new Rect(18f, y + 1f, 22f, 22f), ManaTabTex.SectionStar);
            UiText.Label(new Rect(44f, y + 1f, 280f, 22f), title, UiText.Small, Cream, TextAnchor.MiddleLeft, caps: true);
            y += 26f;
        }

        private void Row(ref float y, string label, string value, Color valueColor, string tip, Color? dot = null, System.Func<string> lazyTip = null, int tipId = 0)
        {
            var r = new Rect(20f, y, 340f, 30f);                        // gen_mana_tab.py ROW_W, ROW_H
            var text = new Rect(r.x, r.y, r.width, r.height - 4f);       // above the rule
            GUI.DrawTexture(r, ManaTabTex.Row);
            if (Mouse.IsOver(r)) Widgets.DrawBoxSolid(text.ContractedBy(6f, 2f), new Color(1f, 1f, 1f, 0.04f));
            UiText.Label(new Rect(text.x + 16f, text.y, 170f, text.height), label, UiText.Small, Muted);
            UiText.Label(new Rect(text.x + 150f, text.y, text.width - 166f, text.height), value, UiText.Small, valueColor, TextAnchor.MiddleRight);
            if (dot.HasValue)
            {
                float vw = UiText.Width(value, UiText.Small);
                Color keep = GUI.color;
                GUI.color = dot.Value;
                GUI.DrawTexture(new Rect(text.xMax - 16f - vw - 15f, text.center.y - 4.5f, 9f, 9f), ManaTabTex.Dot);
                GUI.color = keep;
            }
            if (lazyTip != null) TooltipHandler.TipRegion(r, new TipSignal(lazyTip, 0x4D4F5300 + tipId));
            else TooltipHandler.TipRegion(r, tip);
            y += 32f;
        }

        // -- Traits ---------------------------------------------------------------------------

        // The height the traits take past their first line (the chips wrap as DrawTraits lays them).
        private static float TraitsExtra(CompManaCore core)
        {
            List<MagicTraitDef> traits = core?.Traits;
            if (traits == null || traits.Count < 2) return 0f;
            int rows = 1;
            float x = 20f;
            foreach (MagicTraitDef t in traits)
            {
                float w = UiText.Width(t.LabelCap, UiText.Small) + 34f;
                if (x + w > W - 20f) { x = 20f; rows++; }
                x += w + 8f;
            }
            return (rows - 1) * 32f;
        }

        private void DrawTraits(ref float y, CompManaCore core)
        {
            Section(ref y, "MO_Mana_Traits".Translate());
            List<MagicTraitDef> traits = core.Traits;
            if (traits.Count == 0)
            {
                UiText.Label(new Rect(24f, y + 2f, 300f, 22f), "MO_Mana_NoTraits".Translate(), UiText.Small, Muted);
                y += 30f;
                return;
            }
            float x = 20f;
            foreach (MagicTraitDef t in traits)
            {
                string label = t.LabelCap;
                float w = UiText.Width(label, UiText.Small) + 34f;
                if (x + w > W - 20f) { x = 20f; y += 32f; }
                var r = new Rect(x, y, w, 26f);                         // gen_mana_tab.py CHIP_H
                Chip(r, t.negative ? ManaTabTex.ChipBad : ManaTabTex.Chip);
                UiText.Label(r, label, UiText.Small, Cream, TextAnchor.MiddleCenter);
                if (Mouse.IsOver(r)) Widgets.DrawBoxSolid(r.ContractedBy(2f), new Color(1f, 1f, 1f, 0.05f));
                TooltipHandler.TipRegion(r, t.description);
                x += w + 8f;
            }
            y += 32f;
        }

        private static void Chip(Rect r, Texture2D t)
        {
            const float cap = 13f;                    // a quarter of the 52-wide chip
            GUI.DrawTextureWithTexCoords(new Rect(r.x, r.y, cap, r.height), t, new Rect(0f, 0f, 0.25f, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(r.x + cap, r.y, r.width - cap * 2f, r.height), t, new Rect(0.25f, 0f, 0.5f, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(r.xMax - cap, r.y, cap, r.height), t, new Rect(0.75f, 0f, 0.25f, 1f));
        }

        // -- The trees ------------------------------------------------------------------------

        private void DrawButtons(Rect r)
        {
            float w = (r.width - 12f) / 2f;
            Pawn pawn = SelPawn;
            // The Affinity tree's door: the last affinity tree of theirs opened (its GRIMOIRE pill leads on to every other);
            // with no affinity, the Grimoire itself.
            string own = pawn?.TryGetComp<CompManaCore>()?.TreeToOpen;
            TreeButton(new Rect(r.x, r.y, w, r.height), ManaTabTex.IconAffinityTree, "MO_Mana_AffinityTree".Translate(),
                own != null ? () => Window_MagicTree.Open(pawn, own) : (System.Action)(() => Window_Grimoire.Open(pawn)),
                own != null ? "MO_Mana_AffinityTreeOpen".Translate(AffinityBook.Get(own)?.label ?? own) : "MO_Mana_GrimoireOpen".Translate());
            TreeButton(new Rect(r.x + w + 12f, r.y, w, r.height), ManaTabTex.IconMagicTree, "MO_Mana_MagicTree".Translate(),
                () => Window_MagicTree.Open(pawn), "MO_Mana_TreeOpen".Translate());
            glints.Add(new Vector3(r.x + w / 2f, r.yMax - 1.3f, 16f));
            glints.Add(new Vector3(r.x + w + 12f + w / 2f, r.yMax - 1.3f, 16f));
        }

        /// <summary>The door to a tree. One that is not built yet (no `open`) is drawn and does not open.</summary>
        private static void TreeButton(Rect r, Texture2D icon, string label, System.Action open, string tip = null)
        {
            bool over = Mouse.IsOver(r);
            GUI.DrawTexture(r, over ? ManaTabTex.ButtonHover : ManaTabTex.Button);
            Color keep = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, (over ? 1f : 0.9f) * keep.a);
            // The icon in the medallion at the top centre (gen_mana_tab.py BTN_MED), the label under it.
            GUI.DrawTexture(new Rect(r.center.x - 18f, r.y + 14f, 36f, 36f), icon);
            GUI.color = keep;
            UiText.Label(new Rect(r.x + 10f, r.y + 56f, r.width - 20f, 20f), label, UiText.Small, over ? Color.white : Cream, TextAnchor.MiddleCenter, caps: true);
            if (open != null)
            {
                TooltipHandler.TipRegion(r, tip ?? "MO_Mana_TreeOpen".Translate());
                if (Widgets.ButtonInvisible(r)) open();
                return;
            }
            TooltipHandler.TipRegion(r, "MO_Mana_TreeSoon".Translate(label.Named("TREE")));
            if (Widgets.ButtonInvisible(r))
                Messages.Message("MO_Mana_TreeSoon".Translate(label.Named("TREE")), MessageTypeDefOf.RejectInput, false);
        }
    }

    /// <summary>The Mana tab's textures, read from UI/ManaTab/ uncompressed. About 6 MB.</summary>
    [StaticConstructorOnStartup]
    public static class ManaTabTex
    {
        public static readonly Texture2D Background, Corner, Close, Astrolabe, AstrolabeOuter, Divider, SectionStar, Row,
            RefineFrame, RefineFill, Chip, ChipBad, Glint, Sheen, Button, ButtonHover, IconAffinityTree, IconMagicTree, Dot,
            Tabs, TabsThumb;      // the page switch: the Magic Tree panel's own pill tabs
        public static readonly bool Ready;

        static ManaTabTex()
        {
            Background = UiTex.Load("ManaTab", "TabBackground");
            Corner = UiTex.Load("ManaTab", "FrameCorner");
            Close = UiTex.Load("ManaTab", "Close");
            Astrolabe = UiTex.Load("ManaTab", "Astrolabe");
            AstrolabeOuter = UiTex.Load("ManaTab", "AstrolabeOuter");
            Divider = UiTex.Load("ManaTab", "Divider");
            SectionStar = UiTex.Load("ManaTab", "SectionStar");
            Row = UiTex.Load("ManaTab", "RowBack");
            RefineFrame = UiTex.Load("ManaTab", "RefineFrame");
            RefineFill = UiTex.Load("ManaTab", "RefineFill");
            Chip = UiTex.Load("ManaTab", "Chip");
            ChipBad = UiTex.Load("ManaTab", "ChipBad");
            Glint = UiTex.Load("ManaTab", "Glint");
            Sheen = UiTex.Load("ManaTab", "Sheen");
            Button = UiTex.Load("ManaTab", "Button");
            ButtonHover = UiTex.Load("ManaTab", "ButtonHover");
            IconAffinityTree = UiTex.Load("ManaTab", "IconAffinityTree");
            IconMagicTree = UiTex.Load("ManaTab", "IconMagicTree");
            Dot = UiTex.Load("ManaTab", "Dot");
            Tabs = UiTex.Load("MagicTree", "Tabs");
            TabsThumb = UiTex.Load("MagicTree", "TabsThumb");
            Ready = Background != null && Corner != null && Close != null && Astrolabe != null && AstrolabeOuter != null && Divider != null
                && SectionStar != null && Row != null && RefineFrame != null && RefineFill != null && Chip != null && ChipBad != null && Glint != null && Sheen != null
                && Button != null && ButtonHover != null && IconAffinityTree != null && IconMagicTree != null && Dot != null;
        }
    }

    /// <summary>Reads a UI texture the mod ships outside Textures/, uncompressed.</summary>
    public static class UiTex
    {
        public static string PathOf(string folder, string name)
        {
            ModContentPack pack = ManaOdysseyMod.Pack;
            return pack == null ? null : Path.Combine(pack.RootDir, "UI", folder, name + ".png");
        }

        /// <summary>A PNG's width, from its header, without reading the picture.</summary>
        public static int PngWidth(string path)
        {
            try
            {
                using (FileStream f = File.OpenRead(path))
                {
                    var b = new byte[24];
                    if (f.Read(b, 0, 24) < 24) return 0;
                    return (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
                }
            }
            catch (System.Exception e) when (e is IOException || e is System.UnauthorizedAccessException)
            {
                return 0;
            }
        }

        /// <param name="quiet">A file that may well not be there (a smaller bake, a spell with no picture): no error.</param>
        public static Texture2D Load(string folder, string name, bool quiet = false)
        {
            ModContentPack pack = ManaOdysseyMod.Pack;
            if (pack == null) return null;
            string path = Path.Combine(pack.RootDir, "UI", folder, name + ".png");
            if (!File.Exists(path))
            {
                if (!quiet) Log.Error($"{ManaOdysseyMod.LogPrefix} UI texture not found at {path}.");
                return null;
            }
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
            if (!t.LoadImage(File.ReadAllBytes(path)))
            {
                Log.Error($"{ManaOdysseyMod.LogPrefix} could not decode {path}.");
                Object.Destroy(t);
                return null;
            }
            t.name = "MO_" + name;
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            t.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return t;
        }
    }
}
