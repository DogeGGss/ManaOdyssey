using System.Collections.Generic;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// One thing a spell does to the world. A spell's &lt;cast&gt; lists them:
    ///
    ///   &lt;li Class="ManaOdyssey.SpellEffect_Burst"&gt;
    ///     &lt;on&gt;ball&lt;/on&gt;          when: the moment of the step called "ball"
    ///     &lt;radius&gt;1.9&lt;/radius&gt;  ...
    ///
    /// WHEN is a moment of the spell: the &lt;id&gt; of one of its steps (a
    /// flight's arrival, a mark, the end of a hold). Left out, it is when the
    /// cast ends and the spell is let go.
    /// WHERE is the spot aimed at, or where that step's flight really ended;
    /// with &lt;at&gt;Caster&lt;/at&gt;, the caster.
    ///
    /// There are three kinds, and a spell mixes them freely:
    ///   one-shot   <see cref="Apply"/>: it happens once, at its moment
    ///   held       <see cref="Held"/>: it works every tick the spell is held
    ///   lasting    it leaves a Thing behind that lives on by itself
    ///              (<see cref="SpellEffect_Zone"/>, <see cref="SpellEffect_Spawn"/>)
    ///
    /// Sizes go through the run (<see cref="SpellContext.Size"/>,
    /// <see cref="SpellContext.Power"/>): that is what makes a spell grow
    /// with potency and level, and what makes the ring drawn while aiming
    /// tell the truth (<see cref="DrawPreview"/> uses the same numbers).
    ///
    /// An effect is one object shared by every cast of its spell. It keeps
    /// nothing between two calls: what a held effect has to remember goes in
    /// <see cref="SpellRun.State{T}"/>.
    /// </summary>
    public abstract class SpellEffect
    {
        /// <summary>The moment it happens on: a step's id. Unset: when the spell is let go.</summary>
        public string on;
        public SpellAnchor at = SpellAnchor.Target;
        /// <summary>
        /// The nature it harms with, when it is not the spell's own: a link of a Spellforge spell. "A&gt;B" is a link of
        /// B whose link before was A: where it harms, the reaction of the two happens (<see cref="Reactions"/>).
        /// </summary>
        public string affinity;

        /// <summary>The nature this effect harms with: its own, else its spell's.</summary>
        public string AffinityOf(SpellRun run) => affinity ?? run.spell?.affinity;

        /// <summary>True for an effect that works while the spell is held.</summary>
        public virtual bool Held => false;
        /// <summary>A step of the spell that this effect plays itself (the run then leaves it alone).</summary>
        public virtual string OwnsStep => null;
        /// <summary>Every step it plays itself: <see cref="OwnsStep"/>, and more for an effect that plays several.</summary>
        public virtual IEnumerable<string> OwnedSteps
        {
            get
            {
                if (OwnsStep != null) yield return OwnsStep;
            }
        }

        public virtual void Apply(SpellRun run, SpellMoment moment) { }
        public virtual void HoldStart(SpellRun run) { }
        public virtual void HoldTick(SpellRun run) { }
        public virtual void HoldEnd(SpellRun run) { }
        /// <summary>Draws what the effect would cover, while the player aims.</summary>
        public virtual void DrawPreview(SpellContext ctx, SpellAimInfo aim) { }
        public virtual IEnumerable<string> ConfigErrors(SpellDef spell) { yield break; }

        protected Vector3 PosOf(SpellRun run, SpellMoment moment)
        {
            return at == SpellAnchor.Caster ? run.CasterPos : moment.pos;
        }

        protected IntVec3 CellOf(SpellAimInfo aim)
        {
            return at == SpellAnchor.Caster ? aim.from : aim.cell;
        }

        /// <summary>
        /// Who a one-person effect happens to: what the flight (or the strike of a barrage) landed on, and then only
        /// that, even if it is nothing; for a spell that does not fly, whoever was aimed at.
        /// </summary>
        internal static Thing Struck(SpellRun run, SpellMoment moment)
        {
            return moment.flight ? moment.thing : (moment.thing ?? run.targetThing);
        }

        protected static bool Every(float seconds, ref int next)
        {
            int now = Find.TickManager.TicksGame;
            if (now < next) return false;
            next = now + Mathf.Max(1, Mathf.RoundToInt(seconds * 60f));
            return true;
        }

        protected static readonly List<IntVec3> cells = new List<IntVec3>();
    }

    // ═════════════════════════════════════════════════════════════════════════
    // One-shot
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// A burst: everything within a radius is hit once. It is a real explosion
    /// of the game's (walls stop it, it damages buildings and items, the
    /// caster and friends are not spared), without the game's own smoke and
    /// flash: the spell has its picture already.
    /// With Flame damage, the default, what it touches may catch fire and the
    /// ground it covers may be left burning: that fire is WILDFIRE, the
    /// game's own, and spreads.
    /// </summary>
    public class SpellEffect_Burst : SpellEffect
    {
        public float radius = 1.9f;
        public float damage = 20f;
        public float armorPenetration = -1f;
        public DamageDef damageDef;
        /// <summary>Extra chance, per cell, to leave fire on the ground, on top of what Flame damage does by itself.</summary>
        public float groundFire;
        /// <summary>Weaker toward the edge.</summary>
        public bool falloff = true;
        /// <summary>The caster stands in the middle of it and is not hurt (a landing, a blow on the ground). Everyone else is.</summary>
        public bool spareCaster;
        public SpellOnHit onHit;
        /// <summary>
        /// The share of what it does to flesh that comes back to the caster as health. A burst is the game's own explosion,
        /// which does not say what it did: it is counted as its damage, halved for the falloff, on every living enemy in reach.
        /// </summary>
        public float leech;
        /// <summary>The burst leaves the game's blinding smoke over what it covered (Black Powder).</summary>
        public bool smoke;
        /// <summary>Seconds everyone it reaches is staggered (slowed), and stunned. A stun also stops turrets, as EMP does.</summary>
        public float stagger;
        public float stun;
        /// <summary>Chance that each one it reaches is set alight (whatever its damage: Flame sets alight by itself).</summary>
        public float ignite;
        /// <summary>The whole burst may land as a Black Flash (a divergent's twist), one roll a burst: <see cref="SpellCrit"/>.</summary>
        public float critChance;
        public float critFactor = 2f;
        /// <summary>How many times it bursts, one after another (a variant that strikes three times, each a third as hard).</summary>
        public int hits = 1;
        /// <summary>More damage against a bearer of a mark (shatter), see <see cref="SpellBonus"/>: the blast's strength there, weaker toward the edge.</summary>
        public SpellBonus bonus;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Once(run, moment);
            for (int k = 1; k < hits; k++) run.Later(8 * k, () => Once(run, moment));
        }

        private void Once(SpellRun run, SpellMoment moment)
        {
            IntVec3 c = PosOf(run, moment).ToIntVec3();
            if (!c.InBounds(run.map)) return;
            float r = Mathf.Min(run.Size(radius), GenRadial.MaxRadialPatternRadius - 1f);
            DamageDef def = damageDef ?? DamageDefOf.Flame;
            float amount = SpellCrit.Roll(run, run.targetThing, run.Damage(damage), critChance, critFactor);
            if (bonus != null)
            {
                // Before the blast, while the mark is still there to read.
                foreach (Thing t in new List<Thing>(GenRadial.RadialDistinctThingsAround(c, run.map, r, true)))
                {
                    if (!(t is Pawn marked) || marked == run.caster && spareCaster) continue;
                    float share = falloff && r > 0f ? Mathf.Lerp(1f, 0.2f, marked.Position.DistanceTo(c) / r) : 1f;
                    bonus.Extra(run, marked, amount * share, def, armorPenetration);
                }
            }
            // Before the blast too: whoever it will reach is marked by its nature, or sets a reaction off.
            Reactions.Blast(run, c, r, amount, def, armorPenetration, falloff, AffinityOf(run));
            SpellHarm.Blasting(run.caster, run.map, c.ToVector3Shifted(), r);
            GenExplosion.DoExplosion(c, run.map, r, def, run.caster,
                Mathf.Max(1, Mathf.RoundToInt(amount)), armorPenetration, explosionSound: ManaCastUtility.ExplosionSound(def),
                postExplosionGasType: smoke ? GasType.BlindSmoke : (GasType?)null,
                damageFalloff: falloff, ignoredThings: spareCaster && run.caster != null ? new List<Thing> { run.caster } : null,
                doVisualEffects: false, screenShakeFactor: 0f);
            if (leech > 0f || run.Passive(PassiveStat.Leech) > 0f)
            {
                float each = run.Damage(damage) * (falloff ? 0.5f : 1f), flesh = 0f;
                foreach (Thing t in GenRadial.RadialDistinctThingsAround(c, run.map, r, true))
                    if (t is Pawn p && p != run.caster && !p.Dead && p.RaceProps.IsFlesh && run.IsEnemy(p)) flesh += each;
                ManaCastUtility.Drink(run, flesh, leech);
            }
            if (groundFire <= 0f && onHit == null && stagger <= 0f && stun <= 0f && ignite <= 0f) return;
            // The explosion's own chance to start fire only takes on ground that can burn. Ours is asked over
            // the same cells (walls stop it the same way) and takes on any ground.
            cells.Clear();
            cells.AddRange(def.Worker.ExplosionCellsToHit(c, run.map, r));
            cells.RemoveAll(x => !x.InBounds(run.map));      // a blast at the map's edge reaches cells that are not on it
            if (stagger > 0f || stun > 0f || ignite > 0f) Shake(run, cells);
            // The explosion's blast is still on its way out when this runs: whoever stands where it will reach is
            // the one it harms, so its hediff is laid on them now.
            if (onHit != null)
                for (int i = 0; i < cells.Count; i++)
                {
                    List<Thing> here = cells[i].GetThingList(run.map);
                    for (int k = here.Count - 1; k >= 0; k--)
                        if (here[k] is Pawn p) onHit.Apply(p, 1f, run.caster);
                }
            if (groundFire <= 0f) return;
            float fuel = run.Time(ManaCastUtility.GroundFuel);
            for (int i = 0; i < cells.Count; i++)
            {
                float chance = groundFire * run.PassiveFactor(PassiveStat.GroundFire);
                if (falloff && r > 0f) chance *= Mathf.Lerp(1f, 0.2f, cells[i].DistanceTo(c) / r);
                if (Rand.Chance(chance)) ManaCastUtility.LightFire(run.map, cells[i], Rand.Range(0.1f, 0.925f), fuel, run.caster);
            }
        }

        // The blow's other marks on whoever it reaches (and on turrets, for a stun): laid as the blast goes out.
        private void Shake(SpellRun run, List<IntVec3> area)
        {
            float held = run.PassiveFactor(PassiveStat.Stun);
            int staggerTicks = Mathf.RoundToInt(stagger * held * 60f), stunTicks = Mathf.RoundToInt(stun * held * 60f);
            float fire = ignite > 0f ? ignite + run.Passive(PassiveStat.IgniteChance) / 100f : 0f;
            var reached = new List<Thing>();
            for (int i = 0; i < area.Count; i++) reached.AddRange(area[i].GetThingList(run.map));
            foreach (Thing t in reached)
            {
                if (t.Destroyed || (spareCaster && t == run.caster)) continue;
                if (t is Pawn p)
                {
                    if (p.Dead) continue;
                    if (staggerTicks > 0) p.stances?.stagger?.StaggerFor(staggerTicks);
                    if (stunTicks > 0) p.stances?.stunner?.StunFor(stunTicks, run.caster);
                    if (fire > 0f && Rand.Chance(fire)) p.TryAttachFire(Rand.Range(0.2f, 0.4f), run.caster);
                }
                else if (stunTicks > 0 && t.TryGetComp<CompStunnable>() is CompStunnable stunnable)
                    stunnable.StunHandler?.StunFor(stunTicks, run.caster);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>
    /// A strike on one target: whatever the flight ran into, or for a spell
    /// that does not fly, whoever was aimed at. A flight that hit nothing
    /// strikes nothing.
    /// </summary>
    public class SpellEffect_Strike : SpellEffect
    {
        public float damage = 10f;
        public float armorPenetration;
        public DamageDef damageDef;
        /// <summary>Chance to set the target alight, on top of what Flame damage does by itself.</summary>
        public float ignite;
        /// <summary>Seconds the one it hits is staggered: slowed, as by a heavy blow.</summary>
        public float stagger;
        /// <summary>Seconds the one it hits is stunned: unable to do anything.</summary>
        public float stun;
        /// <summary>
        /// The share of the damage done that comes back to the caster as
        /// health: their own wounds close by that much, the worst first. Only
        /// from flesh: there is nothing to take from a machine or a wall.
        /// </summary>
        public float leech;
        public SpellOnHit onHit;
        /// <summary>Chance for a blow to land at <c>critFactor</c> times its damage (Black Flash: <see cref="SpellCrit"/>).</summary>
        public float critChance;
        public float critFactor = 2f;
        /// <summary>The blow leaves the game's blinding smoke where it lands (Black Powder).</summary>
        public bool smoke;

        /// <summary>How far a blow struck by hand reaches, in cells: the next cell, diagonals included, and a step's grace.</summary>
        public const float MeleeReach = 1.9f;
        /// <summary>How many times it strikes, one after another (a variant that cuts three times, each a third as deep).</summary>
        public int hits = 1;
        /// <summary>More damage against a bearer of a mark (shatter), see <see cref="SpellBonus"/>.</summary>
        public SpellBonus bonus;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Once(run, moment);
            for (int k = 1; k < hits; k++) run.Later(6 * k, () => Once(run, moment));
        }

        private void Once(SpellRun run, SpellMoment moment)
        {
            Thing t = moment.flight ? moment.thing : (moment.thing ?? run.targetThing);
            if (t == null || !t.Spawned || t.Map != run.map) return;
            // Struck by hand: it lands only on what is still within reach when it does. Stepped away, it hits air.
            if (run.Cast.melee && run.caster != null && !t.Position.InHorDistOf(run.caster.Position, MeleeReach)) return;
            bool flesh = t is Pawn struck && struck.RaceProps.IsFlesh;
            float amount = SpellCrit.Roll(run, t, run.Damage(damage), critChance, critFactor);
            IntVec3 where = t.Position;
            float dealt = Hit(run, t, damageDef ?? DamageDefOf.Flame, amount, armorPenetration, ignite, stagger, stun, onHit, AffinityOf(run));
            if (bonus != null && t.Spawned) dealt += bonus.Extra(run, t, amount, damageDef ?? DamageDefOf.Flame, armorPenetration);
            // The caster's Leech passives give every blow of theirs a share of its own; Healing makes it close more.
            float drink = leech + run.Passive(PassiveStat.Leech) / 100f;
            if (drink > 0f && flesh && dealt > 0f) Mend(run.caster, dealt * drink * run.PassiveFactor(PassiveStat.Healing));
            if (smoke) ManaCastUtility.Smoke(run.map, where, run.Size(1.9f));
        }

        /// <summary>
        /// One blow on one thing: the damage, perhaps fire, a stagger, a stun, the hediff it lays (an affinity
        /// variant's twist). Shared by everything that strikes. Returns the damage it really did, after armour.
        /// </summary>
        internal static float Hit(SpellRun run, Thing t, DamageDef def, float amount, float armorPenetration, float ignite, float stagger, float stun = 0f, SpellOnHit onHit = null, string affinity = null)
        {
            float angle = run.caster != null && run.caster.Spawned ? (t.Position - run.caster.Position).AngleFlat : 0f;
            DamageWorker.DamageResult result;
            try { using (SpellHarm.Begin()) result = t.TakeDamage(new DamageInfo(def, amount, armorPenetration, angle, run.caster)); }
            catch (System.Exception e) { ManaCastUtility.BlowFailed(t, e); return 0f; }
            float dealt = result != null ? result.totalDamageDealt : 0f;
            onHit?.Apply(t, dealt, run.caster);
            if (t.Destroyed || !t.Spawned) return dealt;
            // The caster's passives: points on a chance to set alight it already has, longer stuns and staggers.
            if (ignite > 0f) ignite += run.Passive(PassiveStat.IgniteChance) / 100f;
            float held = run.PassiveFactor(PassiveStat.Stun);
            stagger *= held;
            stun *= held;
            if (ignite > 0f && Rand.Chance(ignite)) t.TryAttachFire(Rand.Range(0.2f, 0.4f), run.caster);
            if (!(t is Pawn hit) || hit.Dead) return dealt;
            if (stagger > 0f) hit.stances?.stagger?.StaggerFor(Mathf.RoundToInt(stagger * 60f));
            if (stun > 0f) hit.stances?.stunner?.StunFor(Mathf.RoundToInt(stun * 60f), run.caster);
            if (dealt > 0f) Reactions.Struck(hit, run.caster, affinity ?? run.spell?.affinity, def, amount, armorPenetration);
            return dealt;
        }

        private static List<Hediff_Injury> wounds = new List<Hediff_Injury>();

        /// <summary>Closes someone's wounds by this many points in all, the worst first. Scars are left alone.</summary>
        internal static void Mend(Pawn pawn, float amount)
        {
            if (pawn == null || pawn.Dead || amount <= 0f) return;
            pawn.health.hediffSet.GetHediffs(ref wounds, h => !h.IsPermanent() && h.Severity > 0f);
            wounds.Sort((a, b) => b.Severity.CompareTo(a.Severity));
            for (int i = 0; i < wounds.Count && amount > 0f; i++)
            {
                float take = Mathf.Min(amount, wounds[i].Severity);
                wounds[i].Heal(take);
                amount -= take;
            }
            wounds.Clear();
        }

        // A flight thrown in a direction: the line it will fly.
        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (ctx.Cast.aim != SpellAim.Direction) return;
            ManaCastUtility.BeamCells(ctx.map, aim.from, aim.cell, ctx.Size(ctx.Cast.length), cells);
            ManaCastUtility.DrawCells(ctx, cells);
        }
    }

    /// <summary>
    /// A STROKE: one sweep across the front of the caster, toward whoever was
    /// aimed at. Everyone in the arc is hit once: the arc is &lt;angle&gt;
    /// degrees wide and reaches the spell's &lt;length&gt;.
    ///
    /// It is a blade's stroke, not a blast: it is aimed by a fighter in the
    /// middle of a fight, so by default it spares whoever is not an enemy
    /// (the one it was aimed at is hit whoever they are).
    ///
    /// With a &lt;width&gt; it is not an arc but a THRUST: a straight lane
    /// that many cells wide, as long as the spell's &lt;length&gt;.
    /// </summary>
    public class SpellEffect_Sweep : SpellEffect
    {
        public float angle = 120f;
        /// <summary>Above 0: a straight lane this many cells wide instead of an arc (a lance, a thrust). The angle then means nothing.</summary>
        public float width;
        public float damage = 15f;
        public float armorPenetration;
        public DamageDef damageDef;
        /// <summary>Chance to set each one alight, on top of what Flame damage does by itself.</summary>
        public float ignite;
        public float stagger;
        public float stun;
        public bool enemiesOnly = true;
        public SpellOnHit onHit;
        public float critChance;
        public float critFactor = 2f;
        /// <summary>The share of the damage it does to flesh that comes back to the caster as health.</summary>
        public float leech;
        public bool smoke;
        /// <summary>How many times it strikes, one after another (a variant that cuts three times, each a third as deep).</summary>
        public int hits = 1;
        /// <summary>More damage against a bearer of a mark (shatter), see <see cref="SpellBonus"/>.</summary>
        public SpellBonus bonus;

        private static readonly List<Pawn> struck = new List<Pawn>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Apply(run, moment, 0);
            for (int k = 1; k < hits; k++)
            {
                int n = k;
                run.Later(6 * k, () => Apply(run, moment, n));
            }
        }

        private void Apply(SpellRun run, SpellMoment moment, int hit)
        {
            // Swung from whoever throws it: the caster, or a spirit throwing the spell for them.
            Thing body = run.Body;
            Pawn caster = run.caster;
            if (body == null || !body.Spawned || body.Map != run.map) return;
            IntVec3 toward = moment.pos.ToIntVec3();
            if (toward == body.Position) toward = body.Position + (run.Cast.aim == SpellAim.Direction ? (run.AimDir * 3f).ToIntVec3() : body.Rotation.FacingCell);
            Cells(run, body.Position, toward, run.Size(run.Cast.length));
            // Gathered first: a blow can kill, and the dead leave the cell they were read from.
            struck.Clear();
            for (int i = 0; i < cells.Count; i++)
            {
                List<Thing> here = cells[i].GetThingList(run.map);
                for (int k = 0; k < here.Count; k++)
                {
                    if (!(here[k] is Pawn p) || p == caster || p == body || p.Dead) continue;
                    if (enemiesOnly && p != run.targetThing && !run.IsEnemy(p)) continue;
                    struck.Add(p);
                }
            }
            DamageDef def = damageDef ?? DamageDefOf.Flame;
            float amount = run.Damage(damage);
            float flesh = 0f;
            for (int i = 0; i < struck.Count; i++)
            {
                if (!struck[i].Spawned) continue;
                bool isFlesh = struck[i].RaceProps.IsFlesh;
                float dealt = SpellEffect_Strike.Hit(run, struck[i], def, SpellCrit.Roll(run, struck[i], amount, critChance, critFactor), armorPenetration, ignite, stagger, stun, onHit);
                if (bonus != null && struck[i].Spawned) dealt += bonus.Extra(run, struck[i], amount, def, armorPenetration);
                if (isFlesh) flesh += dealt;
            }
            struck.Clear();
            ManaCastUtility.Drink(run, flesh, leech);
            if (smoke && hit == 0) ManaCastUtility.Smoke(run.map, toward, run.Size(Mathf.Max(1.9f, run.Cast.length * 0.5f)));
        }

        // What it will sweep, while the player aims: the same cells Apply reads. Not for a blow struck by hand: that
        // one is aimed at a person, and swung from wherever the caster has walked to by then.
        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (ctx.Cast.melee || ctx.Cast.length <= 0f) return;
            Cells(ctx, aim.from, aim.cell, ctx.Size(ctx.Cast.length));
            ManaCastUtility.DrawCells(ctx, cells);
        }

        // What the stroke covers: an arc, or with a <width> a straight lane (as wide as the spell has grown, as its
        // length is). The same for the blow and for what is drawn while aiming.
        private void Cells(SpellContext ctx, IntVec3 from, IntVec3 toward, float length)
        {
            if (width > 0f) ManaCastUtility.LaneCells(ctx.map, from, toward, length, ctx.Size(width), cells);
            else ManaCastUtility.ConeCells(ctx.map, from, toward, length, angle, cells);
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (spell.cast != null && spell.cast.length <= 0f) yield return "SpellEffect_Sweep needs the spell's <length>: how far the stroke reaches";
            // Under about 25 degrees an arc misses the cells beside the caster that the stroke passes through.
            if (width <= 0f && angle < 25f && spell.cast != null && !spell.cast.melee)
                yield return $"SpellEffect_Sweep is an arc of {angle} degrees cast from range: that narrow, it is not a line (it leaves out most of the cells it crosses). Give it a <width> instead";
        }
    }

    /// <summary>Which way a knockback throws: away from the caster, to the caster, or to the spot the spell struck.</summary>
    public enum KnockTo { Away, Caster, Point, Out }

    /// <summary>
    /// THROWN BACK: whoever was struck is shoved away from the caster, along
    /// the ground, as far as there is room. One target, or with an
    /// &lt;angle&gt; everyone in an arc in front of the caster (as far as the
    /// spell's &lt;length&gt;). Whoever is stopped short by a wall can be
    /// stunned by it. A big body is thrown less far: the distance is divided
    /// by its size, and what would not move a full cell does not move.
    ///
    /// It uses the game's own way of moving a pawn that is not walking (a
    /// flyer that stays on the ground), so an enemy thrown this way lands on
    /// their feet and goes on with what they were doing.
    /// </summary>
    public class SpellEffect_Knockback : SpellEffect
    {
        /// <summary>The flyer that carries them: a <see cref="SpellFlyer"/> that stays on the ground.</summary>
        public ThingDef flyer;
        /// <summary>Cells they are thrown. Grows with the spell as sizes do.</summary>
        public float distance = 4f;
        /// <summary>Seconds they are stunned when something stopped them before they had gone all the way.</summary>
        public float wallStun;
        /// <summary>Above 0: everyone in an arc this many degrees wide in front of the caster, not one target.</summary>
        public float angle;
        /// <summary>Cells the caster is thrown back themselves, the other way.</summary>
        public float recoil;
        public bool enemiesOnly = true;
        /// <summary>
        /// Which way: Away from the caster (the default; a negative distance pulls back to them), toward the Caster,
        /// toward the Point the moment happened at (a vortex, a well), or Out from that point (a blast of air).
        /// </summary>
        public KnockTo toward = KnockTo.Away;
        /// <summary>With toward Point: everyone within this many cells of the point, not one target.</summary>
        public float radius;
        /// <summary>Above 0: everyone in a straight lane this many cells wide, as long as the spell's &lt;length&gt; (a wave).</summary>
        public float width;

        private static readonly List<IntVec3> line = new List<IntVec3>();
        private static ThingDef shove;

        /// <summary>The plain ground shove every spell can share.</summary>
        internal static ThingDef ShoveFlyer => shove ?? (shove = DefDatabase<ThingDef>.GetNamedSilentFail("MO_SpellShove"));
        /// <summary>The flyer it throws with: its own, or the shared one.</summary>
        private ThingDef Flyer => flyer ?? ShoveFlyer;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            // Whoever throws it: the caster, or the spirit that threw the spell for them.
            Thing body = run.Body;
            Pawn caster = run.caster;
            if (body == null || !body.Spawned || body.Map != run.map || Flyer == null) return;
            Map map = run.map;
            IntVec3 from = body.Position;
            var thrown = new List<Pawn>();
            if ((toward == KnockTo.Point || toward == KnockTo.Out) && radius > 0f)
            {
                IntVec3 c0 = PosOf(run, moment).ToIntVec3();
                foreach (Thing t in GenRadial.RadialDistinctThingsAround(c0, map, Mathf.Min(run.Size(radius), GenRadial.MaxRadialPatternRadius - 1f), true))
                {
                    if (!(t is Pawn p) || p == caster || p == body || p.Dead) continue;
                    if (enemiesOnly && !run.IsEnemy(p)) continue;
                    thrown.Add(p);
                }
            }
            else if (angle > 0f || width > 0f)
            {
                IntVec3 toward = PosOf(run, moment).ToIntVec3();
                if (toward == from) toward = from + (run.Cast.aim == SpellAim.Direction ? (run.AimDir * 3f).ToIntVec3() : body.Rotation.FacingCell);
                if (width > 0f) ManaCastUtility.LaneCells(map, from, toward, run.Size(run.Cast.length), run.Size(width), cells);
                else ManaCastUtility.ConeCells(map, from, toward, run.Size(run.Cast.length), angle, cells);
                for (int i = 0; i < cells.Count; i++)
                {
                    List<Thing> here = cells[i].GetThingList(map);
                    for (int k = 0; k < here.Count; k++)
                    {
                        if (!(here[k] is Pawn p) || p == caster || p == body || p.Dead) continue;
                        if (enemiesOnly && p != run.targetThing && !run.IsEnemy(p)) continue;
                        thrown.Add(p);
                    }
                }
            }
            else
            {
                Pawn p = (moment.flight ? moment.thing : (moment.thing ?? run.targetThing)) as Pawn;
                bool reached = p != null && (!run.Cast.melee || p.Position.InHorDistOf(from, SpellEffect_Strike.MeleeReach));
                if (reached && p != caster && p != body && p.Spawned && !p.Dead && p.Map == map) thrown.Add(p);
            }
            // A negative distance PULLS (Vacuum): toward the caster, as far as the cell beside them (Out: to the point).
            bool pull = distance < 0f || toward == KnockTo.Caster;
            float far = run.Size(Mathf.Abs(distance)) * run.PassiveFactor(PassiveStat.Knockback);
            IntVec3 face = body.Rotation.FacingCell;
            IntVec3 first = thrown.Count > 0 ? thrown[0].Position : IntVec3.Invalid;
            IntVec3 point = PosOf(run, moment).ToIntVec3();
            ThingDef by = Flyer;
            float stopped = wallStun;
            for (int i = 0; i < thrown.Count; i++)
            {
                Pawn p = thrown[i];
                if (!p.Spawned || p.Dead) continue;
                float reach = far / Mathf.Max(1f, p.BodySize);
                Vector3 dir;
                float cells;
                // Out with a negative distance turns round: it PULLS in to the point (Vacuum's inhale), as Point does.
                if (toward == KnockTo.Point || (toward == KnockTo.Out && distance < 0f))
                {
                    Vector3 to = (point - p.Position).ToVector3();
                    if (to.sqrMagnitude < 1f) continue;
                    dir = to.normalized;
                    cells = Mathf.Min(reach, to.magnitude - 0.5f);
                }
                else if (toward == KnockTo.Out)
                {
                    Vector3 away = (p.Position - point).ToVector3();
                    if (away.sqrMagnitude < 0.01f) away = (p.Position - from).ToVector3();
                    if (away.sqrMagnitude < 0.01f) away = face.ToVector3();
                    dir = away.normalized;
                    cells = reach;
                }
                else
                {
                    Vector3 way = (p.Position - from).ToVector3();
                    if (way.sqrMagnitude < 0.01f) way = face.ToVector3();
                    dir = pull ? -way.normalized : way.normalized;
                    cells = pull ? Mathf.Min(reach, way.magnitude - 1.5f) : reach;
                }
                // Thrown as the blast reaches them, not before: an explosion on the same moment spreads out a cell every
                // tick and a half, and a pawn taken off the map by its flyer would never be hit by it.
                int wait = Mathf.Min(20, 2 + Mathf.CeilToInt(1.5f * (p.Position - point).LengthHorizontal));
                run.Later(wait, () => Shove(run, p, dir, cells, stopped, by));
            }
            if (recoil > 0f && run.source == null && caster != null)
            {
                Vector3 back = first.IsValid ? (from - first).ToVector3() : -face.ToVector3();
                if (back.sqrMagnitude < 0.01f) back = -face.ToVector3();
                Vector3 dir = back.normalized;
                float cellsBack = recoil;
                // A tick from now, as a dash is: the cast's own job has ended by then.
                run.Later(1, () => Shove(run, caster, dir, cellsBack, 0f, by));
            }
        }

        /// <summary>
        /// Throws one pawn along a direction, as far as they can go; stuns them if they were stopped short. A throw that
        /// stuns needs its run; one that does not may be made without (a mantle that throws back its attacker).
        /// </summary>
        internal static void Shove(SpellRun run, Pawn p, Vector3 dir, float far, float stun, ThingDef Flyer)
        {
            if (p == null || !p.Spawned || p.Dead || p.Downed || far < 1f || Flyer == null) return;
            Map map = p.Map;
            IntVec3 start = p.Position;
            IntVec3 ideal = (start.ToVector3Shifted() + dir * far).ToIntVec3();
            ManaCastUtility.LineCells(start, ideal, line);
            int last = 0;
            for (int i = 1; i < line.Count; i++)
            {
                if (!line[i].InBounds(map) || !JumpUtility.ValidJumpTarget(p, map, line[i])) break;
                last = i;
            }
            bool stopped = last < line.Count - 1;
            int ticks = 0;
            if (last > 0)
            {
                IntVec3 dest = line[last];
                PawnFlyerProperties flight = Flyer.pawnFlyer;
                float seconds = flight != null ? Mathf.Max((dest - start).LengthHorizontal / Mathf.Max(flight.flightSpeed, 1f), flight.flightDurationMin) : 0.2f;
                ticks = 2 + Mathf.RoundToInt(seconds * 60f);
                SpellFlyer.Throw(Flyer, p, dest, null, null);
            }
            if (!stopped || stun <= 0f || run == null) return;
            int stunTicks = Mathf.RoundToInt(stun * run.PassiveFactor(PassiveStat.Stun) * 60f);
            Pawn by = run.caster;
            if (ticks <= 0) p.stances?.stunner?.StunFor(stunTicks, by);
            else run.Later(ticks, () => { if (p.Spawned && !p.Dead) p.stances?.stunner?.StunFor(stunTicks, by); });
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (flyer != null && !typeof(SpellFlyer).IsAssignableFrom(flyer.thingClass)) yield return $"SpellEffect_Knockback: {flyer.defName} is not a SpellFlyer";
            if ((angle > 0f || width > 0f) && spell.cast != null && spell.cast.length <= 0f) yield return "SpellEffect_Knockback with an <angle> or a <width> needs the spell's <length>";
        }
    }

    /// <summary>
    /// THERE AND BACK: the caster is beside the one aimed at in an instant,
    /// strikes once, and is back where they stood a moment later. They do not
    /// walk: this is not a blow struck by hand in the sense of
    /// &lt;melee&gt;, the spell is aimed from a distance like any other.
    /// If there is no room beside the target, the blow still lands and the
    /// caster does not move.
    /// </summary>
    [Variants.DefaultDamage("Burn")]
    public class SpellEffect_FlashStrike : SpellEffect
    {
        public float damage = 20f;
        public float armorPenetration;
        public DamageDef damageDef;
        public float stagger;
        public float stun;
        public SpellOnHit onHit;
        public float critChance;
        public float critFactor = 2f;
        /// <summary>Seconds the caster stays beside the one they struck before they are back.</summary>
        public float away = 0.2f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn caster = run.caster;
            Thing t = moment.thing ?? run.targetThing;
            if (caster == null || !caster.Spawned || caster.Map != run.map) return;
            if (t == null || !t.Spawned || t.Map != run.map) return;
            Map map = run.map;
            IntVec3 home = caster.Position;
            // The cell beside them nearest to where the caster stands, that the caster can stand on.
            IntVec3 beside = IntVec3.Invalid;
            int best = int.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                IntVec3 c = t.Position + GenAdj.AdjacentCells[i];
                if (!c.InBounds(map) || !c.Standable(map) || c.Fogged(map)) continue;
                int d = (c - home).LengthHorizontalSquared;
                if (d < best) { best = d; beside = c; }
            }
            if (beside.IsValid && beside != home)
            {
                Jump(caster, beside);
                caster.rotationTracker?.FaceTarget(t);
                int back = Mathf.Max(2, Mathf.RoundToInt(away * 60f));
                run.Later(back, () =>
                {
                    if (caster.Spawned && !caster.Dead && !caster.Downed && caster.Map == map && home.Standable(map)) Jump(caster, home);
                });
            }
            SpellEffect_Strike.Hit(run, t, damageDef ?? DamageDefOf.Burn, SpellCrit.Roll(run, t, run.Damage(damage), critChance, critFactor), armorPenetration, 0f, stagger, stun, onHit);
        }

        private static void Jump(Pawn pawn, IntVec3 cell)
        {
            pawn.Position = cell;
            pawn.Notify_Teleported(false, true);
        }
    }

    /// <summary>
    /// Lights a fire: the game's own, which spreads. On the spot, and on
    /// whoever stands there. On ground with nothing to burn it still burns,
    /// for <see cref="fuel"/> seconds.
    /// </summary>
    public class SpellEffect_Ignite : SpellEffect
    {
        public float size = 0.5f;
        public float radius;
        /// <summary>Seconds the fire lasts on bare ground. 0: it only takes where the game would let it.</summary>
        public float fuel = 20f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            IntVec3 c = PosOf(run, moment).ToIntVec3();
            ManaCastUtility.AreaCells(run.map, c, run.Size(radius), cells);
            var spots = new List<IntVec3>(cells);
            foreach (IntVec3 spot in spots)
            {
                List<Thing> here = spot.GetThingList(run.map);
                for (int i = here.Count - 1; i >= 0; i--)
                {
                    Thing t = here[i];
                    if (t != run.caster && t.CanEverAttachFire()) t.TryAttachFire(size, run.caster);
                }
                ManaCastUtility.LightFire(run.map, spot, size, run.Time(fuel), run.caster);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>Puts fire out in a radius: fires on the ground, people and things alight, and spellfire with them.</summary>
    public class SpellEffect_Extinguish : SpellEffect
    {
        public float radius = 4f;
        /// <summary>A hediff it takes off everyone in reach as well, whoever they are: the cure of a fire that is not the game's (Amaterasu's Closed Eye).</summary>
        public HediffDef cure;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            ManaCastUtility.AreaCells(run.map, PosOf(run, moment).ToIntVec3(), run.Size(radius), cells);
            var doomed = new List<Thing>();
            foreach (IntVec3 c in cells) ManaCastUtility.PutOut(run.map, c);
            if (cure != null)
                foreach (IntVec3 c in cells)
                {
                    List<Thing> here = c.GetThingList(run.map);
                    for (int i = here.Count - 1; i >= 0; i--)
                        if (here[i] is Pawn p && p.health?.hediffSet.GetFirstHediffOfDef(cure) is Hediff h) p.health.RemoveHediff(h);
                }
            // Spellfire that has any of its ground in reach goes out whole. Other zones (a mist, a storm, holy ground) stay.
            var zones = new List<Thing>(run.map.listerThings.ThingsOfDef(ManaDefOf.MO_SpellZone));
            foreach (Thing t in zones)
                if (t is SpellZone zone && zone.IsFire && zone.Touches(cells)) zone.End();
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>
    /// A FLURRY: for as long as the spell is held, blow after blow on the one
    /// it was aimed at, one every &lt;interval&gt;. Each lands only if they
    /// are still within reach: someone who steps back is no longer hit, and
    /// the flurry ends when they are gone or down. It plays its own step,
    /// turned toward the target as they move.
    /// </summary>
    public class SpellEffect_Flurry : SpellEffect
    {
        /// <summary>The step that shows it, for as long as it lasts.</summary>
        public string step;
        public float interval = 0.3f;
        public float damage = 6f;
        public float armorPenetration;
        public DamageDef damageDef;
        public float ignite;
        public float stagger;
        public SpellOnHit onHit;
        public float critChance;
        public float critFactor = 2f;

        private class Blows
        {
            public VfxHandle handle;
            public int nextHit;
        }

        public override bool Held => true;
        public override string OwnsStep => step;

        public override void HoldStart(SpellRun run)
        {
            Blows blows = run.State<Blows>(this);
            VfxDef fx = run.spell.StepFx(step);
            if (fx != null && run.caster != null && run.caster.Spawned)
                blows.handle = VfxPlayer.PlayAttached(fx, run.caster, run.aimAngle, run.VisualScale, run.level);
        }

        public override void HoldTick(SpellRun run)
        {
            Blows blows = run.State<Blows>(this);
            Pawn caster = run.caster;
            Thing t = run.targetThing;
            if (caster == null || t == null || !t.Spawned || t.Map != run.map || (t is Pawn p && (p.Dead || p.Downed))) { run.EndHold(); return; }
            // It follows them: the caster turns with them, and so does the picture.
            Vector3 to = t.DrawPos - caster.DrawPos;
            to.y = 0f;
            if (to.sqrMagnitude > 0.0001f) blows.handle.SetRotation(to.AngleFlat());
            run.aimPos = t.DrawPos;
            if (!Every(interval, ref blows.nextHit)) return;
            if (!t.Position.InHorDistOf(caster.Position, SpellEffect_Strike.MeleeReach)) return;
            SpellEffect_Strike.Hit(run, t, damageDef ?? DamageDefOf.Flame, SpellCrit.Roll(run, t, run.Damage(damage), critChance, critFactor), armorPenetration, ignite, stagger, 0f, onHit);
        }

        public override void HoldEnd(SpellRun run)
        {
            run.State<Blows>(this).handle.Release();
        }
    }

    /// <summary>
    /// A DASH: the caster is thrown along the ground to the spot aimed at, in
    /// a straight line, through whoever stands in the way. Every enemy on the
    /// line is struck as they pass, and the line may be left burning. It uses
    /// the game's own way of throwing a pawn (a flyer: here one that stays on
    /// the ground), so they arrive drafted as they were, with their orders.
    /// </summary>
    public class SpellEffect_Dash : SpellEffect
    {
        /// <summary>The flyer that carries the caster: a <see cref="SpellFlyer"/>.</summary>
        public ThingDef flyer;
        public float damage = 15f;
        public float armorPenetration;
        public DamageDef damageDef;
        public float ignite;
        public float stagger;
        /// <summary>Chance, for each cell passed, to leave it burning. Never the one they land on.</summary>
        public float trail;
        /// <summary>The cells passed become this ground for <see cref="trailDuration"/> seconds, then turn back (Glissade's road of ice).</summary>
        public TerrainDef trailTerrain;
        public float trailDuration = 2f;
        public bool enemiesOnly = true;
        public SpellOnHit onHit;
        public float critChance;
        public float critFactor = 2f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn caster = run.caster;
            if (caster == null || !caster.Spawned || caster.Map != run.map || flyer == null) return;
            Map map = run.map;
            IntVec3 from = caster.Position;
            var line = new List<IntVec3>();
            ManaCastUtility.LineCells(from, moment.pos.ToIntVec3(), line);
            // As far along the line as they can stand: the spot was good when it was chosen, it may not be now.
            int last = line.Count - 1;
            while (last > 0 && !JumpUtility.ValidJumpTarget(caster, map, line[last])) last--;
            if (last <= 0) return;
            IntVec3 dest = line[last];
            PawnFlyerProperties flight = flyer.pawnFlyer;
            float seconds = flight != null ? Mathf.Max((dest - from).LengthHorizontal / Mathf.Max(flight.flightSpeed, 1f), flight.flightDurationMin) : 0.2f;
            float amount = run.Damage(damage);
            DamageDef def = damageDef ?? DamageDefOf.Flame;
            float fuel = run.Time(ManaCastUtility.GroundFuel);
            for (int i = 1; i <= last; i++)
            {
                IntVec3 c = line[i];
                bool lands = i == last;
                // Each cell when they reach it. One tick more than the flight's own: it leaves a tick from now.
                run.Later(1 + Mathf.RoundToInt(seconds * 60f * i / last), () =>
                {
                    var here = new List<Thing>(c.GetThingList(map));
                    for (int k = 0; k < here.Count; k++)
                    {
                        if (!(here[k] is Pawn p) || p == caster || p.Dead || !p.Spawned) continue;
                        if (enemiesOnly && !run.IsEnemy(p)) continue;
                        SpellEffect_Strike.Hit(run, p, def, SpellCrit.Roll(run, p, amount, critChance, critFactor), armorPenetration, ignite, stagger, 0f, onHit, AffinityOf(run));
                    }
                    if (!lands && trail > 0f && Rand.Chance(trail * run.PassiveFactor(PassiveStat.GroundFire))) ManaCastUtility.LightFire(map, c, 0.3f, fuel, caster);
                    if (trailTerrain != null && c.InBounds(map) && c.GetTerrain(map).passability != Traversability.Impassable)
                        MapComponent_SpellWorld.Of(map)?.SetTerrain(c, trailTerrain, Mathf.Max(30, Mathf.RoundToInt(run.Time(trailDuration) * 60f)));
                });
            }
            // A tick from now: the cast's own job has ended by then, and the game takes the caster off their feet cleanly.
            run.Later(1, () => SpellFlyer.Throw(flyer, caster, dest, null, null));
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.LineCells(aim.from, aim.cell, cells);
            ManaCastUtility.DrawCells(ctx, cells);
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (flyer == null) yield return "SpellEffect_Dash has no <flyer>";
            else if (!typeof(SpellFlyer).IsAssignableFrom(flyer.thingClass)) yield return $"SpellEffect_Dash: {flyer.defName} is not a SpellFlyer";
        }
    }

    /// <summary>
    /// A LEAP: the caster goes up and comes down on the spot aimed at. Its
    /// &lt;step&gt; is the picture of the flight, played on the caster as
    /// they fly; that step's MOMENT is the landing, so everything the spell
    /// does on landing hangs on it (a burst, the picture of the impact).
    /// </summary>
    public class SpellEffect_Leap : SpellEffect
    {
        /// <summary>The flyer that carries the caster: a <see cref="SpellFlyer"/>.</summary>
        public ThingDef flyer;
        /// <summary>The step that shows the flight. Its moment is the landing.</summary>
        public string step;

        public override string OwnsStep => step;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn caster = run.caster;
            if (caster == null || !caster.Spawned || caster.Map != run.map || flyer == null) return;
            Map map = run.map;
            IntVec3 dest = moment.pos.ToIntVec3();
            if (!JumpUtility.ValidJumpTarget(caster, map, dest)) return;
            run.Later(1, () => SpellFlyer.Throw(flyer, caster, dest, run, step));
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (flyer == null) yield return "SpellEffect_Leap has no <flyer>";
            else if (!typeof(SpellFlyer).IsAssignableFrom(flyer.thingClass)) yield return $"SpellEffect_Leap: {flyer.defName} is not a SpellFlyer";
            if (step == null || spell.StepIndex(step) < 0) yield return "SpellEffect_Leap needs the <step> that shows the flight";
        }
    }

    /// <summary>
    /// Gives someone a hediff for a time: a cloak, a brand, a blessing. If the
    /// hediff has a <see cref="HediffComp_SpellFx"/>, its picture stays on
    /// them for as long as it lasts (give the step that shows it in
    /// &lt;step&gt;, so the cast does not play it a second time).
    /// </summary>
    public class SpellEffect_Hediff : SpellEffect
    {
        public HediffDef hediff;
        /// <summary>Seconds. Needs a Disappears comp on the hediff.</summary>
        public float duration = 30f;
        /// <summary>The duration also grows with the spell's level, as sizes do (20% a level).</summary>
        public bool byLevel;
        /// <summary>
        /// The hediff's severity is set to the spell's level. Give the hediff
        /// a stage for each level (minSeverity 1 to 5) and what it does grows
        /// with the spell, in numbers that can be read in its Def.
        /// </summary>
        public bool severityByLevel;
        /// <summary>
        /// Above 0: not one person but a whole side. Everyone of the caster's
        /// faction within this many cells of the caster gets it, the caster
        /// included.
        /// </summary>
        public float radius;
        public string step;

        public override string OwnsStep => step;

        private static readonly List<Pawn> reached = new List<Pawn>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (hediff == null) return;
            if (radius <= 0f)
            {
                Pawn who = at == SpellAnchor.Caster ? run.caster : Struck(run, moment) as Pawn;
                // Laid on by hand: only on someone who is still within reach when the hand arrives.
                if (at != SpellAnchor.Caster && run.Cast.melee && who != null && run.caster != null && who != run.caster
                    && !who.Position.InHorDistOf(run.caster.Position, SpellEffect_Strike.MeleeReach)) return;
                Give(run, who);
                // Mastered (SpellLevels): Shared, the caster's own side near the one it was laid on gets it too; Spreading, the enemies near them.
                if (who == null || run.caster == null) return;
                bool enemy = who.HostileTo(run.caster);
                float near = enemy ? run.Passive(PassiveStat.Spread)
                    : run.Passive(PassiveStat.Shared) * Core.MagicStatDefOf.Of(run.caster, Core.MagicStatDefOf.MO_SummonPower);
                if (near > 0f) GiveAround(run, near, who, who, enemy);
                return;
            }
            // A buff for the caster's whole side reaches further with their summon power.
            GiveAround(run, run.Size(radius) * Core.MagicStatDefOf.Of(run.caster, Core.MagicStatDefOf.MO_SummonPower), run.caster, null, false);
        }

        /// <summary>Everyone of the caster's faction (or every enemy of theirs) within r cells of center, but skip.</summary>
        private void GiveAround(SpellRun run, float r, Pawn center, Pawn skip, bool enemies)
        {
            Pawn from = run.caster;
            if (from == null || center == null || !center.Spawned || center.Map != run.map) return;
            var all = run.map.mapPawns.AllPawnsSpawned;
            reached.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p == skip || p.Dead) continue;
                if (enemies ? !p.HostileTo(from) : p.Faction == null || p.Faction != from.Faction) continue;
                if (p.Position.InHorDistOf(center.Position, r)) reached.Add(p);
            }
            for (int i = 0; i < reached.Count; i++) Give(run, reached[i]);
            reached.Clear();
        }

        private void Give(SpellRun run, Pawn pawn)
        {
            if (pawn == null || pawn.Dead || AntiMagic.Refuses(pawn, hediff, run.caster)) return;
            Hediff old = pawn.health.hediffSet.GetFirstHediffOfDef(hediff);
            if (old != null) pawn.health.RemoveHediff(old);
            Hediff h = pawn.health.AddHediff(hediff);
            if (severityByLevel) h.Severity = Mathf.Max(1, run.level);
            HediffComp_Disappears gone = h.TryGetComp<HediffComp_Disappears>();
            if (gone != null)
            {
                float seconds = run.Time(duration) * (byLevel ? run.LevelScale : 1f);
                gone.disappearsAfterTicks = Mathf.Max(60, Mathf.RoundToInt(seconds * 60f));
                gone.ticksToDisappear = gone.disappearsAfterTicks;
            }
            HediffComp_SpellFx fx = h.TryGetComp<HediffComp_SpellFx>();
            if (fx != null) { fx.level = run.level; fx.scale = 1f; }
            HediffComp_Rebirth rebirth = h.TryGetComp<HediffComp_Rebirth>();
            if (rebirth != null) { rebirth.level = run.level; rebirth.scale = run.VisualScale; }
            // A ward, a regeneration: as strong as the cast that laid it.
            if (h is HediffWithComps withComps && withComps.comps != null)
            {
                for (int i = 0; i < withComps.comps.Count; i++)
                    if (withComps.comps[i] is ISpellScaled scaled) scaled.Scale(run);
            }
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (hediff == null) yield return "SpellEffect_Hediff has no <hediff>";
        }
    }

    /// <summary>
    /// Sears wounds shut: every bleeding wound is tended at once, and the
    /// price is a burn.
    /// </summary>
    [Variants.DefaultDamage("Burn")]
    public class SpellEffect_Cauterize : SpellEffect
    {
        /// <summary>How well the wounds are tended, 0 to 1.</summary>
        public float quality = 0.5f;
        /// <summary>The burn it costs, in damage.</summary>
        public float burn = 4f;
        /// <summary>What the price is paid in (unset: Burn; Frozen Fire's Frost Seal: frost).</summary>
        public DamageDef damageDef;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!((moment.thing ?? run.targetThing) is Pawn pawn) || pawn.Dead) return;
            int closed = 0;
            List<Hediff> all = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < all.Count; i++)
            {
                if (!all[i].Bleeding || !all[i].TendableNow()) continue;
                all[i].Tended(Mathf.Clamp01(quality * Mathf.Sqrt(run.potency) * run.PassiveFactor(PassiveStat.Healing)), 1f, closed);
                closed++;
            }
            if (closed > 0 && burn > 0f)
                using (SpellHarm.Begin()) pawn.TakeDamage(new DamageInfo(damageDef ?? DamageDefOf.Burn, burn, 0f, -1f, run.caster, null, null, DamageInfo.SourceCategory.ThingOrUnknown, null, instigatorGuilty: false));
        }
    }

    /// <summary>Burns away what is dead or dirty in a radius: filth, blood, corpses. Nothing living is touched.</summary>
    public class SpellEffect_Purge : SpellEffect
    {
        public float radius = 5f;
        public bool corpses = true;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            ManaCastUtility.AreaCells(run.map, PosOf(run, moment).ToIntVec3(), run.Size(radius), cells);
            var doomed = new List<Thing>();
            foreach (IntVec3 c in cells)
            {
                List<Thing> here = c.GetThingList(run.map);
                for (int i = 0; i < here.Count; i++)
                    if (here[i] is Filth || (corpses && here[i] is Corpse)) doomed.Add(here[i]);
            }
            foreach (Thing t in doomed)
                if (!t.Destroyed) t.Destroy();
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Held
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// A beam, for as long as the spell is held. It goes from the caster the
    /// way the spell is aimed, as far as the spell's &lt;length&gt; or the first
    /// wall, and PIERCES: everything on its line is hit, again and again,
    /// every <see cref="interval"/>. The wall that stops it is hit too.
    ///
    /// Its picture is a span effect that lasts about a second, so it is played
    /// again every <see cref="pulse"/> while the beam is held.
    /// </summary>
    public class SpellEffect_Beam : SpellEffect
    {
        /// <summary>The step that shows the beam.</summary>
        public string step;
        /// <summary>Seconds between two plays of that step.</summary>
        public float pulse = 1f;
        /// <summary>Seconds between two hits.</summary>
        public float interval = 0.25f;
        public float damage = 6f;
        public float armorPenetration;
        public DamageDef damageDef;
        /// <summary>Chance, per cell and per hit, to leave fire on the ground.</summary>
        public float groundFire;
        public SpellOnHit onHit;
        /// <summary>The share of the damage it does to flesh that comes back to the caster as health.</summary>
        public float leech;

        public override bool Held => true;
        public override string OwnsStep => step;

        // Known to the map from now on: flights and other beams can clash with it (SpellClash).
        public override void HoldStart(SpellRun run)
        {
            HeldBeam beam = run.State<HeldBeam>(this);
            beam.run = run;
            beam.effect = this;
            beam.side = run.Body?.Faction;
            // Its line at once: two beams let go on the same tick must meet before either hits the other's caster.
            beam.Reach();
            run.map?.GetComponent<MapComponent_ManaCast>()?.Hold(beam);
        }

        public override void HoldTick(SpellRun run)
        {
            HeldBeam beam = run.State<HeldBeam>(this);
            if (beam.run == null) HoldStart(run);
            bool pulsed = Every(pulse, ref beam.nextPulse), hit = Every(interval, ref beam.nextHit);
            // Pushing against another beam, its line follows the point where they meet.
            if (pulsed || (hit && beam.struggle != null)) beam.Reach();
            if (pulsed) beam.Show(run.spell.StepFx(step));
            beam.Lay();
            if (!hit) return;
            float amount = run.Damage(damage);
            for (int i = 0; i < beam.line.Count; i++)
            {
                IntVec3 c = beam.line[i];
                ManaCastUtility.DamageCellDrinking(run, c, damageDef ?? DamageDefOf.Flame, amount, armorPenetration, onHit, leech, affinity: AffinityOf(run));
                if (groundFire > 0f && Rand.Chance(groundFire * run.PassiveFactor(PassiveStat.GroundFire))) ManaCastUtility.LightFire(run.map, c, 0.3f, run.Time(ManaCastUtility.GroundFuel), run.caster);
            }
        }

        // Where it reached, once it is let go: what hangs on its step (a Spellforge spell's next link) happens there.
        public override void HoldEnd(SpellRun run)
        {
            HeldBeam beam = run.State<HeldBeam>(this);
            run.map?.GetComponent<MapComponent_ManaCast>()?.Unhold(beam);
            if (beam.broken)
            {
                // Broken by a clash: it goes at once, and nothing hangs on where it reached.
                for (int i = 0; i < beam.shown.Count; i++) beam.shown[i].Dismiss(0.1f);
                beam.shown.Clear();
                return;
            }
            if (step != null && beam.line.Count > 0) run.Fire(step, new SpellMoment { pos = beam.line[beam.line.Count - 1].ToVector3Shifted() });
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.BeamCells(ctx.map, aim.from, aim.cell, ctx.Size(ctx.Cast.length), cells);
            ManaCastUtility.DrawCells(ctx, cells);
        }
    }

    /// <summary>
    /// A cone in front of the caster, for as long as the spell is held:
    /// everything in it that the caster can see is hit every
    /// <see cref="interval"/>. The spell's &lt;length&gt; is how far it reaches.
    /// </summary>
    public class SpellEffect_Cone : SpellEffect
    {
        /// <summary>How wide it opens, in degrees.</summary>
        public float angle = 50f;
        public float interval = 0.25f;
        public float damage = 3f;
        public float armorPenetration;
        public DamageDef damageDef;
        public float groundFire;
        public SpellOnHit onHit;
        /// <summary>The share of the damage it does to flesh that comes back to the caster as health.</summary>
        public float leech;
        /// <summary>Cells everyone in it is pushed back, away from the caster, at every hit (a jet of water); negative, pulled in.</summary>
        public float push;
        /// <summary>Seconds everyone in it is staggered at every hit.</summary>
        public float stagger;
        /// <summary>Fire in it goes out: on the ground, and on whoever burns.</summary>
        public bool extinguish;
        /// <summary>It harms people only: walls, crops and what lies on the ground are left alone.</summary>
        public bool pawnsOnly;
        /// <summary>Chance, at every hit, that each one in it is set alight.</summary>
        public float ignite;
        /// <summary>A hit may land as a Black Flash (a divergent's twist), one roll a hit: <see cref="SpellCrit"/>.</summary>
        public float critChance;
        public float critFactor = 2f;

        private class Spray { public int nextHit; }

        public override bool Held => true;

        public override void HoldTick(SpellRun run)
        {
            if (!Every(interval, ref run.State<Spray>(this).nextHit)) return;
            ManaCastUtility.ConeCells(run.map, run.caster.Position, run.aimPos.ToIntVec3(), run.Size(run.Cast.length), angle, cells);
            var cone = new List<IntVec3>(cells);
            float amount = damage > 0f ? SpellCrit.Roll(run, null, run.Damage(damage), critChance, critFactor) : 0f;
            foreach (IntVec3 c in cone)
            {
                if (extinguish) ManaCastUtility.PutOut(run.map, c);
                if (amount > 0f) ManaCastUtility.DamageCellDrinking(run, c, damageDef ?? DamageDefOf.Flame, amount, armorPenetration, onHit, leech, pawnsOnly, AffinityOf(run));
                if (groundFire > 0f && Rand.Chance(groundFire * run.PassiveFactor(PassiveStat.GroundFire))) ManaCastUtility.LightFire(run.map, c, 0.3f, run.Time(ManaCastUtility.GroundFuel), run.caster);
            }
            if (push == 0f && stagger <= 0f && ignite <= 0f) return;
            int staggerTicks = Mathf.RoundToInt(stagger * run.PassiveFactor(PassiveStat.Stun) * 60f);
            float fire = ignite > 0f ? ignite + run.Passive(PassiveStat.IgniteChance) / 100f : 0f;
            var people = new List<Pawn>();
            foreach (IntVec3 c in cone)
            {
                List<Thing> here = c.GetThingList(run.map);
                for (int i = 0; i < here.Count; i++)
                    if (here[i] is Pawn p && p != run.caster && !p.Dead) people.Add(p);
            }
            foreach (Pawn p in people)
            {
                if (staggerTicks > 0) p.stances?.stagger?.StaggerFor(staggerTicks);
                if (fire > 0f && Rand.Chance(fire)) p.TryAttachFire(Rand.Range(0.2f, 0.4f), run.caster);
                if (push != 0f)
                {
                    // A negative push PULLS them in (an inhale), as far as the cell beside the caster.
                    Vector3 way = (p.Position - run.caster.Position).ToVector3();
                    float far = run.Size(Mathf.Abs(push)) * run.PassiveFactor(PassiveStat.Knockback) / Mathf.Max(1f, p.BodySize);
                    if (push < 0f) far = Mathf.Min(far, way.magnitude - 1.5f);
                    if (way.sqrMagnitude > 0.01f)
                        SpellEffect_Knockback.Shove(run, p, push > 0f ? way.normalized : -way.normalized, far, 0f, SpellEffect_Knockback.ShoveFlyer);
                }
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.ConeCells(ctx.map, aim.from, aim.cell, ctx.Size(ctx.Cast.length), angle, cells);
            ManaCastUtility.DrawCells(ctx, cells);
        }
    }

    /// <summary>
    /// Something that stands on the spot aimed at for as long as the spell is
    /// held, and that the caster can walk across the ground by steering: a
    /// shaft of sunlight. Everything within its radius is hit every
    /// <see cref="interval"/>. It follows the aim at the spell's
    /// &lt;steerSpeed&gt;, never faster.
    /// </summary>
    public class SpellEffect_Lance : SpellEffect
    {
        /// <summary>The step that shows it: a looping effect, which this moves by its handle.</summary>
        public string step;
        public float radius = 1.5f;
        public float interval = 0.25f;
        public float damage = 10f;
        public float armorPenetration;
        public DamageDef damageDef;
        public float groundFire;
        public SpellOnHit onHit;
        /// <summary>The share of the damage it does to flesh that comes back to the caster as health.</summary>
        public float leech;

        private class Lance
        {
            public Vector3 pos;
            public VfxHandle handle;
            public int nextHit;
        }

        public override bool Held => true;
        public override string OwnsStep => step;

        public override void HoldStart(SpellRun run)
        {
            Lance lance = run.State<Lance>(this);
            lance.pos = run.targetPos;
            VfxDef fx = run.spell.StepFx(step);
            if (fx != null) lance.handle = VfxPlayer.Play(fx, run.map, lance.pos, 0f, run.VisualScale, run.level);
        }

        public override void HoldTick(SpellRun run)
        {
            Lance lance = run.State<Lance>(this);
            lance.pos = Vector3.MoveTowards(lance.pos, run.aimPos, run.Cast.steerSpeed / 60f);
            lance.handle.SetPosition(lance.pos);
            if (!Every(interval, ref lance.nextHit)) return;
            ManaCastUtility.AreaCells(run.map, lance.pos.ToIntVec3(), run.Size(radius), cells);
            var under = new List<IntVec3>(cells);
            float amount = run.Damage(damage);
            foreach (IntVec3 c in under)
            {
                ManaCastUtility.DamageCellDrinking(run, c, damageDef ?? DamageDefOf.Flame, amount, armorPenetration, onHit, leech, affinity: AffinityOf(run));
                if (groundFire > 0f && Rand.Chance(groundFire * run.PassiveFactor(PassiveStat.GroundFire))) ManaCastUtility.LightFire(run.map, c, 0.3f, run.Time(ManaCastUtility.GroundFuel), run.caster);
            }
        }

        public override void HoldEnd(SpellRun run)
        {
            Lance lance = run.State<Lance>(this);
            lance.handle.Release();
            // Where it stood last: what hangs on its step (a Spellforge spell's next link) happens there.
            if (step != null) run.Fire(step, new SpellMoment { pos = lance.pos });
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.DrawArea(ctx, aim.cell, ctx.Size(radius));
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Lasting
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// A zone's ground: a circle round the spot, the line drawn, a lane along the cast, and for a Spellforge link that
    /// happens where the one before struck, a Cone opening from the spot the way the spell was cast and a line Across it.
    /// </summary>
    public enum ZoneShape { Circle, Line, Lane, Cone, Across }

    /// <summary>
    /// SPELLFIRE, and anything like it: ground that does something to whoever
    /// stands on it, for a time. A circle round the spot, or the line the
    /// player drew. It is one <see cref="SpellZone"/> Thing, so it is saved
    /// with the game.
    ///
    /// Unlike a burst, it starts no fire of the game's and never spreads: it
    /// is there for as long as the spell says and then it is gone. Its default
    /// damage, Burn, does not set people alight either.
    ///
    /// With &lt;bound&gt; it lasts only while the spell is held (a firestorm).
    /// </summary>
    [Variants.DefaultDamage("Burn")]
    public class SpellEffect_Zone : SpellEffect
    {
        public ZoneShape shape = ZoneShape.Circle;
        public float radius = 3f;
        /// <summary>Seconds it lasts. Ignored when it is bound to the hold.</summary>
        public float duration = 10f;
        public bool bound;
        public float interval = 0.5f;
        public float damage;
        public DamageDef damageDef;
        /// <summary>A hediff that builds on those inside, by <see cref="severity"/> each interval (heatstroke).</summary>
        public HediffDef hediff;
        public float severity = 0.03f;
        /// <summary>Its hediff only on the caster's enemies (Ghostfire's dread), or only on everyone else (Holy Water's mending). Never on its caster.</summary>
        public bool enemiesOnly, alliesOnly;
        /// <summary>Its hediff reaches the caster too when they stand in it.</summary>
        public bool includeCaster;
        /// <summary>The step that shows it. The zone plays it for as long as it lasts.</summary>
        public string step;
        /// <summary>The share of what it does to flesh that comes back to the caster as health (with their Leech passives).</summary>
        public float leech;
        /// <summary>For a Line: one copy of the picture on every cell of it, each starting <see cref="stagger"/> after the last.</summary>
        public bool perCell;
        public float stagger = 0.05f;
        /// <summary>Fire on its ground, and on whoever stands in it, goes out at every interval: a firebreak, wet ground.</summary>
        public bool extinguish;
        /// <summary>A hediff laid on whoever its damage harms (never its caster).</summary>
        public SpellOnHit onHit;
        /// <summary>Cells everyone in it but its caster is dragged toward its middle at every interval (a well, a black hole).</summary>
        public float pull;
        /// <summary>For a Lane: how many cells wide, along the cast's length from the caster (a tide along the ground).</summary>
        public float width = 1.5f;
        /// <summary>Its picture is drawn at its step's own scale too (a Spellforge link's step carries the link's size).</summary>
        public bool scaled;
        /// <summary>For a Cone: how far it reaches from the spot, and how wide it opens; for Across: how long the line is.</summary>
        public float length = 6f;
        public float angle = 50f;

        private class Bound { public SpellZone zone; }

        public override bool Held => bound;
        public override string OwnsStep => step;

        private void CellsFor(SpellContext ctx, IntVec3 from, IntVec3 center, IntVec3 start, IntVec3 end, Vector3 dir, List<IntVec3> into)
        {
            if (shape == ZoneShape.Lane) ManaCastUtility.LaneCells(ctx.map, from, start, ctx.Size(ctx.Cast.length), ctx.Size(width), into);
            else if (shape == ZoneShape.Line && end.IsValid) ManaCastUtility.LineCells(start, end, into);
            else if (shape == ZoneShape.Cone)
                ManaCastUtility.ConeCells(ctx.map, center, (center.ToVector3Shifted() + dir * ctx.Size(length)).ToIntVec3(), ctx.Size(length), angle, into);
            else if (shape == ZoneShape.Across)
            {
                Vector3 side = new Vector3(dir.z, 0f, -dir.x) * (ctx.Size(length) / 2f), mid = center.ToVector3Shifted();
                ManaCastUtility.LineCells((mid - side).ToIntVec3(), (mid + side).ToIntVec3(), into);
            }
            else ManaCastUtility.AreaCells(ctx.map, center, ctx.Size(radius), into);
            for (int i = into.Count - 1; i >= 0; i--)
                if (!into[i].InBounds(ctx.map) || into[i].Filled(ctx.map)) into.RemoveAt(i);
        }

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            IntVec3 center = PosOf(run, moment).ToIntVec3();
            CellsFor(run, run.caster != null && run.caster.Spawned ? run.caster.Position : center, center, run.target.Cell, run.lineEnd, run.AimDir, cells);
            if (cells.Count == 0) return;
            if (!center.InBounds(run.map)) center = cells[0];
            var zone = (SpellZone)ThingMaker.MakeThing(ManaDefOf.MO_SpellZone);
            zone.cells = new List<IntVec3>(cells);
            zone.caster = run.caster;
            zone.endTick = bound ? int.MaxValue : Find.TickManager.TicksGame + Mathf.Max(30, Mathf.RoundToInt(run.Time(duration) * 60f));
            zone.interval = Mathf.Max(5, Mathf.RoundToInt(interval * 60f));
            zone.damage = run.Damage(damage);
            zone.damageDef = damageDef ?? DamageDefOf.Burn;
            zone.hediff = hediff;
            zone.severity = severity * run.potency;
            zone.enemiesOnly = enemiesOnly;
            zone.alliesOnly = alliesOnly;
            zone.includeCaster = includeCaster;
            zone.fx = run.spell.StepFx(step);
            zone.perCell = perCell && (shape == ZoneShape.Line || shape == ZoneShape.Across);
            zone.stagger = stagger;
            zone.fxScale = run.VisualScale * (scaled ? SpellFigure.Step(run, step)?.scale ?? 1f : 1f);
            zone.level = run.level;
            zone.leech = leech + run.Passive(PassiveStat.Leech) / 100f;
            zone.extinguish = extinguish;
            zone.pull = pull > 0f ? run.Size(pull) : 0f;
            if (onHit != null) { zone.onHitHediff = onHit.hediff; zone.onHitSeverity = onHit.severity; }
            zone.affinity = AffinityOf(run);
            // A picture made to face the aim faces it for as long as the zone lasts.
            SpellStep st = SpellFigure.Step(run, step);
            zone.rotation = st != null && (st.aim || st.stand) ? run.aimAngle : 0f;
            GenSpawn.Spawn(zone, center, run.map);
            if (bound) run.State<Bound>(this).zone = zone;
        }

        public override void HoldEnd(SpellRun run)
        {
            SpellZone zone = run.State<Bound>(this).zone;
            if (zone != null && !zone.Destroyed) zone.End();
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            Vector3 dir = (aim.cell - aim.from).ToVector3();
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : new Vector3(0f, 0f, 1f);
            CellsFor(ctx, aim.from, CellOf(aim), aim.cell, aim.end, dir, cells);
            ManaCastUtility.DrawCells(ctx, cells);
        }
    }

    /// <summary>
    /// Leaves a Thing of its own kind on the spot: a mine, an ember that warms
    /// a room. The Thing is a <see cref="SpellThing"/> and does the rest.
    /// </summary>
    public class SpellEffect_Spawn : SpellEffect
    {
        public ThingDef thing;
        /// <summary>Seconds it lasts.</summary>
        public float duration = 60f;
        /// <summary>The step that shows it while it is there.</summary>
        public string step;
        /// <summary>For a thing that bursts: the step that shows the burst, its radius and its damage.</summary>
        public string burstStep;
        public float radius;
        public float damage;
        /// <summary>What its burst deals (unset: Flame).</summary>
        public DamageDef damageDef;
        /// <summary>For a thing that bursts: how near an enemy has to come, in cells. 0: onto its cell.</summary>
        public float trigger;
        /// <summary>How many of these one caster can keep at once. The oldest goes when one too many is made.</summary>
        public int limit;

        public override string OwnsStep => step;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            IntVec3 c = PosOf(run, moment).ToIntVec3();
            if (thing == null || !c.InBounds(run.map) || c.Filled(run.map)) return;
            if (thing.passability == Traversability.Impassable && !ManaCastUtility.FreeSpot(run.map, c, 3f, out c)) return;
            var made = (SpellThing)ThingMaker.MakeThing(thing);
            made.caster = run.caster;
            made.side = run.caster?.Faction;
            made.trigger = run.Size(trigger);
            made.endTick = Find.TickManager.TicksGame + Mathf.Max(60, Mathf.RoundToInt(run.SummonTime(duration) * 60f));
            made.fx = run.spell.StepFx(step);
            made.burstFx = run.spell.StepFx(burstStep);
            made.radius = run.Size(radius);
            made.damage = run.Damage(damage);
            made.damageDef = damageDef;
            made.fxScale = run.VisualScale;
            made.level = run.level;
            SpellStep st = SpellFigure.Step(run, step);
            made.rotation = st != null && (st.aim || st.stand) ? run.aimAngle : 0f;
            GenSpawn.Spawn(made, c, run.map);
            if (limit > 0) run.caster?.TryGetComp<CompManaCast>()?.Keep(made, limit + ExtraCount(run.potency) + Mathf.RoundToInt(run.Passive(PassiveStat.Kept)));
        }

        /// <summary>More of a count (strikes, jumps, marks): potency's, and the spell's own levels' (SpellLevels).</summary>
        internal static int ExtraCount(SpellRun run) => ExtraCount(run.potency) + Mathf.RoundToInt(run.Passive(PassiveStat.Count));

        // One more at potency 1.5, 2.25, 3...: the steps agreed for counts.
        internal static int ExtraCount(float potency)
        {
            int n = 0;
            for (float at = 1.5f; potency >= at && n < 6; at *= 1.5f) n++;
            return n;
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (thing == null) yield return "SpellEffect_Spawn has no <thing>";
            else if (!typeof(SpellThing).IsAssignableFrom(thing.thingClass)) yield return $"SpellEffect_Spawn: {thing.defName} is not a SpellThing";
            if (burstStep != null && spell.StepIndex(burstStep) < 0) yield return $"SpellEffect_Spawn names a <burstStep> \"{burstStep}\" the spell does not have";
        }
    }

    /// <summary>
    /// Calls a SPIRIT: something that stays where it was called, for a time,
    /// and fights for its summoner (<see cref="Spirit"/>). It senses every
    /// enemy within &lt;detect&gt; cells that it can see and throws
    /// &lt;casts&gt; at them, one every &lt;interval&gt; seconds. What it
    /// throws is the very spell a mage would cast, without the circle, at
    /// the spirit's own level: the level its summoning was cast at. Its
    /// reach grows as every size does, with level and potency.
    ///
    /// It can be attacked and destroyed (its hit points are its Def's). Then
    /// it leaves nothing but &lt;deathStep&gt;, the picture of it going.
    /// </summary>
    public class SpellEffect_Spirit : SpellEffect
    {
        public ThingDef thing;
        /// <summary>Seconds it stays, if nothing destroys it first.</summary>
        public float duration = 60f;
        /// <summary>The step that shows it while it is there.</summary>
        public string step;
        /// <summary>The step that shows it being destroyed.</summary>
        public string deathStep;
        /// <summary>The spell it throws. Not a held one.</summary>
        public SpellDef casts;
        /// <summary>How far it senses, in cells, at level 1 and potency 1.</summary>
        public float detect = 16f;
        /// <summary>Seconds between two throws.</summary>
        public float interval = 3f;
        /// <summary>How many one caster can keep at once. The oldest goes when one too many is called.</summary>
        public int limit = 1;
        /// <summary>A healer: it throws its spell at wounded allies within reach instead of at enemies.</summary>
        public bool allies;
        /// <summary>How much more enemies want to attack it than anyone else: a guardian that draws them onto itself.</summary>
        public float threat = 1f;

        public override string OwnsStep => step;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            IntVec3 c = PosOf(run, moment).ToIntVec3();
            if (thing == null || !c.InBounds(run.map) || c.Filled(run.map)) return;
            // Something no one can walk through is not set down on someone: on the nearest free cell instead.
            if (thing.passability == Traversability.Impassable && !ManaCastUtility.FreeSpot(run.map, c, 3f, out c)) return;
            if (!(ThingMaker.MakeThing(thing) is Spirit spirit)) return;
            spirit.caster = run.caster;
            // Its side: what makes its summoner's enemies its own, and makes them attack it.
            if (run.caster?.Faction != null) spirit.SetFaction(run.caster.Faction);
            spirit.endTick = Find.TickManager.TicksGame + Mathf.Max(60, Mathf.RoundToInt(run.SummonTime(duration) * 60f));
            spirit.fx = run.spell.StepFx(step);
            spirit.deathFx = run.spell.StepFx(deathStep);
            spirit.fxScale = run.VisualScale;
            spirit.level = run.level;
            spirit.potency = run.potency;
            spirit.damage = run.damage;
            spirit.casts = casts;
            spirit.allies = allies;
            spirit.threat = threat;
            spirit.detect = Mathf.Min(run.Size(detect), Spirit.MaxDetect);
            spirit.interval = Mathf.Max(15, Mathf.RoundToInt(interval * 60f));
            // What it will throw is read now, not at its first shot.
            if (casts != null) SpellCaster.Warm(casts);
            GenSpawn.Spawn(spirit, c, run.map);
            if (limit > 0) run.caster?.TryGetComp<CompManaCast>()?.Keep(spirit, limit + SpellEffect_Spawn.ExtraCount(run.potency) + Mathf.RoundToInt(run.Passive(PassiveStat.Kept)));
        }

        // While aiming: the ground the spirit will watch from that spot.
        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            IntVec3 c = CellOf(aim);
            if (!c.InBounds(ctx.map)) return;
            GenDraw.DrawRadiusRing(c, Mathf.Min(ctx.Size(detect), Spirit.MaxDetect), ManaCastUtility.ColorOf(ctx.spell.affinity));
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (thing == null) yield return "SpellEffect_Spirit has no <thing>";
            else if (!typeof(Spirit).IsAssignableFrom(thing.thingClass)) yield return $"SpellEffect_Spirit: {thing.defName} is not a Spirit";
            if (deathStep != null && spell.StepIndex(deathStep) < 0) yield return $"SpellEffect_Spirit names a <deathStep> \"{deathStep}\" the spell does not have";
            if (casts == null) yield return "SpellEffect_Spirit has no <casts>";
            else if (casts.cast == null) yield return $"SpellEffect_Spirit: {casts.defName} has no <cast> block to throw";
            else if (casts.cast.Held) yield return $"SpellEffect_Spirit: {casts.defName} is a held spell, a spirit cannot throw it";
        }
    }

    // ── Raw mana ─────────────────────────────────────────────────────────────

    /// <summary>
    /// TELEPORTS. The caster is gone from where they stand and is on the spot
    /// aimed at (Blink, Teleport), or, with <c>swap</c>, the caster and
    /// whoever the spell is cast on change places. <c>delay</c> is how long
    /// after the moment it happens: the time the spell's picture takes to
    /// close on them. The spot has to be one they can stand on and have seen.
    /// </summary>
    public class SpellEffect_Teleport : SpellEffect
    {
        public bool swap;
        public float delay;
        /// <summary>Not to the spot aimed at but to the caster's MARK nearest it (<see cref="SpellEffect_Mark"/>). No mark, no jump.</summary>
        public bool toMark;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn caster = run.caster;
            if (caster == null || !caster.Spawned || caster.Map != run.map) return;
            Map map = run.map;
            Pawn other = swap ? (moment.thing ?? run.targetThing) as Pawn : null;
            IntVec3 dest = moment.pos.ToIntVec3();
            if (toMark)
            {
                MapComponent_SpellWorld.Mark mark = MapComponent_SpellWorld.Of(map)?.NearestMark(caster, dest);
                if (mark == null) return;
                dest = mark.Cell;
            }
            run.Later(Mathf.Max(0, Mathf.RoundToInt(delay * 60f)), () =>
            {
                if (!caster.Spawned || caster.Dead || caster.Map != map) return;
                if (swap)
                {
                    if (other == null || other == caster || !other.Spawned || other.Dead || other.Map != map) return;
                    IntVec3 mine = caster.Position, theirs = other.Position;
                    Put(caster, theirs, false);
                    Put(other, mine, true);
                    return;
                }
                if (!dest.InBounds(map) || !dest.Standable(map) || dest.Fogged(map)) return;
                Put(caster, dest, false);
            });
        }

        // The caster's own job is the cast, which ends by itself; anyone else was on their way somewhere that is
        // no longer where they thought.
        private static void Put(Pawn pawn, IntVec3 cell, bool endJob)
        {
            pawn.Position = cell;
            pawn.Notify_Teleported(endJob, true);
        }
    }

    /// <summary>
    /// MANA from one mage to another. The caster gives some of theirs to
    /// whoever the spell is cast on (Mana Transfer) or, with <c>drain</c>,
    /// takes it from them. No more than the one has and the other can hold.
    /// </summary>
    public class SpellEffect_ManaFlow : SpellEffect
    {
        public float amount = 30f;
        public bool drain;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn other = (moment.thing ?? run.targetThing) as Pawn;
            if (other == null || other == run.caster || other.Dead) return;
            CompManaCast mine = run.caster?.TryGetComp<CompManaCast>(), theirs = other.TryGetComp<CompManaCast>();
            if (mine == null || theirs == null) return;
            CompManaCast from = drain ? theirs : mine, to = drain ? mine : theirs;
            float moved = Mathf.Min(run.Power(amount), Mathf.Min(from.Mana, to.MaxMana - to.Mana));
            if (moved <= 0f) return;
            from.SetMana(from.Mana - moved);
            to.SetMana(to.Mana + moved);
        }
    }

    /// <summary>
    /// Lifts the fog of war round a spot (Far Sight). What it shows stays
    /// seen: the game has no way to fog a place again.
    /// </summary>
    public class SpellEffect_Reveal : SpellEffect
    {
        public float radius = 6f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            IntVec3 center = moment.pos.ToIntVec3();
            if (!center.InBounds(map)) return;
            float r = Mathf.Min(run.Size(radius), GenRadial.MaxRadialPatternRadius - 1f);
            int cells = GenRadial.NumCellsInRadius(r);
            for (int i = 0; i < cells; i++)
            {
                IntVec3 c = center + GenRadial.RadialPattern[i];
                if (c.InBounds(map) && c.Fogged(map)) map.fogGrid.Unfog(c);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.DrawArea(ctx, aim.cell, ctx.Size(radius));
        }
    }

    /// <summary>
    /// Takes every spell's mark off someone (Dispel): the hediffs this mod
    /// lays on people, good and bad alike. A wound a spell made is a wound
    /// and stays.
    /// </summary>
    public class SpellEffect_Dispel : SpellEffect
    {
        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn who = at == SpellAnchor.Caster ? run.caster : (moment.thing ?? run.targetThing) as Pawn;
            if (who == null || who.Dead || who.health == null) return;
            List<Hediff> all = who.health.hediffSet.hediffs;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                if (i >= all.Count) continue;
                Hediff h = all[i];
                // A hediff with a cure of its own (Amaterasu: only Closed Eye puts it out) is not Dispel's to take.
                if (h.def.defName.StartsWith("MO_") && !h.def.HasComp(typeof(HediffComp_EndlessBurn))) who.health.RemoveHediff(h);
            }
        }
    }

    /// <summary>
    /// SUMMONS A WEAPON into the caster's hand (Mana Blade): an ordinary
    /// weapon of the game, made of a material that only spells make. What the
    /// caster was holding is put away in their pack (dropped if it cannot
    /// be). The weapon is kept by a hediff on the caster
    /// (<see cref="HediffComp_ManaBlade"/>): when that ends, or the weapon
    /// leaves their hand, it is gone and they take back what they put away.
    /// Its quality is the spell's level: normal at 1, legendary at 5.
    /// </summary>
    public class SpellEffect_SummonWeapon : SpellEffect
    {
        public ThingDef weapon;
        public ThingDef stuff;
        public HediffDef hediff;
        /// <summary>Seconds it lasts. Needs a Disappears comp on the hediff.</summary>
        public float duration = 90f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn pawn = run.caster;
            if (pawn == null || pawn.Dead || pawn.equipment == null || weapon == null || hediff == null) return;
            // One already summoned goes first: removing its hediff takes it away and gives back what was stowed.
            Hediff old = pawn.health.hediffSet.GetFirstHediffOfDef(hediff);
            if (old != null) pawn.health.RemoveHediff(old);

            var blade = ThingMaker.MakeThing(weapon, weapon.MadeFromStuff ? stuff : null) as ThingWithComps;
            if (blade == null) return;
            QualityCategory quality = (QualityCategory)Mathf.Clamp((int)QualityCategory.Normal + run.level - 1, (int)QualityCategory.Normal, (int)QualityCategory.Legendary);
            blade.TryGetComp<CompQuality>()?.SetQuality(quality, ArtGenerationContext.Colony);

            ThingWithComps held = pawn.equipment.Primary;
            Thing stowed = null;
            if (held != null)
            {
                if (pawn.inventory != null && pawn.equipment.TryTransferEquipmentToContainer(held, pawn.inventory.innerContainer)) stowed = held;
                else if (!pawn.equipment.TryDropEquipment(held, out ThingWithComps _, pawn.Position))
                {
                    blade.Destroy();
                    return;
                }
            }
            pawn.equipment.AddEquipment(blade);

            Hediff h = pawn.health.AddHediff(hediff);
            HediffComp_Disappears gone = h.TryGetComp<HediffComp_Disappears>();
            if (gone != null)
            {
                gone.disappearsAfterTicks = Mathf.Max(60, Mathf.RoundToInt(run.Time(duration) * 60f));
                gone.ticksToDisappear = gone.disappearsAfterTicks;
            }
            HediffComp_ManaBlade keeps = h.TryGetComp<HediffComp_ManaBlade>();
            if (keeps != null) { keeps.blade = blade; keeps.stowed = stowed; }
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (weapon == null) yield return "SpellEffect_SummonWeapon has no <weapon>";
            else if (weapon.MadeFromStuff && stuff == null) yield return $"SpellEffect_SummonWeapon: {weapon.defName} is made of a material, give its <stuff>";
            if (hediff == null) yield return "SpellEffect_SummonWeapon has no <hediff> to keep the weapon by";
        }
    }
}
