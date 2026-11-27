using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ManaOdyssey
{
    /// <summary>
    /// The SHADOW KEEP's button (the user's design, 2026-11-13): a LEFT click, then one of the mage's soldiers, takes
    /// them into the keep; a RIGHT click opens the keep, each soldier in it with a Summon button. Given by CompDeathMagic
    /// to a mage who has learned Shadow Keep, drawn as every spell button is (SpellButton).
    /// </summary>
    public class Command_ShadowKeep : Command_Spell
    {
        private static SpellDef keepSpell;
        public static SpellDef Spell => keepSpell ?? (keepSpell = DefDatabase<SpellDef>.GetNamedSilentFail("MO_Spell_Death_ShadowKeep"));

        private static readonly Dictionary<string, SpellDef> keeps = new Dictionary<string, SpellDef>();

        /// <summary>The Shadow Keep the mage has learned, Death's or a divergent's (MO_Spell_Monarch_ShadowKeep), or null.</summary>
        public static SpellDef SpellOf(Core.CompManaCore core)
        {
            if (core == null || !core.IsMage) return null;
            foreach (string k in core.AttunedAffinities)
            {
                if (!DeathMagic.IsDeath(k)) continue;
                if (!keeps.TryGetValue(k, out SpellDef s)) keeps[k] = s = DefDatabase<SpellDef>.GetNamedSilentFail("MO_Spell_" + k + "_ShadowKeep");
                if (s != null && core.LevelOf(s) > 0) return s;
            }
            return null;
        }

        /// <summary>An army of its own instead of the mage's: the Black Standard's (Artefacts), with its own cap.</summary>
        public CompDeathMagic army;
        public int armyCap;

        public static Command_ShadowKeep For(Pawn mage, SpellDef spell, CompDeathMagic army = null, int armyCap = 0)
        {
            var c = new Command_ShadowKeep
            {
                army = army,
                armyCap = armyCap,
                pawn = mage,
                spell = spell,
                defaultLabel = spell.label,
                defaultDesc = "MO_Keep_GizmoDesc".Translate(spell.LabelCap.Named("SPELL"), (spell.description ?? "").Named("DESCRIPTION")),
                icon = Hud.SpellIcons.For(spell),
                groupable = false,
            };
            c.looksOnly = c.BeginStore;
            return c;
        }

        private void BeginStore()
        {
            CompDeathMagic d = army ?? CompDeathMagic.Of(pawn);
            if (d == null || !pawn.Spawned) return;
            if (!d.Soldiers.Any(p => p.Spawned && p.Map == pawn.Map))
            {
                Messages.Message("MO_Keep_NoSoldiers".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }
            var parms = new TargetingParameters
            {
                canTargetPawns = true,
                canTargetBuildings = false,
                canTargetItems = false,
                canTargetLocations = false,
                mapObjectTargetsMustBeAutoAttackable = false,
                validator = t => t.Thing is Pawn p && d.IsSoldier(p) && p.Spawned,
            };
            Find.Targeter.BeginTargeting(parms, t => { if (t.Thing is Pawn p) DeathMagic.Store(pawn, p, army); });
        }

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 1 && Mouse.IsOver(new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), 75f)))
            {
                e.Use();
                Hud.Window_ShadowKeep.Open(pawn, army, armyCap);
                return new GizmoResult(GizmoState.Clear);
            }
            return base.GizmoOnGUI(topLeft, maxWidth, parms);
        }
    }
}

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// THE SHADOW KEEP's window: the approved page (VfxForge/studio/shadow_keep.html) drawn by hand, the Magic Tree's
    /// panel turned black (UI/ShadowKeep, baked by AManaOdyssey-Dev/UI/gen_shadow_keep.py). The panel is 456 x 900
    /// logical pixels, scaled as the other screens are (s = the screen over 1920 x 1080), in the middle of the screen.
    /// Each soldier in the keep has a row: their shadow, name, what they were, health, and a Summon button.
    /// </summary>
    public class Window_ShadowKeep : Window
    {
        private const float DesignW = 1920f, DesignH = 1080f, PW = 456f, PH = 900f;
        private const float ListX = 28f, ListY = 266f, ListW = 400f, ListH = 532f, RowH = 92f, RowGap = 8f;

        private static readonly Color Cream = new Color(0.925f, 0.898f, 0.847f);
        private static readonly Color Muted = new Color(0.66f, 0.64f, 0.6f);
        private static readonly Color GoldHi = new Color(0.94f, 0.85f, 0.63f);
        private static readonly Color Soul = new Color(0.957f, 0.969f, 1f);
        private static readonly Color Ink = new Color(0.11f, 0.1f, 0.09f);

        private readonly Pawn mage;
        private float s = 1f, ox, oy, ui = 1f, scroll;
        private Vector2 mouse;
        private string toast;
        private float toastAt = -99f, openedAt;
        private static KeepTex tex;

        private sealed class KeepTex
        {
            public readonly Texture2D Panel, Row, Purse, Toast, FaceDisc, FaceRing, Learn, LearnHover, LearnOff, Divider, Close, CloseHover;
            public bool Ready => Panel != null && Row != null && Purse != null && Learn != null && FaceDisc != null && FaceRing != null;

            public KeepTex()
            {
                Panel = UiTex.Load("ShadowKeep", "Panel");
                Row = UiTex.Load("ShadowKeep", "Row");
                Purse = UiTex.Load("ShadowKeep", "Purse");
                Toast = UiTex.Load("ShadowKeep", "Toast");
                FaceDisc = UiTex.Load("ShadowKeep", "FaceDisc");
                FaceRing = UiTex.Load("ShadowKeep", "FaceRing");
                Learn = UiTex.Load("MagicTree", "Learn");
                LearnHover = UiTex.Load("MagicTree", "LearnHover");
                LearnOff = UiTex.Load("MagicTree", "LearnOff");
                Divider = UiTex.Load("MagicTree", "Divider");
                Close = UiTex.Load("MagicTree", "Close");
                CloseHover = UiTex.Load("MagicTree", "CloseHover");
            }
        }

        public static void Open(Pawn mage, CompDeathMagic army = null, int armyCap = 0)
        {
            if (mage == null || (army ?? CompDeathMagic.Of(mage)) == null) return;
            if (tex == null) tex = new KeepTex();
            if (!tex.Ready) return;   // the missing file is named in the log by UiTex
            Find.WindowStack.Add(new Window_ShadowKeep(mage) { army = army, armyCap = armyCap });
        }

        private Window_ShadowKeep(Pawn mage)
        {
            this.mage = mage;
            layer = WindowLayer.Dialog;
            doWindowBackground = false;
            drawShadow = false;
            doCloseX = false;
            doCloseButton = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            absorbInputAroundWindow = true;
            preventCameraMotion = false;
            onlyOneOfTypeAllowed = true;
            draggable = false;
            resizeable = false;
            soundAppear = SoundDefOf.TabOpen;
            soundClose = SoundDefOf.TabClose;
        }

        public override Vector2 InitialSize => new Vector2(UI.screenWidth, UI.screenHeight);
        protected override float Margin => 0f;

        public override void PreOpen()
        {
            base.PreOpen();
            openedAt = Time.realtimeSinceStartup;
        }

        private void Measure()
        {
            s = Mathf.Max(0.05f, Mathf.Min(UI.screenWidth / DesignW, UI.screenHeight / DesignH));
            ox = (UI.screenWidth - PW * s) / 2f;
            oy = (UI.screenHeight - PH * s) / 2f;
        }

        public override void WindowUpdate()
        {
            base.WindowUpdate();
            windowRect = new Rect(0f, 0f, UI.screenWidth, UI.screenHeight);
        }

        public override void DoWindowContents(Rect inRect)
        {
            Measure();
            Event ev = Event.current;
            mouse = new Vector2((ev.mousePosition.x - ox) / s, (ev.mousePosition.y - oy) / s);
            ui = Mathf.Max(0.01f, Mathf.Abs(GUI.matrix.m00));
            try
            {
                if (ev.type == EventType.Repaint) Draw();
                else if (ev.type == EventType.MouseDown && ev.button == 0) { Click(); ev.Use(); }
                else if (ev.type == EventType.ScrollWheel) { scroll += ev.delta.y * 24f; ev.Use(); }
            }
            catch (Exception e)
            {
                Log.Error($"{ManaOdysseyMod.LogPrefix} the Shadow Keep could not be drawn and was closed: {e}");
                Close(false);
            }
            finally
            {
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
            }
        }

        // ── Who is where ────────────────────────────────────────────────────

        private CompDeathMagic army;
        private int armyCap;
        private CompDeathMagic Keep => army ?? CompDeathMagic.Of(mage);

        private List<Pawn> Kept()
        {
            var list = new List<Pawn>();
            CompDeathMagic d = Keep;
            if (d == null) return list;
            for (int i = 0; i < d.Keep.Count; i++) if (d.Keep[i] != null && !d.Keep[i].Dead) list.Add(d.Keep[i]);
            return list;
        }

        private float MaxScroll(int rows) => Mathf.Max(0f, rows * (RowH + RowGap) - RowGap - ListH);

        private static bool Over(Vector2 m, float x, float y, float w, float h) => m.x >= x && m.x < x + w && m.y >= y && m.y < y + h;

        private static Rect SummonAt(float rowY) => new Rect(ListX + ListW - 24f - 108f, rowY + 12f, 108f, 36f);

        // Under Summon: let the soldier go for good (2026-11-17, the user: "there is no way to cancel a rise").
        private static Rect DismissAt(float rowY) => new Rect(ListX + ListW - 24f - 108f, rowY + 54f, 108f, 26f);

        private void Click()
        {
            if (Over(mouse, 396f, 62f, 34f, 34f) || !Over(mouse, 0f, 0f, PW, PH)) { Close(); return; }
            List<Pawn> kept = Kept();
            if (!Over(mouse, ListX, ListY, ListW, ListH)) return;
            for (int i = 0; i < kept.Count; i++)
            {
                Pawn soldier = kept[i];
                if (DismissAt(ListY + i * (RowH + RowGap) - scroll).Contains(mouse))
                {
                    SoundDefOf.Click.PlayOneShotOnCamera();
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                        "MO_Keep_DismissConfirm".Translate(soldier.LabelShortCap.Named("PAWN")),
                        () =>
                        {
                            DeathMagic.Dismiss(mage, soldier, army);
                            toast = "MO_Keep_Dismissed".Translate(soldier.LabelShortCap.Named("PAWN"));
                            toastAt = Time.realtimeSinceStartup;
                        }, destructive: true));
                    return;
                }
                Rect b = SummonAt(ListY + i * (RowH + RowGap) - scroll);
                if (!b.Contains(mouse) || !mage.Spawned) continue;
                if (DeathMagic.Summon(mage, kept[i], army))
                {
                    SoundDefOf.Click.PlayOneShotOnCamera();
                    toast = "MO_Keep_Rises".Translate(kept[i].LabelShortCap.Named("PAWN"), mage.LabelShortCap.Named("MAGE"));
                    toastAt = Time.realtimeSinceStartup;
                }
                return;
            }
        }

        // ── Drawing ─────────────────────────────────────────────────────────

        private Rect R(float x, float y, float w, float h) => new Rect(ox + x * s, oy + y * s, w * s, h * s);

        private static void Img(Texture2D t, Rect r, Color c)
        {
            if (t == null || c.a <= 0.003f) return;
            GUI.color = c;
            GUI.DrawTexture(r, t);
        }

        /// <summary>A pill in three pieces, its round ends as wide as half its height (the page's border-image).</summary>
        private void Pill(Texture2D t, float x, float y, float w, float h, float capU, Color c)
        {
            if (t == null) return;
            GUI.color = c;
            Rect r = R(x, y, w, h);
            float cap = r.height / 2f;
            GUI.DrawTextureWithTexCoords(new Rect(r.x, r.y, cap, r.height), t, new Rect(0f, 0f, capU, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(r.x + cap, r.y, r.width - cap * 2f, r.height), t, new Rect(capU, 0f, 1f - capU * 2f, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(r.xMax - cap, r.y, cap, r.height), t, new Rect(1f - capU, 0f, capU, 1f));
        }

        /// <summary>The row's frame: its sides and foot kept, its middle stretched (border-image 0 24 20 24 / 0 12 10 12).</summary>
        private void Row(float y, float alpha)
        {
            Texture2D t = tex.Row;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            float u = 24f / t.width, vb = 20f / t.height;
            Rect r = R(ListX, y, ListW, RowH);
            float side = 12f * s, foot = 10f * s;
            void Part(float x, float yy, float w, float h, float u0, float v0, float uw, float vh) =>
                GUI.DrawTextureWithTexCoords(new Rect(x, yy, w, h), t, new Rect(u0, v0, uw, vh));
            Part(r.x, r.y, side, r.height - foot, 0f, vb, u, 1f - vb);
            Part(r.x + side, r.y, r.width - side * 2f, r.height - foot, u, vb, 1f - u * 2f, 1f - vb);
            Part(r.xMax - side, r.y, side, r.height - foot, 1f - u, vb, u, 1f - vb);
            Part(r.x, r.yMax - foot, side, foot, 0f, 0f, u, vb);
            Part(r.x + side, r.yMax - foot, r.width - side * 2f, foot, u, 0f, 1f - u * 2f, vb);
            Part(r.xMax - side, r.yMax - foot, side, foot, 1f - u, 0f, u, vb);
        }

        private void Txt(string s0, float x, float y, float w, float h, float px, Color c, TextAnchor a = TextAnchor.MiddleLeft)
            => UiText.Label(R(x, y, w, h), s0, px * s, c, a);

        private void Draw()
        {
            float t = Time.realtimeSinceStartup;
            float rise = Mathf.Clamp01((t - openedAt) / 0.45f), ease = 1f - Mathf.Pow(1f - rise, 3f);
            GUI.color = new Color(0.016f, 0.02f, 0.035f, 0.72f * ease);
            GUI.DrawTexture(new Rect(0f, 0f, UI.screenWidth, UI.screenHeight), BaseContent.WhiteTex);
            oy += (1f - ease) * 26f * s;
            CompDeathMagic d = Keep;
            List<Pawn> kept = Kept();
            Color fade = new Color(1f, 1f, 1f, ease);

            Img(tex.Panel, R(0f, 0f, PW, PH), fade);
            Img(Over(mouse, 396f, 62f, 34f, 34f) ? tex.CloseHover : tex.Close, R(396f, 62f, 34f, 34f), fade);
            UiText.DisplayLine(R(0f, 70f, PW, 56f), "MO_Keep_Title".Translate(), 46f * s, GoldHi);
            Txt((mage.LabelShortCap + " · " + Core.Affinities.Label(DeathMagic.FamilyOf(mage) ?? DeathMagic.Key)).ToUpperInvariant(), 0f, 122f, PW, 24f, 14f, Muted, TextAnchor.MiddleCenter);

            // the two pills
            string soldiers = "MO_Keep_Soldiers".Translate().Resolve().ToUpperInvariant(), souls = "MO_Keep_Souls".Translate().Resolve().ToUpperInvariant();
            string sv = (d?.SoldierCount ?? 0) + "/" + (army != null ? armyCap : DeathMagic.SoldierCap(mage)), uv = (d?.souls ?? 0).ToString();
            float w1 = 40f + UiText.Width(soldiers, 14f) + 8f + UiText.Width(sv, 18f), w2 = 40f + UiText.Width(souls, 14f) + 8f + UiText.Width(uv, 18f);
            float px = (PW - w1 - 12f - w2) / 2f;
            void PillOf(string k, string v, float w)
            {
                Pill(tex.Purse, px, 158f, w, 38f, 0.25f, fade);
                float kw = UiText.Width(k, 14f);
                Txt(k, px + 20f, 158f, kw + 2f, 38f, 14f, Muted);
                Txt(v, px + 20f + kw + 8f, 158f, w - kw - 40f, 38f, 18f, Cream);
                px += w + 12f;
            }
            PillOf(soldiers, sv, w1);
            PillOf(souls, uv, w2);
            Img(tex.Divider, R(58f, 212f, 340f, 18f), fade);
            int field = Mathf.Max(0, (d?.SoldierCount ?? 0) - kept.Count);
            Txt("MO_Keep_Count".Translate(kept.Count.Named("KEPT"), field.Named("FIELD")), 0f, 230f, PW, 22f, 13f, Muted, TextAnchor.MiddleCenter);

            // the rows, clipped to the list
            scroll = Mathf.Clamp(scroll, 0f, MaxScroll(kept.Count));
            if (kept.Count == 0)
            {
                List<string> lines = UiText.Wrap("MO_Keep_Empty".Translate(), 16f, 376f);
                for (int i = 0; i < lines.Count; i++) Txt(lines[i], 40f, 400f + i * 24f, 376f, 24f, 16f, Muted, TextAnchor.MiddleCenter);
            }
            GUI.BeginClip(R(ListX - 4f, ListY, ListW + 8f, ListH));
            float clipX = ox + (ListX - 4f) * s, clipY = oy + ListY * s;
            ox -= clipX; oy -= clipY;
            try
            {
                for (int i = 0; i < kept.Count; i++)
                {
                    float y = ListY + i * (RowH + RowGap) - scroll;
                    if (y + RowH < ListY || y > ListY + ListH) continue;
                    DrawRow(kept[i], y, ease);
                }
            }
            finally { ox += clipX; oy += clipY; GUI.EndClip(); }

            List<string> hint = UiText.Wrap("MO_Keep_Hint".Translate(), 13f, 368f);
            for (int i = 0; i < hint.Count; i++) Txt(hint[i], 44f, 812f + i * 19f, 368f, 19f, 13f, Muted, TextAnchor.MiddleCenter);

            // a word after a summon, under the window
            float age = t - toastAt;
            if (toast != null && age < 2.4f)
            {
                float a = Mathf.Clamp01(age / 0.25f) * Mathf.Clamp01((2.4f - age) / 0.3f);
                Img(tex.Toast, R(-28f, 918f, 512f, 60f), new Color(1f, 1f, 1f, a));
                Txt(toast, -28f, 918f, 512f, 60f, 17f, new Color(Cream.r, Cream.g, Cream.b, a), TextAnchor.MiddleCenter);
            }
        }

        private void DrawRow(Pawn p, float y, float alpha)
        {
            Row(y, alpha);
            Face(p, ListX + 22f + 35f, y + 6f + 35f);
            float x = ListX + 106f, w = 148f;
            Txt(p.LabelShortCap, x, y + 4f, w, 26f, 19f, Cream);
            string was = p.story != null ? p.story.TitleCap : p.KindLabel.CapitalizeFirst();
            Txt(was, x, y + 28f, w, 16f, 12f, Muted);
            float hp = Mathf.Clamp01(p.health.summaryHealth.SummaryHealthPercent);
            GUI.color = new Color(0f, 0f, 0f, 0.45f);
            GUI.DrawTexture(R(x, y + 50f, w, 6f), BaseContent.WhiteTex);
            GUI.color = Color.Lerp(new Color(0.55f, 0.59f, 0.68f), Soul, hp);
            GUI.DrawTexture(R(x, y + 50f, w * hp, 6f), BaseContent.WhiteTex);
            bool hurt = p.health.hediffSet.hediffs.Any(h => h is Hediff_Injury);
            Txt(hurt ? "MO_Keep_Healing".Translate() : "MO_Keep_Ready".Translate(), x, y + 58f, w, 16f, 12f, hurt ? Muted : Soul);

            Rect b = SummonAt(y);
            bool can = mage.Spawned, over = can && b.Contains(mouse);
            Pill(!can ? tex.LearnOff ?? tex.Learn : over ? tex.LearnHover ?? tex.Learn : tex.Learn, b.x, b.y, b.width, b.height, 0.1f, Color.white);
            Txt("MO_Keep_Summon".Translate(), b.x, b.y, b.width, b.height, 15f, can ? Ink : new Color(Ink.r, Ink.g, Ink.b, 0.5f), TextAnchor.MiddleCenter);
            Rect x0 = DismissAt(y);
            bool overX = x0.Contains(mouse);
            Pill(tex.Purse, x0.x, x0.y, x0.width, x0.height, 0.25f, overX ? new Color(1f, 0.82f, 0.78f) : Color.white);
            Txt("MO_Keep_Dismiss".Translate().Resolve().ToUpperInvariant(), x0.x, x0.y, x0.width, x0.height, 12f, overX ? Cream : Muted, TextAnchor.MiddleCenter);
        }

        /// <summary>A soldier's shadow: the disc, their portrait drawn BLACK cut round in rows of one screen pixel, the ring.</summary>
        private void Face(Pawn p, float cx, float cy)
        {
            const float Size = 70f;
            Img(tex.FaceDisc, R(cx - Size / 2f, cy - Size / 2f, Size, Size), Color.white);
            RenderTexture rt = PortraitsCache.Get(p, new Vector2(128f, 128f), Rot4.South, new Vector3(0f, 0f, 0.2f), 1.75f, healthStateOverride: PawnHealthState.Mobile);
            if (rt != null)
            {
                GUI.color = new Color(0.02f, 0.02f, 0.03f, 1f);
                float pxl = 1f / ui, gx = ox + cx * s, R0 = Size / 2f * s;
                float top = Mathf.Round((oy + cy * s - R0) * ui) / ui, gy = top + R0;
                int rows = Mathf.CeilToInt(2f * R0 * ui);
                for (int i = 0; i < rows; i++)
                {
                    float y0 = top + i * pxl, dyc = y0 + pxl / 2f - gy;
                    if (Mathf.Abs(dyc) >= R0) continue;
                    float hw = Mathf.Sqrt(R0 * R0 - dyc * dyc);
                    GUI.DrawTextureWithTexCoords(new Rect(gx - hw, y0, hw * 2f, pxl), rt,
                        new Rect((R0 - hw) / (2f * R0), 1f - (y0 + pxl - top) / (2f * R0), hw / R0, pxl / (2f * R0)));
                }
            }
            Img(tex.FaceRing, R(cx - Size / 2f, cy - Size / 2f, Size, Size), Color.white);
        }
    }
}
