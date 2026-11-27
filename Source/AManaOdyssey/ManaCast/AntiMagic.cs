using System;
using System.Collections.Generic;
using ManaOdyssey.Core;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ManaOdyssey
{
    /// <summary>
    /// ANTI-MAGIC (2026-11-14), a PRIMORDIAL affinity (the user: "a global counter of how magic works, inspired by black
    /// clover"). It casts nothing that stays: it UNMAKES magic. Its mages tear it with their bare hands (a sword was "too
    /// blatantly taken from black clover", the user). No passive gimmick (the user: "the spells are unique enough"): every
    /// counter lives in a spell. What its spells do, all MINE:
    ///   * what a spell made comes apart (<see cref="IsMagic"/>: zones, spirits, mines, domes, gates, seals, servants),
    ///   * what a spell laid on someone comes off (<see cref="Strip"/>: the mod's hediffs, buffs or curses),
    ///   * a spell being cast or held stops (<see cref="StopCasting"/>), the risen fall,
    ///   * spells in the air break, are sent back or are eaten (<see cref="NullField"/>),
    ///   * a mage is silenced: their sensitivity goes to nothing, so no spell and no psycast (MO_AntiMagic_Silenced),
    ///   * an anti-magic skin takes less of a spell's harm (<see cref="HediffComp_NullSkin"/>, <see cref="SpellHarm"/>).
    /// </summary>
    public static class AntiMagic
    {
        public const string Key = "AntiMagic";

        private static VfxDef unmakeFx, returnFx, drawnFx;
        private static HediffDef silenced, stored, unseen;
        private static DamageDef damage;
        public static VfxDef UnmakeFx => unmakeFx ?? (unmakeFx = DefDatabase<VfxDef>.GetNamedSilentFail("MO_AntiMagic_Unmake"));
        public static VfxDef ReturnFx => returnFx ?? (returnFx = DefDatabase<VfxDef>.GetNamedSilentFail("MO_AntiMagic_Returned"));
        public static VfxDef DrawnFx => drawnFx ?? (drawnFx = DefDatabase<VfxDef>.GetNamedSilentFail("MO_AntiMagic_Drawn"));
        public static HediffDef SilencedDef => silenced ?? (silenced = DefDatabase<HediffDef>.GetNamedSilentFail("MO_AntiMagic_Silenced"));
        public static HediffDef StoredDef => stored ?? (stored = DefDatabase<HediffDef>.GetNamedSilentFail("MO_AntiMagic_Stored"));
        public static HediffDef UnseenDef => unseen ?? (unseen = DefDatabase<HediffDef>.GetNamedSilentFail("MO_AntiMagic_Unseen"));
        /// <summary>Magic turned on itself: what comes back and what was eaten deal this. No armour stops it.</summary>
        public static DamageDef Damage => damage ?? (damage = DefDatabase<DamageDef>.GetNamedSilentFail("MO_Null") ?? DamageDefOf.Blunt);

        /// <summary>Anti-Magic or one of its divergents (none yet).</summary>
        public static bool IsAntiMagic(string affinity) => affinity == Key || (affinity != null && AffinityVariantDef.Named(affinity)?.parent == Key);

        /// <summary>A mage who casts anti-magic: their own null fields and silences leave them alone.</summary>
        public static bool IsAntiMagicMage(Pawn p)
        {
            CompManaCore core = p?.TryGetComp<CompManaCore>();
            if (core == null || !core.IsMage) return false;
            foreach (string k in core.AttunedAffinities) if (IsAntiMagic(k)) return true;
            return false;
        }

        /// <summary>Something magic coming apart, where it was: a hole snaps open and shuts, grey shards.</summary>
        public static void Show(Map map, Vector3 at, float scale = 1f)
        {
            if (map == null || UnmakeFx == null) return;
            at.y = 0f;
            VfxPlayer.Play(UnmakeFx, map, at, Rand.Range(0f, 360f), scale);
        }

        // ── What a spell made ────────────────────────────────────────────────

        /// <summary>A Thing that only a spell makes and that only lasts by it. Not the embers a phoenix comes back out of
        /// (they hold a body), nor the kindling a real fire burns on (the fire is the game's).</summary>
        public static bool IsMagic(Thing t) => t is SpellZone || t is Spirit || (t is SpellThing && !(t is RebirthEmbers) && !(t is Kindling))
            || (t is Pawn p && Summons.Of(p) != null);

        /// <summary>Whose a magic thing is.</summary>
        public static Faction SideOf(Thing t)
        {
            if (t is Spirit s) return s.Faction;
            if (t is SpellThing st) return st.side ?? st.caster?.Faction;
            if (t is SpellZone z) return z.caster?.Faction;
            return t?.Faction;
        }

        /// <summary>Takes a magic thing out of the world, with the picture of it coming apart.</summary>
        public static void Unmake(Thing t)
        {
            if (t == null || t.Destroyed) return;
            Map map = t.MapHeld;
            Vector3 at = t.DrawPos;
            if (t is SpellZone z) z.End();
            else if (t is Spirit spirit && spirit.Spawned) spirit.Kill(null);
            else if (t is Pawn p && Summons.Of(p) is HediffComp_Summoned s) s.Leave();
            else t.Destroy(DestroyMode.Vanish);
            Show(map, at, 0.8f);
        }

        // ── What a spell laid on someone ─────────────────────────────────────

        /// <summary>One of the mod's hediffs that a spell lays and that magic holds up: a ward, a buff, a curse, a mark.
        /// Not what has a cure of its own (Amaterasu), not the risen's (they fall another way), not what Absorb ate.</summary>
        public static bool IsMagicHediff(Hediff h)
        {
            HediffDef d = h?.def;
            if (d == null || !d.defName.StartsWith("MO_")) return false;
            if (d == StoredDef || d.defName == "MO_CouncilSpared") return false;
            if (d.HasComp(typeof(HediffComp_EndlessBurn)) || d.HasComp(typeof(HediffComp_Risen))) return false;
            return true;
        }

        /// <summary>Takes the magic off someone: what helps them (<paramref name="good"/>) and what harms them (<paramref name="bad"/>).
        /// Returns how many went.</summary>
        public static int Strip(Pawn p, bool good, bool bad)
        {
            if (p?.health == null || p.Dead) return 0;
            int n = 0;
            List<Hediff> all = p.health.hediffSet.hediffs;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                if (i >= all.Count) continue;
                Hediff h = all[i];
                if (!IsMagicHediff(h) || (h.def.isBad ? !bad : !good)) continue;
                p.health.RemoveHediff(h);
                n++;
            }
            return n;
        }

        /// <summary>The spell they are casting or holding stops (as Counterspell does it). True if there was one.</summary>
        public static bool StopCasting(Pawn who)
        {
            SpellRun theirs = who?.TryGetComp<CompManaCast>()?.current;
            if (theirs == null) return false;
            if (theirs.holding) theirs.EndHold();
            else if (!theirs.released) theirs.Cancel();
            else return false;
            if (who.CurJobDef != null && who.CurJobDef.driverClass == typeof(JobDriver_ManaCast)) who.jobs.EndCurrentJob(JobCondition.InterruptForced);
            return true;
        }

        /// <summary>Silenced for that many ticks at least: their sensitivity is nothing, so they cast nothing, spells and
        /// psycasts alike (the game itself refuses a psycast at zero psychic sensitivity, which is mana sensitivity).</summary>
        public static void Silence(Pawn p, int ticks)
        {
            HediffDef d = SilencedDef;
            if (d == null || p?.health == null || p.Dead) return;
            Hediff h = p.health.hediffSet.GetFirstHediffOfDef(d);
            bool fresh = h == null;
            if (fresh) h = p.health.AddHediff(d);
            HediffComp_Disappears gone = h.TryGetComp<HediffComp_Disappears>();
            if (gone != null && gone.ticksToDisappear < ticks)
            {
                gone.ticksToDisappear = ticks;
                if (gone.disappearsAfterTicks < ticks) gone.disappearsAfterTicks = ticks;
            }
            if (fresh) StopCasting(p);
        }

        /// <summary>Is someone out of magic's sight (Unseen Step): enemy mages do not aim at them.</summary>
        public static bool Unseen(Pawn p) => UnseenDef != null && p?.health != null && p.health.hediffSet.HasHediff(UnseenDef);

        // ── Absorb's store ───────────────────────────────────────────────────

        /// <summary>What Absorb ate is kept on the mage, as damage, for Give Back to throw.</summary>
        public static void Store(Pawn p, float amount)
        {
            if (p?.health == null || p.Dead || amount <= 0f || StoredDef == null) return;
            Hediff h = p.health.hediffSet.GetFirstHediffOfDef(StoredDef) ?? p.health.AddHediff(StoredDef);
            h.Severity = Mathf.Min(h.Severity + amount, StoredDef.maxSeverity);
            h.TryGetComp<HediffComp_Disappears>()?.ResetElapsedTicks();
        }

        /// <summary>Everything stored, taken (and gone from them).</summary>
        public static float TakeStored(Pawn p)
        {
            Hediff h = StoredDef != null ? p?.health?.hediffSet.GetFirstHediffOfDef(StoredDef) : null;
            if (h == null) return 0f;
            float have = h.Severity;
            p.health.RemoveHediff(h);
            return have;
        }

        // ── An anti-magic skin ───────────────────────────────────────────────

        /// <summary>Their strongest anti-magic skin (the one that lets the least of a spell through), or null.</summary>
        public static HediffComp_NullSkin SkinOf(Pawn p)
        {
            List<Hediff> all = p?.health?.hediffSet?.hediffs;
            if (all == null) return null;
            HediffComp_NullSkin best = null;
            for (int i = 0; i < all.Count; i++)
            {
                if (!(all[i] is HediffWithComps h) || h.comps == null) continue;
                for (int k = 0; k < h.comps.Count; k++)
                    if (h.comps[k] is HediffComp_NullSkin s && (best == null || s.Props.taken < best.Props.taken)) best = s;
            }
            return best;
        }

        /// <summary>A spell's blow on someone whose skin is anti-magic: they take their share of it. True if none of it.</summary>
        internal static bool TakeSpellHarm(Pawn p, ref DamageInfo dinfo)
        {
            HediffComp_NullSkin skin = SkinOf(p);
            if (skin == null || skin.Props.taken >= 1f || !SpellHarm.Is(p, dinfo)) return false;
            skin.Unmade(p);
            if (skin.Props.taken <= 0f) return true;
            dinfo.SetAmount(dinfo.Amount * skin.Props.taken);
            return false;
        }

        /// <summary>A blow by an anti-magic hand (Null Arm, Hollow Form, Zero): it tears the magic off whoever it strikes,
        /// and the spell they were casting.</summary>
        internal static void Hands(Pawn victim, DamageInfo dinfo)
        {
            if (!(dinfo.Instigator is Pawn by) || by == victim || dinfo.Def == null || dinfo.Def.isRanged || dinfo.Def.isExplosive) return;
            HediffComp_NullSkin skin = SkinOf(by);
            if (skin == null || !skin.Props.hands || SpellHarm.Is(victim, dinfo)) return;
            if ((Strip(victim, good: true, bad: false) > 0) | StopCasting(victim)) Show(victim.Map, victim.DrawPos, 0.6f);
        }

        /// <summary>Is a curse kept off them: their skin is anti-magic and refuses curses, and it is an enemy's.</summary>
        public static bool Refuses(Pawn target, HediffDef def, Thing by)
        {
            if (target == null || def == null || !def.isBad || !def.defName.StartsWith("MO_")) return false;
            HediffComp_NullSkin skin = SkinOf(target);
            if (skin == null || !skin.Props.refuseCurses) return false;
            if (by == null || by.HostileTo(target))
            {
                skin.Unmade(target);
                return true;
            }
            return false;
        }

        // ── Spells in the air ────────────────────────────────────────────────

        /// <summary>A spell broken in the air is sent back at whoever threw it, as anti-magic damage as large as its own.</summary>
        public static void SendBack(Map map, Vector3 from, Thing to, float power, Pawn by)
        {
            if (map == null || to == null || to.Destroyed || !to.Spawned || to.Map != map || power <= 0f) return;
            from.y = 0f;
            Vector3 end = to.DrawPos;
            end.y = 0f;
            float seconds = Mathf.Clamp((end - from).MagnitudeHorizontal() / 30f, 0.12f, 1.2f);
            if (ReturnFx != null) VfxPlayer.PlayTravel(ReturnFx, map, from, end, seconds).ReleaseAt(seconds);   // it loops: let go as it lands
            map.GetComponent<MapComponent_ManaCast>()?.After(Mathf.RoundToInt(seconds * 60f), () =>
            {
                if (to.Destroyed || !to.Spawned || to.Map != map) return;
                Show(map, to.DrawPos, 0.8f);
                using (SpellHarm.Begin()) to.TakeDamage(new DamageInfo(Damage, power, 0f, -1f, by));
            });
        }

        /// <summary>A spell in the air pulled to the mage who guards (Bulwark of Nothing), where it comes apart.</summary>
        public static void DrawTo(Map map, Vector3 from, Pawn to)
        {
            if (map == null || to == null || !to.Spawned) return;
            from.y = 0f;
            Vector3 end = to.DrawPos;
            end.y = 0f;
            if (DrawnFx != null) VfxPlayer.PlayTravel(DrawnFx, map, from, end, 0.22f);
            map.GetComponent<MapComponent_ManaCast>()?.After(13, () => { if (to.Spawned) Show(map, to.DrawPos, 0.7f); });
        }

        internal static float Dist2(Vector3 a, Vector3 b) => (a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z);

        /// <summary>The square of the distance from a point to a segment, on the ground.</summary>
        internal static float SegDist2(Vector3 p, Vector3 a, Vector3 b)
        {
            float vx = b.x - a.x, vz = b.z - a.z, len2 = vx * vx + vz * vz;
            float k = len2 > 1e-6f ? Mathf.Clamp01(((p.x - a.x) * vx + (p.z - a.z) * vz) / len2) : 0f;
            float dx = p.x - a.x - vx * k, dz = p.z - a.z - vz * k;
            return dx * dx + dz * dz;
        }

        /// <summary>Breaks every spell in the air that the test picks, with the picture where each was. How many.</summary>
        public static int BreakFlights(Map map, Func<SpellProjectile, bool> which)
        {
            List<SpellProjectile> flying = map?.GetComponent<MapComponent_ManaCast>()?.Flying;
            if (flying == null) return 0;
            int n = 0;
            for (int i = 0; i < flying.Count; i++)
            {
                SpellProjectile f = flying[i];
                if (f.broken || !which(f)) continue;
                Vector3 at = f.PosNow;
                f.Break();
                Show(map, at, 0.6f);
                n++;
            }
            return n;
        }
    }

    /// <summary>
    /// Is a blow a SPELL's: every place spells harm through opens a scope around the blow (<see cref="Begin"/>), and a
    /// spell's explosion (the game's, which lands over the next ticks, outside any scope) is noted by who set it off and
    /// where (<see cref="Blasting"/>). Asked by an anti-magic skin (<see cref="AntiMagic.TakeSpellHarm"/>).
    /// </summary>
    public static class SpellHarm
    {
        private static int depth;
        private struct Blast
        {
            public Thing by;
            public Map map;
            public Vector3 at;
            public float r2;
            public int until;
        }
        private static readonly List<Blast> blasts = new List<Blast>();

        public readonly struct Scope : IDisposable
        {
            public void Dispose()
            {
                if (depth > 0) depth--;
            }
        }

        /// <summary>Everything harmed until the scope is disposed is harmed by a spell.</summary>
        public static Scope Begin()
        {
            depth++;
            return new Scope();
        }

        /// <summary>A spell's explosion, by <paramref name="by"/>, that many cells round <paramref name="at"/>, landing over the next second and a half.</summary>
        public static void Blasting(Thing by, Map map, Vector3 at, float radius)
        {
            if (map == null) return;
            float r = radius + 1.5f;
            blasts.Add(new Blast { by = by, map = map, at = at, r2 = r * r, until = Find.TickManager.TicksGame + 90 });
        }

        public static bool Is(Thing victim, DamageInfo dinfo)
        {
            if (depth > 0) return true;
            if (blasts.Count == 0 || victim == null) return false;
            int now = Find.TickManager.TicksGame;
            Vector3 p = victim.DrawPos;
            for (int i = blasts.Count - 1; i >= 0; i--)
            {
                Blast b = blasts[i];
                if (now > b.until) { blasts.RemoveAt(i); continue; }
                if (b.map != victim.MapHeld || dinfo.Instigator != b.by) continue;
                if (AntiMagic.Dist2(p, b.at) <= b.r2) return true;
            }
            return false;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Null fields: where spells in the air break
    // ═════════════════════════════════════════════════════════════════════════

    public enum NullKind
    {
        /// <summary>Spells flown into it break.</summary>
        Break,
        /// <summary>Spells flown into it are sent back at whoever threw them (Return).</summary>
        Return,
        /// <summary>Spells flown into it are eaten: their damage is stored on the mage (Absorb, for Give Back).</summary>
        Absorb,
        /// <summary>Spells flown into it are pulled to the mage, who unmakes them (Bulwark of Nothing).</summary>
        Draw,
    }

    public enum NullSilence { None, Enemies, Everyone }

    /// <summary>
    /// A place where magic does not hold, for a time: hostile spells in the air that come into it break (or are sent
    /// back, eaten, drawn to the mage), hostile beams that cross it are cut, magic things left in it come apart, and with
    /// <see cref="silence"/> whoever stands in it cannot cast (but anti-magic mages). On a spot, or on the mage (it moves
    /// with them). Not saved: like a cast, it is gone with a load.
    /// </summary>
    public sealed class NullField
    {
        public Pawn owner;
        public Faction side;
        public Thing follow;
        public Vector3 at;
        public float radius;
        public int until;
        public NullKind kind;
        public NullSilence silence;
        public bool things, beams = true;
        /// <summary>A field held by a cast (Absorb): it ends when the hold does.</summary>
        public SpellRun run;
        public VfxHandle picture;

        public Vector3 Center
        {
            get
            {
                if (follow != null && follow.Spawned) { Vector3 p = follow.DrawPos; p.y = 0f; return p; }
                return at;
            }
        }

        /// <summary>Is a side's magic hostile to this field's.</summary>
        public bool Hostile(Faction f)
        {
            if (f == null) return false;
            if (side == null) return owner == null || f != owner.Faction;
            return f != side && f.HostileTo(side);
        }
    }

    /// <summary>The null fields of a map, checked every tick before the spells in the air move (MapComponent_ManaCast).</summary>
    public class MapComponent_AntiMagic : MapComponent
    {
        public readonly List<NullField> fields = new List<NullField>();
        private static readonly List<HeldBeam> cut = new List<HeldBeam>();
        private static readonly List<Thing> near = new List<Thing>();

        public MapComponent_AntiMagic(Map map) : base(map) { }

        public static MapComponent_AntiMagic Of(Map map) => map?.GetComponent<MapComponent_AntiMagic>();

        public NullField Add(NullField f)
        {
            fields.Add(f);
            if (f.things) UnmakeThings(f, f.Center);
            return f;
        }

        public void End(NullField f)
        {
            if (f == null) return;
            if (f.picture.Alive) f.picture.Release();
            fields.Remove(f);
        }

        /// <summary>Before the flights move: a flight in a field (or about to fly into it this tick) breaks before it can land.
        /// True if any broke (the caller takes them off its list).</summary>
        internal bool BeforeFlights(List<SpellProjectile> flying, List<HeldBeam> beams)
        {
            if (fields.Count == 0) return false;
            int now = Find.TickManager.TicksGame;
            bool any = false;
            for (int i = fields.Count - 1; i >= 0; i--)
            {
                NullField f = fields[i];
                bool gone = now >= f.until || (f.follow != null && (f.follow.Destroyed || !f.follow.Spawned || f.follow.Map != map))
                    || (f.run != null && !f.run.holding);
                if (gone)
                {
                    if (f.picture.Alive) f.picture.Release();
                    fields.RemoveAt(i);
                    continue;
                }
                Vector3 c = f.Center;
                float r2 = f.radius * f.radius;
                for (int k = 0; k < flying.Count; k++)
                {
                    SpellProjectile p = flying[k];
                    if (p.broken || !f.Hostile(p.side)) continue;
                    if (AntiMagic.SegDist2(c, p.PosNow, p.PosNext) > r2) continue;
                    Catch(f, p);
                    any = true;
                }
                if (f.beams)
                    for (int k = 0; k < beams.Count; k++)
                    {
                        HeldBeam b = beams[k];
                        if (b.broken || b.run == null || !f.Hostile(b.side) || cut.Contains(b)) continue;
                        if (AntiMagic.SegDist2(c, b.From, b.Tip) > r2) continue;
                        cut.Add(b);
                        if (f.kind == NullKind.Absorb) AntiMagic.Store(f.owner, b.Power);
                    }
                if ((now + i) % 20 == 0)
                {
                    if (f.silence != NullSilence.None) Silence(f, c);
                    if (f.things) UnmakeThings(f, c);
                }
            }
            for (int k = 0; k < cut.Count; k++)
            {
                HeldBeam b = cut[k];
                Vector3 tip = b.Tip;
                b.run?.EndHold();
                AntiMagic.Show(map, tip, 0.8f);
            }
            cut.Clear();
            return any;
        }

        private void Catch(NullField f, SpellProjectile p)
        {
            Vector3 at = p.PosNow;
            float power = p.Power;
            p.Break();
            switch (f.kind)
            {
                case NullKind.Return:
                    AntiMagic.Show(map, at, 0.6f);
                    AntiMagic.SendBack(map, at, p.run?.Body, power, f.owner);
                    break;
                case NullKind.Absorb:
                    AntiMagic.Show(map, at, 0.6f);
                    AntiMagic.Store(f.owner, power);
                    break;
                case NullKind.Draw:
                    AntiMagic.DrawTo(map, at, f.owner);
                    break;
                default:
                    AntiMagic.Show(map, at, 0.6f);
                    break;
            }
        }

        private void Silence(NullField f, Vector3 c)
        {
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            float r2 = f.radius * f.radius;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p.Dead || p == f.owner || !p.RaceProps.Humanlike || AntiMagic.Dist2(p.DrawPos, c) > r2) continue;
                if (f.silence == NullSilence.Enemies && !f.Hostile(p.Faction)) continue;
                if (AntiMagic.IsAntiMagicMage(p)) continue;
                AntiMagic.Silence(p, 75);
            }
        }

        private void UnmakeThings(NullField f, Vector3 c)
        {
            near.Clear();
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(c.ToIntVec3(), map, f.radius, true))
                if (AntiMagic.IsMagic(t) && (f.silence == NullSilence.Everyone || f.Hostile(AntiMagic.SideOf(t)))) near.Add(t);
            for (int i = 0; i < near.Count; i++) AntiMagic.Unmake(near[i]);
            near.Clear();
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Effects
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// UNMAKES magic, once: on the one struck or aimed at, everyone and everything within a radius, a lane from the caster
    /// (a run), or the whole map. Whose magic: the caster's enemies' (the default), or anyone's. It can take off their buffs
    /// and wards (<see cref="buffs"/>) and their curses (<see cref="curses"/>), stop what they are casting, make the risen
    /// fall, break spells in the air, take magic things apart, undo what spells changed in the world (walls raised, ground
    /// turned, roofs laid), and lay a hediff on everyone it reaches (a silence). With <see cref="touch"/>, one person: an
    /// ally is cleansed of curses, an enemy stripped of what helps them.
    /// </summary>
    public class SpellEffect_Nullify : SpellEffect
    {
        public float radius;
        /// <summary>Above 0: a lane this many cells wide from where the caster stood to where it happened.</summary>
        public float width;
        /// <summary>The whole map (World Without Magic).</summary>
        public bool map;
        public SpellWho who = SpellWho.Enemies;
        public bool touch;
        public bool buffs = true;
        public bool curses;
        public bool holds = true;
        public bool risen = true;
        public bool things = true;
        public bool flights = true;
        /// <summary>What spells changed in the world comes undone (walls raised, ground turned, roofs, wards on buildings).</summary>
        public bool world;
        public HediffDef hediff;
        public float duration = 10f;
        public bool byLevel;
        /// <summary>The caster gets the hediff too (World Without Magic: nobody casts).</summary>
        public bool self;
        /// <summary>The size of the picture shown on everyone it took something from. 0: none.</summary>
        public float picture = 0.7f;

        private static readonly List<Pawn> reached = new List<Pawn>();
        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map m = run.map;
            if (m == null) return;
            Vector3 center = PosOf(run, moment);
            Vector3 from = run.caster != null && run.caster.Spawned ? run.CasterPos : center;
            float r = radius > 0f ? run.Size(radius) : 0f, half = width > 0f ? run.Size(width) * 0.5f : 0f;
            bool area = map || r > 0f || half > 0f;
            bool Inside(Vector3 p) => map || (half > 0f ? AntiMagic.SegDist2(p, from, center) <= half * half : AntiMagic.Dist2(p, center) <= r * r);
            bool Theirs(Faction f) => who == SpellWho.Anyone || (who == SpellWho.Enemies ? f != null && run.caster != null && f.HostileTo(run.caster.Faction) : f == run.caster?.Faction);

            reached.Clear();
            if (area)
            {
                IReadOnlyList<Pawn> pawns = m.mapPawns.AllPawnsSpawned;
                for (int i = 0; i < pawns.Count; i++)
                    if (!pawns[i].Dead && Inside(pawns[i].DrawPos)) reached.Add(pawns[i]);
            }
            else if (Struck(run, moment) is Pawn one && !one.Dead) reached.Add(one);

            int ticks = Mathf.Max(60, Mathf.RoundToInt(run.Time(duration) * (byLevel ? run.LevelScale : 1f) * 60f));
            for (int i = 0; i < reached.Count; i++)
            {
                Pawn p = reached[i];
                bool mine = p == run.caster;
                bool enemy = !mine && run.IsEnemy(p);
                bool took = false;
                if (touch && !area)
                {
                    if (enemy) { took |= AntiMagic.Strip(p, good: true, bad: false) > 0; took |= AntiMagic.StopCasting(p); }
                    else took |= AntiMagic.Strip(p, good: false, bad: true) > 0;
                }
                else if (!mine && (who == SpellWho.Anyone || (who == SpellWho.Enemies) == enemy))
                {
                    took |= AntiMagic.Strip(p, buffs, curses) > 0;
                    if (holds) took |= AntiMagic.StopCasting(p);
                    if (risen && DeathMagic.RisenOf(p) is HediffComp_Risen dead) { dead.FallNow(); took = true; }
                }
                else if (mine && who == SpellWho.Anyone)
                    took |= AntiMagic.Strip(p, buffs, curses) > 0;
                if (hediff != null && (!mine || self) && (who == SpellWho.Anyone || mine || (who == SpellWho.Enemies) == enemy) && p.RaceProps.Humanlike)
                {
                    if (hediff == AntiMagic.SilencedDef) AntiMagic.Silence(p, ticks);
                    else Lay(p, ticks);
                }
                if (took && picture > 0f) AntiMagic.Show(m, p.DrawPos, picture);
            }
            reached.Clear();

            if (things && area)
            {
                found.Clear();
                if (map) found.AddRange(m.listerThings.AllThings);
                else
                    foreach (Thing t in GenRadial.RadialDistinctThingsAround(center.ToIntVec3(), m, Mathf.Max(r, half + (center - from).MagnitudeHorizontal()), true)) found.Add(t);
                for (int i = 0; i < found.Count; i++)
                {
                    Thing t = found[i];
                    if (AntiMagic.IsMagic(t) && !t.Destroyed && Inside(t.DrawPos) && Theirs(AntiMagic.SideOf(t))) AntiMagic.Unmake(t);
                }
                found.Clear();
            }
            if (flights && area)
                AntiMagic.BreakFlights(m, f => Theirs(f.side) && f.side != run.caster?.Faction && Inside(f.PosNow));
            if (world && area) MapComponent_SpellWorld.Of(m)?.Undo(map ? (IntVec3?)null : center.ToIntVec3(), Mathf.Max(r, half));
        }

        private void Lay(Pawn p, int ticks)
        {
            Hediff h = p.health.hediffSet.GetFirstHediffOfDef(hediff) ?? p.health.AddHediff(hediff);
            HediffComp_Disappears gone = h.TryGetComp<HediffComp_Disappears>();
            if (gone != null) { gone.disappearsAfterTicks = ticks; gone.ticksToDisappear = ticks; }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (map) return;
            if (width > 0f)
            {
                cells.Clear();
                ManaCastUtility.LaneCells(ctx.map, aim.from, CellOf(aim), (CellOf(aim) - aim.from).LengthHorizontal, ctx.Size(width), cells);
                ManaCastUtility.DrawCells(ctx, cells);
            }
            else if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>
    /// A NULL FIELD for a time (<see cref="NullField"/>): on the spot aimed at, a little ahead of the caster toward the aim
    /// (<see cref="ahead"/>, a hand's sweep), or on the caster (<see cref="follow"/>). It lasts <see cref="duration"/>
    /// seconds, or, <see cref="whileHeld"/>, for as long as the spell is held. Its <see cref="step"/> is the picture it
    /// plays for as long as it lasts.
    /// </summary>
    public class SpellEffect_NullField : SpellEffect
    {
        public float radius = 1.5f;
        public float duration = 2f;
        public bool byLevel;
        public NullKind kind = NullKind.Break;
        public NullSilence silence = NullSilence.None;
        public bool things;
        public bool beams = true;
        public bool follow;
        public float ahead;
        public bool whileHeld;
        public string step;

        public override bool Held => whileHeld;
        public override string OwnsStep => step;

        private class Bound { public NullField field; }

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (whileHeld) return;
            int ticks = Mathf.Max(30, Mathf.RoundToInt(run.Time(duration) * (byLevel ? run.LevelScale : 1f) * 60f));
            Make(run, moment, Find.TickManager.TicksGame + ticks);
        }

        public override void HoldStart(SpellRun run)
        {
            if (!whileHeld) return;
            NullField f = Make(run, run.AtTarget(), int.MaxValue);
            if (f != null) { f.run = run; run.State<Bound>(this).field = f; }
        }

        public override void HoldEnd(SpellRun run)
        {
            if (!whileHeld) return;
            NullField f = run.State<Bound>(this).field;
            if (f != null && run.map != null) MapComponent_AntiMagic.Of(run.map)?.End(f);
        }

        private NullField Make(SpellRun run, SpellMoment moment, int until)
        {
            MapComponent_AntiMagic fields = MapComponent_AntiMagic.Of(run.map);
            if (fields == null) return null;
            Vector3 at = follow ? run.CasterPos : PosOf(run, moment) + run.AimDir * (ahead > 0f ? run.Size(ahead) : 0f);
            at.y = 0f;
            var f = new NullField
            {
                owner = run.caster,
                side = run.caster?.Faction,
                follow = follow ? run.caster : null,
                at = at,
                radius = run.Size(radius),
                until = until,
                kind = kind,
                silence = silence,
                things = things,
                beams = beams,
            };
            VfxDef fx = step != null ? run.spell.StepFx(step) : null;
            if (fx != null)
            {
                float rot = SpellFigure.Step(run, step) is SpellStep st && (st.aim || st.stand) ? run.aimAngle : 0f;
                f.picture = follow && run.caster != null && run.caster.Spawned
                    ? VfxPlayer.PlayAttached(fx, run.caster, rot, run.VisualScale, run.level)
                    : VfxPlayer.Play(fx, run.map, at, rot, run.VisualScale, run.level);
            }
            return fields.Add(f);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (follow || ahead > 0f) return;
            ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>
    /// UNMAKE: the one struck by hand has the magic torn out of them. It harms them more the more mana they hold and the
    /// greater their core (<see cref="perMana"/>, <see cref="perStage"/>), their mana goes to nothing (<see cref="drain"/>),
    /// what helps them comes off (<see cref="strip"/>) and the spell they were casting stops. With no damage it only drains
    /// (Core Seal).
    /// </summary>
    public class SpellEffect_TearOut : SpellEffect
    {
        public float damage = 14f;
        public DamageDef damageDef;
        public float perMana = 0.25f;
        public float perStage = 2f;
        public bool drain = true;
        public bool strip = true;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!(Struck(run, moment) is Pawn p) || p.Dead || p == run.caster) return;
            if (run.Cast.melee && run.caster != null && !p.Position.InHorDistOf(run.caster.Position, SpellEffect_Strike.MeleeReach + 0.5f)) return;
            CompManaCast pool = p.TryGetComp<CompManaCast>();
            CompManaCore core = p.TryGetComp<CompManaCore>();
            float mana = pool?.Mana ?? 0f;
            int stage = core != null && core.IsMage ? core.Stage : 0;
            float amount = damage > 0f ? run.Damage(damage + perMana * mana + perStage * stage) : 0f;
            if (drain && pool != null && mana > 0f) pool.SetMana(0f);
            if (strip) AntiMagic.Strip(p, good: true, bad: false);
            AntiMagic.StopCasting(p);
            if (amount <= 0f) return;
            float angle = run.caster != null ? (p.Position - run.caster.Position).AngleFlat : -1f;
            using (SpellHarm.Begin()) p.TakeDamage(new DamageInfo(damageDef ?? AntiMagic.Damage, amount, 0f, angle, run.caster));
        }
    }

    /// <summary>
    /// GIVE BACK: what Absorb ate is thrown back. The one it lands on takes the spell's own damage and everything stored
    /// (and the store is spent); everyone else within <see cref="radius"/> half of it.
    /// </summary>
    public class SpellEffect_GiveBack : SpellEffect
    {
        public float damage = 20f;
        public float radius = 2f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map m = run.map;
            if (m == null) return;
            float amount = run.Damage(damage) + AntiMagic.TakeStored(run.caster);
            Pawn hit = Struck(run, moment) as Pawn;
            Vector3 c = moment.pos;
            float r = run.Size(radius);
            using (SpellHarm.Begin())
            {
                if (hit != null && !hit.Dead) hit.TakeDamage(new DamageInfo(AntiMagic.Damage, amount, 0f, -1f, run.caster));
                if (r <= 0f) return;
                IReadOnlyList<Pawn> pawns = m.mapPawns.AllPawnsSpawned;
                var around = new List<Pawn>();
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn p = pawns[i];
                    if (p != hit && !p.Dead && run.IsEnemy(p) && AntiMagic.Dist2(p.DrawPos, c) <= r * r) around.Add(p);
                }
                for (int i = 0; i < around.Count; i++) around[i].TakeDamage(new DamageInfo(AntiMagic.Damage, amount * 0.5f, 0f, -1f, run.caster));
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    /// <summary>
    /// BEAM BREAKER: a tear thrown along the aim, the spell's &lt;length&gt; long and <see cref="width"/> wide. Every hostile
    /// beam that crosses it is cut (its caster lets go) and its caster stunned by the backlash; hostile mages standing in it
    /// stop what they cast and are stunned too; spells in the air crossing it break.
    /// </summary>
    public class SpellEffect_BreakBeams : SpellEffect
    {
        public float width = 1.5f;
        public float stun = 2.5f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map m = run.map;
            MapComponent_ManaCast clock = m?.GetComponent<MapComponent_ManaCast>();
            if (clock == null) return;
            Vector3 a = run.CasterPos;
            float len = run.Size(run.Cast.length > 0f ? run.Cast.length : 12f);
            Vector3 b = a + run.AimDir * len;
            float half = run.Size(width) * 0.5f + 0.5f;
            int stunTicks = Mathf.RoundToInt(run.Time(stun) * 60f);
            var hit = new List<HeldBeam>();
            foreach (HeldBeam beam in clock.Beams)
            {
                if (beam.broken || beam.run == null || beam.run.caster == run.caster) continue;
                if (beam.side != null && run.caster != null && !beam.side.HostileTo(run.caster.Faction)) continue;
                if (Crosses(a, b, beam.From, beam.Tip, half)) hit.Add(beam);
            }
            for (int i = 0; i < hit.Count; i++)
            {
                Pawn who = hit[i].run.caster;
                Vector3 tip = hit[i].Tip;
                hit[i].run.EndHold();
                AntiMagic.Show(m, tip, 1f);
                Stun(who, stunTicks, run.caster);
            }
            IReadOnlyList<Pawn> pawns = m.mapPawns.AllPawnsSpawned;
            var stopped = new List<Pawn>();
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p.Dead || !run.IsEnemy(p) || AntiMagic.SegDist2(p.DrawPos, a, b) > half * half) continue;
                stopped.Add(p);
            }
            for (int i = 0; i < stopped.Count; i++)
                if (AntiMagic.StopCasting(stopped[i])) { Stun(stopped[i], stunTicks, run.caster); AntiMagic.Show(m, stopped[i].DrawPos, 0.8f); }
            AntiMagic.BreakFlights(m, f => f.side != null && run.caster != null && f.side.HostileTo(run.caster.Faction)
                && AntiMagic.SegDist2(f.PosNow, a, b) <= half * half);
        }

        private static void Stun(Pawn p, int ticks, Pawn by)
        {
            if (p != null && !p.Dead && p.Spawned && ticks > 0) p.stances?.stunner?.StunFor(ticks, by, addBattleLog: false, showMote: true);
        }

        // Do two segments on the ground pass within `near` of each other.
        private static bool Crosses(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float near)
        {
            float n2 = near * near;
            if (AntiMagic.SegDist2(c, a, b) <= n2 || AntiMagic.SegDist2(d, a, b) <= n2 || AntiMagic.SegDist2(a, c, d) <= n2 || AntiMagic.SegDist2(b, c, d) <= n2) return true;
            float d1 = Side(c, d, a), d2 = Side(c, d, b), d3 = Side(a, b, c), d4 = Side(a, b, d);
            return d1 * d2 < 0f && d3 * d4 < 0f;
        }

        private static float Side(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            cells.Clear();
            ManaCastUtility.LaneCells(ctx.map, aim.from, aim.cell, ctx.Size(ctx.Cast.length > 0f ? ctx.Cast.length : 12f), ctx.Size(width), cells);
            ManaCastUtility.DrawCells(ctx, cells);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // The skin
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// An ANTI-MAGIC SKIN (Null Arm, Null Skin, Hollow Form, Zero): of a spell's harm only <see cref="taken"/> reaches them
    /// (0: none of it); with <see cref="refuseCurses"/> no enemy's curse takes; with <see cref="hands"/> their blows by hand
    /// tear the magic off whoever they strike. Read in CompManaWarded and where spells lay their hediffs.
    /// </summary>
    public class HediffCompProperties_NullSkin : HediffCompProperties
    {
        public float taken = 1f;
        public bool refuseCurses;
        public bool hands;

        public HediffCompProperties_NullSkin() { compClass = typeof(HediffComp_NullSkin); }
    }

    public class HediffComp_NullSkin : HediffComp
    {
        private int nextShown;

        public HediffCompProperties_NullSkin Props => (HediffCompProperties_NullSkin)props;

        /// <summary>The picture of a spell coming apart on them, no more than three times a second.</summary>
        internal void Unmade(Pawn p)
        {
            int now = Find.TickManager.TicksGame;
            if (now < nextShown || p == null || !p.Spawned) return;
            nextShown = now + 20;
            AntiMagic.Show(p.Map, p.DrawPos, 0.6f);
        }
    }
}
