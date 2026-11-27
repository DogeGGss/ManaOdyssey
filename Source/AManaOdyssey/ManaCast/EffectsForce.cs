using System.Collections.Generic;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// A BARRAGE: strikes that fall one after another on spots around the moment (a rain of fire, hail, arrows of
    /// light, a storm's bolts). Each strike plays the spell's &lt;step&gt; where it falls and, at the step's mark (or at
    /// once), does what is listed under &lt;effects&gt; there, as if a flight had landed on that spot: on whoever
    /// stands on it, or on no one. Its moment is then the step's own, so the steps that hang on it (an impact) play
    /// there too, and the spell's effects that happen &lt;on&gt; it happen at every strike as well.
    /// A share of the strikes (&lt;seek&gt;) is aimed at an enemy standing in the area, when there is one.
    ///
    /// Not held: &lt;count&gt; strikes over &lt;duration&gt; seconds (one more at potency 1.5, 2.25, 3, as for
    /// every count). Held (&lt;bound&gt;, the spell needs a &lt;channel&gt;): one every &lt;interval&gt; for as long
    /// as the spell is held, around where it is aimed now (steering moves it).
    /// </summary>
    public class SpellEffect_Barrage : SpellEffect
    {
        public float radius = 4f;
        public int count = 8;
        public float duration = 3f;
        public float interval = 0.4f;
        public bool bound;
        public float seek = 0.5f;
        /// <summary>A strike lands only on a standing enemy: never on a friend, the caster or someone already down.</summary>
        public bool enemiesOnly;
        public string step;
        public List<SpellEffect> effects;

        private class Storm
        {
            public int next;
        }

        private static readonly List<Pawn> standing = new List<Pawn>();

        public override bool Held => bound;
        public override string OwnsStep => step;

        public override IEnumerable<string> OwnedSteps
        {
            get
            {
                if (step != null) yield return step;
                if (effects == null) yield break;
                foreach (SpellEffect e in effects)
                    if (e != null) foreach (string id in e.OwnedSteps) yield return id;
            }
        }

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (bound) return;      // a held barrage falls for as long as the spell is held, not on a moment
            Vector3 middle = PosOf(run, moment);
            int n = Mathf.Max(1, count + SpellEffect_Spawn.ExtraCount(run));
            int span = Mathf.Max(0, Mathf.RoundToInt(run.Time(duration) * 60f));
            for (int i = 0; i < n; i++)
            {
                // The first falls at once, the last at the end; the rest a little off the beat, so it does not drum.
                float at = n == 1 ? 0f : (float)i / (n - 1);
                if (i > 0 && i < n - 1) at += Rand.Range(-0.35f, 0.35f) / (n - 1);
                run.Later(Mathf.Clamp(Mathf.RoundToInt(at * span), 0, span), () => Strike(run, middle));
            }
        }

        public override void HoldStart(SpellRun run)
        {
            run.State<Storm>(this).next = 0;
        }

        public override void HoldTick(SpellRun run)
        {
            Storm storm = run.State<Storm>(this);
            if (!Every(interval, ref storm.next)) return;
            Strike(run, at == SpellAnchor.Caster ? run.CasterPos : run.aimPos);
        }

        private void Strike(SpellRun run, Vector3 middle)
        {
            Map map = run.map;
            if (map == null) return;
            float r = Mathf.Min(run.Size(radius), GenRadial.MaxRadialPatternRadius - 1f);
            IntVec3 centre = middle.ToIntVec3();
            Pawn aimed = seek > 0f && Rand.Chance(seek) ? AnEnemy(run, centre, r) : null;
            Vector3 pos;
            if (aimed != null) pos = aimed.DrawPos;
            else
            {
                IntVec3 c = centre + GenRadial.RadialPattern[Rand.Range(0, GenRadial.NumCellsInRadius(r))];
                if (!c.InBounds(map)) return;
                pos = c.ToVector3Shifted() + new Vector3(Rand.Range(-0.3f, 0.3f), 0f, Rand.Range(-0.3f, 0.3f));
            }
            pos.y = 0f;
            SpellStep s = SpellFigure.Step(run, step);
            if (s?.fx != null) VfxPlayer.Play(s.fx, map, pos, s.aim ? run.aimAngle : 0f, s.scale * run.VisualScale, run.level);
            // What it does happens when it lands: the step's mark, if it has one (a stone that falls before it hits).
            int wait = s != null && s.mark > 0f ? Mathf.RoundToInt(s.mark * 60f) : 0;
            if (wait <= 0) Land(run, pos, aimed);
            else run.Later(wait, () => Land(run, pos, aimed));
        }

        private void Land(SpellRun run, Vector3 pos, Pawn aimed)
        {
            Map map = run.map;
            IntVec3 cell = pos.ToIntVec3();
            if (!cell.InBounds(map)) return;
            // Whoever it was aimed at, if they are still where it falls; otherwise whoever stands there now.
            Thing who = aimed != null && aimed.Spawned && aimed.Map == map && aimed.Position.InHorDistOf(cell, 1.5f) ? aimed : cell.GetFirstPawn(map);
            if (enemiesOnly && who is Pawn wp && (wp.Downed || wp == run.caster || !run.IsEnemy(wp))) who = null;
            var moment = new SpellMoment { pos = pos, thing = who, flight = true };
            if (effects != null)
            {
                for (int i = 0; i < effects.Count; i++)
                {
                    SpellEffect e = effects[i];
                    if (e == null) continue;
                    try { e.Apply(run, moment); }
                    catch (System.Exception ex) { Log.Error($"{ManaOdysseyMod.LogPrefix} {run.spell?.defName}: a barrage's strike: {ex}"); }
                }
            }
            if (step != null) run.Fire(step, moment, again: true);
        }

        // One of the enemies standing in the area, at random.
        private static Pawn AnEnemy(SpellRun run, IntVec3 centre, float r)
        {
            IReadOnlyList<Pawn> all = run.map.mapPawns.AllPawnsSpawned;
            standing.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p.Dead || p.Downed || !run.IsEnemy(p) || !p.Position.InHorDistOf(centre, r)) continue;
                standing.Add(p);
            }
            Pawn found = standing.Count > 0 ? standing.RandomElement() : null;
            standing.Clear();
            return found;
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (step != null && spell.StepIndex(step) < 0) yield return $"SpellEffect_Barrage: no step called {step}";
            if (bound && (spell.cast == null || !spell.cast.Held)) yield return "SpellEffect_Barrage: <bound> needs a held spell (<channel>)";
            if (step == null && effects.NullOrEmpty()) yield return "SpellEffect_Barrage: neither a <step> nor <effects>: it would do nothing";
            if (effects == null) yield break;
            foreach (SpellEffect e in effects)
            {
                if (e == null) continue;
                if (e.Held) yield return $"SpellEffect_Barrage: {e.GetType().Name} is held and cannot be one strike's";
                foreach (string err in e.ConfigErrors(spell)) yield return "SpellEffect_Barrage > " + err;
            }
        }
    }

    /// <summary>
    /// A CHAIN: strikes the one hit (or the target), then leaps to the nearest enemy within &lt;range&gt; of them that
    /// it can see, &lt;jumps&gt; times, never twice the same, each blow &lt;falloff&gt; times the one before. Aimed at
    /// the ground, or a flight that hit nothing, it leaps from that spot. Its &lt;step&gt; is played from each link to
    /// the next, as a beam (a span).
    /// </summary>
    [Variants.DefaultDamage("Burn")]
    public class SpellEffect_Chain : SpellEffect
    {
        public float damage = 10f;
        public float armorPenetration;
        public DamageDef damageDef;
        public int jumps = 3;
        public float range = 5f;
        public float falloff = 0.8f;
        public float stun;
        public string step;
        /// <summary>A step played from each link to the next WITHOUT taking it over: the spell still plays it as its own too.</summary>
        public string link;
        public SpellOnHit onHit;
        /// <summary>Each leap's blow may land as a Black Flash (a divergent's twist): <see cref="SpellCrit"/>.</summary>
        public float critChance;
        public float critFactor = 2f;

        // Between a link and the blow it carries: the beam is seen to arrive.
        private const int LinkTicks = 4;

        public override string OwnsStep => step;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            if (map == null) return;
            var done = new HashSet<Thing>();
            Vector3 from = PosOf(run, moment);
            float amount = run.Damage(damage);
            int left = jumps + SpellEffect_Spawn.ExtraCount(run);
            Thing first = at == SpellAnchor.Caster ? null : Struck(run, moment);
            if (first != null && first.Spawned && first.Map == map)
            {
                Blow(run, first, amount);
                done.Add(first);
                from = first.Spawned ? first.DrawPos : from;
                amount *= falloff;
            }
            from.y = 0f;
            Jump(run, from, amount, left, done);
        }

        private void Jump(SpellRun run, Vector3 from, float amount, int left, HashSet<Thing> done)
        {
            if (left <= 0 || amount < 0.5f || run.map == null) return;
            Pawn next = Nearest(run, from, Mathf.Min(run.Size(range), GenRadial.MaxRadialPatternRadius - 1f), done);
            if (next == null) return;
            done.Add(next);
            Vector3 to = next.DrawPos;
            to.y = 0f;
            SpellStep s = SpellFigure.Step(run, step ?? link);
            if (s?.fx != null) VfxPlayer.PlaySpan(s.fx, run.map, from, to, s.scale * run.VisualScale, run.level);
            run.Later(LinkTicks, () =>
            {
                Vector3 here = to;
                if (next.Spawned && next.Map == run.map && !next.Dead)
                {
                    Blow(run, next, amount);
                    if (next.Spawned) { here = next.DrawPos; here.y = 0f; }
                }
                Jump(run, here, amount * falloff, left - 1, done);
            });
        }

        private void Blow(SpellRun run, Thing t, float amount)
        {
            SpellEffect_Strike.Hit(run, t, damageDef ?? DamageDefOf.Burn, SpellCrit.Roll(run, t, amount, critChance, critFactor), armorPenetration, 0f, 0f, stun, onHit);
        }

        private static Pawn Nearest(SpellRun run, Vector3 from, float r, HashSet<Thing> done)
        {
            IReadOnlyList<Pawn> all = run.map.mapPawns.AllPawnsSpawned;
            IntVec3 cell = from.ToIntVec3();
            Pawn best = null;
            float bestDist = r * r;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p.Dead || p.Downed || done.Contains(p) || !run.IsEnemy(p)) continue;
                float d = (p.DrawPos - from).MagnitudeHorizontalSquared();
                if (d > bestDist) continue;
                if (!GenSight.LineOfSight(cell, p.Position, run.map, skipFirstCell: true)) continue;
                best = p;
                bestDist = d;
            }
            return best;
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (step != null && spell.StepIndex(step) < 0) yield return $"SpellEffect_Chain: no step called {step}";
            if (link != null && spell.StepIndex(link) < 0) yield return $"SpellEffect_Chain: no step called {link} (its <link>)";
        }
    }

    /// <summary>
    /// EVERYTHING STOPS: every enemy on the map, or within &lt;radius&gt; of the moment, is held where they stand for
    /// &lt;duration&gt; seconds (the game's own stun: they cannot move, act or turn, but can still be hit). With
    /// &lt;projectiles&gt;, every hostile shot or shell in flight there is taken out of the air.
    /// </summary>
    public class SpellEffect_StopAll : SpellEffect
    {
        public float duration = 10f;
        public float radius;
        public bool projectiles;
        /// <summary>A divergent that cannot stop time (Verdigris): those it would stop get this hediff instead, for as long, and shots fly on.</summary>
        public HediffDef slow;

        private static readonly List<Pawn> held = new List<Pawn>();
        private static readonly List<Thing> shots = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            if (map == null) return;
            int ticks = Mathf.Max(1, Mathf.RoundToInt(run.Time(duration) * 60f));
            Vector3 middle = PosOf(run, moment);
            float r = radius > 0f ? run.Size(radius) : 0f;
            held.Clear();
            IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p.Dead || !run.IsEnemy(p)) continue;
                if (r > 0f && (p.DrawPos - middle).MagnitudeHorizontalSquared() > r * r) continue;
                held.Add(p);
            }
            for (int i = 0; i < held.Count; i++)
            {
                Pawn p = held[i];
                if (slow == null) { p.stances?.stunner?.StunFor(ticks, run.caster, addBattleLog: false, showMote: false, disableRotation: true); continue; }
                if (p.health == null || AntiMagic.Refuses(p, slow, run.caster)) continue;
                Hediff old = p.health.hediffSet.GetFirstHediffOfDef(slow);
                if (old != null) p.health.RemoveHediff(old);
                HediffComp_Disappears gone = p.health.AddHediff(slow).TryGetComp<HediffComp_Disappears>();
                if (gone != null) { gone.disappearsAfterTicks = ticks; gone.ticksToDisappear = ticks; }
            }
            held.Clear();
            if (!projectiles || slow != null) return;
            shots.Clear();
            shots.AddRange(map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile));
            for (int i = 0; i < shots.Count; i++)
            {
                if (!(shots[i] is Projectile shot) || shot.Destroyed) continue;
                Thing from = shot.Launcher;
                bool hostile = from is Pawn shooter ? run.IsEnemy(shooter) : from != null && run.caster != null && from.HostileTo(run.caster);
                if (!hostile) continue;
                if (r > 0f && (shot.DrawPos - middle).MagnitudeHorizontalSquared() > r * r) continue;
                shot.Destroy(DestroyMode.Vanish);
            }
            shots.Clear();
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>
    /// A hediff comp that wants to know the cast that laid it: its strength grows with the spell's level and potency
    /// and with the caster's passives. <see cref="SpellEffect_Hediff"/> calls it on every comp that has it, once the
    /// hediff is on.
    /// </summary>
    public interface ISpellScaled
    {
        void Scale(SpellRun run);
    }

    /// <summary>
    /// A WARD on a person: it takes harm meant for them (read in <see cref="CompManaWarded"/> before any blow lands).
    /// It breaks when it has taken &lt;points&gt; of damage in all, or after &lt;hits&gt; blows, whichever comes first
    /// (neither: it takes everything for as long as the hediff lasts), and the hediff goes with it.
    /// &lt;rangedOnly&gt; / &lt;meleeOnly&gt;: only shots, or only blows struck by hand. &lt;chance&gt;: of taking a
    /// given blow. &lt;lethalOnly&gt;: only a blow that would put them down or kill them, and it breaks on it: a second
    /// chance (the game does not say ahead whether a blow will, so it is judged: a blow as big as what is left of the
    /// weakest vital part, or any blow once they are below half health).
    /// &lt;immobile&gt;: they cannot move or act while it lasts (a prison of ice, a stopped second).
    /// </summary>
    public class HediffCompProperties_Ward : HediffCompProperties
    {
        public float points;
        public int hits;
        public bool rangedOnly;
        public bool meleeOnly;
        public float chance = 1f;
        public bool lethalOnly;
        public VfxDef breakFx;
        public bool immobile;
        /// <summary>The share of a ranged blow it takes that is dealt back to whoever shot it (a mirror).</summary>
        public float reflect;

        public HediffCompProperties_Ward() { compClass = typeof(HediffComp_Ward); }

        public override IEnumerable<string> ConfigErrors(HediffDef parentDef)
        {
            foreach (string e in base.ConfigErrors(parentDef)) yield return e;
            if (rangedOnly && meleeOnly) yield return "a ward cannot be both rangedOnly and meleeOnly";
        }
    }

    public class HediffComp_Ward : HediffComp, ISpellScaled
    {
        /// <summary>What it can still take. Read only when the ward has points.</summary>
        public float left;
        public int hitsLeft;
        public int level = 1;
        public float scale = 1f;
        private bool broken;
        // Two mirrors would otherwise shoot each other's shot back for ever.
        private static bool reflecting;

        public HediffCompProperties_Ward Props => (HediffCompProperties_Ward)props;

        public override bool CompShouldRemove => broken;

        public override string CompLabelInBracketsExtra => Props.points > 0f && !broken ? Mathf.CeilToInt(left).ToString() : null;

        public override void CompPostMake()
        {
            left = Props.points;
            hitsLeft = Props.hits;
        }

        public void Scale(SpellRun run)
        {
            left = Props.points > 0f ? run.Power(Props.points) * run.PassiveFactor(PassiveStat.Ward) : 0f;
            hitsLeft = Props.hits;
            level = run.level;
            scale = run.VisualScale;
        }

        public override void CompPostPostAdd(DamageInfo? dinfo)
        {
            if (Props.immobile) Hold();
        }

        public override void CompPostTick(ref float severityAdjustment)
        {
            if (Props.immobile && !broken) Hold();
        }

        public override void CompPostTickInterval(ref float severityAdjustment, int delta)
        {
            if (Props.immobile && !broken) Hold();
        }

        public override void CompPostPostRemoved()
        {
            if (Props.immobile) Pawn?.stances?.stunner?.StopStun();
        }

        // Kept from moving and acting: the game's stun, renewed before it runs out.
        private void Hold()
        {
            StunHandler stun = Pawn?.stances?.stunner;
            if (stun != null && stun.StunTicksLeft < 30) stun.StunFor(90, null, addBattleLog: false, showMote: false, disableRotation: true);
        }

        /// <summary>Takes what it can of a blow. True when nothing of it is left to land; otherwise the blow is made smaller.</summary>
        public bool Take(ref DamageInfo dinfo)
        {
            if (broken) return false;
            HediffCompProperties_Ward pr = Props;
            bool melee = IsMelee(dinfo);
            if (pr.meleeOnly && !melee) return false;
            if (pr.rangedOnly && melee) return false;
            if (pr.lethalOnly && !Dangerous(Pawn, dinfo)) return false;
            if (pr.chance < 1f && !Rand.Chance(pr.chance)) return false;
            float amount = dinfo.Amount;
            bool spent = false;
            if (pr.lethalOnly)
            {
                amount = 0f;
                spent = true;
            }
            else
            {
                if (pr.points > 0f)
                {
                    float took = Mathf.Min(left, amount);
                    left -= took;
                    amount -= took;
                    if (left <= 0.01f) spent = true;
                }
                else amount = 0f;
                if (pr.hits > 0 && --hitsLeft <= 0) spent = true;
            }
            if (pr.reflect > 0f && !melee && dinfo.Instigator is Pawn shooter && shooter != Pawn && shooter.Spawned && !shooter.Dead && !reflecting)
            {
                float taken = dinfo.Amount - amount;
                if (taken > 0.5f)
                {
                    reflecting = true;
                    try { shooter.TakeDamage(new DamageInfo(dinfo.Def, taken * pr.reflect, dinfo.ArmorPenetrationInt, -1f, Pawn)); }
                    finally { reflecting = false; }
                }
            }
            if (spent) Break();
            if (amount <= 0.001f) return true;
            dinfo.SetAmount(amount);
            return false;
        }

        private void Break()
        {
            broken = true;
            Pawn p = Pawn;
            if (Props.immobile) p?.stances?.stunner?.StopStun();
            if (Props.breakFx != null && p != null && p.Spawned) VfxPlayer.Play(Props.breakFx, p.Map, p.DrawPos, 0f, scale, level);
        }

        private static bool IsMelee(DamageInfo d)
        {
            if (d.Def != null && (d.Def.isRanged || d.Def.isExplosive)) return false;
            return d.Tool != null || d.WeaponBodyPartGroup != null || (d.Weapon != null && d.Weapon.IsMeleeWeapon);
        }

        private static readonly List<BodyPartRecord> parts = new List<BodyPartRecord>();

        // Would this blow put them down or kill them? Judged, not known: the game decides where it lands afterwards.
        private static bool Dangerous(Pawn p, DamageInfo d)
        {
            if (p == null || p.Dead) return false;
            if (p.health.summaryHealth.SummaryHealthPercent < 0.5f) return true;
            float weakest = float.MaxValue;
            parts.Clear();
            parts.AddRange(p.health.hediffSet.GetNotMissingParts());
            for (int i = 0; i < parts.Count; i++)
            {
                List<BodyPartTagDef> tags = parts[i].def.tags;
                bool vital = false;
                for (int k = 0; k < tags.Count && !vital; k++) vital = tags[k].vital;
                if (vital) weakest = Mathf.Min(weakest, p.health.hediffSet.GetPartHealth(parts[i]));
            }
            parts.Clear();
            return d.Amount >= weakest * 0.8f;
        }

        public override void CompExposeData()
        {
            Scribe_Values.Look(ref left, "moWardLeft");
            Scribe_Values.Look(ref hitsLeft, "moWardHits");
            Scribe_Values.Look(ref level, "moWardLevel", 1);
            Scribe_Values.Look(ref scale, "moWardScale", 1f);
            Scribe_Values.Look(ref broken, "moWardBroken");
        }

        /// <summary>Every ward on the pawn takes what it can of the blow, in the order they were laid. True when nothing is left.</summary>
        internal static bool TakeAll(Pawn pawn, ref DamageInfo dinfo)
        {
            List<Hediff> hediffs = pawn.health?.hediffSet?.hediffs;
            if (hediffs == null) return false;
            for (int i = 0; i < hediffs.Count; i++)
            {
                if (!(hediffs[i] is HediffWithComps h) || h.comps == null) continue;
                for (int k = 0; k < h.comps.Count; k++)
                {
                    if (h.comps[k] is HediffComp_Ward w && w.Take(ref dinfo)) return true;
                }
            }
            return false;
        }
    }
}
