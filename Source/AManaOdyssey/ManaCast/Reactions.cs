using System;
using System.Collections.Generic;
using System.Text;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>
    /// ELEMENTAL REACTIONS in the world, after Genshin's. A spell that harms someone leaves on them, for a few seconds,
    /// the mark of what its affinity is made of, its NATURE (<see cref="Hediff_ElementMark"/>). A spell of another
    /// nature that harms them while the mark is on sets off the reaction of the two, whoever cast either: one mage's
    /// frost and another's fire make a Melt. The mark is spent by it, and the same pawn does not react again for
    /// <see cref="Cooldown"/> ticks (a held beam and a zone would set one off every other blow).
    ///
    /// Struck from the three places every spell harms through: <see cref="SpellEffect_Strike.Hit"/>,
    /// <see cref="ManaCastUtility.DamageCell"/> (beams, cones, lances, zones) and <see cref="SpellEffect_Burst"/>.
    /// A spell that only lays a hediff marks no one. Another mod's blows of a nature (an elemental beast's) come in
    /// through the other <c>Struck</c>.
    ///
    /// The natures and the table are the Spellforge's (NATURE and REACTIONS in VfxForge/studio/spellforge.html, where
    /// the links of a chain react the same way): CHANGE BOTH. A divergent affinity has its parent's nature. What each
    /// reaction does is MINE, read off the Spellforge's words for it; every number is a placeholder.
    ///
    /// A JOINT of a spell of one's own (the Spellforge, an affinity written "A&gt;B": a link of B after a link of A)
    /// sets off the reaction of the two on everyone the link harms, mark or no mark: that is where the two meet. What the
    /// reaction adds to the blow is already in the link's own numbers (<see cref="Forge.Spellforge.Hit"/>: Melt and
    /// Vaporize half again, Eclipse twice, Resonance a quarter larger, Echo twice), so a joint's reaction adds the rest
    /// only: its picture, its name and what it does besides harm.
    /// </summary>
    public static class Reactions
    {
        public enum Nature : byte { None, Heat, Cold, Wet, Shock, Air, Stone, Life, Light, Dark, Time, Mana }
        public enum Kind : byte { None, Melt, Vaporize, Conduct, Overload, Superconduct, Freeze, Swirl, Crystallize, Wildfire, Bloom, Eclipse, Echo, Resonance }

        /// <summary>Ticks after a reaction before the same pawn can react again (marks are still laid meanwhile).</summary>
        public const int Cooldown = 120;

        private static readonly Dictionary<string, Nature> natures = new Dictionary<string, Nature>
        {
            { "Fire", Nature.Heat }, { "Explosion", Nature.Heat }, { "Ice", Nature.Cold }, { "Water", Nature.Wet }, { "Cloud", Nature.Wet },
            { "Blood", Nature.Wet }, { "Lightning", Nature.Shock }, { "Wind", Nature.Air }, { "Earth", Nature.Stone }, { "Metal", Nature.Stone },
            { "Wood", Nature.Life }, { "Light", Nature.Light }, { "Star", Nature.Light }, { "Dark", Nature.Dark }, { "Death", Nature.Dark }, { "Time", Nature.Time },
            { "Mana", Nature.Mana },
        };

        // Which reaction two natures set off, whichever came first. Filled in the page's order: the first that fits wins.
        private static readonly Kind[,] table = BuildTable();

        private static Kind[,] BuildTable()
        {
            int n = Enum.GetValues(typeof(Nature)).Length;
            var t = new Kind[n, n];
            Nature[] elements = { Nature.Heat, Nature.Cold, Nature.Wet, Nature.Shock };
            var any = new List<Nature>();
            for (int i = 1; i < n; i++) any.Add((Nature)i);
            Pair(t, Kind.Melt, Nature.Heat, Nature.Cold);
            Pair(t, Kind.Vaporize, Nature.Heat, Nature.Wet);
            Pair(t, Kind.Conduct, Nature.Shock, Nature.Wet);
            Pair(t, Kind.Overload, Nature.Shock, Nature.Heat);
            Pair(t, Kind.Superconduct, Nature.Shock, Nature.Cold);
            Pair(t, Kind.Freeze, Nature.Cold, Nature.Wet);
            Pair(t, Kind.Swirl, Nature.Air, elements);
            Pair(t, Kind.Crystallize, Nature.Stone, elements);
            Pair(t, Kind.Wildfire, Nature.Life, Nature.Heat);
            Pair(t, Kind.Bloom, Nature.Life, Nature.Wet);
            Pair(t, Kind.Eclipse, Nature.Light, Nature.Dark);
            Pair(t, Kind.Echo, Nature.Time, any.ToArray());
            Pair(t, Kind.Resonance, Nature.Mana, any.ToArray());
            return t;
        }

        private static void Pair(Kind[,] t, Kind k, Nature a, params Nature[] others)
        {
            foreach (Nature b in others)
            {
                if (a == b) continue;
                if (t[(int)a, (int)b] == Kind.None) t[(int)a, (int)b] = k;
                if (t[(int)b, (int)a] == Kind.None) t[(int)b, (int)a] = k;
            }
        }

        public static Kind Between(Nature a, Nature b) => table[(int)a, (int)b];

        /// <summary>An affinity's nature (a divergent one has its parent's); None for anything else.</summary>
        public static Nature NatureOf(string affinity)
        {
            if (affinity == null) return Nature.None;
            if (natures.TryGetValue(affinity, out Nature n)) return n;
            string parent = AffinityVariantDef.Named(affinity)?.parent;
            n = parent != null && natures.TryGetValue(parent, out Nature p) ? p : Nature.None;
            natures[affinity] = n;
            return n;
        }

        // ── Struck ───────────────────────────────────────────────────────────

        // When each pawn last set off each reaction, by thing id and kind. Not saved: it only holds one back for two seconds.
        private static readonly Dictionary<long, int> reacted = new Dictionary<long, int>();

        /// <summary>A game left behind: its ticks are not this game's (an earlier save loaded held everyone back until then).</summary>
        internal static void Forget() => reacted.Clear();

        private static long KeyOf(Pawn p, Kind k) => ((long)p.thingIDNumber << 8) | (byte)k;

        /// <summary>"A&gt;B", a Spellforge link of B after one of A: B, and A in <paramref name="joint"/>.</summary>
        public static string Split(string affinity, out string joint)
        {
            joint = null;
            int at = affinity?.IndexOf('>') ?? -1;
            if (at < 0) return affinity;
            joint = affinity.Substring(0, at);
            return affinity.Substring(at + 1);
        }

        /// <summary>
        /// A mage whose spell harms someone is seen for a while (the user, 2026-11-08: an unseen mage was killing riflemen who
        /// could never shoot back). The game's own invisibility does it: <c>recoverFromDisruptedTicks</c> on each unseen hediff.
        /// </summary>
        private static void Reveal(Pawn by)
        {
            List<Hediff> hs = by?.health?.hediffSet?.hediffs;
            if (hs == null) return;
            for (int i = 0; i < hs.Count; i++)
                if (hs[i] is HediffWithComps hc)
                    for (int k = 0; k < hc.comps.Count; k++)
                        if (hc.comps[k] is HediffComp_Invisibility inv) inv.DisruptInvisibility();
        }

        /// <summary>
        /// A spell of <paramref name="affinity"/> has just harmed <paramref name="victim"/> with a blow of
        /// <paramref name="amount"/> (before armour): it marks them with its nature, or sets off the reaction with the mark
        /// they carry. Never on <paramref name="by"/>, whose spell it is: a mage's own fire does not mark them.
        /// </summary>
        public static void Struck(Thing victim, Pawn by, string affinity, DamageDef def, float amount, float armorPenetration)
        {
            if (!(victim is Pawn p) || p == by || p.Dead || !p.Spawned || p.health?.hediffSet == null) return;
            Reveal(by);
            if (AntiMagic.IsAntiMagic(affinity))
            {
                // Anti-magic has no nature: it sets nothing off, and the mark another spell left is unmade.
                Hediff_ElementMark left = MarkOf(p);
                if (left != null) p.health.RemoveHediff(left);
                return;
            }
            Nature n = NatureOf(Split(affinity, out string joint));
            if (n == Nature.None) return;
            React(p, by, n, joint != null ? NatureOf(joint) : Nature.None, def, amount, armorPenetration);
        }

        /// <summary>
        /// A blow that is no spell's but carries a nature (another mod's frost slime biting, a demon's claw, through a
        /// bridge): it marks <paramref name="victim"/>, or sets off the reaction with the mark they carry, as a spell of
        /// that nature would. Cheap when it does nothing; call it after the blow has landed.
        /// </summary>
        public static void Struck(Thing victim, Pawn by, Nature nature, DamageDef def, float amount, float armorPenetration)
        {
            if (nature == Nature.None || !(victim is Pawn p) || p == by || p.Dead || !p.Spawned || p.health?.hediffSet == null) return;
            React(p, by, nature, Nature.None, def, amount, armorPenetration);
        }

        // before: a Spellforge joint's first link, whatever mark they carry (None for any other blow).
        private static void React(Pawn p, Pawn by, Nature n, Nature before, DamageDef def, float amount, float armorPenetration)
        {
            if (!ManaOdysseySettings.Current.reactionsEnabled) return;      // the player's settings: no mark, no reaction
            try
            {
                Hediff_ElementMark mark = MarkOf(p);
                // A Spellforge joint: the link before is what this one meets, whatever mark they carry.
                Kind j = before != Nature.None && before != n ? Between(before, n) : Kind.None;
                if (j != Kind.None)
                {
                    if (Cooling(p, j)) return;
                    if (mark != null && mark.nature == before) p.health.RemoveHediff(mark);
                    reacted[KeyOf(p, j)] = Find.TickManager.TicksGame;
                    SetOff(j, p, by, before, n, def, amount, armorPenetration, baked: true);
                    return;
                }
                Kind k = mark != null ? Between(mark.nature, n) : Kind.None;
                if (k != Kind.None && !Cooling(p, k))
                {
                    Nature had = mark.nature;
                    p.health.RemoveHediff(mark);
                    reacted[KeyOf(p, k)] = Find.TickManager.TicksGame;
                    SetOff(k, p, by, had, n, def, amount, armorPenetration);
                    return;
                }
                Lay(p, n, mark);
            }
            catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a reaction on {p} threw: {e}", 77120650); }
        }

        /// <summary>
        /// For a burst: everyone on the cells it will reach (walls stop it as they stop the blast) is struck before it
        /// lands, weaker toward the edge as the blast is.
        /// </summary>
        public static void Blast(SpellRun run, IntVec3 c, float r, float amount, DamageDef def, float armorPenetration, bool falloff, string affinity = null)
        {
            affinity = affinity ?? run.spell?.affinity;
            if (NatureOf(Split(affinity, out _)) == Nature.None) return;
            var struck = new List<Pawn>();
            foreach (IntVec3 x in def.Worker.ExplosionCellsToHit(c, run.map, r))
            {
                if (!x.InBounds(run.map)) continue;
                List<Thing> here = x.GetThingList(run.map);
                for (int k = 0; k < here.Count; k++)
                    if (here[k] is Pawn p && !p.Dead) struck.Add(p);
            }
            foreach (Pawn p in struck)
            {
                float share = falloff && r > 0f ? Mathf.Lerp(1f, 0.2f, p.Position.DistanceTo(c) / r) : 1f;
                Struck(p, run.caster, affinity, def, amount * share, armorPenetration);
            }
        }

        private static Hediff_ElementMark MarkOf(Pawn p)
        {
            List<Hediff> hs = p.health.hediffSet.hediffs;
            for (int i = 0; i < hs.Count; i++)
                if (hs[i] is Hediff_ElementMark m) return m;
            return null;
        }

        private static bool Cooling(Pawn p, Kind k)
        {
            if (!reacted.TryGetValue(KeyOf(p, k), out int at)) return false;
            int since = Find.TickManager.TicksGame - at;
            return since >= 0 && since < Cooldown;      // a tick from before a load is not held against them
        }

        // A pawn carries one mark, the last nature that struck them.
        private static void Lay(Pawn p, Nature n, Hediff_ElementMark mark)
        {
            if (mark == null)
            {
                mark = (Hediff_ElementMark)HediffMaker.MakeHediff(ReactionDefOf.MO_ElementMark, p);
                mark.nature = n;
                p.health.AddHediff(mark);
                return;
            }
            mark.nature = n;
            mark.TryGetComp<HediffComp_Disappears>()?.ResetElapsedTicks();
        }

        // ── What each does ───────────────────────────────────────────────────

        // baked: a Spellforge joint, whose link already strikes as hard as the reaction makes it (and twice for an Echo).
        private static void SetOff(Kind k, Pawn p, Pawn by, Nature had, Nature n, DamageDef def, float amount, float ap, bool baked = false)
        {
            Map map = p.Map;
            IntVec3 cell = p.Position;
            // What a Swirl carries, what a Crystallize takes the colour of: the one that is not air or stone.
            Nature other = had == Nature.Air || had == Nature.Stone ? n : had;
            Show(k, p, by, other);
            float extra = baked ? 0f : 1f;
            switch (k)
            {
                case Kind.Melt: Blow(p, by, def, amount * 0.5f * extra, ap); break;
                case Kind.Vaporize: Blow(p, by, def, amount * 0.5f * extra, ap); ManaCastUtility.Smoke(map, cell, 2.5f); break;
                case Kind.Eclipse: Blow(p, by, def, amount * extra, ap); Give(p, ReactionDefOf.MO_Reaction_Eclipsed); break;
                case Kind.Resonance: Blow(p, by, def, amount * 0.25f * extra, ap); break;
                case Kind.Echo: if (!baked) Later(map, 60, () => Blow(p, by, def, amount, ap)); break;
                case Kind.Freeze: Stun(p, by, 3f); break;
                case Kind.Superconduct: Give(p, ReactionDefOf.MO_Reaction_Shattered); break;
                case Kind.Conduct:
                    Stun(p, by, 2f);
                    foreach (Pawn q in Near(map, cell, 3f, p, by))
                    {
                        Hediff_ElementMark wet = MarkOf(q);
                        if (wet == null || wet.nature != Nature.Wet) continue;
                        q.health.RemoveHediff(wet);
                        Stun(q, by, 2f);
                    }
                    break;
                case Kind.Swirl:
                    // Carried to everyone round them but the mage's own side: a mark, not a second reaction.
                    foreach (Pawn q in Near(map, cell, 2f, p, by))
                        if (by == null || q.Faction == null || q.Faction != by.Faction) Lay(q, other, MarkOf(q));
                    break;
                case Kind.Crystallize: Ward(by, amount); break;
                // Timed to their pictures: the orb blows at 0.72 s, the fire runs along the vines, the pods burst at 1.46 s.
                case Kind.Overload: Later(map, 43, () => Overload(map, p, cell, by, amount)); break;
                case Kind.Wildfire: Later(map, 30, () => Wildfire(map, p, cell, by)); break;
                case Kind.Bloom: Later(map, 88, () => Bloom(map, cell, by, amount)); break;
            }
        }

        // Its picture where it happened (a Crystallize's on the mage, whom it follows) and its name over it.
        private static void Show(Kind k, Pawn p, Pawn by, Nature other)
        {
            Map map = p.Map;
            bool onMage = k == Kind.Crystallize && by != null && by.Spawned && by.Map == map;
            string name = "MO_Reaction_" + k;
            if (k == Kind.Swirl || k == Kind.Crystallize) name += "_" + other;
            VfxDef fx = DefDatabase<VfxDef>.GetNamedSilentFail(name);
            if (fx != null)
            {
                if (onMage) VfxPlayer.PlayAttached(fx, by);
                else VfxPlayer.Play(fx, map, p.DrawPos);
            }
            Vector3 over = (onMage ? by.DrawPos : p.DrawPos) + new Vector3(0f, 0f, 0.8f);
            MoteMaker.ThrowText(over, map, ("MO_ReactionName_" + k).Translate(), ColorOf(k), 3.2f);
        }

        private static void Blow(Pawn p, Pawn by, DamageDef def, float amount, float ap)
        {
            if (amount < 0.5f || p.Dead || !p.Spawned) return;
            float angle = by != null && by.Spawned && by.Map == p.Map ? (p.Position - by.Position).AngleFlat : 0f;
            using (SpellHarm.Begin()) p.TakeDamage(new DamageInfo(def ?? DamageDefOf.Blunt, amount, ap, angle, by));
        }

        private static void Stun(Pawn p, Pawn by, float seconds)
        {
            if (!p.Dead && p.Spawned) p.stances?.stunner?.StunFor(Mathf.RoundToInt(seconds * 60f), by);
        }

        private static Hediff Give(Pawn p, HediffDef def)
        {
            if (p == null || p.Dead || def == null) return null;
            Hediff old = p.health.hediffSet.GetFirstHediffOfDef(def);
            if (old != null) p.health.RemoveHediff(old);
            return p.health.AddHediff(def);
        }

        // A ward of crystal on the mage: it takes as much as the blow that made it (at least its Def's points).
        private static void Ward(Pawn by, float amount)
        {
            if (by == null || by.Dead || !by.Spawned) return;
            HediffComp_Ward ward = Give(by, ReactionDefOf.MO_Reaction_CrystalWard)?.TryGetComp<HediffComp_Ward>();
            if (ward != null) ward.left = Mathf.Max(ward.left, amount);
        }

        private static List<Pawn> Near(Map map, IntVec3 c, float radius, Pawn skip, Pawn by)
        {
            var list = new List<Pawn>();
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(c, map, radius, true))
                if (t is Pawn q && q != skip && q != by && !q.Dead) list.Add(q);
            return list;
        }

        private static void Later(Map map, int ticks, Action action) => map?.GetComponent<MapComponent_ManaCast>()?.After(ticks, action);

        // It blows up again where they are, and throws everyone it reaches back (but the mage who set it off).
        private static void Overload(Map map, Pawn p, IntVec3 cell, Pawn by, float amount)
        {
            if (p.Spawned && p.Map == map) cell = p.Position;
            if (!cell.InBounds(map)) return;
            const float radius = 1.9f;
            List<Pawn> thrown = Near(map, cell, radius, null, by);
            SpellHarm.Blasting(by, map, cell.ToVector3Shifted(), radius);
            GenExplosion.DoExplosion(cell, map, radius, DamageDefOf.Bomb, by, Mathf.Max(1, Mathf.RoundToInt(amount)),
                explosionSound: ManaCastUtility.ExplosionSound(DamageDefOf.Bomb), ignoredThings: by != null ? new List<Thing> { by } : null,
                doVisualEffects: false, screenShakeFactor: 0f);
            Vector3 from = by != null && by.Spawned && by.Map == map ? by.Position.ToVector3Shifted() : cell.ToVector3Shifted() - Vector3.forward;
            foreach (Pawn q in thrown)
            {
                Vector3 away = q.Position.ToVector3Shifted() - (q.Position == cell ? from : cell.ToVector3Shifted());
                away.y = 0f;
                if (away.sqrMagnitude < 0.01f) away = Vector3.forward;
                Vector3 dir = away.normalized;
                // After the blast has reached them (it spreads over a few ticks): thrown now, they would fly out of it.
                Later(map, 8, () => SpellEffect_Knockback.Shove(null, q, dir, 2f, 0f, SpellEffect_Knockback.ShoveFlyer));
            }
        }

        private static void Wildfire(Map map, Pawn p, IntVec3 cell, Pawn by)
        {
            if (p.Spawned && p.Map == map && !p.Dead)
            {
                cell = p.Position;
                p.TryAttachFire(0.3f, by);
            }
            foreach (IntVec3 c in GenRadial.RadialCellsAround(cell, 2.5f, true))
                if (c.InBounds(map) && Rand.Chance(0.6f)) ManaCastUtility.LightFire(map, c, Rand.Range(0.3f, 0.7f), ManaCastUtility.GroundFuel, by);
        }

        private static void Bloom(Map map, IntVec3 cell, Pawn by, float amount)
        {
            if (!cell.InBounds(map)) return;
            SpellHarm.Blasting(by, map, cell.ToVector3Shifted(), 1.6f);
            GenExplosion.DoExplosion(cell, map, 1.6f, DamageDefOf.Stab, by, Mathf.Max(1, Mathf.RoundToInt(amount)),
                explosionSound: ManaCastUtility.ExplosionSound(DamageDefOf.Stab), damageFalloff: true,
                ignoredThings: by != null ? new List<Thing> { by } : null, doVisualEffects: false, screenShakeFactor: 0f);
        }

        // ── Words and colours ────────────────────────────────────────────────

        private static readonly Color[] kindColors =
        {
            Color.white, Hex("#ffb07a"), Hex("#f4f7ff"), Hex("#b59cff"), Hex("#ff6a5a"), Hex("#9fe8ff"), Hex("#bfefff"),
            Hex("#6fe3b8"), Hex("#e2c27a"), Hex("#ff8a2a"), Hex("#9fdc5a"), Hex("#c35bff"), Hex("#f0a830"), Hex("#4abaff"),
        };

        private static readonly Color[] natureColors =
        {
            Color.white, Hex("#ff6a2a"), Hex("#9fe8ff"), Hex("#3fa2ff"), Hex("#b59cff"), Hex("#6fe3b8"), Hex("#c49a5a"),
            Hex("#7fbf4a"), Hex("#ffd76a"), Hex("#c35bff"), Hex("#f0a830"), Hex("#4abaff"),
        };

        private static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out Color c) ? c : Color.white;

        public static Color ColorOf(Kind k) => kindColors[(int)k];
        public static Color ColorOf(Nature n) => natureColors[(int)n];
        public static string Word(Nature n) => ("MO_Nature_" + n).Translate();

        /// <summary>What sets this mark off, a line a nature: "cold: Melt, the blow strikes half again as hard".</summary>
        public static string ReactsWith(Nature n)
        {
            var sb = new StringBuilder("MO_Mark_ReactsWith".Translate());
            int count = Enum.GetValues(typeof(Nature)).Length;
            for (int i = 1; i < count; i++)
            {
                Kind k = Between(n, (Nature)i);
                if (k == Kind.None) continue;
                sb.AppendLine();
                sb.Append("  " + "MO_Mark_ReactsLine".Translate(Word((Nature)i).Named("NATURE"), ("MO_ReactionName_" + k).Translate().Named("REACTION"),
                    ("MO_ReactionWhat_" + k).Translate().Named("WHAT")));
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// The mark of a nature a spell left on whoever it harmed (<see cref="Reactions"/>): one a pawn, the last spell's,
    /// gone after its Def's few seconds. Its label says the nature, in that nature's colour; its tip, what sets it off.
    /// </summary>
    public class Hediff_ElementMark : HediffWithComps
    {
        public Reactions.Nature nature;

        public override string LabelInBrackets
        {
            get
            {
                string word = Reactions.Word(nature), rest = base.LabelInBrackets;
                return rest.NullOrEmpty() ? word : word + ", " + rest;
            }
        }

        public override Color LabelColor => Reactions.ColorOf(nature);

        public override string TipStringExtra
        {
            get
            {
                string rest = base.TipStringExtra;
                return Reactions.ReactsWith(nature) + (rest.NullOrEmpty() ? "" : "\n" + rest);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref nature, "nature");
        }
    }

    [DefOf]
    public static class ReactionDefOf
    {
        public static HediffDef MO_ElementMark;
        public static HediffDef MO_Reaction_Shattered;
        public static HediffDef MO_Reaction_Eclipsed;
        public static HediffDef MO_Reaction_CrystalWard;

        static ReactionDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(ReactionDefOf));
        }
    }
}
