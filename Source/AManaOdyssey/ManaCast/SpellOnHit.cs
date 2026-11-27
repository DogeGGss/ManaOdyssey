using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// A hediff laid on whatever a damaging effect harms: the twist of an affinity variant (Frozen Fire chills,
    /// Amaterasu's black fire never goes out, Ghostfire's makes its targets dread). It is written into the copies of
    /// the parent's casts by <see cref="Variants.PatchOperationVariants"/> (the variant's &lt;rules&gt;&lt;onHit&gt;),
    /// but any effect may carry one.
    ///
    /// Struck again, the bearer's hediff grows by <c>severity</c> (as far as the hediff's own maxSeverity: that is
    /// how many times it stacks) and, if it runs out by itself, lasts from the new blow.
    /// </summary>
    /// <summary>
    /// A BONUS AGAINST A MARK (Ice shatters what is frozen, Explosion detonates what is primed): a blow that lands on a
    /// bearer of <see cref="hediff"/> at or above <see cref="minSeverity"/> deals <see cref="factor"/> times its damage
    /// (the extra is a second blow of the same kind), and the mark is taken off if <see cref="consume"/>.
    /// </summary>
    public class SpellBonus
    {
        public HediffDef hediff;
        public float minSeverity = 1f;
        public float factor = 2f;
        public bool consume;

        /// <summary>The extra blow, if the target carries the mark. Returns the damage it really did.</summary>
        public float Extra(SpellRun run, Thing target, float amount, DamageDef def, float armorPenetration)
        {
            if (hediff == null || factor <= 1f || !(target is Pawn p) || p.Dead || !p.Spawned || p.health == null) return 0f;
            Hediff mark = p.health.hediffSet.GetFirstHediffOfDef(hediff);
            if (mark == null || mark.Severity < minSeverity) return 0f;
            float extra = amount * (factor - 1f);
            float dealt = 0f;
            if (extra > 0f)
            {
                float angle = run.caster != null && run.caster.Spawned ? (p.Position - run.caster.Position).AngleFlat : 0f;
                DamageWorker.DamageResult r;
                using (SpellHarm.Begin()) r = p.TakeDamage(new DamageInfo(def, extra, armorPenetration, angle, run.caster));
                dealt = r != null ? r.totalDamageDealt : 0f;
            }
            if (consume && !p.Dead && p.health.hediffSet.hediffs.Contains(mark)) p.health.RemoveHediff(mark);
            return dealt;
        }
    }

    public class SpellOnHit
    {
        public HediffDef hediff;
        public float severity = 1f;
        /// <summary>Another laid with it: a variant's twist keeps the spell's own mark (`also`) instead of replacing it.</summary>
        public SpellOnHit also;

        // What else a Spellforge link's RIDER does to whoever its blows harm (Forge/SpellComposer.cs). MINE, placeholders.
        /// <summary>Mana taken from them and given to the caster, a blow.</summary>
        public float mana;
        /// <summary>Their wards come off.</summary>
        public bool purge;
        /// <summary>The blow jumps to this many others within three cells, each struck as hard (an arc).</summary>
        public int jump;
        /// <summary>This share of the blow falls on them again a second later (a second star).</summary>
        public float again;
        /// <summary>The damage of a jump or a blow again.</summary>
        public DamageDef damageDef;
        /// <summary>Years they age, a blow.</summary>
        public float years;
        /// <summary>Filth left where the one struck stands (a divergent's rule: Black Blood's fuel).</summary>
        public ThingDef filth;

        /// <summary>
        /// Lays it on <paramref name="victim"/> if a blow really harmed them (<paramref name="dealt"/> above 0), unless
        /// they are the one who cast it: a mage is not chilled by their own frost, nor terrified by their own wisps.
        /// </summary>
        public void Apply(Thing victim, float dealt, Thing caster = null)
        {
            also?.Apply(victim, dealt, caster);
            // A divergent whose blows leave something on the ground (Black Blood: a puddle of fuel), where the one struck stands or fell.
            if (filth != null && dealt > 0f && victim != null && victim != caster && victim.MapHeld != null)
                FilthMaker.TryMakeFilth(victim.PositionHeld, victim.MapHeld, filth);
            if (dealt <= 0f || victim == caster || !(victim is Pawn p) || p.Dead || p.health == null) return;
            if (mana > 0f || purge || jump > 0 || again > 0f || years > 0f) Ride(p, dealt, caster as Pawn);
            if (hediff == null || AntiMagic.Refuses(p, hediff, caster)) return;
            Hediff h = p.health.hediffSet.GetFirstHediffOfDef(hediff);
            if (h == null)
            {
                h = HediffMaker.MakeHediff(hediff, p);
                if (caster is Pawn by && h is HediffWithComps withComps)
                    foreach (HediffComp c in withComps.comps) (c as IHediffCaster)?.SetCaster(by);
                h.Severity = severity;
                p.health.AddHediff(h);
                return;
            }
            h.Severity = Mathf.Min(h.Severity + severity, hediff.maxSeverity);
            h.TryGetComp<HediffComp_Disappears>()?.ResetElapsedTicks();
        }

        // A jump and a second blow strike through the game directly: they are not spells, and set nothing else off.
        private void Ride(Pawn p, float dealt, Pawn by)
        {
            Map map = p.Map;
            if (mana > 0f && by != null)
            {
                CompManaCast from = p.TryGetComp<CompManaCast>(), to = by.TryGetComp<CompManaCast>();
                if (from != null && to != null)
                {
                    float take = Mathf.Min(mana, from.Mana);
                    from.SetMana(from.Mana - take);
                    to.SetMana(Mathf.Min(to.MaxMana, to.Mana + take));
                }
            }
            if (purge)
            {
                var wards = p.health.hediffSet.hediffs.FindAll(h => h.TryGetComp<HediffComp_Ward>() != null);
                foreach (Hediff h in wards) p.health.RemoveHediff(h);
            }
            if (years > 0f && p.ageTracker != null) p.ageTracker.AgeBiologicalTicks += (long)(years * GenDate.TicksPerYear);
            DamageDef def = damageDef ?? DamageDefOf.Blunt;
            if (jump > 0 && map != null)
            {
                int left = jump;
                foreach (Thing t in GenRadial.RadialDistinctThingsAround(p.Position, map, 3f, true))
                {
                    if (left <= 0) break;
                    if (!(t is Pawn q) || q == p || q == by || q.Dead || q.Downed || (by != null && !q.HostileTo(by))) continue;
                    if (!GenSight.LineOfSight(p.Position, q.Position, map)) continue;
                    using (SpellHarm.Begin()) q.TakeDamage(new DamageInfo(def, dealt, 0f, (q.Position - p.Position).AngleFlat, by));
                    left--;
                }
            }
            if (again > 0f && map != null)
                map.GetComponent<MapComponent_ManaCast>()?.After(60, () =>
                {
                    if (!p.Dead && p.Spawned && p.Map == map) using (SpellHarm.Begin()) p.TakeDamage(new DamageInfo(def, dealt * again, 0f, -1f, by));
                });
        }
    }
}
