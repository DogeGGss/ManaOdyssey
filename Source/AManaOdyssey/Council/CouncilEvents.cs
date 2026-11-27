using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace ManaOdyssey.Council
{
    /// <summary>The Council's six events, one a rank of notoriety (Keyed MO_Stars_Does1..6 say what each is).</summary>
    public enum CouncilEvent { None, Census, Fine, Warrant, Kidnap, TaskForce, Edict }

    /// <summary>
    /// What the Magic Council SENDS (2026-11-10, the user: commands to trigger the events, and "can high stars like 4 and 5
    /// stars still trigger 3 star events ? for more diversity ?", then all six). A colony with stars draws one now and then
    /// (<see cref="GameComponent_Notoriety"/>): its own rank twice as likely as each rank under it, the peaceful ranks (1, 2)
    /// only while the Council is not hostile, the hostile ones (3 to 6) once it is. Every number here is mine.
    /// </summary>
    public static class CouncilEvents
    {
        public const float WardenPoints = 150f;     // the threat points a warden of a squad stands for: their kind's combat power
        public static int KillsFrom => ManaOdysseySettings.Current.killsFromStars;      // the player's settings; shipped 5: under five stars the Council's blows do not kill

        /// <summary>Whether the Council kills at that many stars, as a sentence: the rank texts and the squads' letters
        /// take it as {KILL}, so they stay true whatever the player set and whichever event the stars drew.</summary>
        public static TaggedString KillLine(int stars) => (stars >= KillsFrom ? "MO_Council_Kills" : "MO_Council_Spares").Translate();

        /// <summary>What the Council does at a rank (MO_Stars_Does1..6).</summary>
        public static TaggedString Does(int rank) => ("MO_Stars_Does" + rank).Translate(KillLine(rank).Named("KILL"));
        public const int AnswerTicks = GenDate.TicksPerDay;

        public static bool Hostile(CouncilEvent e) => e >= CouncilEvent.Warrant;

        private static Faction Council => GameComponent_MagicCouncil.Council;

        public static CouncilEvent Pick(int stars)
        {
            if (stars <= 0) return CouncilEvent.None;
            int top = Mathf.Min(stars, (int)CouncilEvent.Edict);
            int lo = top >= GameComponent_Notoriety.HostileFrom ? (int)CouncilEvent.Warrant : (int)CouncilEvent.Census;
            var pool = new List<CouncilEvent>();
            for (int r = lo; r <= top; r++)
            {
                pool.Add((CouncilEvent)r);
                if (r == top) pool.Add((CouncilEvent)r);   // its own rank twice
            }
            return pool.RandomElement();
        }

        public static bool Send(CouncilEvent e, Map map)
        {
            if (map == null || Council == null || GameComponent_Notoriety.Asleep) return false;
            switch (e)
            {
                case CouncilEvent.Census: return Census(map);
                case CouncilEvent.Fine: return Fine(map);
                case CouncilEvent.Warrant: return Warrant(map);
                case CouncilEvent.None: return false;
                default: return Raid(e, map);
            }
        }

        // ---------------------------------------------------------------------------------------------------------
        // Peaceful: they walk in, wait a day for an answer, and leave

        public static int RegisterFee(Pawn p) => Mathf.RoundToInt(100 * ((p.TryGetComp<Core.CompManaCore>()?.Stage ?? 0) + 1) * ManaOdysseySettings.Current.councilFees);

        private static bool Census(Map map)
        {
            List<Pawn> squad = Wardens(4);
            if (!Arrive(squad, map, PawnsArrivalModeDefOf.EdgeWalkIn)) return false;
            Lord lord = Visit(squad, map);
            List<Pawn> mages = GameComponent_Notoriety.StrongMages();
            if (mages.Count == 0)
            {
                Find.LetterStack.ReceiveLetter("MO_Council_CensusLabel".Translate(), "MO_Council_CensusNone".Translate(), LetterDefOf.NeutralEvent, squad);
                return true;
            }
            int fee = mages.Sum(RegisterFee);
            Ask(CouncilEvent.Census, fee, lord, mages, "MO_Council_CensusLabel".Translate(),
                "MO_Council_CensusText".Translate(mages.Select(p => p.LabelShortCap).ToCommaList(true).Named("PAWNS"), fee.Named("FEE")), squad);
            return true;
        }

        private static bool Fine(Map map)
        {
            List<Pawn> squad = Wardens(6);
            if (!Arrive(squad, map, PawnsArrivalModeDefOf.EdgeWalkIn)) return false;
            Lord lord = Visit(squad, map);
            int fee = Mathf.RoundToInt(Mathf.Max(300, Mathf.RoundToInt(map.wealthWatcher.WealthTotal * 0.02f / 50f) * 50) * ManaOdysseySettings.Current.councilFees);
            Ask(CouncilEvent.Fine, fee, lord, null, "MO_Council_FineLabel".Translate(), "MO_Council_FineText".Translate(fee.Named("FEE")), squad);
            return true;
        }

        private static Lord Visit(List<Pawn> squad, Map map)
        {
            if (!RCellFinder.TryFindRandomSpotJustOutsideColony(squad[0], out IntVec3 spot)) spot = squad[0].Position;
            return LordMaker.MakeNewLord(Council, new LordJob_VisitColony(Council, spot, AnswerTicks + GenDate.TicksPerHour * 2), map, squad);
        }

        private static void Ask(CouncilEvent e, int fee, Lord lord, List<Pawn> mages, string label, string text, List<Pawn> squad)
        {
            int id = GameComponent_Notoriety.Self.Demand(e, fee, lord, mages);
            var letter = (ChoiceLetter_CouncilDemand)LetterMaker.MakeLetter(label, text, NotorietyDefOf.MO_CouncilDemand, new LookTargets(squad), Council);
            letter.id = id;
            letter.StartTimeout(AnswerTicks);
            Find.LetterStack.ReceiveLetter(letter);
        }

        /// <summary>A visiting squad turns on the colony (a refused fine).</summary>
        public static void Assault(Lord lord)
        {
            Map map = lord?.Map;
            if (map == null) return;
            List<Pawn> pawns = lord.ownedPawns.Where(p => p.Spawned && !p.Dead).ToList();
            // Moved over without ending their jobs: removing a lord ends its pawns' jobs, and a visitor left without one on
            // the map's edge (where they walked in) leaves the map that very moment.
            lord.RemovePawns(pawns);
            map.lordManager.RemoveLord(lord);
            if (pawns.Count > 0) LordMaker.MakeNewLord(Council, new LordJob_AssaultColony(Council, canKidnap: true, canTimeoutOrFlee: true, canSteal: false), map, pawns);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Hostile

        /// <summary>3 stars: the warrant's bounty grows, and another hostile faction comes to collect it.</summary>
        private static bool Warrant(Map map)
        {
            GameComponent_Notoriety n = GameComponent_Notoriety.Self;
            Pawn mage = n.Wanted().Select(kv => kv.Key).FirstOrDefault();
            Faction hunters = Find.FactionManager.AllFactionsListForReading.Where(f => !f.IsPlayer && !f.defeated && !f.Hidden && f != Council
                && f.def.humanlikeFaction && f.HostileTo(Faction.OfPlayer) && f.def.pawnGroupMakers != null
                && f.def.pawnGroupMakers.Any(g => g.kindDef == PawnGroupKindDefOf.Combat)).RandomElementWithFallback();
            if (hunters == null || mage == null) return Raid(CouncilEvent.Kidnap, map);   // nobody else wants it: the Council's own squad
            int bounty = n.RaiseBounty();
            float points = StorytellerUtility.DefaultThreatPointsNow(map) * (1f + bounty / 4000f);
            var parms = new IncidentParms
            {
                target = map, faction = hunters, forced = true,
                points = Mathf.Max(points, hunters.def.MinPointsToGeneratePawnGroup(PawnGroupKindDefOf.Combat)),
                raidStrategy = RaidStrategyDefOf.ImmediateAttack, raidArrivalMode = PawnsArrivalModeDefOf.EdgeWalkIn,
                customLetterLabel = "MO_Council_WarrantLabel".Translate(),
                customLetterText = "MO_Council_WarrantText".Translate(mage.LabelShortCap.Named("PAWN"), bounty.Named("BOUNTY"), hunters.Name.Named("FACTION")),
            };
            return IncidentDefOf.RaidEnemy.Worker.TryExecute(parms);
        }

        /// <summary>4 to 6 stars: wardens drop in, with a general (task force), or two and an elder (the Edict).</summary>
        private static bool Raid(CouncilEvent e, Map map)
        {
            float points = StorytellerUtility.DefaultThreatPointsNow(map);
            List<Pawn> leaders = Roster(GameComponent_MagicCouncil.Generals, e == CouncilEvent.TaskForce ? 1 : e == CouncilEvent.Edict ? 2 : 0)
                .Concat(Roster(GameComponent_MagicCouncil.Elders, e == CouncilEvent.Edict ? 1 : 0)).ToList();
            float k = e == CouncilEvent.Kidnap ? 1f : e == CouncilEvent.TaskForce ? 1.2f : 1.5f;
            int min = e == CouncilEvent.Kidnap ? 6 : e == CouncilEvent.TaskForce ? 10 : 16, max = e == CouncilEvent.Kidnap ? 14 : e == CouncilEvent.TaskForce ? 24 : 32;
            List<Pawn> wardens = Wardens(Mathf.Clamp(Mathf.RoundToInt(points * k / WardenPoints), min, max));
            List<Pawn> squad = leaders.Concat(wardens).ToList();
            if (!Arrive(squad, map, PawnsArrivalModeDefOf.EdgeDrop, leaders)) return false;
            Pawn mage = GameComponent_Notoriety.Self?.Wanted().Select(kv => kv.Key).FirstOrDefault();
            LordJob job = e == CouncilEvent.Kidnap ? new LordJob_CouncilCapture(Council, mage)
                : new LordJob_AssaultColony(Council, canKidnap: true, canTimeoutOrFlee: e != CouncilEvent.Edict, canSteal: false);
            LordMaker.MakeNewLord(Council, job, map, squad);

            string who = leaders.Select(p => p.LabelShortCap).ToCommaList(true);
            string key = "MO_Council_" + e + "Text" + (e == CouncilEvent.TaskForce && leaders.Count == 0 ? "NoGeneral" : "");
            TaggedString text = key.Translate(wardens.Count.Named("N"), who.Named("LEADERS"), (mage?.LabelShortCap ?? "MO_Council_YourMages".Translate().Resolve()).Named("PAWN"),
                KillLine(GameComponent_Notoriety.Self?.Stars ?? 0).Named("KILL"));
            Find.LetterStack.ReceiveLetter(("MO_Council_" + e + "Label").Translate(), text, LetterDefOf.ThreatBig, squad, Council);
            return true;
        }

        // The roster's living generals and elders who are out in the world (not on a map, not held by anyone).
        private static List<Pawn> Roster(IReadOnlyList<Pawn> roster, int n) => n <= 0 ? new List<Pawn>()
            : roster.Where(p => p != null && !p.Dead && !p.Spawned && p.Faction == Council && Find.WorldPawns.Contains(p)).InRandomOrder().Take(n).ToList();

        private static List<Pawn> Wardens(int n)
        {
            PawnKindDef kind = PawnKindDef.Named("MO_Council_Warden");
            var made = new List<Pawn>();
            n = Mathf.Max(1, Mathf.RoundToInt(n * ManaOdysseySettings.Current.councilSquadSize));      // the player's settings
            for (int i = 0; i < n; i++)
            {
                try { made.Add(PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, Council, PawnGenerationContext.NonPlayer, forceGenerateNewPawn: true, mustBeCapableOfViolence: true))); }
                catch (Exception ex) { Log.Error($"{ManaOdysseyMod.LogPrefix} a warden could not be made: {ex}"); }
            }
            return made;
        }

        private static bool Arrive(List<Pawn> pawns, Map map, PawnsArrivalModeDef mode, List<Pawn> fromWorld = null)
        {
            var parms = new IncidentParms { target = map, faction = Council, raidArrivalMode = mode };
            if (pawns.Count == 0 || !mode.Worker.TryResolveRaidSpawnCenter(parms)) return false;
            if (fromWorld != null) foreach (Pawn p in fromWorld) Find.WorldPawns.RemovePawn(p);
            mode.Worker.Arrive(pawns, parms);
            return true;
        }

        // ---------------------------------------------------------------------------------------------------------
        // Silver: what lies in storage or in the home area, not forbidden (the squad is on the map: no beacon needed)

        private static IEnumerable<Thing> Silver(Map map) => map.listerThings.ThingsOfDef(ThingDefOf.Silver)
            .Where(t => t.Spawned && !t.IsForbidden(Faction.OfPlayer) && (t.IsInAnyStorage() || map.areaManager.Home[t.Position]));

        public static bool HasSilver(Map map, int amount) => map != null && Silver(map).Sum(t => t.stackCount) >= amount;

        public static bool TakeSilver(Map map, int amount)
        {
            if (!HasSilver(map, amount)) return false;
            foreach (Thing t in Silver(map).ToList())
            {
                if (amount <= 0) break;
                int take = Mathf.Min(amount, t.stackCount);
                t.SplitOff(take).Destroy();
                amount -= take;
            }
            return true;
        }

        // ---------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Under five stars the Council takes and does not kill: a colonist it hurts cannot die for a day after its last blow
        /// (MO_CouncilSpared, preventsDeath), long enough to be carried off or tended. Called from CompManaWarded.
        /// </summary>
        public static void Spare(Pawn pawn, DamageInfo dinfo)
        {
            if (pawn.Faction != Faction.OfPlayer || Council == null || dinfo.Instigator?.Faction != Council) return;
            if ((GameComponent_Notoriety.Self?.Stars ?? 0) >= KillsFrom) return;
            Hediff h = pawn.health.hediffSet.GetFirstHediffOfDef(NotorietyDefOf.MO_CouncilSpared);
            if (h == null) pawn.health.AddHediff(NotorietyDefOf.MO_CouncilSpared);
            else if (h.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears d) d.ticksToDisappear = GenDate.TicksPerDay;
        }
    }

    /// <summary>
    /// The kidnap squad: an assault that, once the wanted mage is down, sends its nearest standing warden to carry them off
    /// the map. The game's raiders only take someone downed within 18 cells of them, and a squad of mages fights from
    /// further: without this they downed the colony and left with no one.
    /// </summary>
    public class LordJob_CouncilCapture : LordJob_AssaultColony
    {
        public Pawn target;

        public LordJob_CouncilCapture() { }

        public LordJob_CouncilCapture(Faction faction, Pawn target) : base(faction, canKidnap: true, canTimeoutOrFlee: true, canSteal: false)
        {
            this.target = target;
        }

        public override void LordJobTick()
        {
            base.LordJobTick();
            if (target == null || Find.TickManager.TicksGame % 120 != 0 || !target.Spawned || !target.Downed || target.Map != lord.Map) return;
            if (lord.ownedPawns.Any(p => p.CurJobDef == JobDefOf.Kidnap && p.CurJob.targetA.Thing == target)) return;
            Pawn taker = lord.ownedPawns.Where(p => p.Spawned && !p.Downed && p.CanReserveAndReach(target, PathEndMode.OnCell, Danger.Deadly))
                .OrderBy(p => p.Position.DistanceToSquared(target.Position)).FirstOrDefault();
            if (taker == null || !RCellFinder.TryFindBestExitSpot(taker, out IntVec3 exit)) return;
            Job job = JobMaker.MakeJob(JobDefOf.Kidnap, target, exit);
            job.count = 1;
            taker.jobs.StartJob(job, JobCondition.InterruptForced);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref target, "moCaptureTarget");
        }
    }

    /// <summary>The census's and the fine's letter: pay or refuse, within a day (unanswered is refused).</summary>
    public class ChoiceLetter_CouncilDemand : ChoiceLetter
    {
        public int id;

        public override IEnumerable<DiaOption> Choices
        {
            get
            {
                GameComponent_Notoriety n = GameComponent_Notoriety.Self;
                if (ArchivedOnly || n == null || !n.Pending(id))
                {
                    yield return Option_Close;
                    yield break;
                }
                bool census = n.DemandKind == CouncilEvent.Census;
                int fee = n.DemandFee;
                var pay = new DiaOption((census ? "MO_Council_Register" : "MO_Council_Pay").Translate(fee.Named("FEE")))
                {
                    action = () => { n.Answer(true); Find.LetterStack.RemoveLetter(this); },
                    resolveTree = true,
                };
                if (!CouncilEvents.HasSilver(n.DemandMap, fee)) pay.Disable("MO_Council_NeedSilver".Translate(fee.Named("FEE")));
                yield return pay;
                yield return new DiaOption((census ? "MO_Council_Decline" : "MO_Council_Refuse").Translate())
                {
                    action = () => { n.Answer(false); Find.LetterStack.RemoveLetter(this); },
                    resolveTree = true,
                };
                yield return Option_Postpone;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref id, "moDemandId");
        }
    }
}
