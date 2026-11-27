using System.Collections.Generic;
using ManaOdyssey.Vfx;
using ManaOdyssey.Vfx.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Dev
{
    /// <summary>
    /// DEV TOOL. The spells a pawn has equipped in the Magic tab, and the gizmos
    /// that cast them. It exists so every spell can be looked at in the real
    /// game before magic has rules: a cast plays the spell's effects and does
    /// nothing else (no cost, no cooldown, no damage).
    ///
    /// Only shown in dev mode, only on the player's own people. The comp is
    /// added to every humanlike ThingDef at startup by <see cref="DevMagicBoot"/>;
    /// it does no work per tick and writes nothing to a save until a spell is
    /// equipped.
    /// </summary>
    public class CompDevMagic : ThingComp
    {
        public List<SpellDef> equipped = new List<SpellDef>();
        /// <summary>The spell level these casts are played at, 1 to 5.</summary>
        public int level = 1;
        /// <summary>
        /// Stands in for mana sensitivity times aptitude until those exist: 1 is
        /// an ordinary mage, 3 a prodigy. It sizes every cast from this pawn.
        /// </summary>
        public float potency = 1f;

        private Pawn Pawn => parent as Pawn;

        /// <summary>True when the dev Magic tools should show for this pawn right now.</summary>
        public bool Usable
        {
            get
            {
                Pawn pawn = Pawn;
                return Prefs.DevMode && pawn != null && pawn.Spawned && pawn.Faction == Faction.OfPlayer;
            }
        }

        public bool IsEquipped(SpellDef spell) => equipped.Contains(spell);

        public void SetEquipped(SpellDef spell, bool on)
        {
            if (on) { if (!equipped.Contains(spell)) equipped.Add(spell); }
            else equipped.Remove(spell);
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            if (!Usable || equipped.Count == 0) yield break;
            Pawn pawn = Pawn;
            CompManaCast mana = pawn.GetComp<CompManaCast>();
            // The spells they have LEARNED (the Magic Tree) have their own buttons, and the mana bar with them.
            Core.CompManaCore core = pawn.GetComp<Core.CompManaCore>();
            bool learnedShown = core != null && core.ShowsSpells;
            if (mana != null && !learnedShown) yield return new Hud.Gizmo_ManaBar { comp = mana };
            for (int i = 0; i < equipped.Count; i++)
            {
                SpellDef spell = equipped[i];
                if (spell == null) continue;
                if (spell.cast != null)
                {
                    if (learnedShown && core.LevelOf(spell) > 0) continue;      // it has its button already
                    // A spell with rules: Mana Cast aims it, casts it and makes it do what it does.
                    yield return Command_Spell.For(pawn, spell, level);
                    continue;
                }
                yield return new Command_Spell
                {
                    defaultLabel = spell.label,
                    defaultDesc = "MO_DevSpell_GizmoDesc".Translate(spell.LabelCap.Named("SPELL"), TierLabel(spell.tier).Named("TIER"),
                        level.Named("LEVEL"), (spell.description ?? "").Named("DESCRIPTION")),
                    icon = DevMagicIcons.For(spell),
                    pawn = pawn,
                    spell = spell,
                    level = level,
                    groupable = false,
                    looksOnly = () => BeginCast(pawn, spell),
                };
            }
        }

        public static string TierLabel(SpellTier tier) => ("MO_Tier_" + tier).Translate();

        private void BeginCast(Pawn pawn, SpellDef spell)
        {
            if (spell.target == SpellTarget.Self)
            {
                SpellCaster.Cast(pawn, spell, pawn, level, potency);
                return;
            }
            var parms = new TargetingParameters
            {
                canTargetLocations = true,
                canTargetSelf = true,
                canTargetPawns = true,
                canTargetBuildings = true,
                canTargetItems = true,
                canTargetPlants = true,
                mapObjectTargetsMustBeAutoAttackable = false,
            };
            float range = spell.range;
            // The player is choosing a target: read the spell's atlases in the meantime.
            SpellCaster.Warm(spell);
            Find.Targeter.BeginTargeting(parms,
                action: target =>
                {
                    if (!pawn.Spawned) return;
                    pawn.rotationTracker?.FaceTarget(target);
                    SpellCaster.Cast(pawn, spell, target, level, potency);
                },
                highlightAction: target => { if (target.IsValid) GenDraw.DrawTargetHighlight(target); },
                targetValidator: target => target.IsValid && pawn.Spawned && target.Cell.InBounds(pawn.Map)
                    && target.Cell.DistanceTo(pawn.Position) <= range + 0.5f,
                caster: pawn,
                // The reach of the spell while aiming. This is the game's own targeting ring, not part of the effect.
                onUpdateAction: _ => { if (pawn.Spawned && range > 0f && range < GenRadial.MaxRadialPatternRadius) GenDraw.DrawRadiusRing(pawn.Position, range); });
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            // Nothing equipped, nothing written: a save made without ever opening the tab is untouched.
            if (Scribe.mode == LoadSaveMode.Saving && equipped.Count == 0 && level == 1 && potency == 1f) return;
            Scribe_Collections.Look(ref equipped, "moDevSpells", LookMode.Def);
            Scribe_Values.Look(ref level, "moDevSpellLevel", 1);
            Scribe_Values.Look(ref potency, "moDevPotency", 1f);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (equipped == null) equipped = new List<SpellDef>();
                equipped.RemoveAll(s => s == null);      // a spell Def that no longer exists
                level = Mathf.Clamp(level, 1, VfxLevels.MaxLevel);
                potency = Mathf.Clamp(potency, 0.4f, 4f);
            }
        }
    }

    /// <summary>
    /// Gizmo icons borrowed from the VFX kit: each tier's own cast-circle art,
    /// so a spell's button shows its tier at a glance. There is no icon art for
    /// spells yet; this costs none.
    /// </summary>
    public static class DevMagicIcons
    {
        // The single-frame circle element that is most that tier's, after the affinity prefix.
        private static readonly string[] ByTier =
        {
            "CircleMinor", "CircleAdeptOuter", "Sigil", "BandSaint", "BandKing", "BandEmperor", "BandGod",
        };

        public static Texture For(SpellDef spell)
        {
            int tier = Mathf.Clamp((int)spell.tier, 0, ByTier.Length - 1);
            VfxElementDef element = DefDatabase<VfxElementDef>.GetNamedSilentFail(spell.affinity + "_" + ByTier[tier]);
            Texture tex = element?.MaterialFor(VfxComp.ModePost)?.mainTexture;
            return tex != null ? tex : BaseContent.BadTex;
        }
    }

    /// <summary>
    /// Gives every humanlike race the dev Magic comp and tab. Done here, on the
    /// loaded Defs, and not with XML patches or Harmony: it reaches races added
    /// by other mods and leaves nothing behind if this tool is removed.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class DevMagicBoot
    {
        static DevMagicBoot()
        {
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def.race == null) continue;
                // A race of mages that is not a person's (RaceMagic): a core and Death's comp, no tabs.
                bool person = def.race.Humanlike;
                if (!person && RaceMagic.Of(def)?.mage != true) continue;

                if (def.comps == null) def.comps = new List<CompProperties>();
                if (person && !def.comps.Any(c => c.compClass == typeof(CompDevMagic)))
                    def.comps.Add(new CompProperties(typeof(CompDevMagic)));
                if (!def.comps.Any(c => c.compClass == typeof(Core.CompManaCore)))
                    def.comps.Add(new CompProperties(typeof(Core.CompManaCore)));
                if (!def.comps.Any(c => c.compClass == typeof(CompDeathMagic)))
                    def.comps.Add(new CompProperties(typeof(CompDeathMagic)));
                if (!person) continue;

                // ThingDef.ResolveReferences has already turned inspectorTabs into
                // shared instances, so both lists have to be kept in step by hand.
                if (def.inspectorTabs == null) def.inspectorTabs = new List<System.Type>();
                // The Mana tab is not a dev tool: every colonist has a core.
                if (!def.inspectorTabs.Contains(typeof(Hud.ITab_ManaCore)))
                {
                    def.inspectorTabs.Add(typeof(Hud.ITab_ManaCore));
                    if (def.inspectorTabsResolved == null) def.inspectorTabsResolved = new List<InspectTabBase>();
                    def.inspectorTabsResolved.Add(InspectTabManager.GetSharedInstance(typeof(Hud.ITab_ManaCore)));
                }
                if (!def.inspectorTabs.Contains(typeof(ITab_Magic)))
                {
                    def.inspectorTabs.Add(typeof(ITab_Magic));
                    if (def.inspectorTabsResolved == null) def.inspectorTabsResolved = new List<InspectTabBase>();
                    def.inspectorTabsResolved.Add(InspectTabManager.GetSharedInstance(typeof(ITab_Magic)));
                }
            }
        }
    }
}

