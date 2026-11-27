using UnityEngine;
using Verse;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// The mana bar, in the look of Genshin Impact's menus: a navy panel with a
    /// gold hairline, a cream pill-shaped trough with a sparkle on each end,
    /// and a blue gradient for the mana.
    ///
    /// Drawn in layers, back to front: panel (with the empty trough), the
    /// mana lost a moment ago (ghost), the mana, a shimmer running over it,
    /// the frame (which hides the fill's edges), the bright leading edge, then
    /// the icon and text. The textures and this layout are baked together by
    /// AManaOdyssey-Dev/UI/gen_mana_bar.py: the constants below mirror it.
    ///
    /// Every animation is a function of real time, not a step per call:
    /// OnGUI runs several times a frame.
    /// </summary>
    [StaticConstructorOnStartup]
    public class Gizmo_ManaBar : Gizmo
    {
        // Layout in gizmo pixels, mirrored from gen_mana_bar.py.
        private const float Width = 212f;
        private const float BarX0 = 16f, BarX1 = 196f, BarY0 = 44f, BarY1 = 57f;
        private const float EdgeW = 14f, EdgeH = 22f;

        private const float GhostHold = 0.45f;          // seconds lost mana stays before it drains
        private const float GhostDrain = 0.8f;          // fraction of the bar per second
        private const float ShimmerPeriod = 3.4f;       // a shimmer crosses the bar once every
        private const float ShimmerCross = 1.1f;        // and takes this long doing it

        private static readonly Color Cream = new Color(236 / 255f, 229 / 255f, 216 / 255f);
        public CompManaCast comp;

        private static bool dragging;

        public Gizmo_ManaBar()
        {
            Order = -100f;      // first, before the spells
        }

        public override float GetWidth(float maxWidth) => Mathf.Min(Width, maxWidth);

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, Width, Height);
            if (!ManaBarTex.Ready) return new GizmoResult(GizmoState.Clear);

            float max = comp.MaxMana;
            float mana = comp.Mana;
            float frac = max > 0f ? Mathf.Clamp01(mana / max) : 0f;
            float now = Time.realtimeSinceStartup;
            float ghost = Ghost(frac, now);

            Rect bar = new Rect(rect.x + BarX0, rect.y + BarY0, BarX1 - BarX0, BarY1 - BarY0);

            GUI.DrawTexture(rect, ManaBarTex.Panel);
            if (ghost > frac + 0.001f) Fill(bar, ManaBarTex.Ghost, ghost);
            if (frac > 0f)
            {
                Fill(bar, ManaBarTex.Fill, frac);
                Shimmer(bar, frac, now);
            }
            GUI.DrawTexture(rect, ManaBarTex.Frame);
            if (frac > 0.01f)
            {
                float pulse = 0.85f + 0.15f * Mathf.Sin(now * 3.1f);
                GUI.color = new Color(1f, 1f, 1f, pulse);
                GUI.DrawTexture(new Rect(bar.x + bar.width * frac - EdgeW / 2f, bar.center.y - EdgeH / 2f, EdgeW, EdgeH), ManaBarTex.Edge);
                GUI.color = Color.white;
            }

            GUI.DrawTexture(new Rect(rect.x + 12f, rect.y + 9f, 18f, 18f), ManaBarTex.Icon);
            UiText.Label(new Rect(rect.x + 34f, rect.y + 7f, 100f, 24f), "MO_Mana_Label".Translate(), UiText.Small, Cream, TextAnchor.MiddleLeft, caps: true);
            UiText.Label(new Rect(rect.x + 100f, rect.y + 7f, 96f, 24f), Mathf.FloorToInt(mana) + " / " + Mathf.RoundToInt(max), UiText.Small, Cream, TextAnchor.MiddleRight);

            if (Mouse.IsOver(rect))
                TooltipHandler.TipRegion(rect, "MO_Mana_Tip".Translate(Mathf.FloorToInt(mana).Named("MANA"), Mathf.RoundToInt(max).Named("MAX"),
                    comp.RegenPerSecond.ToString("0.#").Named("REGEN")));

            // Dev mode only (the whole bar is a dev tool for now): click or drag on the bar to set the mana.
            if (Prefs.DevMode) DevDrag(bar, max);
            return new GizmoResult(GizmoState.Clear);
        }

        private static void Fill(Rect bar, Texture2D tex, float frac)
        {
            GUI.DrawTextureWithTexCoords(new Rect(bar.x, bar.y, bar.width * frac, bar.height), tex, new Rect(0f, 0f, frac, 1f));
        }

        private static void Shimmer(Rect bar, float frac, float now)
        {
            float t = (now % ShimmerPeriod) / ShimmerCross;
            if (t >= 1f) return;
            Rect lit = new Rect(bar.x, bar.y, bar.width * frac, bar.height);
            float w = ManaBarTex.Shimmer.width / 2f;           // baked at 2 texels a pixel
            GUI.BeginGroup(lit);
            GUI.DrawTexture(new Rect(Mathf.Lerp(-w, lit.width, t), 0f, w, lit.height), ManaBarTex.Shimmer);
            GUI.EndGroup();
        }

        /// <summary>
        /// The ghost of mana just lost: it holds where the bar was, then drains
        /// down to it. Each new loss starts it again from where it is shown.
        /// </summary>
        private float Ghost(float frac, float now)
        {
            float shown = Mathf.Max(frac, comp.ghostFrom - GhostDrain * Mathf.Max(0f, now - comp.ghostStart));
            if (comp.lastShown >= 0f && frac < comp.lastShown - 0.0005f)
            {
                comp.ghostFrom = Mathf.Max(shown, comp.lastShown);
                comp.ghostStart = now + GhostHold;
                shown = comp.ghostFrom;
            }
            comp.lastShown = frac;
            return shown;
        }

        private void DevDrag(Rect bar, float max)
        {
            Event ev = Event.current;
            Rect grab = bar.ExpandedBy(4f);
            if (ev.type == EventType.MouseDown && ev.button == 0 && grab.Contains(ev.mousePosition)) dragging = true;
            if (!dragging) return;
            if (ev.type == EventType.MouseDown || ev.type == EventType.MouseDrag)
            {
                comp.SetMana(Mathf.Clamp01((ev.mousePosition.x - bar.x) / bar.width) * max);
                ev.Use();
            }
            else if (ev.rawType == EventType.MouseUp)
            {
                dragging = false;
            }
        }
    }

    /// <summary>
    /// The bar's textures, read from UI/ManaBar/ by the mod itself so they stay
    /// uncompressed (thin gold lines and gradients do not survive DXT). About
    /// 0.3 MB in all.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class ManaBarTex
    {
        public static readonly Texture2D Panel, Frame, Fill, Ghost, Edge, Shimmer, Icon;
        public static readonly bool Ready;

        static ManaBarTex()
        {
            Panel = Load("ManaPanel");
            Frame = Load("ManaFrame");
            Fill = Load("ManaFill");
            Ghost = Load("ManaGhost");
            Edge = Load("ManaEdge");
            Shimmer = Load("ManaShimmer");
            Icon = Load("ManaIcon");
            Ready = Panel != null && Frame != null && Fill != null && Ghost != null && Edge != null && Shimmer != null && Icon != null;
        }

        private static Texture2D Load(string name) => UiTex.Load("ManaBar", name);
    }
}
