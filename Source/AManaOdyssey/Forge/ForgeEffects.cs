using System.Collections.Generic;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Forge
{
    /// <summary>
    /// A BEAM THAT FORKS, where the link before struck: it reaches out to the <see cref="count"/> nearest enemies within
    /// <see cref="radius"/> of the spot (that it can see from there), strikes each, and plays its picture from the spot
    /// to each as a beam. Forks it has nobody for reach out to points round the spot, for the look. Its steps are the
    /// fork pictures the composer laid out (<see cref="forks"/>): it plays them itself.
    /// </summary>
    public class SpellEffect_Fork : SpellEffect
    {
        public int count = 2;
        public float radius = 3f;
        public float damage = 10f;
        public float armorPenetration;
        public DamageDef damageDef;
        public SpellOnHit onHit;
        public List<string> forks;

        public override IEnumerable<string> OwnedSteps
        {
            get
            {
                if (forks != null) foreach (string id in forks) yield return id;
            }
        }

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            Vector3 from = PosOf(run, moment);
            IntVec3 c = from.ToIntVec3();
            if (!c.InBounds(map)) return;
            float r = Mathf.Min(run.Size(radius), GenRadial.MaxRadialPatternRadius - 1f);
            var hit = new List<Pawn>();
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(c, map, r, true))
            {
                if (hit.Count >= count) break;
                if (!(t is Pawn p) || p == run.caster || p.Dead || (moment.thing == p && moment.flight) || !run.IsEnemy(p)) continue;
                if (!GenSight.LineOfSight(c, p.Position, map, true)) continue;
                hit.Add(p);
            }
            VfxDef fx = forks != null && forks.Count > 0 ? run.spell.StepFx(forks[0]) : null;
            float scale = (forks != null && forks.Count > 0 ? SpellFigure.Step(run, forks[0])?.scale ?? 1f : 1f) * run.VisualScale;
            for (int k = 0; k < count; k++)
            {
                Vector3 to;
                if (k < hit.Count) to = hit[k].DrawPos;
                else
                {
                    float a = 0.5f + k / (float)count * Mathf.PI * 2f;
                    to = from + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
                }
                to.y = 0f;
                if (fx != null) VfxPlayer.PlaySpan(fx, map, from, to, scale, run.level);
            }
            float amount = run.Damage(damage);
            foreach (Pawn p in hit)
                SpellEffect_Strike.Hit(run, p, damageDef ?? DamageDefOf.Flame, amount, armorPenetration, 0f, 0f, 0f, onHit, AffinityOf(run));
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, aim.cell, ctx.Size(radius));
    }

    /// <summary>
    /// An AURA the mage wears, the Spellforge's: for <see cref="duration"/> seconds, their <see cref="stat"/> is
    /// <see cref="gain"/> percent higher, or, with no stat, a ward of <see cref="gain"/> points takes the blows meant for
    /// them. Its picture is its look's own (<see cref="step"/>), kept on the mage while it lasts.
    /// </summary>
    public class SpellEffect_Aura : SpellEffect
    {
        public StatDef stat;
        public float gain = 10f;
        public float duration = 20f;
        public string step;

        public override string OwnsStep => step;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn pawn = run.caster;
            if (pawn == null || pawn.Dead || pawn.health == null) return;
            HediffDef def = stat != null ? ForgeDefOf.MO_Forge_Aura : ForgeDefOf.MO_Forge_AuraWard;
            Hediff old = pawn.health.hediffSet.GetFirstHediffOfDef(def);
            if (old != null) pawn.health.RemoveHediff(old);
            Hediff h = HediffMaker.MakeHediff(def, pawn);
            if (h is Hediff_ForgedAura aura)
            {
                aura.stat = stat;
                aura.gain = gain;
                aura.spellLabel = run.spell.label;
            }
            pawn.health.AddHediff(h);
            HediffComp_Disappears gone = h.TryGetComp<HediffComp_Disappears>();
            if (gone != null)
            {
                gone.disappearsAfterTicks = Mathf.Max(60, Mathf.RoundToInt(run.Time(duration) * 60f));
                gone.ticksToDisappear = gone.disappearsAfterTicks;
            }
            HediffComp_Ward ward = h.TryGetComp<HediffComp_Ward>();
            if (ward != null) ward.left = Mathf.Max(ward.left, run.Power(gain));
            HediffComp_SpellFx fx = h.TryGetComp<HediffComp_SpellFx>();
            if (fx != null)
            {
                fx.fx = step != null ? run.spell.StepFx(step) : null;
                fx.level = run.level;
                fx.scale = SpellFigure.Step(run, step)?.scale ?? 1f;
            }
        }
    }

    /// <summary>The Spellforge aura's hediff: what it raises and by how much are its own, so its stage is made for it.</summary>
    public class Hediff_ForgedAura : HediffWithComps
    {
        public StatDef stat;
        public float gain;
        public string spellLabel;
        private HediffStage stage;

        public override HediffStage CurStage
        {
            get
            {
                if (stage != null) return stage;
                stage = new HediffStage();
                if (stat != null) stage.statFactors = new List<StatModifier> { new StatModifier { stat = stat, value = 1f + gain / 100f } };
                return stage;
            }
        }

        public override string LabelInBrackets => spellLabel.NullOrEmpty() ? base.LabelInBrackets : spellLabel;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Defs.Look(ref stat, "stat");
            Scribe_Values.Look(ref gain, "gain");
            Scribe_Values.Look(ref spellLabel, "spellLabel");
        }
    }

    [DefOf]
    public static class ForgeDefOf
    {
        public static HediffDef MO_Forge_Aura;
        public static HediffDef MO_Forge_AuraWard;
        public static ThingDef MO_SpellDash;

        static ForgeDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(ForgeDefOf));
        }
    }
}
