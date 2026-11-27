using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using ManaOdyssey.Vfx;

namespace ManaOdyssey
{
    /// <summary>
    /// THE MANA DOMAIN (2026-11-22, the user: "a peak of the mastery of the affinity, similar to mana unbound ... like Mana Zone
    /// from Black Clover"; then: it needs the last core stage (no spells at level 5), the AI opens it only with a foe inside,
    /// its range grows well with its level, cast time and cooldown x0.3 inside, no general has one, named "Mana Domain: <a
    /// place>"). One spell an affinity, above its God spells (MagicTree adds the node); the mage's mana spread round them, for
    /// a while, following them. Inside it, for that affinity's spells: cast anywhere in it (no range, no line of sight), cast
    /// time and cooldown x0.3, potency +25%; hidden foes are seen; and the affinity's own TWIST pulses every 2 s. When it ends
    /// its mage's mana is gone; no other price (the user, 2026-11-22: "we should remove the debuff after usage", what sets it
    /// apart from Mana Unbound). Every twist and number but the user's MINE.
    /// </summary>
    public class SpellEffect_ManaDomain : SpellEffect
    {
        /// <summary>Its radius at level 1 and potency 1, in cells; it grows as a spell's areas do (level, potency, Area).</summary>
        public float radius = 16f;
        /// <summary>Seconds; 20% longer a level.</summary>
        public float duration = 30f;
        /// <summary>The step that holds the domain's picture: the run skips it and the domain plays it at its own size, for as
        /// long as it lasts (a divergent's copy is recoloured by the variants because a step names it).</summary>
        public string step;
        /// <summary>The step that holds the mage's FORM (their body drawn lit, Vfx form): played on them at its own size.</summary>
        public string formStep;

        public override string OwnsStep => step;

