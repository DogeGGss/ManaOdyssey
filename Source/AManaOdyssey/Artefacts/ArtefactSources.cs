using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Artefacts
{
    /// <summary>The Divine artefacts made in this game: each exists once (the user's list, "fine like this").</summary>
    public class GameComponent_Artefacts : GameComponent
    {
        private HashSet<string> divine = new HashSet<string>();

        public GameComponent_Artefacts(Game game) { }

        private static GameComponent_Artefacts Get => Current.Game?.GetComponent<GameComponent_Artefacts>();
        public static bool Made(ThingDef d) => d != null && Get?.divine.Contains(d.defName) == true;
        public static void Note(ThingDef d) { if (d != null) Get?.divine.Add(d.defName); }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref divine, "moDivineMade", LookMode.Value);
            if (divine == null) divine = new HashSet<string>();
        }
    }

    /// <summary>
    /// WHERE ARTEFACTS COME FROM (the user: strangers who are no mages cast from theirs, "but the artefacts are very
    /// expensive"; the rest MINE): classes I and II are crafted; strangers carry one now and then, more often and of a
    /// higher class as the colony's threat grows (a Divine one only once a game each, from the top threats); quest
    /// rewards of 2,000 silver and up may be one of classes I to III; some traders stock classes I to III
    /// (Patches/Artefacts.xml).
    /// </summary>
    public static class ArtefactSources
    {
        public const int DivineLevel = 5;
        public const float MinReward = 2000f;
        // (class by its level, least threat points, chance), from the top: one roll for all. MINE.
        private static readonly (int level, float points, float chance)[] Arming =
            { (5, 7000f, 0.004f), (4, 4000f, 0.01f), (3, 2000f, 0.02f), (2, 800f, 0.03f), (1, 0f, 0.04f) };

        private static Dictionary<int, List<ThingDef>> byLevel;

        public static List<ThingDef> OfLevel(int level)
        {
            if (byLevel == null)
            {
                byLevel = new Dictionary<int, List<ThingDef>>();
                foreach (ThingDef d in DefDatabase<ThingDef>.AllDefsListForReading)
                {
                    var props = d.GetCompProperties<CompProperties_Artefact>();
                    if (props == null || d.IsBlueprint || d.IsFrame) continue;
                    if (!byLevel.TryGetValue(props.level, out List<ThingDef> list)) byLevel[props.level] = list = new List<ThingDef>();
                    list.Add(d);
                }
            }
            return byLevel.TryGetValue(level, out List<ThingDef> found) ? found : new List<ThingDef>();
        }

        /// <summary>An artefact of that class, a Divine one only if this game has not made it yet; null when none is left.</summary>
        public static ThingDef Pick(int level)
        {
            List<ThingDef> pool = OfLevel(level).Where(d => level < DivineLevel || !GameComponent_Artefacts.Made(d)).ToList();
            return pool.Count == 0 ? null : pool.RandomElement();
        }

        /// <summary>A stranger's artefact, rolled once when they first spawn (CompManaCore.PostSpawnSetup), in place of their weapon.</summary>
        public static void Arm(Pawn pawn)
        {
            if (pawn?.equipment == null || pawn.Faction == Faction.OfPlayer || !pawn.RaceProps.Humanlike) return;
            if (pawn.DevelopmentalStage != DevelopmentalStage.Adult || pawn.WorkTagIsDisabled(WorkTags.Violent)) return;
            if (pawn.kindDef?.GetModExtension<Council.CouncilBuild>() != null) return;
            IIncidentTarget at = (IIncidentTarget)Find.AnyPlayerHomeMap ?? Find.World;
            if (at == null || Find.Storyteller == null) return;
            float points = StorytellerUtility.DefaultThreatPointsNow(at);
            Rand.PushState(pawn.thingIDNumber ^ 0x41727466);
            try
            {
                float roll = Rand.Value, upTo = 0f;
                foreach ((int level, float least, float chance) in Arming)
                {
                    if (points < least) continue;
                    upTo += chance * ManaOdysseySettings.Current.artefactOdds;
                    if (roll >= upTo) continue;
                    ThingDef d = Pick(level);
                    if (d == null) continue;
                    Thing made = ThingMaker.MakeThing(d);
                    if (made is Apparel jewel)
                    {
                        if (pawn.apparel == null || !ApparelUtility.HasPartsToWear(pawn, d)) continue;
                        pawn.apparel.Wear(jewel, dropReplacedApparel: false);
                    }
                    else
                    {
                        pawn.equipment.DestroyAllEquipment();
                        pawn.equipment.AddEquipment((ThingWithComps)made);
                    }
                    return;
                }
            }
            finally { Rand.PopState(); }
        }

        /// <summary>Who carries a Divine artefact (the legendary mages' letter names them too).</summary>
        public static CompArtefact DivineOf(Pawn p) => Artefact.All(p).FirstOrDefault(a => a.Props.level >= DivineLevel);
    }

    /// <summary>A quest reward of 2,000 silver and up: the dearest class of I to III the reward can hold.</summary>
    public class ThingSetMaker_Artefact : ThingSetMaker
    {
        protected override bool CanGenerateSub(ThingSetMakerParams parms) =>
            !parms.totalMarketValueRange.HasValue || parms.totalMarketValueRange.Value.max >= ArtefactSources.MinReward;

        protected override void Generate(ThingSetMakerParams parms, List<Thing> outThings)
        {
            float max = parms.totalMarketValueRange?.max ?? float.MaxValue;
            for (int level = 3; level >= 1; level--)
            {
                ThingDef d = ArtefactSources.OfLevel(level).Where(x => x.BaseMarketValue <= max && (parms.validator == null || parms.validator(x))).RandomElementWithFallback();
                if (d == null) continue;
                outThings.Add(ThingMaker.MakeThing(d));
                return;
            }
        }

        protected override IEnumerable<ThingDef> AllGeneratableThingsDebugSub(ThingSetMakerParams parms)
        {
            for (int level = 1; level <= 3; level++)
                foreach (ThingDef d in ArtefactSources.OfLevel(level)) yield return d;
        }
    }
}
