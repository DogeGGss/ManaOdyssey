using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace ManaOdyssey
{
    /// <summary>
    /// MECHANIST (2026-11-15), Metal's fifth path, for Biotech's mechs (the user: "a whole mech branch ... linked to
    /// mechanoids and mechanitor role"). Its spells exist only with Biotech (their Defs carry MayRequire). The user's three
    /// rules: the support spells work for ANY Metal mage on the colony's mechs, a mechlink only adds; a mech the magic
    /// makes or takes (Scrapborn, Override, Reforge) is KEPT for good only by a mechanitor mage with free bandwidth for
    /// it, else it lasts a while and falls; a Metal mage is NOT a mechanitor without a mechlink. Every number is mine.
    /// </summary>
    public static class MechMagic
    {
        /// <summary>Whose mech it is: the mage whose magic holds it, else its mechanitor.</summary>
        public static Pawn MasterOf(Pawn p)
        {
            if (p == null || !p.RaceProps.IsMechanoid) return null;
            foreach (Hediff h in p.health.hediffSet.hediffs)
                if (h.TryGetComp<HediffComp_MageMech>() is HediffComp_MageMech c && c.master != null) return c.master;
            return p.GetOverseer();
        }

        public static bool IsMech(Thing t) => (t as Pawn ?? (t as Corpse)?.InnerPawn)?.RaceProps?.IsMechanoid == true;

        /// <summary>A spell that touches mechs only: aimed at one (<c>mechs</c>) or a pulse that strikes no one else.</summary>
        public static bool OnlyMechs(SpellDef s) => s?.cast != null && (s.cast.mechs || s.cast.effects != null && s.cast.effects.Any(e => e is SpellEffect_MechPulse));

        /// <summary>
        /// A mech the magic made or took wears its mage's colour (the game's own body tint, <c>skinColorTint</c>): one
        /// hediff an affinity of Metal's family, MO_Mech_Bound_&lt;affinity&gt;; another mage's colour is taken off first.
        /// </summary>
        public static void Tint(Pawn mech, string affinity)
        {
            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail("MO_Mech_Bound_" + affinity) ?? DefDatabase<HediffDef>.GetNamedSilentFail("MO_Mech_Bound_Metal");
            if (def == null) return;
            foreach (Hediff old in mech.health.hediffSet.hediffs.Where(h => h.def.defName.StartsWith("MO_Mech_Bound_")).ToList())
                mech.health.RemoveHediff(old);
            mech.health.AddHediff(def);
        }

        /// <summary>A mechanitor mage with free bandwidth for this mech: they can keep it.</summary>
        public static bool CanKeep(Pawn mage, Pawn mech)
        {
            if (mage?.mechanitor == null || !MechanitorUtility.IsMechanitor(mage) || mech?.OverseerSubject == null) return false;
            return mage.mechanitor.TotalBandwidth - mage.mechanitor.UsedBandwidth >= mech.GetStatValue(StatDefOf.BandwidthCost);
        }

        public static void ChangeSide(Pawn mech, Faction to)
        {
            if (mech.Faction == to) return;
            mech.GetLord()?.Notify_PawnLost(mech, PawnLostCondition.ChangedFaction);
            if (mech.guest?.HostFaction != null) mech.guest.SetGuestStatus(null);
            mech.SetFaction(to);
        }

        /// <summary>
        /// The mech is the mage's now: KEPT for good, overseen by them, when they are a mechanitor with bandwidth for it
        /// (and <paramref name="keepable"/>); else bound by <paramref name="hediff"/> until <paramref name="endTick"/>,
        /// then it falls as <paramref name="fall"/> says. True when it is kept.
        /// </summary>
        public static bool Take(Pawn mage, Pawn mech, string affinity, HediffDef hediff, int endTick, MechFall fall, bool keepable = true)
        {
            if (mage == null || mech == null || mech.Dead) return false;
            ChangeSide(mech, mage.Faction);
            mech.jobs?.StopAll();
            Tint(mech, affinity);
            if (keepable && CanKeep(mage, mech))
            {
                mage.relations.AddDirectRelation(PawnRelationDefOf.Overseer, mech);
                if (mage.Faction == Faction.OfPlayer)
                    Messages.Message("MO_Mech_Kept".Translate(mech.LabelShortCap.Named("MECH"), mage.LabelShortCap.Named("MAGE")), mech, MessageTypeDefOf.PositiveEvent, false);
                return true;
            }
            if (mage.Faction != Faction.OfPlayer) mage.GetLord()?.AddPawn(mech);
            if (hediff == null) return false;
            Hediff h = HediffMaker.MakeHediff(hediff, mech);
            if (h.TryGetComp<HediffComp_MageMech>() is HediffComp_MageMech c) { c.master = mage; c.endTick = endTick; c.fall = fall; }
            mech.health.AddHediff(h);
            return false;
        }

        /// <summary>Ticks from now to the next dawn (6 in the morning), never less than an hour: Legion's night.</summary>
        public static int UntilDawn(Map map)
        {
            int toDawn = (15000 - GenLocalDate.DayTick(map) + 60000) % 60000;
            if (toDawn < 2500) toDawn += 60000;
            return toDawn;
        }
    }

    public enum MechFall
    {
        /// <summary>It shuts down: dead, its wreck left where it stood.</summary>
        Wreck,
        /// <summary>It comes apart: no wreck, a chunk of slag.</summary>
        Slag,
    }

    public class HediffCompProperties_MageMech : HediffCompProperties
    {
        /// <summary>Played where it falls.</summary>
        public VfxDef fallFx;
        public HediffCompProperties_MageMech() { compClass = typeof(HediffComp_MageMech); }
    }

    /// <summary>A mech the magic holds for a while: when its time is up it falls (shuts down, or comes apart into slag).</summary>
    public class HediffComp_MageMech : HediffComp
    {
        public Pawn master;
        public int endTick = -1;
        public MechFall fall;
        private bool falling;

        public override void CompPostTickInterval(ref float severityAdjustment, int delta)
        {
            Pawn p = Pawn;
            if (falling || p == null || p.Dead || endTick < 0 || Find.TickManager.TicksGame < endTick) return;
            falling = true;
            // not killed inside its own hediff's tick
            if (p.MapHeld?.GetComponent<MapComponent_ManaCast>() is MapComponent_ManaCast clock) clock.After(1, Fall);
            else Fall();
        }

        /// <summary>The magic taken off it (Dispel, anti-magic) before its time: it falls all the same.</summary>
        public override void CompPostPostRemoved()
        {
            if (falling || Pawn == null || Pawn.Dead) return;
            falling = true;
            if (Pawn.MapHeld?.GetComponent<MapComponent_ManaCast>() is MapComponent_ManaCast clock) clock.After(1, Fall);
        }

        public void Fall()
        {
            Pawn p = Pawn;
            if (p == null || p.Dead || p.Destroyed) return;
            // bound again since (a Reforge of its wreck): the new binding decides when it falls
            if (p.health.hediffSet.hediffs.Any(h => h.TryGetComp<HediffComp_MageMech>() is HediffComp_MageMech other && other != this)) return;
            Map map = p.MapHeld;
            IntVec3 cell = p.PositionHeld;
            VfxDef fx = ((HediffCompProperties_MageMech)props).fallFx;
            if (fx != null && p.Spawned) VfxPlayer.Play(fx, map, p.DrawPos);
            p.Kill(null);
            if (fall != MechFall.Slag || map == null) return;
            Corpse c = p.Corpse;
            if (c != null && !c.Destroyed) c.Destroy();
            if (cell.InBounds(map)) GenPlace.TryPlaceThing(ThingMaker.MakeThing(ThingDefOf.ChunkSlagSteel), cell, map, ThingPlaceMode.Near);
        }

        public override string CompLabelInBracketsExtra =>
            endTick < 0 ? null : Mathf.Max(0, endTick - Find.TickManager.TicksGame).ToStringTicksToPeriod(allowSeconds: true, shortForm: true);

        public override void CompExposeData()
        {
            Scribe_References.Look(ref master, "moMaster");
            Scribe_Values.Look(ref endTick, "moEndTick", -1);
            Scribe_Values.Look(ref fall, "moFall");
            Scribe_Values.Look(ref falling, "moFalling");
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Effects
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>JUMPSTART: the mage's mana poured into a mech's power: <c>energy</c> points (most mechs hold 100), x the spell's power.</summary>
    public class SpellEffect_MechPower : SpellEffect
    {
        public float energy = 30f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!(Struck(run, moment) is Pawn mech) || !mech.RaceProps.IsMechanoid || mech.Dead) return;
            Need_MechEnergy need = mech.needs?.energy;
            if (need != null) need.CurLevel = Mathf.Min(need.MaxLevel, need.CurLevel + run.Power(energy));
        }
    }

    /// <summary>MAGNETIC PULSE: every enemy mech within the radius is struck and stunned; no one else is touched.</summary>
    public class SpellEffect_MechPulse : SpellEffect
    {
        public float radius = 5f;
        public float damage = 6f;
        public float stun = 4f;

        private static readonly List<Pawn> found = new List<Pawn>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            IntVec3 c = PosOf(run, moment).ToIntVec3();
            if (map == null || !c.InBounds(map)) return;
            found.Clear();
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(c, map, Mathf.Min(run.Size(radius), GenRadial.MaxRadialPatternRadius - 1f), true))
                if (t is Pawn p && !p.Dead && p.RaceProps.IsMechanoid && run.IsEnemy(p)) found.Add(p);
            foreach (Pawn p in found)
                SpellEffect_Strike.Hit(run, p, DamageDefOf.Blunt, run.Damage(damage), 0f, 0f, 0f, run.Time(stun), null, AffinityOf(run));
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, aim.cell, ctx.Size(radius));
    }

    /// <summary>OVERRIDE: one enemy mech is the mage's for <c>seconds</c>, then it shuts down; a mechanitor mage with free
    /// bandwidth keeps it. A mech bound to a mechanitor already cannot be taken.</summary>
    public class SpellEffect_TakeMech : SpellEffect
    {
        public HediffDef hediff;
        public float seconds = 60f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!(Struck(run, moment) is Pawn mech) || !mech.RaceProps.IsMechanoid || mech.Dead || run.caster == null) return;
            if (mech.GetOverseer() != null)
            {
                Messages.Message("MO_Mech_Overseen".Translate(mech.LabelShortCap.Named("MECH")), mech, MessageTypeDefOf.RejectInput, false);
                return;
            }
            MechMagic.Take(run.caster, mech, run.spell.affinity, hediff, Find.TickManager.TicksGame + Mathf.RoundToInt(run.SummonTime(seconds) * 60f), MechFall.Wreck);
        }
    }

    /// <summary>SCRAPBORN: a real mech built where the spell lands, of the kind its level calls for (<c>kinds</c>, Novice-sized
    /// first); it lasts <c>seconds</c> and comes apart into slag, unless a mechanitor mage has the bandwidth to keep it.</summary>
    public class SpellEffect_Scrapborn : SpellEffect
    {
        public List<PawnKindDef> kinds;
        public HediffDef hediff;
        public float seconds = 90f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            IntVec3 c = PosOf(run, moment).ToIntVec3();
            if (kinds.NullOrEmpty() || map == null || run.caster == null || !c.InBounds(map)) return;
            PawnKindDef kind = kinds[Mathf.Clamp(run.level - 1, 0, kinds.Count - 1)];
            if (!CellFinder.TryFindRandomCellNear(c, map, 2, x => x.Standable(map) && x.GetFirstPawn(map) == null, out IntVec3 spot)) spot = c;
            Pawn mech = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, run.caster.Faction, forceGenerateNewPawn: true));
            GenSpawn.Spawn(mech, spot, map, Rot4.South);
            MechMagic.Take(run.caster, mech, run.spell.affinity, hediff, Find.TickManager.TicksGame + Mathf.RoundToInt(run.SummonTime(seconds) * 60f), MechFall.Slag);
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (kinds.NullOrEmpty()) yield return "SpellEffect_Scrapborn has no <kinds>";
        }
    }

    /// <summary>REFORGE: a mech's wreck stands up again as the mage's, whole; it lasts <c>seconds</c> and shuts down again,
    /// unless a mechanitor mage has the bandwidth to keep it.</summary>
    public class SpellEffect_Reforge : SpellEffect
    {
        public HediffDef hediff;
        public float seconds = 120f;

        private static readonly SpellEffect_Heal mender = new SpellEffect_Heal { scars = true };

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!(Struck(run, moment) is Corpse c) || run.caster == null) return;
            Pawn mech = c.InnerPawn;
            if (mech == null || !mech.RaceProps.IsMechanoid) return;
            if (!ResurrectionUtility.TryResurrect(mech, new ResurrectionParams { gettingScarsChance = 0f, canKidnap = false, canTimeoutOrFlee = false, useAvoidGridSmart = true, canSteal = false, invisibleStun = false }))
                return;
            Hediff sick = mech.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.ResurrectionSickness);
            if (sick != null) mech.health.RemoveHediff(sick);
            mender.HealOne(mech, 9999f, 1f);
            MechMagic.Take(run.caster, mech, run.spell.affinity, hediff, Find.TickManager.TicksGame + Mathf.RoundToInt(run.SummonTime(seconds) * 60f), MechFall.Wreck);
        }
    }

    /// <summary>
    /// MACHINE GOD: until dawn every mech on the map that no mechanitor oversees serves the mage, enemies' too, and at dawn
    /// those it took shut down (Death's Legion, for mechs; none of them is kept). The mage's own mechs are overclocked
    /// until dawn instead (<c>own</c>).
    /// </summary>
    public class SpellEffect_MachineGod : SpellEffect
    {
        public HediffDef hediff;
        public HediffDef own;
        public VfxDef touch;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            Pawn mage = run.caster;
            if (map == null || mage == null) return;
            int until = MechMagic.UntilDawn(map);
            int end = Find.TickManager.TicksGame + until;
            int taken = 0;
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned.ToList())
            {
                if (p.Dead || !p.RaceProps.IsMechanoid || p == mage) continue;
                Pawn overseer = p.GetOverseer();
                if (p.Faction == mage.Faction && (overseer == null || overseer == mage))
                {
                    if (own != null)
                    {
                        Hediff h = HediffMaker.MakeHediff(own, p);
                        if (h.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears d) d.ticksToDisappear = until;
                        p.health.AddHediff(h);
                    }
                }
                else if (overseer == null)
                {
                    MechMagic.Take(mage, p, run.spell.affinity, hediff, end, MechFall.Wreck, keepable: false);
                    taken++;
                }
                else continue;
                if (touch != null) VfxPlayer.Play(touch, map, p.DrawPos);
            }
            Messages.Message("MO_MachineGod_Rises".Translate(mage.LabelShortCap.Named("PAWN"), taken.Named("N")), mage, MessageTypeDefOf.NeutralEvent);
        }
    }

    /// <summary>A mechanitor mage's bandwidth or control groups, raised by the Mechanist path's passives (flat counts).</summary>
    public class StatPart_MechMagic : StatPart
    {
        public PassiveStat stat = PassiveStat.Bandwidth;

        private static float Bonus(StatRequest req, PassiveStat s)
        {
            if (!(req.Thing is Pawn p) || p.mechanitor == null) return 0f;
            return p.TryGetComp<Core.CompManaCore>()?.MageBonus(s) ?? 0f;
        }

        public override void TransformValue(StatRequest req, ref float val) => val += Bonus(req, stat);

        public override string ExplanationPart(StatRequest req)
        {
            float b = Bonus(req, stat);
            return b == 0f ? null : "MO_Mech_StatPart".Translate() + ": +" + b.ToString("0");
        }
    }
}
