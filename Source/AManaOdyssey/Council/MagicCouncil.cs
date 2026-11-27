using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Core;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace ManaOdyssey.Council
{
    /// <summary>
    /// What a rank of the Magic Council is, magically (2026-11-03, the user: "a specific build for magic council pawns ...
    /// a hierarchy between their magic mastery level, considering general should have their affinity maxxed, the elders
    /// are maxxed as well but with primordial affinities"). On their PawnKindDef: <see cref="CompManaCore"/> reads it
    /// instead of rolling the core, and grants the trees when the mage is first trained. Every number is in the Def.
    /// </summary>
    public class CouncilBuild : DefModExtension
    {
        public IntRange stage;
        public FloatRange sensitivity = FloatRange.One;
        /// <summary>The kinds of affinity this rank may have; none: raw mana only.</summary>
        public List<Affinities.Kind> kinds;
        public float affinityChance = 1f;
        /// <summary>Their affinity's tree learned whole, every spell at this level; 0: not given, they train as anyone does.</summary>
        public int ownLevel;
        /// <summary>False: never a Mana Domain, whatever is learned (the user, 2026-11-22: "make sure generals don't have mana zones").</summary>
        public bool domain = true;
        /// <summary>The same for raw mana's tree.</summary>
        public int rawLevel;
        /// <summary>Spells of raw mana they always know, with the way up to them.</summary>
        public List<SpellDef> kit;
        /// <summary>The ceiling of what they train to on top of that: a soldier's years of practice must not reach a God spell.</summary>
        public SpellTier maxTier = SpellTier.God;
        public int maxLevel = 5;

        public static bool Of(Pawn p) => p?.kindDef != null && p.kindDef.HasModExtension<CouncilBuild>();

        public string RollAffinity()
        {
            if (kinds.NullOrEmpty() || !Rand.Chance(affinityChance)) return null;
            List<Affinities.Info> pool = Affinities.All.Where(a => kinds.Contains(a.kind)).ToList();
            return pool.Count == 0 ? null : pool.RandomElement().key;
        }
    }

    [DefOf]
    public static class CouncilDefOf
    {
        public static FactionDef MO_MagicCouncil;

        static CouncilDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(CouncilDefOf));
    }

    /// <summary>
    /// The Magic Council as a faction: hidden (no base, no caravan, no line in the Factions tab), the Empire's ally, and the
    /// enemy of whoever is at war with the Empire but not the other way round (the user: "more like a sub faction, linked
    /// to the Empire"). Made here and not at world creation, so a running save gets it too.
    /// </summary>
    public class GameComponent_MagicCouncil : GameComponent
    {
        public const int GeneralCount = 5, ElderCount = 3;
        private List<Pawn> generals = new List<Pawn>();
        private List<Pawn> elders = new List<Pawn>();
        private bool disbanded;
        // Their names, kept apart: the game discards a dead pawn whose body is gone, and the Council's page still names them.
        private List<string> generalNames = new List<string>(), elderNames = new List<string>();

        public GameComponent_MagicCouncil(Game game) { }

        public static Faction Council => Find.FactionManager.FirstFactionOfDef(CouncilDefOf.MO_MagicCouncil);

        private static GameComponent_MagicCouncil Self => Current.Game?.GetComponent<GameComponent_MagicCouncil>();

        /// <summary>
        /// The Council's five generals and three elders in this game: made once, with the game (or the first time an older save
        /// is loaded), kept as world pawns and saved, so whoever sends a general or an elder sends one of these (the user,
        /// 2026-11-06: fresh for each new game, never again on load). The dead stay listed, dead: they are not replaced.
        /// </summary>
        public static IReadOnlyList<Pawn> Generals => Self?.generals ?? new List<Pawn>();
        public static IReadOnlyList<Pawn> Elders => Self?.elders ?? new List<Pawn>();

        /// <summary>
        /// THE COUNCIL IS NO MORE once its three elders are dead (the user, 2026-11-14: "the magic council is no more whenever the
        /// 3 elder dies"): no stars, no squads, nobody keeps count of the colony's mages. A captive elder still counts as one.
        /// </summary>
        public static bool Disbanded => Self?.disbanded == true;

        /// <summary>Dead, or gone from the game (a roster pawn the game discarded after death).</summary>
        public static bool Dead(Pawn p) => p == null || p.Dead;

        public static IReadOnlyList<string> GeneralNames => Self?.generalNames ?? new List<string>();
        public static IReadOnlyList<string> ElderNames => Self?.elderNames ?? new List<string>();

        /// <summary>Alive but the colony's own now (recruited, enslaved): no longer of the Council. A prisoner still is.</summary>
        public static bool Left(Pawn p) => p != null && !p.Dead && p.Faction == Faction.OfPlayer;

        public static int EldersLeft => Self?.elders.Count(p => !Dead(p) && !Left(p)) ?? 0;
        public static int GeneralsLeft => Self?.generals.Count(p => !Dead(p) && !Left(p)) ?? 0;

        /// <summary>
        /// An elder is dying (CompManaCore.Notify_Killed, inside the game's Kill: they may not read as dead yet), or the hourly
        /// look: the third elder dead disbands the Council.
        /// </summary>
        public static void CheckElders(Pawn dying = null)
        {
            GameComponent_MagicCouncil self = Self;
            if (self == null || self.disbanded || self.elders.Count + self.generals.Count == 0) return;
            if (self.elders.Any(p => !Dead(p) && !Left(p) && p != dying)) return;
            self.disbanded = true;
            GameComponent_Notoriety.Self?.Disband();
            FollowEmpire();
            Find.LetterStack.ReceiveLetter("MO_Council_DisbandedLabel".Translate(), "MO_Council_DisbandedText".Translate(), LetterDefOf.PositiveEvent);
        }

        public override void StartedNewGame() => Ensure();

        public override void LoadedGame() => Ensure();

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref generals, "moGenerals", LookMode.Reference);
            Scribe_Collections.Look(ref elders, "moElders", LookMode.Reference);
            Scribe_Values.Look(ref disbanded, "moCouncilDisbanded");
            Scribe_Collections.Look(ref generalNames, "moGeneralNames", LookMode.Value);
            Scribe_Collections.Look(ref elderNames, "moElderNames", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                generals = generals?.Where(p => p != null).ToList() ?? new List<Pawn>();
                elders = elders?.Where(p => p != null).ToList() ?? new List<Pawn>();
                generalNames = generalNames ?? new List<string>();
                elderNames = elderNames ?? new List<string>();
            }
        }

        private void MakeRoster()
        {
            Faction council = Council;
            if (council == null || generals.Count + elders.Count > 0) return;
            generals = Make("MO_Council_General", GeneralCount, "MO_StaffArch");
            elders = Make("MO_Council_Elder", ElderCount, "MO_StaffWorld");
            if (council.leader == null && elders.Count > 0) council.leader = elders[0];
        }

        // Each holds a staff of their rank that none of the others holds: five of the twelve archstaffs, three of the five
        // World Staffs, a new draw each game.
        private static List<Pawn> Make(string kind, int count, string staffTag)
        {
            PawnKindDef def = DefDatabase<PawnKindDef>.GetNamed(kind);
            List<ThingDef> staffs = DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.weaponTags != null && d.weaponTags.Contains(staffTag)).InRandomOrder().ToList();
            var made = new List<Pawn>();
            for (int i = 0; i < count; i++)
            {
                Pawn p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(def, Council, PawnGenerationContext.NonPlayer, forceGenerateNewPawn: true, mustBeCapableOfViolence: true));
                if (i < staffs.Count && p.equipment != null)
                {
                    p.equipment.DestroyAllEquipment();
                    p.equipment.AddEquipment((ThingWithComps)ThingMaker.MakeThing(staffs[i]));
                }
                Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.KeepForever);
                made.Add(p);
            }
            return made;
        }

        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame % GenDate.TicksPerHour != 0) return;
            FollowEmpire();
            // The roster's dead stay known (the Council's window lists them): back in the world, the game would discard them.
            HashSet<Pawn> kept = Find.WorldPawns.ForcefullyKeptPawns;
            foreach (Pawn p in generals.Concat(elders))
                if (p != null && !kept.Contains(p) && Find.WorldPawns.Contains(p)) kept.Add(p);
            CheckElders();
        }

        private void Ensure()
        {
            if (Council == null) FactionGenerator.CreateFactionAndAddToManager(CouncilDefOf.MO_MagicCouncil);
            FollowEmpire();
            MakeRoster();
            // a save from before the names were kept: the roster as it still is
            if (generalNames.Count == 0) generalNames = generals.Select(p => p.LabelShortCap).ToList();
            if (elderNames.Count == 0) elderNames = elders.Select(p => p.LabelShortCap).ToList();
        }

        // Hostile to the player while the Empire is, or from three stars of notoriety on (GameComponent_Notoriety).
        internal static void FollowEmpire()
        {
            Faction council = Council, empire = Faction.OfEmpire, player = Faction.OfPlayer;
            if (council == null) return;
            if (Disbanded)
            {
                if (council.RelationKindWith(player) == FactionRelationKind.Hostile) council.SetRelationDirect(player, FactionRelationKind.Neutral, false);
                return;
            }
            // a world can be made without the Empire: the stars still decide
            if (empire != null && council.RelationKindWith(empire) != FactionRelationKind.Ally) council.SetRelationDirect(empire, FactionRelationKind.Ally, false);
            bool hostile = (empire != null && empire.HostileTo(player)) || (GameComponent_Notoriety.Self?.Stars ?? 0) >= GameComponent_Notoriety.HostileFrom;
            FactionRelationKind toPlayer = hostile ? FactionRelationKind.Hostile : FactionRelationKind.Neutral;
            if (council.RelationKindWith(player) != toPlayer) council.SetRelationDirect(player, toPlayer, false);
        }
    }
}
