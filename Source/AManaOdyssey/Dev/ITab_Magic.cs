using System.Collections.Generic;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Dev
{
    /// <summary>
    /// DEV TOOL. The "Magic" tab on a colonist: every spell in the game, grouped
    /// by affinity and path, with a tick box to equip it. An equipped spell is a
    /// gizmo on that pawn (see <see cref="CompDevMagic"/>). The level buttons at
    /// the top set the spell level every cast from this pawn is played at.
    ///
    /// Shown in dev mode only. It is here to look at spells in the real game,
    /// not to play with them: a cast has no cost and no effect on the world.
    /// </summary>
    public class ITab_Magic : ITab
    {
        private const float Pad = 14f;
        private const float RowHeight = 28f;
        private const float HeaderHeight = 30f;

        private Vector2 scroll;
        private float listHeight;

        public ITab_Magic()
        {
            size = new Vector2(460f, 596f);
            labelKey = "MO_TabMagic";
        }

        private CompDevMagic Comp => SelPawn?.TryGetComp<CompDevMagic>();

        public override bool IsVisible
        {
            get
            {
                CompDevMagic comp = Comp;
                return comp != null && comp.Usable;
            }
        }

        protected override void FillTab()
        {
            CompDevMagic comp = Comp;
            if (comp == null) return;
            List<SpellDef> spells = DefDatabase<SpellDef>.AllDefsListForReading;

            var rect = new Rect(Pad, Pad, size.x - Pad * 2f, size.y - Pad * 2f);
            float y = rect.y;

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(rect.x, y, rect.width - 24f, 32f), "MO_Magic_Title".Translate());
            y += 34f;
            Text.Font = GameFont.Tiny;
            GUI.color = Color.gray;
            var note = new Rect(rect.x, y, rect.width, 44f);
            Widgets.Label(note, "MO_Magic_DevNote".Translate());
            GUI.color = Color.white;
            Text.Font = GameFont.Small;
            y += 48f;

            // Spell level: one of five.
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(rect.x, y, 120f, 28f), "MO_Magic_Level".Translate());
            Text.Anchor = TextAnchor.UpperLeft;
            float bx = rect.x + 124f;
            for (int l = 1; l <= VfxLevels.MaxLevel; l++)
            {
                var b = new Rect(bx, y, 36f, 28f);
                if (comp.level == l) Widgets.DrawHighlightSelected(b);
                if (Widgets.ButtonText(b, l.ToString())) comp.level = l;
                bx += 40f;
            }
            GUI.color = Color.gray;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(bx + 6f, y, rect.xMax - bx - 6f, 28f), "MO_Magic_LevelScale".Translate(VfxLevels.Scale(comp.level).ToString("0.0").Named("SCALE")));
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
            y += 36f;

            // Potency: what mana sensitivity and aptitude will be. It sizes what a cast does and covers.
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(rect.x, y, 120f, 28f), "MO_Magic_Potency".Translate());
            GUI.color = Color.gray;
            Widgets.Label(new Rect(rect.x + 124f + 204f, y, rect.width - 328f, 28f), "MO_Magic_PotencyValue".Translate(comp.potency.ToString("0.0").Named("POTENCY"),
                SpellContext.PotencySize(comp.potency).ToString("0.00").Named("SIZE")));
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            comp.potency = Mathf.Round(Widgets.HorizontalSlider(new Rect(rect.x + 124f, y + 6f, 196f, 16f), comp.potency, 0.4f, 4f) * 10f) / 10f;
            y += 36f;

            float half = (rect.width - 8f) / 2f;
            if (Widgets.ButtonText(new Rect(rect.x, y, half, 28f), "MO_Magic_EquipAll".Translate()))
            {
                foreach (SpellDef spell in spells) comp.SetEquipped(spell, true);
            }
            if (Widgets.ButtonText(new Rect(rect.x + half + 8f, y, half, 28f), "MO_Magic_EquipNone".Translate()))
            {
                comp.equipped.Clear();
            }
            y += 36f;

            // The list. Spells are grouped as the Defs are written: a header
            // whenever the affinity or the path changes.
            var outRect = new Rect(rect.x, y, rect.width, rect.yMax - y);
            var viewRect = new Rect(0f, 0f, outRect.width - 16f, Mathf.Max(listHeight, outRect.height));
            Widgets.BeginScrollView(outRect, ref scroll, viewRect);
            float ly = 0f;
            string group = null;
            for (int i = 0; i < spells.Count; i++)
            {
                SpellDef spell = spells[i];
                string g = spell.affinity + " · " + spell.path;
                if (g != group)
                {
                    group = g;
                    if (ly > 0f) ly += 6f;
                    // With the affinity variants there are well over a thousand rows: only those in view are drawn.
                    if (InView(ly, HeaderHeight, outRect.height))
                    {
                        Text.Anchor = TextAnchor.LowerLeft;
                        GUI.color = new Color(1f, 0.62f, 0.3f);
                        Widgets.Label(new Rect(0f, ly, viewRect.width, HeaderHeight), Core.Affinities.Label(spell.affinity) + " · " + spell.path);
                        GUI.color = Color.white;
                        Text.Anchor = TextAnchor.UpperLeft;
                        Widgets.DrawLineHorizontal(0f, ly + HeaderHeight, viewRect.width);
                    }
                    ly += HeaderHeight + 2f;
                }
                if (!InView(ly, RowHeight, outRect.height))
                {
                    ly += RowHeight;
                    continue;
                }

                var row = new Rect(0f, ly, viewRect.width, RowHeight);
                if (i % 2 == 1) Widgets.DrawLightHighlight(row);
                Widgets.DrawHighlightIfMouseover(row);

                bool on = comp.IsEquipped(spell);
                bool was = on;
                Widgets.Checkbox(new Vector2(row.x + 4f, row.y + 2f), ref on);
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(row.x + 36f, row.y, row.width - 140f, RowHeight), spell.LabelCap);
                Text.Anchor = TextAnchor.MiddleRight;
                GUI.color = Color.gray;
                Widgets.Label(new Rect(row.xMax - 104f, row.y, 100f, RowHeight), CompDevMagic.TierLabel(spell.tier));
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;

                // The whole row toggles, not only the box.
                if (Widgets.ButtonInvisible(new Rect(row.x + 30f, row.y, row.width - 30f, RowHeight))) on = !on;
                if (on != was) comp.SetEquipped(spell, on);
                if (!spell.description.NullOrEmpty()) TooltipHandler.TipRegion(row, spell.description);
                ly += RowHeight;
            }
            listHeight = ly;
            Widgets.EndScrollView();

            bool InView(float top, float height, float shown) => top + height >= scroll.y && top <= scroll.y + shown;

            // Leave the GUI as it was found.
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
        }
    }
}
