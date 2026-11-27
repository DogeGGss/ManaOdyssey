using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// An injury that also STUNS a person, as its Def's causeStun and constantStunDurationTicks say. The game itself
    /// lets a pawn be stunned only by its own Stun, EMP (on machines), NerveStun and the mech band's shockwave: a mod's
    /// damage type marked causeStun never stuns anyone (Static, Dazzle).
    /// </summary>
    public class DamageWorker_StunningInjury : DamageWorker_AddInjury
    {
        public override DamageResult Apply(DamageInfo dinfo, Thing thing)
        {
            DamageResult result = base.Apply(dinfo, thing);
            if (def.causeStun && thing is Pawn p && !p.Dead && !p.Downed && p.Spawned)
            {
                int ticks = def.constantStunDurationTicks ?? Mathf.RoundToInt(dinfo.Amount * 30f);
                if (ticks > 0) p.stances?.stunner?.StunFor(ticks, dinfo.Instigator, addBattleLog: false);
            }
            return result;
        }
    }

    /// <summary>A Def extension that makes a thing a STORM ROD: the storm's lightning that would strike within &lt;reach&gt; of it strikes it.</summary>
    public class StormRodExtension : DefModExtension
    {
        public float reach = 30f;
    }

    /// <summary>
    /// A storm's lightning strike, as the game's, but drawn to the nearest STORM ROD within reach of where it would have
    /// struck. The game's thunderstorms are patched to use it (Patches/StormRod.xml); with no rod on the map it is the
    /// game's own strike, falling where the game would have let it fall.
    /// </summary>
    public class WeatherEvent_RodLightning : WeatherEvent_LightningStrike
    {
        private static List<ThingDef> rods;

        public WeatherEvent_RodLightning(Map map) : base(map, Target(map)) { }

        private static IntVec3 Target(Map map)
        {
            if (rods == null) rods = DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.GetModExtension<StormRodExtension>() != null).ToList();
            if (rods.Count == 0) return IntVec3.Invalid;
            // Where the game would have struck.
            IntVec3 strike = CellFinderLoose.RandomCellWith(c => c.Standable(map) && !map.roofGrid.Roofed(c), map);
            if (!strike.IsValid) return IntVec3.Invalid;
            Thing best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < rods.Count; i++)
            {
                float reach = rods[i].GetModExtension<StormRodExtension>().reach;
                List<Thing> here = map.listerThings.ThingsOfDef(rods[i]);
                for (int k = 0; k < here.Count; k++)
                {
                    float d = (here[k].Position - strike).LengthHorizontalSquared;
                    if (d <= reach * reach && d < bestDist) { best = here[k]; bestDist = d; }
                }
            }
            return best != null ? best.Position : strike;
        }
    }

    /// <summary>
    /// WAKE (a divergent's twist): the hediff it is on (a sleep, a daze) ends as soon as its bearer is hurt.
    /// </summary>
    public class HediffCompProperties_Wake : HediffCompProperties
    {
        public HediffCompProperties_Wake() { compClass = typeof(HediffComp_Wake); }
    }

    public class HediffComp_Wake : HediffComp
    {
        private bool woken;

        public override bool CompShouldRemove => woken;

        public override void Notify_PawnPostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            if (totalDamageDealt > 0f && dinfo.Def != null && dinfo.Def.harmsHealth) woken = true;
        }

        public override void CompExposeData()
        {
            Scribe_Values.Look(ref woken, "moWoken");
        }
    }

    public class HediffCompProperties_EndlessBurn : HediffCompProperties
    {
        /// <summary>What it deals, every second.</summary>
        public float damage = 2f;
        public DamageDef damageDef;

        public HediffCompProperties_EndlessBurn()
        {
            compClass = typeof(HediffComp_EndlessBurn);
        }
    }

    /// <summary>
    /// AMATERASU's black fire (the user, 2026-10-23: "It burns the ennemy forever"): its bearer burns every second
    /// until they die or someone puts it out. It is not the game's fire, so nothing the game does to fire touches it
    /// (rain, water, a fire foam popper, Snuff); Dispel does not take it either (<see cref="SpellEffect_Dispel"/>).
    /// Only its variant's Closed Eye does (<see cref="SpellEffect_Extinguish.cure"/>). A downed bearer keeps burning
    /// (the user, 2026-10-24: "Yes"), so whoever it touches is rarely taken alive.
    /// </summary>
    public class HediffComp_EndlessBurn : HediffComp, IHediffCaster
    {
        private HediffCompProperties_EndlessBurn Props => (HediffCompProperties_EndlessBurn)props;
        private int next;
        private Pawn caster;    // who lit it (SpellOnHit): its blows and kills are theirs

        public void SetCaster(Pawn p) => caster = p;

        public override void CompPostTick(ref float severityAdjustment) => Burn();

        public override void CompPostTickInterval(ref float severityAdjustment, int delta) => Burn();

        private void Burn()
        {
            Pawn pawn = Pawn;
            int now = Find.TickManager.TicksGame;
            if (now < next || pawn == null || pawn.Dead || !pawn.Spawned) return;
            next = now + 60;
            pawn.TakeDamage(new DamageInfo(Props.damageDef ?? DamageDefOf.Burn, Props.damage, 0f, -1f, caster, null, null,
                DamageInfo.SourceCategory.ThingOrUnknown, null, instigatorGuilty: false));
        }

        public override void CompExposeData()
        {
            base.CompExposeData();
            Scribe_Values.Look(ref next, "moNextBurn");
            Scribe_References.Look(ref caster, "moCaster");
        }
    }
}
