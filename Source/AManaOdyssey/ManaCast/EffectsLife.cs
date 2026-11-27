using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace ManaOdyssey
{
    // ═════════════════════════════════════════════════════════════════════════
    // What spells do to PEOPLE beyond hurting them: healing, bringing back,
    // ageing, feeding, calming, taking control (2026-10-24, the spell
    // integration). Generic: each affinity's casts set the numbers.
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>Who an effect on people reaches: the one aimed at, or everyone fitting within a radius of the moment.</summary>
    internal static class SpellPeople
    {
        private static readonly List<Pawn> found = new List<Pawn>();

        public static List<Pawn> Find(SpellRun run, SpellMoment moment, Vector3 at, float radius, bool allies, bool enemies, bool notSelf = false)
        {
            found.Clear();
            if (radius <= 0f)
            {
                if (SpellEffect.Struck(run, moment) is Pawn one && !one.Dead) found.Add(one);
                return found;
            }
            float r = Mathf.Min(run.Size(radius), GenRadial.MaxRadialPatternRadius - 1f);
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(at.ToIntVec3(), run.map, r, true))
            {
                if (!(t is Pawn p) || p.Dead || (notSelf && p == run.caster)) continue;
                bool enemy = run.IsEnemy(p);
                if (enemy ? enemies : allies) found.Add(p);
            }
            return found;
        }
    }

    /// <summary>
    /// HEALS: wounds close, the worst first, on the one aimed at, or on every ally within the radius. It can also tend
    /// what bleeds, take blood loss away, cure the illnesses named, close only what is recent (time turned back), close
    /// old scars, and make the caster pay in their own blood. The Healing passives make all of it stronger.
    /// </summary>
    public class SpellEffect_Heal : SpellEffect
    {
        public float amount = 10f;
        public float radius;
        public bool notSelf;
        public bool tend;
        public float tendQuality = 0.6f;
        public float bloodLoss;
        public List<HediffDef> cure;
        /// <summary>Above 0: only wounds newer than that many seconds.</summary>
        public float maxAge;
        public bool scars;
        /// <summary>Damage the caster takes, as their own blood (Transfuse).</summary>
        public float casterCost;
        public bool enemies;

        private static readonly List<Hediff> work = new List<Hediff>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            float factor = run.PassiveFactor(PassiveStat.Healing);
            float points = run.Power(amount) * factor;
            List<Pawn> who = SpellPeople.Find(run, moment, PosOf(run, moment), radius, true, enemies, notSelf);
            for (int i = 0; i < who.Count; i++) HealOne(who[i], points, factor);
            if (casterCost > 0f && run.caster != null && !run.caster.Dead && who.Count > 0)
                run.caster.TakeDamage(new DamageInfo(DamageDefOf.Cut, casterCost, 999f, -1f, run.caster));
        }

        public void HealOne(Pawn p, float points, float factor)
        {
            if (p?.health == null || p.Dead) return;
            HediffSet set = p.health.hediffSet;
            if (!cure.NullOrEmpty())
                foreach (HediffDef d in cure)
                {
                    Hediff h = set.GetFirstHediffOfDef(d);
                    if (h != null) p.health.RemoveHediff(h);
                }
            if (bloodLoss > 0f)
            {
                Hediff loss = set.GetFirstHediffOfDef(HediffDefOf.BloodLoss);
                if (loss != null) loss.Severity = Mathf.Max(0f, loss.Severity - bloodLoss * factor);
            }
            if (tend)
            {
                work.Clear();
                work.AddRange(set.hediffs);
                int n = 0;
                foreach (Hediff h in work)
                    if (h.Bleeding && h.TendableNow()) h.Tended(Mathf.Clamp01(tendQuality * factor), 1f, n++);
            }
            if (points <= 0f) return;
            work.Clear();
            int ageLimit = maxAge > 0f ? Mathf.RoundToInt(maxAge * 60f) : int.MaxValue;
            foreach (Hediff h in set.hediffs)
                if (h is Hediff_Injury inj && (scars || !inj.IsPermanent()) && inj.ageTicks <= ageLimit) work.Add(h);
            work.Sort((a, b) => b.Severity.CompareTo(a.Severity));
            for (int i = 0; i < work.Count && points > 0f; i++)
            {
                var inj = (Hediff_Injury)work[i];
                float take = Mathf.Min(points, inj.Severity);
                inj.Heal(take);
                points -= take;
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    public class HediffCompProperties_Regen : HediffCompProperties
    {
        public float amount = 1f;
        public float interval = 1f;
        public float radius;
        public bool tend;

        public HediffCompProperties_Regen() { compClass = typeof(HediffComp_Regen); }
    }

    /// <summary>
    /// While the hediff lasts its bearer mends a little every interval; with a radius, everyone near them does (an aura).
    /// Laid by a spell, it mends as much more as the spell's level, potency and the caster's Healing passives say.
    /// </summary>
    public class HediffComp_Regen : HediffComp, ISpellScaled
    {
        public float factor = 1f;

        private HediffCompProperties_Regen Props => (HediffCompProperties_Regen)props;
        private static readonly SpellEffect_Heal mender = new SpellEffect_Heal();

        public void Scale(SpellRun run)
        {
            factor = run.Power(1f) * run.PassiveFactor(PassiveStat.Healing);
        }

        public override void CompPostTick(ref float severityAdjustment)
        {
            Pawn pawn = Pawn;
            if (pawn == null || !pawn.Spawned || pawn.Dead || !pawn.IsHashIntervalTick(Mathf.Max(1, Mathf.RoundToInt(Props.interval * 60f)))) return;
            mender.tend = Props.tend;
            if (Props.radius <= 0f) { mender.HealOne(pawn, Props.amount, factor); return; }
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(pawn.Position, pawn.Map, Mathf.Min(Props.radius, GenRadial.MaxRadialPatternRadius - 1f), true))
                if (t is Pawn p && !p.Dead && !p.HostileTo(pawn)) mender.HealOne(p, Props.amount, factor);
        }

        public override void CompExposeData()
        {
            Scribe_Values.Look(ref factor, "moRegenFactor", 1f);
        }
    }

    /// <summary>
    /// BRINGS BACK THE DEAD: the body aimed at (aim Thing with Corpse among its targets), or every body of an ally within
    /// the radius that died less than `maxAge` seconds ago. The game's own resurrection; whole again with `heal`.
    /// </summary>
    public class SpellEffect_Resurrect : SpellEffect
    {
        public float radius;
        public float maxAge;
        public bool heal;
        public bool sickness = true;
        /// <summary>Laid on the caster only if someone rose (seconds: `priceDuration`).</summary>
        public HediffDef price;
        public float priceDuration = 60f;
        /// <summary>No body there: one of the colony's dead whose body is gone is raised on the spot (chosen from a list).</summary>
        public bool lost;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            int raised = 0;
            IntVec3 spot = PosOf(run, moment).ToIntVec3();
            if (radius <= 0f)
            {
                if (Struck(run, moment) is Corpse c && Raise(run, c.InnerPawn)) raised++;
            }
            else
            {
                SpellArea.Things(run, spot, radius, found);
                int now = Find.TickManager.TicksGame;
                foreach (Thing t in found)
                {
                    if (!(t is Corpse corpse) || corpse.InnerPawn == null || corpse.InnerPawn.HostileTo(run.caster)) continue;
                    if (maxAge > 0f && now - corpse.timeOfDeath > maxAge * 60f) continue;
                    if (Raise(run, corpse.InnerPawn)) raised++;
                }
            }
            if (raised > 0) { Pay(run); return; }
            if (lost) Lost(run, spot);
        }

        // The colony's dead whose bodies are gone (burnt, eaten, lost on a far map): kept by the world, never discarded.
        private void Lost(SpellRun run, IntVec3 spot)
        {
            Map map = run.map;
            var gone = Find.WorldPawns.AllPawnsDead.Where(p => p.Faction == Faction.OfPlayer && p.RaceProps.Humanlike && !p.Discarded && p.Corpse == null).ToList();
            if (gone.Count == 0) { Messages.Message("MO_Resurrect_NoneLost".Translate(), MessageTypeDefOf.RejectInput, false); return; }
            var options = gone.Select(p => new FloatMenuOption(p.LabelShortCap, () =>
            {
                if (map == null || !p.Dead || p.Discarded || !ResurrectionUtility.TryResurrect(p, new ResurrectionParams { dontSpawn = true })) return;
                if (Find.WorldPawns.Contains(p)) Find.WorldPawns.RemovePawn(p);
                IntVec3 at = CellFinder.StandableCellNear(spot, map, 3f, null);
                GenSpawn.Spawn(p, at.IsValid ? at : spot, map);
                After(p);
                Pay(run);
            })).ToList();
            Find.WindowStack.Add(new FloatMenu(options, "MO_Resurrect_Whom".Translate()));
        }

        private void Pay(SpellRun run)
        {
            if (price == null || run.caster == null || run.caster.Dead) return;
            Hediff h = run.caster.health.AddHediff(price);
            HediffComp_Disappears timer = h.TryGetComp<HediffComp_Disappears>();
            if (timer != null) timer.ticksToDisappear = timer.disappearsAfterTicks = Mathf.Max(60, Mathf.RoundToInt(priceDuration * 60f));
        }

        private bool Raise(SpellRun run, Pawn pawn)
        {
            if (pawn == null || !pawn.Dead) return false;
            var p = new ResurrectionParams { gettingScarsChance = 0f, canKidnap = false, canTimeoutOrFlee = false, useAvoidGridSmart = true, canSteal = false, invisibleStun = false };
            if (!ResurrectionUtility.TryResurrect(pawn, p)) return false;
            After(pawn);
            return true;
        }

        private void After(Pawn pawn)
        {
            if (!sickness)
            {
                Hediff s = pawn.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.ResurrectionSickness);
                if (s != null) pawn.health.RemoveHediff(s);
            }
            if (heal) new SpellEffect_Heal { amount = 9999f, tend = true, bloodLoss = 1f }.HealOne(pawn, 9999f, 1f);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>
    /// HOLLOWING: the affinity of the one struck is torn out of them (sealed: its tree read only, its spells not cast)
    /// and the caster holds it besides their own, in no slot. With `giveBack`: what was torn out of the one struck
    /// (or of everyone within the radius) comes back (Second Dawn).
    /// </summary>
    public class SpellEffect_TakeAffinity : SpellEffect
    {
        public bool giveBack;
        public float radius;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (giveBack)
            {
                foreach (Pawn p in SpellPeople.Find(run, moment, PosOf(run, moment), radius, true, true).ToList())
                {
                    List<string> back = p.TryGetComp<Core.CompManaCore>()?.GiveBack();
                    if (back != null && back.Count > 0)
                        Messages.Message("MO_Affinity_GivenBack".Translate(p.LabelShort.Named("PAWN"), string.Join(", ", back.Select(Core.Affinities.Label)).Named("AFFINITY")), p, MessageTypeDefOf.PositiveEvent, false);
                }
                return;
            }
            if (!(Struck(run, moment) is Pawn who) || who.Dead || who == run.caster) return;
            Core.CompManaCore theirs = who.TryGetComp<Core.CompManaCore>(), mine = run.caster?.TryGetComp<Core.CompManaCore>();
            if (theirs == null || mine == null) return;
            string key = theirs.TakeOwn();
            if (key == null) return;
            mine.Steal(key);
            mine.TakeLearned(theirs, key);
            Messages.Message("MO_Affinity_Taken".Translate(run.caster.LabelShort.Named("CASTER"), Core.Affinities.Label(key).Named("AFFINITY"), who.LabelShort.Named("PAWN")), who, MessageTypeDefOf.NeutralEvent, false);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>
    /// AGES or REJUVENATES: years added to the one aimed at (or every enemy within the radius; every ally with `allies`),
    /// negative years taking them away. `casterYears` is what the caster pays. `cureAge` also takes away the chronic
    /// illnesses of old age; with `kill`, those aged past their race's span die of it. The Years passives scale it.
    /// </summary>
    public class SpellEffect_Age : SpellEffect
    {
        public float years;
        public float casterYears;
        public float radius;
        public bool allies;
        public bool cureAge;
        public bool kill;
        /// <summary>Years: rejuvenation stops here (never below one year; someone already younger is left as they are).</summary>
        public float minAge;

        private static readonly string[] OfAge = { "BadBack", "Frail", "Cataract", "Dementia", "Alzheimers", "HearingLoss", "HeartArteryBlockage" };

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            float f = run.PassiveFactor(PassiveStat.Years);
            if (years != 0f)
            {
                List<Pawn> who = SpellPeople.Find(run, moment, PosOf(run, moment), radius, allies, !allies);
                for (int i = 0; i < who.Count; i++) AgeOne(who[i], years * f * (years > 0f ? run.potency : 1f));
            }
            if (casterYears != 0f && run.caster != null)
                AgeOne(run.caster, casterYears * f * (casterYears > 0f ? Core.MagicStatDefOf.Of(run.caster, Core.MagicStatDefOf.MO_SpellPrice) : 1f));
        }

        private void AgeOne(Pawn p, float y)
        {
            if (p?.ageTracker == null || p.Dead) return;
            long ticks = (long)(y * GenDate.TicksPerYear);
            long now = p.ageTracker.AgeBiologicalTicks;
            p.ageTracker.AgeBiologicalTicks = System.Math.Max(System.Math.Min(now, (long)(System.Math.Max(1f, minAge) * GenDate.TicksPerYear)), now + ticks);
            if (cureAge && y < 0f)
                foreach (string name in OfAge)
                {
                    HediffDef d = DefDatabase<HediffDef>.GetNamedSilentFail(name);
                    Hediff h = d != null ? p.health.hediffSet.GetFirstHediffOfDef(d) : null;
                    if (h != null) p.health.RemoveHediff(h);
                }
            if (kill && y > 0f && p.RaceProps != null && p.ageTracker.AgeBiologicalYearsFloat > p.RaceProps.lifeExpectancy * 1.5f) p.Kill(null);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>The one aimed at (or every ally within the radius) is fed: their food need filled by `nutrition`.</summary>
    public class SpellEffect_Feed : SpellEffect
    {
        public float nutrition = 1f;
        public float radius;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            List<Pawn> who = SpellPeople.Find(run, moment, PosOf(run, moment), radius, true, false);
            foreach (Pawn p in who)
                if (p.needs?.food != null) p.needs.food.CurLevelPercentage = Mathf.Min(1f, p.needs.food.CurLevelPercentage + nutrition);
        }
    }

    /// <summary>A downed ally aimed at is laid in the nearest bed they may use, as a rescuer would have carried them.</summary>
    public class SpellEffect_Rescue : SpellEffect
    {
        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!(Struck(run, moment) is Pawn p) || !p.Spawned || !p.Downed || p.InBed()) return;
            Building_Bed bed = RestUtility.FindBedFor(p, run.caster ?? p, false, true) ?? RestUtility.FindPatientBedFor(p);
            if (bed == null) { Messages.Message("MO_Cast_NoBed".Translate(p.Named("PAWN")), p, MessageTypeDefOf.RejectInput, false); return; }
            p.DeSpawn();
            GenSpawn.Spawn(p, RestUtility.GetBedSleepingSlotPosFor(p, bed), bed.Map);
            RestUtility.TuckIntoBed(bed, run.caster ?? p, p, true);
        }
    }

    /// <summary>Mental breaks end for everyone within the radius; each is given `thought`, if one is set.</summary>
    public class SpellEffect_Calm : SpellEffect
    {
        public float radius = 5f;
        public ThoughtDef thought;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            List<Pawn> who = SpellPeople.Find(run, moment, PosOf(run, moment), radius, true, true);
            foreach (Pawn p in who)
            {
                p.MentalState?.RecoverFromState();
                if (thought != null) p.needs?.mood?.thoughts?.memories?.TryGainMemory(thought);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
    }

    /// <summary>A mood memory for every colonist within the radius (0: the whole map), with recreation if `joy`.</summary>
    public class SpellEffect_Thought : SpellEffect
    {
        public ThoughtDef thought;
        public float radius;
        public float joy;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Vector3 at = PosOf(run, moment);
            float r = run.Size(radius);
            foreach (Pawn p in run.map.mapPawns.FreeColonistsSpawned)
            {
                if (radius > 0f && (p.Position.ToVector3Shifted() - at).sqrMagnitude > r * r) continue;
                if (thought != null) p.needs?.mood?.thoughts?.memories?.TryGainMemory(thought);
                if (joy > 0f) p.needs?.joy?.GainJoy(joy, JoyKindDefOf.Meditative);
            }
        }
    }

    /// <summary>Takes memories out of the one aimed at: every bad one, or with `all` every one.</summary>
    public class SpellEffect_Forget : SpellEffect
    {
        public bool all;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!(Struck(run, moment) is Pawn p)) return;
            MemoryThoughtHandler mem = p.needs?.mood?.thoughts?.memories;
            if (mem == null) return;
            var list = new List<Thought_Memory>(mem.Memories);
            foreach (Thought_Memory m in list)
                if (all || m.MoodOffset() < 0f) mem.RemoveMemory(m);
        }
    }

    /// <summary>The one aimed at drops what they hold; with `pull` it lands at the caster's feet.</summary>
    public class SpellEffect_Disarm : SpellEffect
    {
        public bool pull;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!(Struck(run, moment) is Pawn p) || p.equipment?.Primary == null || !p.Spawned) return;
            if (!p.equipment.TryDropEquipment(p.equipment.Primary, out ThingWithComps dropped, p.Position)) return;
            if (pull && dropped != null && run.caster != null && run.caster.Spawned && dropped.Spawned)
            {
                dropped.DeSpawn();
                GenPlace.TryPlaceThing(dropped, run.caster.Position, run.caster.Map, ThingPlaceMode.Near);
            }
        }
    }

    /// <summary>
    /// CONTROL: the one aimed at fights for the caster's side for `duration` seconds, then goes back to their own. Kept
    /// by a hediff (MO_SpellControlled) that remembers their faction, so a save in between is safe.
    /// </summary>
    public class SpellEffect_Control : SpellEffect
    {
        public float duration = 15f;
        public HediffDef hediff;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!(Struck(run, moment) is Pawn p) || p.Dead || run.caster?.Faction == null || p.Faction == run.caster.Faction) return;
            HediffDef def = hediff ?? DefDatabase<HediffDef>.GetNamedSilentFail("MO_SpellControlled");
            if (def == null) return;
            Hediff h = HediffMaker.MakeHediff(def, p);
            HediffComp_Controlled c = h.TryGetComp<HediffComp_Controlled>();
            if (c == null) return;
            c.endTick = Find.TickManager.TicksGame + Mathf.RoundToInt(run.Time(duration) * 60f);
            if (p.Faction == Faction.OfPlayer)
            {
                // One of the colony's is never taken out of it: a colonist who leaves the faction and comes back has their
                // work priorities and medical care reset, an animal its master and bond. They turn on whoever is near instead.
                MentalStateDef state = p.RaceProps.Humanlike ? DefDatabase<MentalStateDef>.GetNamedSilentFail("MO_Marionette") ?? MentalStateDefOf.Berserk
                    : p.RaceProps.IsMechanoid ? MentalStateDefOf.BerserkMechanoid : MentalStateDefOf.Manhunter;
                if (state == null || !p.mindState.mentalStateHandler.TryStartMentalState(state, null, forced: true, forceWake: true, transitionSilently: true)) return;
                c.turned = state;
                p.health.AddHediff(h);
                return;
            }
            c.was = p.Faction;
            // killed while the colony holds their strings, they die as who they were (HediffComp_Controlled.Notify_PawnKilled)
            c.quiet = run.caster.Faction == Faction.OfPlayer && !p.forceNoDeathNotification;
            if (c.quiet) p.forceNoDeathNotification = true;
            p.health.AddHediff(h);
            p.GetLord()?.Notify_PawnLost(p, PawnLostCondition.ChangedFaction);
            p.SetFaction(run.caster.Faction);
            p.jobs?.StopAll();
        }
    }

    public class HediffCompProperties_Controlled : HediffCompProperties
    {
        public HediffCompProperties_Controlled() { compClass = typeof(HediffComp_Controlled); }
    }

    public class HediffComp_Controlled : HediffComp
    {
        public Faction was;
        public int endTick;
        /// <summary>One of the colony's: no change of faction, this mental state for as long.</summary>
        public MentalStateDef turned;
        /// <summary>Their death while held sends no colonist's death letter (the game decides that before anything else in Kill).</summary>
        public bool quiet;

        public override bool CompShouldRemove => Find.TickManager.TicksGame >= endTick;

        /// <summary>
        /// A puppet killed while it is held dies as who they were: a raider on the colony's strings got a colonist's death
        /// letter, mourning and a grave (release tests, 2026-11-24). First thing in the game's Kill, before its thoughts.
        /// </summary>
        public override void Notify_PawnKilled()
        {
            Pawn p = Pawn;
            if (p == null || was == null || p.Faction == was) return;
            p.SetFaction(was);
        }

        public override void CompPostPostRemoved()
        {
            Pawn p = Pawn;
            if (p == null) return;
            if (quiet) p.forceNoDeathNotification = false;
            if (turned != null)
            {
                if (!p.Dead && p.MentalStateDef == turned) p.MentalState.RecoverFromState();
                return;
            }
            if (p.Dead || was == null || p.Faction == was) return;
            p.GetLord()?.Notify_PawnLost(p, PawnLostCondition.ChangedFaction);
            p.SetFaction(was);
            p.jobs?.StopAll();
        }

        public override void CompExposeData()
        {
            Scribe_References.Look(ref was, "moWas");
            Scribe_Values.Look(ref endTick, "moEnd");
            Scribe_Defs.Look(ref turned, "moTurned");
            Scribe_Values.Look(ref quiet, "moQuiet");
        }
    }
}
