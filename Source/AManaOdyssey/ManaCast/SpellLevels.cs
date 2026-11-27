using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// WHAT EACH LEVEL OF A SPELL ADDS (2026-11-08, the user: raising a spell "displays the same things each time ... we
    /// should precise what improve, making it a bit more interesting ... rather than just scale and power ×X"). Every
    /// level still makes a spell 20% larger and stronger (<see cref="Vfx.VfxLevels"/>); on top of that, levels 2 to 4 each
    /// add ONE named upgrade and level 5 a MASTERY, a twist of its own. An upgrade is a passive effect on that one spell:
    /// it is summed with the tree's passives (<see cref="Core.CompManaCore.SpellBonus"/>) and read where they are.
    ///
    /// A SpellDef may write its own (<see cref="SpellDef.levels"/>); else they are worked out here from what its cast
    /// does: level 2 more of what the spell is for, level 3 its own flavour (a stun longer, one strike more), level 4 how
    /// it handles where it is worst (a long cooldown, a long cast), level 5 its mastery. The rules and every number are
    /// MINE, placeholders.
    /// </summary>
    public static class SpellLevels
    {
        private static readonly Dictionary<SpellDef, PassiveEffect[]> plans = new Dictionary<SpellDef, PassiveEffect[]>();

        /// <summary>What levels 2 to 5 add (index 0 is level 2, 3 the mastery); null for a spell that is not cast.</summary>
        public static PassiveEffect[] Of(SpellDef spell)
        {
            if (spell?.cast == null) return null;
            if (!plans.TryGetValue(spell, out PassiveEffect[] plan))
                plans[spell] = plan = spell.levels != null && spell.levels.Count == 4 ? spell.levels.ToArray() : Work(spell);
            return plan;
        }

        // -- What a spell does, read off its cast ----------------------------------------------------

        private sealed class Does
        {
            public bool damage, heal, ward, lasts, area, stun, knock, ignite, leech, ground, summon, moves, strike;
            public string count;            // strike, jump or mark: what one more of is
            public bool echoSafe = true;    // nothing in it that must not happen twice
            public int selfHediffs;         // hediffs it lays on its own caster
            public bool selfSafe = true;    // ...all of a kind that can be shared
            public int targetHediffs;       // hediffs it lays on the one it is cast on
            public bool targetSafe = true;
        }

        // Effects that may happen twice, half as strong, with nothing doubled that should not be (no summons, walls,
        // terrain, resurrections, years, mana moved, things made or gathered).
        private static readonly HashSet<string> EchoSafe = new HashSet<string>
        {
            "SpellEffect_Strike", "SpellEffect_Burst", "SpellEffect_Sweep", "SpellEffect_Zone", "SpellEffect_Knockback",
            "SpellEffect_Pattern", "SpellEffect_Barrage", "SpellEffect_Heal", "SpellEffect_Cauterize", "SpellEffect_Extinguish",
            "SpellEffect_BreakRoof", "SpellEffect_Smoke", "SpellEffect_Chain", "SpellEffect_Mark", "SpellEffect_Connect",
            "SpellEffect_Ignite", "SpellEffect_Hediff", "SpellEffect_Purge", "SpellEffect_Dispel", "SpellEffect_ClearGas",
            "SpellEffect_Owns",
        };

        private static readonly HashSet<string> Moves = new HashSet<string>
        {
            "SpellEffect_Dash", "SpellEffect_Leap", "SpellEffect_Teleport", "SpellEffect_FlashStrike", "SpellEffect_Recall", "SpellEffect_Gate",
        };

        // What a buff laid on its caster may hold and still be given to allies too: nothing that lends, resurrects,
        // flies, unbinds mana or echoes. The Mana Shield is paid from its bearer's own mana: a non-mage's breaks at once.
        private static readonly HashSet<string> Shareable = new HashSet<string>
        {
            "HediffCompProperties_Disappears", "HediffCompProperties_SpellFx", "HediffCompProperties_CastSpeed",
            "HediffCompProperties_Ward", "HediffCompProperties_Retaliate", "HediffCompProperties_Regen",
        };
        private static readonly HashSet<string> NotShared = new HashSet<string> { "MO_Mana_Shielded" };

        private static readonly Dictionary<(Type, string), FieldInfo> fields = new Dictionary<(Type, string), FieldInfo>();

        /// <summary>A number field of an effect (or of a comp's props), 0 when it has none of that name.</summary>
        private static float Num(object o, string name)
        {
            Type t = o.GetType();
            if (!fields.TryGetValue((t, name), out FieldInfo f))
                fields[(t, name)] = f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            object v = f?.GetValue(o);
            return v is float x ? x : v is int i ? i : 0f;
        }

        private static void Read(SpellDef spell, List<SpellEffect> effects, Does d)
        {
            if (effects == null) return;
            foreach (SpellEffect e in effects)
            {
                if (e == null) continue;
                string name = e.GetType().Name;
                if (!EchoSafe.Contains(name)) d.echoSafe = false;
                if (Moves.Contains(name)) d.moves = true;
                if (name == "SpellEffect_Strike") d.strike = true;
                if (Num(e, "damage") > 0f) d.damage = true;
                if (e is SpellEffect_Heal || e is SpellEffect_Cauterize) d.heal = true;
                if (e is SpellEffect_Fortify) d.ward = true;
                if (Num(e, "radius") > 0f || Num(e, "length") > 0f || Num(e, "width") > 0f) d.area = true;
                // a barrage's duration is how long its strikes take to fall: longer is not better; a soldier raised for good
                // (Arise) keeps a duration it never uses: it is a summon instead, its mastery one more soldier
                bool forGood = (e as SpellEffect_Raise)?.bound == true;
                if (!(e is SpellEffect_Barrage) && !forGood && Num(e, "duration") > 0f) d.lasts = true;
                if (forGood) d.summon = true;
                // a zone's own stagger (0.05 s a pulse) only slows: a stun is one that holds
                if (Num(e, "stun") > 0f || Num(e, "stagger") >= 0.25f || Num(e, "wallStun") > 0f) d.stun = true;
                if ((e is SpellEffect_Knockback && Num(e, "distance") != 0f) || Num(e, "push") != 0f) d.knock = true;
                if (Num(e, "ignite") > 0f) d.ignite = true;
                if (Num(e, "leech") > 0f) d.leech = true;
                if (Num(e, "groundFire") > 0f || Num(e, "trail") > 0f) d.ground = true;
                if (e is SpellEffect_Spirit || e is SpellEffect_Summon || (e is SpellEffect_Spawn && Num(e, "limit") > 0f)) d.summon = true;
                if (d.count == null)
                {
                    if (e is SpellEffect_Barrage b && !b.bound) d.count = "Strike";
                    else if (e is SpellEffect_Chain) d.count = "Jump";
                    else if (e is SpellEffect_Mark) d.count = "Mark";
                }
                if (e is SpellEffect_Hediff h && h.hediff != null)
                {
                    bool onCaster = h.radius <= 0f && (h.at == SpellAnchor.Caster || spell.cast.aim == SpellAim.Self);
                    bool onTarget = h.radius <= 0f && !onCaster;
                    bool shareable = !NotShared.Contains(h.hediff.defName);
                    if (h.hediff.comps != null)
                        foreach (HediffCompProperties c in h.hediff.comps)
                        {
                            if (!Shareable.Contains(c.GetType().Name)) shareable = false;
                            if (c is HediffCompProperties_Ward && Num(c, "points") > 0f) d.ward = true;
                            if (c is HediffCompProperties_Regen) d.heal = true;
                        }
                    if (onCaster)
                    {
                        d.echoSafe = false;
                        d.selfHediffs++;
                        if (!shareable) d.selfSafe = false;
                    }
                    if (onTarget)
                    {
                        d.targetHediffs++;
                        if (!shareable) d.targetSafe = false;
                    }
                }
                // what falls in a barrage, what hangs on a pattern's stars: their effects count too
                foreach (FieldInfo f in e.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                    if (f.FieldType == typeof(List<SpellEffect>)) Read(spell, (List<SpellEffect>)f.GetValue(e), d);
            }
        }

        /// <summary>A flight that goes straight and stops at the first enemy it meets: one that could cut through.</summary>
        private static bool Straight(SpellDef spell)
        {
            if (spell.cast.flights == null) return false;
            foreach (SpellFlight f in spell.cast.flights)
            {
                if (f == null || f.arc || f.homing) continue;
                int i = spell.StepIndex(f.step);
                if (i >= 0 && spell.steps[i].from != SpellAnchor.Sky && spell.steps[i].to != SpellAnchor.None && !spell.steps[i].span) return true;
            }
            return false;
        }

        private static PassiveEffect Effect(PassiveStat stat, float value) => new PassiveEffect { stat = stat, value = value };

        private static PassiveEffect[] Work(SpellDef spell)
        {
            SpellCast cast = spell.cast;
            var d = new Does();
            Read(spell, cast.effects, d);
            bool held = cast.Held;
            bool range = cast.aim != SpellAim.Self && spell.range > 0f && !cast.fixedRange && !cast.melee;
            bool straight = d.strike && Straight(spell);
            bool selfBuff = cast.aim == SpellAim.Self && d.selfHediffs == 1 && d.selfSafe;
            bool allyBuff = cast.aim == SpellAim.Thing && cast.who == SpellWho.Allies && d.targetHediffs == 1 && d.targetSafe;
            bool curse = cast.aim == SpellAim.Thing && cast.who == SpellWho.Enemies && d.targetHediffs == 1;
            float cooldown = cast.cooldown, castTime = ManaCastUtility.CastTime(spell), mana = ManaCastUtility.ManaCost(spell);

            // Level 5: the first mastery that fits it.
            PassiveEffect mastery =
                held ? Effect(PassiveStat.HeldCost, -50f)
                : d.moves ? Effect(PassiveStat.CastTime, -75f)
                : d.summon ? Effect(PassiveStat.Kept, 1f)
                : straight ? Effect(PassiveStat.Pierce, 3f)
                : d.echoSafe && (d.damage || d.heal) ? Effect(PassiveStat.Echo, 50f)
                : selfBuff || allyBuff ? Effect(PassiveStat.Shared, 4f)
                : curse ? Effect(PassiveStat.Spread, 3f)
                : d.lasts ? Effect(PassiveStat.Duration, 100f)
                : Effect(PassiveStat.Cost, -50f);

            var used = new HashSet<PassiveStat> { mastery.stat };
            PassiveEffect First(params (bool fits, PassiveStat stat, float value)[] options)
            {
                foreach (var o in options)
                    if (o.fits && used.Add(o.stat)) return Effect(o.stat, o.value);
                return null;
            }
            // how it handles, where it is worst first
            var handling = new (bool, PassiveStat, float)[]
            {
                (cooldown >= 20f, PassiveStat.Cooldown, -30f), (held, PassiveStat.HeldCost, -30f), (castTime >= 1.5f, PassiveStat.CastTime, -30f),
                (mana >= 20f, PassiveStat.Cost, -20f), (cooldown > 0f, PassiveStat.Cooldown, -30f), (castTime > 0f, PassiveStat.CastTime, -30f),
                (true, PassiveStat.Cost, -20f), (range, PassiveStat.Range, 30f),
            };
            // when nothing else is left: a little cheaper again
            PassiveEffect cheaper = Effect(PassiveStat.Cost, -10f);

            // Level 2: more of what it is for.
            PassiveEffect main = First((d.damage, PassiveStat.Damage, 20f), (d.heal, PassiveStat.Healing, 30f), (d.ward, PassiveStat.Ward, 30f),
                (d.lasts || held, PassiveStat.Duration, 40f), (d.area, PassiveStat.Area, 15f), (range, PassiveStat.Range, 30f))
                ?? First(handling) ?? cheaper;
            // Level 3: its own flavour, else what is left of the rest.
            PassiveEffect flavour = First((d.count != null, PassiveStat.Count, 1f), (d.stun, PassiveStat.Stun, 50f), (d.knock, PassiveStat.Knockback, 50f),
                (d.ignite, PassiveStat.IgniteChance, 15f), (d.leech, PassiveStat.Leech, 10f), (d.ground, PassiveStat.GroundFire, 50f),
                (d.area, PassiveStat.Area, 15f), (d.lasts || held, PassiveStat.Duration, 40f), (d.heal, PassiveStat.Healing, 30f),
                (d.ward, PassiveStat.Ward, 30f), (range, PassiveStat.Range, 30f))
                ?? First(handling) ?? cheaper;
            // Level 4: how it handles. A long cooldown is eased first; else one of the ways it can be, which changes from spell to spell.
            PassiveEffect ease = cooldown >= 30f ? First((true, PassiveStat.Cooldown, -30f)) : null;
            if (ease == null)
            {
                var ways = new List<(bool, PassiveStat, float)>();
                foreach (var o in new[] { (cooldown > 0f, PassiveStat.Cooldown, -30f), (castTime > 0f, PassiveStat.CastTime, -30f), (true, PassiveStat.Cost, -20f), (held, PassiveStat.HeldCost, -30f) })
                    if (o.Item1 && !used.Contains(o.Item2)) ways.Add(o);
                if (ways.Count > 0) ease = First(ways[(int)((uint)GenText.StableStringHash(spell.defName) % (uint)ways.Count)]);
            }
            ease = ease ?? First(handling) ?? cheaper;
            return new[] { main, flavour, ease, mastery };
        }

        // -- In words ---------------------------------------------------------------------------------

        private static bool IsCount(PassiveStat s) => s == PassiveStat.Kept || s == PassiveStat.Count || s == PassiveStat.Pierce;

        /// <summary>What one upgrade does, in a few words: "+20% damage", "-30% cooldown", "+1 strike".</summary>
        public static string Words(SpellDef spell, PassiveEffect e)
        {
            string amount = (e.value < 0f ? "-" : "+") + Mathf.Abs(e.value).ToString("0.#") + (IsCount(e.stat) ? "" : "%");
            string key = "MO_Level_" + e.stat;
            if (e.stat == PassiveStat.Count)
            {
                var d = new Does();
                Read(spell, spell.cast?.effects, d);
                key += "_" + (d.count ?? "Strike");
            }
            return key.CanTranslate() ? key.Translate(amount.Named("AMOUNT")).ToString() : amount + " " + ("MO_Stat_" + e.stat).Translate();
        }

        private static PassiveEffect MasteryOf(SpellDef spell)
        {
            PassiveEffect[] plan = Of(spell);
            return plan != null && plan.Length == 4 ? plan[3] : null;
        }

        /// <summary>A level's row in the Magic Tree: what it adds. Level 1 is the spell as it is learned.</summary>
        public static string Row(SpellDef spell, int level)
        {
            PassiveEffect[] plan = Of(spell);
            if (plan == null || level < 2 || level - 2 >= plan.Length || plan[level - 2] == null) return "MO_Tree_LevelBase".Translate();
            PassiveEffect e = plan[level - 2];
            return level - 2 == 3 ? "MO_Tree_LevelMastery".Translate(MasteryName(spell).Named("NAME")).ToString() : Words(spell, e);
        }

        /// <summary>The mastery's name: "Echo", "Piercing".</summary>
        public static string MasteryName(SpellDef spell)
        {
            PassiveEffect e = MasteryOf(spell);
            if (e == null) return "";
            string key = "MO_Mastery_" + e.stat;
            return key.CanTranslate() ? key.Translate().ToString() : Words(spell, e);
        }

        /// <summary>What mastering it does, as a sentence, or null.</summary>
        public static string MasteryLine(SpellDef spell)
        {
            PassiveEffect e = MasteryOf(spell);
            if (e == null) return null;
            string key = "MO_MasteryLine_" + e.stat;
            // a summoned creature's mastery also keeps it for good (SpellEffect_Summon.ForGoodAt)
            if (e.stat == PassiveStat.Kept && spell.cast?.effects != null && spell.cast.effects.Any(x => x is SpellEffect_Summon)) key = "MO_MasteryLine_KeptForGood";
            return key.CanTranslate()
                ? key.Translate(Mathf.Abs(e.value).ToString("0.#").Named("N")).ToString()
                : "MO_MasteryLine_Any".Translate(Words(spell, e).Named("WHAT")).ToString();
        }
    }
}