        public override IEnumerable<string> OwnedSteps
        {
            get
            {
                if (step != null) yield return step;
                if (formStep != null) yield return formStep;
            }
        }

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn p = run.caster;
            HediffDef def = ManaDomain.Def;
            if (p?.health == null || p.Dead || def == null) return;
            Hediff old = p.health.hediffSet.GetFirstHediffOfDef(def);
            if (old != null) p.health.RemoveHediff(old);
            Hediff h = HediffMaker.MakeHediff(def, p);
            var c = h.TryGetComp<HediffComp_ManaDomain>();
            int ticks = Mathf.RoundToInt(run.Time(duration) * (1f + 0.2f * (run.level - 1)) * 60f);
            if (c != null)
            {
                c.radius = run.Size(radius);
                c.affinity = run.spell?.affinity;
                c.fxName = run.spell?.steps?.FirstOrDefault(s => s.id == step)?.fx?.defName;
                c.formName = formStep == null ? null : run.spell?.steps?.FirstOrDefault(s => s.id == formStep)?.fx?.defName;
                c.endTick = Find.TickManager.TicksGame + ticks;
                c.strength = (1f + (p.TryGetComp<Core.CompManaCore>()?.Stage ?? 0)) * run.Power(1f);
            }
            HediffComp_Disappears gone = h.TryGetComp<HediffComp_Disappears>();
            if (gone != null) gone.ticksToDisappear = ticks;
            p.health.AddHediff(h);
        }
    }

    public class HediffCompProperties_ManaDomain : HediffCompProperties
    {
        public HediffCompProperties_ManaDomain() => compClass = typeof(HediffComp_ManaDomain);
    }

    public class HediffComp_ManaDomain : HediffComp
    {
        public float radius;
        public string affinity;
        public int endTick = -1;
        public string fxName, formName;
        private VfxHandle fx, form;

        private const int Pulse = 120;
        /// <summary>The radius its picture is drawn at, at scale 1 (Vfx_*_ManaDomain, written by make_domains.py).</summary>
        public const float DrawnRadius = 16f;

        public Pawn Mage => Pawn;
        /// <summary>How strong it is in a clash: (1 + core stage) x potency x level size, at its opening (DomainClash.cs).</summary>
        public float strength;
        internal VfxHandle Fx => fx;
        /// <summary>A cell inside it, and not lost to another domain clashing with it.</summary>
        public bool Covers(IntVec3 c) => Pawn.Spawned && c.InHorDistOf(Pawn.Position, radius) && !DomainClashes.Lost(this, c.ToVector3Shifted());
        public float Strength => strength > 0f ? strength : 1f + (Pawn.TryGetComp<Core.CompManaCore>()?.Stage ?? 0);

        public override void CompPostMake()
        {
            base.CompPostMake();
            ManaDomain.Active.Add(this);
        }

        public override void CompPostPostAdd(DamageInfo? dinfo)
        {
            base.CompPostPostAdd(dinfo);
            Show();         // at once: a hediff's interval tick can be a second away
        }

        public override void CompPostTickInterval(ref float severityAdjustment, int delta)
        {
            if (!Pawn.Spawned) return;
            Show();
            if (Pawn.IsHashIntervalTick(Pulse, delta)) ManaDomain.PulseAt(this);
        }

        // Its picture, sized to it, and the mage's form, for as long as it lasts (not saved: played again after a load).
        private void Show()
        {
            if (!Pawn.Spawned) return;
            if (!fx.Alive && fxName != null && DefDatabase<VfxDef>.GetNamedSilentFail(fxName) is VfxDef def)
                fx = VfxPlayer.PlayAttached(def, Pawn, 0f, radius / DrawnRadius, 1);
            if (!form.Alive && formName != null && DefDatabase<VfxDef>.GetNamedSilentFail(formName) is VfxDef fd)
                form = VfxPlayer.PlayAttached(fd, Pawn, 0f, 1f, 1);
        }

        public override void CompPostPostRemoved()
        {
            base.CompPostPostRemoved();
            ManaDomain.Active.Remove(this);
            fx.Release();
            form.Release();
            // the price: their mana, nothing more (the user removed the daze that followed)
            Pawn.TryGetComp<CompManaCast>()?.SetMana(0f);
        }

        public override string CompLabelInBracketsExtra
        {
            get { int left = endTick - Find.TickManager.TicksGame; return left > 0 ? left.ToStringSecondsFromTicks() : null; }
        }

        public override void CompExposeData()
        {
            Scribe_Values.Look(ref radius, "moDomainRadius");
            Scribe_Values.Look(ref affinity, "moDomainAffinity");
            Scribe_Values.Look(ref endTick, "moDomainEnd", -1);
            Scribe_Values.Look(ref fxName, "moDomainFx");
            Scribe_Values.Look(ref formName, "moDomainForm");
            Scribe_Values.Look(ref strength, "moDomainStrength");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) ManaDomain.Active.Add(this);
        }
    }

    public static class ManaDomain
    {
        /// <summary>Every domain open now (a domain registers as it is made or loaded; one of a game left behind is skipped).</summary>
        internal static readonly HashSet<HediffComp_ManaDomain> Active = new HashSet<HediffComp_ManaDomain>();

        private static HediffDef def;
        public static HediffDef Def => def ?? (def = DefDatabase<HediffDef>.GetNamedSilentFail("MO_ManaDomain"));

        public static float CastTimeFactor => ManaOdysseySettings.Current.domainCastFactor;
        public static float CooldownFactor => ManaOdysseySettings.Current.domainCooldownFactor;
        public static float PotencyFactor => ManaOdysseySettings.Current.domainPotency;

        public static bool IsDomain(SpellDef s) => s?.cast?.effects != null && s.cast.effects.Any(e => e is SpellEffect_ManaDomain);

        /// <summary>The domain this mage has open, or null.</summary>
        public static HediffComp_ManaDomain Of(Pawn p)
        {
            Hediff h = Def == null ? null : p?.health?.hediffSet?.GetFirstHediffOfDef(Def);
            return h?.TryGetComp<HediffComp_ManaDomain>();
        }

        /// <summary>Their domain, when it is of this spell's affinity (it only serves its own magic).</summary>
        public static HediffComp_ManaDomain For(Pawn p, SpellDef spell)
        {
            HediffComp_ManaDomain d = Of(p);
            return d != null && spell != null && d.affinity == spell.affinity && !IsDomain(spell) ? d : null;
        }

        public static float CastTime(Pawn p, SpellDef spell) => For(p, spell) != null ? CastTimeFactor : 1f;

        public static float Cooldown(Pawn p, SpellDef spell)
        {
            HediffComp_ManaDomain d = For(p, spell);
            return d == null ? 1f : CooldownFactor * (Twist.Of(d.affinity).cooldownTimes > 0f ? Twist.Of(d.affinity).cooldownTimes : 1f);
        }

        public static float Potency(Pawn p, SpellDef spell) => For(p, spell) != null ? PotencyFactor : 1f;

        /// <summary>How far a spell of this mage reaches inside their domain (0 without one): anywhere in it.</summary>
        public static float Range(Pawn p, SpellDef spell) => For(p, spell)?.radius ?? 0f;

        /// <summary>Is this cell inside the domain that serves this spell: no line of sight is needed there.</summary>
        public static bool Reaches(Pawn p, SpellDef spell, IntVec3 c) => For(p, spell)?.Covers(c) == true;

        /// <summary>The radius a mage would open this domain spell at (the AI waits for a foe inside it).</summary>
        public static float RadiusFor(Pawn p, SpellDef spell)
        {
            var e = spell?.cast?.effects?.OfType<SpellEffect_ManaDomain>().FirstOrDefault();
            return e == null ? 0f : ManaCastUtility.ContextFor(p, spell).Size(e.radius);
        }

        /// <summary>Is this pawn inside a hostile domain (the AI then opens its own: the answer to a domain is a domain).</summary>
        public static bool InsideHostile(Pawn p)
        {
            if (Active.Count == 0 || p?.Map == null) return false;
            foreach (HediffComp_ManaDomain d in Active)
                if (d.Pawn != p && d.Pawn.Map == p.Map && d.Covers(p.Position) && d.Pawn.HostileTo(p)) return true;
            return false;
        }

        /// <summary>A hostile Anti-Magic domain over this pawn: no spell of theirs can be cast inside it.</summary>
        public static bool Nulled(Pawn p)
        {
            if (Active.Count == 0 || p?.Map == null) return false;
            foreach (HediffComp_ManaDomain d in Active)
                if (d.Pawn != p && d.Pawn.Map == p.Map && Twist.Of(d.affinity).nullMagic && d.Covers(p.Position) && d.Pawn.HostileTo(p)) return true;
            return false;
        }

        /// <summary>Someone died: inside an Explosion domain they burst, inside a Death domain they rise for its mage.</summary>
        public static void Died(Pawn dead, Map map)
        {
            if (Active.Count == 0 || dead == null || map == null) return;
            IntVec3 at = dead.PositionHeld;
            foreach (HediffComp_ManaDomain d in Active.ToList())
            {
                Pawn mage = d.Pawn;
                if (mage == null || mage == dead || mage.Map != map || !d.Covers(at) || !mage.HostileTo(dead)) continue;
                Twist t = Twist.Of(d.affinity);
                if (t.burstOnDeath)
                    map.GetComponent<MapComponent_ManaCast>()?.After(1, () => GenExplosion.DoExplosion(at, map, 2.4f, DamageDefOf.Bomb, mage, 18, ignoredThings: Allies(mage, map)));
                if (t.raiseOnDeath)
                {
                    int until = d.endTick;
                    map.GetComponent<MapComponent_ManaCast>()?.After(2, () => { if (dead.Corpse is Corpse c && c.Spawned) SpellEffect_Raise.RaiseOne(c, mage, false, until, null, d.affinity); });
                }
            }
        }

        /// <summary>A spell of a Star domain's mage let go: a star strikes a foe inside the domain.</summary>
        public static void Cast(Pawn mage, SpellDef spell)
        {
            HediffComp_ManaDomain d = For(mage, spell);
            if (d == null || !Twist.Of(d.affinity).starOnCast || !mage.Spawned) return;
            Pawn foe = Foes(d).RandomElementWithFallback();
            if (foe == null) return;
            foe.TakeDamage(new DamageInfo(DamageDefOf.Burn, 14f, 0.5f, -1f, mage));
            FleckMaker.Static(foe.DrawPos, foe.Map, FleckDefOf.ExplosionFlash, 2.5f);
        }

        private static List<Thing> Allies(Pawn mage, Map map) =>
            map.mapPawns.AllPawnsSpawned.Where(x => x == mage || !x.HostileTo(mage)).Cast<Thing>().ToList();

        private static IEnumerable<Pawn> Foes(HediffComp_ManaDomain d) =>
            d.Pawn.Map.mapPawns.AllPawnsSpawned.Where(x => !x.Dead && x.HostileTo(d.Pawn) && d.Covers(x.Position));

        /// <summary>Every 2 s: hidden foes are seen, and the affinity's twist lands on foes and friends inside.</summary>
        internal static void PulseAt(HediffComp_ManaDomain d)
        {
            Pawn mage = d.Pawn;
            Map map = mage.Map;
            Twist t = Twist.Of(d.affinity);
            foreach (Pawn x in map.mapPawns.AllPawnsSpawned.ToList())
            {
                if (x.Dead || !d.Covers(x.Position)) continue;
                bool foe = x.HostileTo(mage);
                if (foe)
                {
                    Reveal(x);
                    if (t.enemyHediff != null) Refresh(x, t.enemyHediff);
                    if (t.enemyDamage != null && t.damage > 0f) x.TakeDamage(new DamageInfo(t.enemyDamage, t.damage, 0f, -1f, mage));
                    if (t.bleed > 0f) HealthUtility.AdjustSeverity(x, HediffDefOf.BloodLoss, t.bleed);
                    if (t.stunChance > 0f && Rand.Chance(t.stunChance)) x.stances?.stunner?.StunFor(120, mage, false);
                }
                else if (x.RaceProps.IsFlesh || x == mage)
                {
                    if (t.allyHediff != null) Refresh(x, t.allyHediff);
                    if (t.heal > 0f) Mender.HealOne(x, t.heal, 1f);
                }
            }
        }

        private static readonly SpellEffect_Heal Mender = new SpellEffect_Heal { tend = false };

        private static readonly Dictionary<string, HediffDef> hediffs = new Dictionary<string, HediffDef>();

        private static void Refresh(Pawn p, string name)
        {
            if (!hediffs.TryGetValue(name, out HediffDef h)) hediffs[name] = h = DefDatabase<HediffDef>.GetNamedSilentFail(name);
            if (h == null || p.health == null) return;
            Hediff had = p.health.hediffSet.GetFirstHediffOfDef(h);
            if (had?.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears gone) { gone.ticksToDisappear = Mathf.Max(gone.ticksToDisappear, 200); return; }
            if (had == null) p.health.AddHediff(h);
        }

        private static void Reveal(Pawn p)
        {
            List<Hediff> hs = p?.health?.hediffSet?.hediffs;
            if (hs == null) return;
            for (int i = 0; i < hs.Count; i++)
                if (hs[i] is HediffWithComps hc)
                    for (int k = 0; k < hc.comps.Count; k++)
                        if (hc.comps[k] is HediffComp_Invisibility inv) inv.DisruptInvisibility();
        }

        /// <summary>
        /// What each affinity's domain does besides (a divergent's is its parent's). MINE, from the proposal the user kept:
        /// Fire smoulders foes; Water heals friends and slows foes; Earth armours friends; Wind hastens friends and spoils
        /// foes' aim; Wood roots foes and mends friends; Lightning hastens friends and stuns foes now and then; Cloud spoils
        /// aim; Explosion bursts the foes killed inside; Metal spoils foes' blows and shots; Ice slows foes hard and freezes
        /// some; Blood bleeds foes and mends the mage's side; Light dazzles foes and mends friends; Dark blinds foes; Star
        /// strikes a foe with each spell; Time slows foes, hastens friends and cooldowns run three times faster again; Death
        /// raises the foes who die inside; Anti-Magic stops every hostile spell inside.
        /// </summary>
        public class Twist
        {
            public string enemyHediff, allyHediff;
            public DamageDef enemyDamage;
            public float damage, heal, bleed, stunChance, cooldownTimes;
            public bool burstOnDeath, raiseOnDeath, starOnCast, nullMagic;

            private static Dictionary<string, Twist> table;
            private static readonly Twist none = new Twist();

            public static Twist Of(string affinity)
            {
                if (affinity == null) return none;
                if (table == null) Build();
                if (table.TryGetValue(affinity, out Twist t)) return t;
                string parent = Core.Affinities.Get(affinity)?.parent;
                return parent != null && table.TryGetValue(parent, out t) ? t : none;
            }

            private static void Build()
            {
                const string Slow = "MO_Domain_Slowed", Haste = "MO_Domain_Hastened", Aim = "MO_Domain_Hindered", Blind = "MO_Domain_Blinded";
                table = new Dictionary<string, Twist>
                {
                    ["Fire"] = new Twist { enemyDamage = DamageDefOf.Burn, damage = 3f, allyHediff = "MO_Domain_Fireproof" },
                    ["Water"] = new Twist { heal = 4f, enemyHediff = Slow },
                    ["Earth"] = new Twist { allyHediff = "MO_Domain_Bulwark" },
                    ["Wind"] = new Twist { allyHediff = Haste, enemyHediff = Aim },
                    ["Wood"] = new Twist { enemyHediff = Slow, heal = 3f },
                    ["Lightning"] = new Twist { allyHediff = Haste, stunChance = 0.12f },
                    ["Cloud"] = new Twist { enemyHediff = Aim, heal = 2f },
                    ["Explosion"] = new Twist { burstOnDeath = true },
                    ["Metal"] = new Twist { enemyHediff = Aim, allyHediff = "MO_Domain_Bulwark" },
                    ["Ice"] = new Twist { enemyHediff = "MO_Domain_Frozen", stunChance = 0.08f },
                    ["Blood"] = new Twist { bleed = 0.03f, heal = 3f },
                    ["Light"] = new Twist { enemyHediff = Blind, heal = 3f },
                    ["Dark"] = new Twist { enemyHediff = "MO_Domain_Darkened" },
                    ["Star"] = new Twist { starOnCast = true },
                    ["Time"] = new Twist { enemyHediff = Slow, allyHediff = Haste, cooldownTimes = 1f / 3f },
                    ["Death"] = new Twist { raiseOnDeath = true },
                    ["AntiMagic"] = new Twist { nullMagic = true },
                };
            }
        }
    }
}
