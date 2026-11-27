using System.Collections.Generic;
using System.Linq;
using System.Text;
using ManaOdyssey.Core;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Hud
{
    /// <summary>
    /// A Death mage's SOULS (2026-11-15, the user: "a custom guizmo for the soul count and detail in the tooltip its
    /// purpose"): the mana bar's narrower twin beside it, a gauge of cold soul light filled to souls / cap, and a tip
    /// saying how souls come and what this mage's spells spend them on. Textures and layout by
    /// AManaOdyssey-Dev/UI/gen_soul_gizmo.py: the constants below mirror it.
    /// </summary>
    [StaticConstructorOnStartup]
    public class Gizmo_Souls : Gizmo
    {
        private const float Width = 140f;
        private const float BarX0 = 16f, BarX1 = 124f, BarY0 = 44f, BarY1 = 57f;
        private static readonly Color Cream = new Color(236 / 255f, 229 / 255f, 216 / 255f);

        private static readonly Texture2D Panel = UiTex.Load("Souls", "SoulPanel"), Frame = UiTex.Load("Souls", "SoulFrame"),
            Fill = UiTex.Load("Souls", "SoulFill"), Icon = UiTex.Load("Souls", "SoulIcon");

        public Pawn mage;

        public Gizmo_Souls()
        {
            Order = -99f;       // right after the mana bar
        }

        public override float GetWidth(float maxWidth) => Mathf.Min(Width, maxWidth);

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, Width, Height);
            CompDeathMagic d = CompDeathMagic.Of(mage);
            if (d == null || Panel == null || Frame == null || Fill == null || Icon == null) return new GizmoResult(GizmoState.Clear);
            int souls = d.souls, cap = DeathMagic.SoulCap(mage);
            float frac = cap > 0 ? Mathf.Clamp01(souls / (float)cap) : 0f;

            GUI.DrawTexture(rect, Panel);
            if (frac > 0f)
            {
                Rect bar = new Rect(rect.x + BarX0, rect.y + BarY0, (BarX1 - BarX0) * frac, BarY1 - BarY0);
                GUI.DrawTextureWithTexCoords(bar, Fill, new Rect(0f, 0f, frac, 1f));
            }
            GUI.DrawTexture(rect, Frame);
            GUI.DrawTexture(new Rect(rect.x + 12f, rect.y + 9f, 18f, 18f), Icon);
            UiText.Label(new Rect(rect.x + 34f, rect.y + 7f, 60f, 24f), "MO_Souls_Label".Translate(), UiText.Small, Cream, TextAnchor.MiddleLeft, caps: true);
            UiText.Label(new Rect(rect.x + 70f, rect.y + 7f, 54f, 24f), souls + " / " + cap, UiText.Small, Cream, TextAnchor.MiddleRight);

            if (Mouse.IsOver(rect)) TooltipHandler.TipRegion(rect, () => Tip(mage, d), 0x534f554c);
            return new GizmoResult(GizmoState.Clear);
        }

        /// <summary>How souls come and what they pay for, in this mage's own spells (a divergent's carry its names).</summary>
        private static string Tip(Pawn mage, CompDeathMagic d)
        {
            string fam = DeathMagic.FamilyOf(mage) ?? DeathMagic.Key;
            CompManaCore core = mage.TryGetComp<CompManaCore>();
            List<SpellDef> spells = DefDatabase<SpellDef>.AllDefsListForReading.Where(s => s.affinity == fam && s.cast != null).ToList();
            string Name(string key) => (DefDatabase<SpellDef>.GetNamedSilentFail("MO_Spell_" + fam + "_" + key)
                ?? DefDatabase<SpellDef>.GetNamedSilentFail("MO_Spell_Death_" + key))?.LabelCap ?? key;

            var uses = new StringBuilder();
            foreach (SpellDef s in spells.OrderBy(s => s.tier))
            {
                string line = null;
                foreach (SpellEffect e in s.cast.effects ?? Enumerable.Empty<SpellEffect>())
                {
                    if (e is SpellEffect_Harvest h)
                        line = "MO_Souls_UseHarvest".Translate(s.LabelCap.Named("SPELL"), Mathf.RoundToInt(ManaCastUtility.ContextFor(mage, s).Power(h.mana)).Named("MANA"));
                    else if (e is SpellEffect_SoulBurst b)
                        line = "MO_Souls_UseBurst".Translate(s.LabelCap.Named("SPELL"), Mathf.RoundToInt(b.perSoul).Named("PER"));
                }
                if (line == null && s.cast.souls > 0) line = "MO_Souls_UseCost".Translate(s.LabelCap.Named("SPELL"), s.cast.souls.Named("N"));
                if (line == null) continue;
                if (core != null && core.LevelOf(s) <= 0) line += "MO_Souls_NotLearned".Translate();
                uses.AppendLine("  - " + line);
            }
            return "MO_Souls_Tip".Translate(d.souls.Named("SOULS"), DeathMagic.SoulCap(mage).Named("CAP"), DeathMagic.SoulReach.Named("REACH"),
                Name("ReapersForm").Named("REAPER"), Name("SoulCage").Named("CAGE"), Name("SoulHarvest").Named("HARVEST"),
                uses.ToString().TrimEnd().Named("USES"));
        }
    }
}