namespace ManaOdyssey
{
    /// <summary>
    /// What Mana Odyssey makes of a race that is not a person's (another mod's creatures, given this by a patch):
    /// every one of them born a mage of an affinity, and whether Death can stand one up. Their core still rolls its
    /// gift and stage, and the mod's rules for strangers (<see cref="Core.CompManaCore.StrangerRules"/>) still run.
    /// </summary>
    public class RaceMagic : DefModExtension
    {
        /// <summary>Every one of the race is a mage: a core, the Mana Cast comps, the AI casts for them.</summary>
        public bool mage;
        /// <summary>The affinity they are born to; null: raw mana only.</summary>
        public string affinity;
        /// <summary>Death's Raise, Arise and Legion stand one of them up (a person always can be).</summary>
        public bool raisable;

        private static RaceMagic[] byIndex;
        private static readonly RaceMagic none = new RaceMagic();

        /// <summary>The race's, or null. Cached by def index: the mages' clock asks it of every pawn.</summary>
        public static RaceMagic Of(ThingDef def)
        {
            if (def == null) return null;
            int i = def.index;
            if (i == ushort.MaxValue) return def.GetModExtension<RaceMagic>();
            if (byIndex == null || i >= byIndex.Length) System.Array.Resize(ref byIndex, System.Math.Max(i + 1, DefDatabase<ThingDef>.DefCount));
            RaceMagic r = byIndex[i] ?? (byIndex[i] = def.GetModExtension<RaceMagic>() ?? none);
            return r == none ? null : r;
        }

        /// <summary>A pawn the mod's magic is for: a person, or one of a race of mages.</summary>
        public static bool IsMageRace(Pawn p) => p.RaceProps.Humanlike || Of(p.def)?.mage == true;
    }
}
