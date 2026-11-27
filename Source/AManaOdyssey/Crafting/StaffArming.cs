using System.Collections.Generic;
using ManaOdyssey.Core;
using ManaOdyssey.Council;
using RimWorld;
using Verse;

namespace ManaOdyssey.Crafting
{
    /// <summary>On a named staff: the affinity of the crystals it is made with, so a mage of that affinity is given it.</summary>
    public class StaffAffinity : DefModExtension
    {
        public string affinity;
    }

    /// <summary>
    /// Most mages not of the player's carry a staff of their level (the user, 2026-11-06: "it needs to be the case for most
    /// ennemies, their staff equal to their level"). Given once, when the pawn first spawns, in place of the weapon its kind
    /// gave it. The class follows the core's stage; the World Staffs are never given (five in the world); the Magic
    /// Council's ranks keep the weapons of their build. Share and stages MINE.
    /// </summary>
    public static class StaffArming
    {
        public static float Share => ManaOdysseySettings.Current.staffShare;
        // the lowest stage of each class, from the highest
        private static readonly (int stage, string klass)[] Ladder = { (15, "Arch"), (11, "Named"), (6, "Bound"), (0, "Hedge") };
        private static Dictionary<string, List<ThingDef>> byClass;

        public static string ClassFor(int stage)
        {
            foreach ((int from, string klass) in Ladder) if (stage >= from) return klass;
            return "Hedge";
        }

        public static List<ThingDef> StaffsOf(string klass)
        {
            if (byClass == null)
            {
                byClass = new Dictionary<string, List<ThingDef>>();
                foreach (ThingDef d in DefDatabase<ThingDef>.AllDefsListForReading)
                {
                    if (d.weaponTags == null) continue;
                    foreach (string tag in d.weaponTags)
                    {
                        if (!tag.StartsWith("MO_Staff") || tag == "MO_Staff") continue;
                        string k = tag.Substring("MO_Staff".Length);
                        if (!byClass.TryGetValue(k, out List<ThingDef> list)) byClass[k] = list = new List<ThingDef>();
                        list.Add(d);
                    }
                }
            }
            return byClass.TryGetValue(klass, out List<ThingDef> found) ? found : new List<ThingDef>();
        }

        public static void Arm(Pawn pawn, CompManaCore core)
        {
            if (pawn.equipment == null || pawn.Faction == Faction.OfPlayer || !pawn.RaceProps.Humanlike) return;
            if (pawn.DevelopmentalStage != DevelopmentalStage.Adult || pawn.WorkTagIsDisabled(WorkTags.Violent)) return;
            if (pawn.kindDef?.GetModExtension<CouncilBuild>() != null) return;
            if (!core.IsMage || !Rand.ChanceSeeded(Share, pawn.thingIDNumber ^ 0x53746166)) return;
            ThingDef def = Pick(ClassFor(core.Stage), core.Affinity);
            if (def == null) return;
            var staff = (ThingWithComps)ThingMaker.MakeThing(def);
            staff.TryGetComp<CompQuality>()?.SetQuality(QualityUtility.GenerateQualityGeneratingPawn(pawn.kindDef, def), ArtGenerationContext.Outsider);
            pawn.equipment.DestroyAllEquipment();
            pawn.equipment.AddEquipment(staff);
        }

        /// <summary>A staff of that class; at the named class, the one of the mage's affinity (or its parent's) when there is one.</summary>
        public static ThingDef Pick(string klass, string affinity)
        {
            List<ThingDef> pool = StaffsOf(klass);
            if (pool.Count == 0) return null;
            if (affinity != null)
            {
                string parent = Affinities.Get(affinity)?.parent;
                foreach (ThingDef d in pool)
                {
                    string a = d.GetModExtension<StaffAffinity>()?.affinity;
                    if (a != null && (a == affinity || a == parent)) return d;
                }
            }
            return pool.RandomElement();
        }
    }
}
