using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ManaOdyssey
{
    /// <summary>What a spell is for, to a mage who fights (worked out from its effects, once a spell).</summary>
    [Flags]
    public enum SpellRole
    {
        None = 0,
        Attack = 1,
        Heal = 2,
        Buff = 4,
        Defense = 8,
        Counter = 16,
        Escape = 32,
        Summon = 64,
        /// <summary>Cover for themselves and their side: a dome, a sanctuary, a wall raised across the line of fire.</summary>
        Shelter = 128,
        /// <summary>A surge with a price after it (Mana Unbound): cast in a fight only, just before the great spells.</summary>
        Surge = 256,
        /// <summary>A Mana Domain: opened in a fight, only with a foe already inside its radius.</summary>
        Domain = 512,
    }

    /// <summary>
    /// The mages the player does not command fight with their spells (2026-10-25, the user: a mage "will protect himself
    /// when something is being casted on him, he will buff himself when preparing to battle and far away enough, he will
    /// privilege powerful spells at the start, he will buff his allies when possible, we need to make them challenging
    /// and worth their value"). What they know: what their core has let them learn in their trees
    /// (<see cref="Core.CompManaCore.TrainAsNpc"/>). Each mage thinks every 1.5 s (spread over the ticks, from
    /// <see cref="MapComponent_ManaCast"/>), and at once when a hostile spell begins on them (<see cref="Notify_CastBegun"/>).
    /// What they do, in this order:
    ///   1. a friend (or they) badly hurt within reach: heal;
    ///   2. in a fight (an enemy within 30 cells in sight): the strongest attack first (the opener), then attacks
    ///      weighed by tier, with a share of buffs on friends who lack one; mana is kept for a defence;
    ///   3. enemies about but none in sight (far, or behind walls): buffs on themselves, then on friends, and summons;
    ///   4. a fight just over: mend the lightly hurt.
    /// Enemies are ACTIVE threats only (vanilla's own test: awake, unfogged, a danger), so a mage at peace (a merchant, a
    /// visitor) neither buffs nor mends (2026-11-16, the user: they cast buffs "even when not fighting like as merchants").
    /// The player's mages think the same way, with only the spells set to auto-cast and only while drafted
    /// (<see cref="AutoSpells"/>).
    /// A place spell that would catch a friend is not cast there. Same cast job, aiming rules, mana and cooldowns as a
    /// player's click. Every number here is MINE, a placeholder.
    /// </summary>
    public static class ManaCastAI
    {
        public const float FightRange = 30f, AwareRange = 60f;
        public const int Every = 90;
        private const int FightForgets = 3600;      // a minute without a foe in sight: the next one is a new fight (a new opener)
        private const int HoldsAtMost = 600;        // ticks a held spell that does not strike is kept up, from the moment it was chosen

        /// <summary>No AI casting at all (the bench's scenarios set it so their dummies hold still).</summary>
        public static bool Off;

        /// <summary>What the mages decided, one line a cast (the bench's battle scenario reads it); null when not kept.</summary>
        public static List<string> Trace;

        private class Mind
        {
            public int lastFight = -99999;
            public bool opened;
            public int lastShelter = -99999;
            /// <summary>When each spell was last cast: a buff lands at its spell's mark, after the cast job has ended.</summary>
            public readonly Dictionary<SpellDef, int> cast = new Dictionary<SpellDef, int>();

            public bool Recent(SpellDef s, int ticks = 600) => cast.TryGetValue(s, out int t) && Find.TickManager.TicksGame - t < ticks;
        }

        private static readonly Dictionary<int, Mind> minds = new Dictionary<int, Mind>();
        private static readonly Dictionary<SpellDef, SpellRole> roles = new Dictionary<SpellDef, SpellRole>();
        private static readonly Dictionary<SpellDef, float> areas = new Dictionary<SpellDef, float>();
        private static readonly Dictionary<SpellDef, HediffDef> buffs = new Dictionary<SpellDef, HediffDef>();
        private static readonly List<Pawn> foes = new List<Pawn>(), friends = new List<Pawn>(), spared = new List<Pawn>();

        /// <summary>A game left behind: its mages' memories are not this game's.</summary>
        internal static void Forget() => minds.Clear();

        private static Mind MindOf(Pawn p)
        {
            if (!minds.TryGetValue(p.thingIDNumber, out Mind m))
            {
                if (minds.Count > 2000) minds.Clear();
                minds[p.thingIDNumber] = m = new Mind();
            }
            return m;
        }

        // ── What a spell is for ──────────────────────────────────────────────────────────────────

        public static bool IsAttack(SpellDef s) => (RoleOf(s) & SpellRole.Attack) != 0;

        public static SpellRole RoleOf(SpellDef s)
        {
            if (s?.cast == null) return SpellRole.None;
            if (roles.TryGetValue(s, out SpellRole r)) return r;
            SpellCast c = s.cast;
            r = SpellRole.None;
            if (c.effects != null)
            {
                foreach (SpellEffect e in c.effects)
                {
                    if (e is SpellEffect_Strike || e is SpellEffect_Burst || e is SpellEffect_Sweep || e is SpellEffect_Beam || e is SpellEffect_Cone
                        || e is SpellEffect_Lance || e is SpellEffect_Barrage || e is SpellEffect_Chain || e is SpellEffect_Pattern || e is SpellEffect_Flurry
                        || e is SpellEffect_TearOut || e is SpellEffect_GiveBack || e is SpellEffect_MechPulse || e is SpellEffect_TakeMech
                        || (e is SpellEffect_Zone z && z.damage > 0f))
                    {
                        if (c.aim != SpellAim.Self && c.aim != SpellAim.Line && c.who != SpellWho.Allies) r |= SpellRole.Attack;
                    }
                    else if (e is SpellEffect_ManaDomain) r |= SpellRole.Domain;
                    else if (e is SpellEffect_Dome) r |= SpellRole.Shelter;
                    else if (e is SpellEffect_Wall w && (w.shape == WallShape.Line || w.shape == WallShape.Across)) r |= SpellRole.Shelter;
                    else if (e is SpellEffect_Zone zs && zs.damage <= 0f && zs.hediff != null && !zs.hediff.isBad && (zs.alliesOnly || zs.includeCaster)) r |= SpellRole.Shelter;
                    else if (e is SpellEffect_Heal h && !h.enemies) r |= SpellRole.Heal;
                    else if (e is SpellEffect_Counterspell || e is SpellEffect_BreakBeams) r |= SpellRole.Counter;
                    else if (e is SpellEffect_Nullify nu && c.aim != SpellAim.Self && nu.who != SpellWho.Allies && !nu.map) r |= SpellRole.Counter;
                    else if (e is SpellEffect_NullField nf && (nf.follow || c.aim == SpellAim.Self)) r |= SpellRole.Defense;
                    else if (e is SpellEffect_Teleport t && !t.swap && !t.toMark && c.aim == SpellAim.Point) r |= SpellRole.Escape;
                    else if ((e is SpellEffect_Spirit sp && !sp.allies) || e is SpellEffect_Summon || e is SpellEffect_Scrapborn
                        || e is SpellEffect_Reforge || e is SpellEffect_MachineGod) r |= SpellRole.Summon;
                    else if (e is SpellEffect_Hediff hd && hd.hediff != null && !hd.hediff.isBad
                        && (hd.at == SpellAnchor.Caster || c.aim == SpellAim.Self || c.who == SpellWho.Allies || hd.radius > 0f))
                    {
                        r |= hd.hediff.comps != null && hd.hediff.comps.Any(x => x is HediffCompProperties_ManaUnbound) ? SpellRole.Surge
                            : Protects(hd.hediff) ? SpellRole.Defense : SpellRole.Buff;
                        if (!buffs.ContainsKey(s)) buffs[s] = hd.hediff;
                    }
                }
            }
            roles[s] = r;
            return r;
        }

        // A hediff that turns blows aside: a ward, Mana Shield, or less harm taken, or armour.
        private static bool Protects(HediffDef h)
        {
            if (h.defName == "MO_Mana_Shielded" || h.comps != null && h.comps.Any(c => c is HediffCompProperties_Ward)) return true;
            if (h.comps != null && h.comps.Any(c => c is HediffCompProperties_NullSkin skin && skin.taken < 1f)) return true;
            if (h.stages == null) return false;
            foreach (HediffStage st in h.stages)
            {
                if (st.statFactors != null && st.statFactors.Any(m => m.stat == StatDefOf.IncomingDamageFactor && m.value < 1f)) return true;
                if (st.statOffsets != null && st.statOffsets.Any(m => (m.stat == StatDefOf.ArmorRating_Sharp || m.stat == StatDefOf.ArmorRating_Blunt) && m.value > 0f)) return true;
            }
            return false;
        }

        /// <summary>The good hediff a buff or defence spell lays, to see whether someone has it already.</summary>
        public static HediffDef BuffOf(SpellDef s)
        {
            RoleOf(s);
            return buffs.TryGetValue(s, out HediffDef h) ? h : null;
        }

        /// <summary>How far round its spot a spell reaches (its largest radius), before it grows with the caster.</summary>
        public static float AreaOf(SpellDef s)
        {
            if (s?.cast == null) return 0f;
            if (areas.TryGetValue(s, out float a)) return a;
            a = 0f;
            void Read(IEnumerable<SpellEffect> list)
            {
                if (list == null) return;
                foreach (SpellEffect e in list)
                {
                    if (e == null) continue;
                    FieldInfo f = e.GetType().GetField("radius");
                    if (f != null && f.FieldType == typeof(float)) a = Mathf.Max(a, (float)f.GetValue(e));
                    if (e is SpellEffect_Barrage b) Read(b.effects);
                }
            }
            Read(s.cast.effects);
            if (s.cast.aim == SpellAim.Direction) a = Mathf.Max(a, 1.5f);
            areas[s] = a;
            return a;
        }

        // ── The clock ─────────────────────────────────────────────────────────────────────────

        /// <summary>Once a tick from the map's clock: the mages whose turn it is.</summary>
        public static void Tick(Map map)
        {
            if (Off) return;
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = pawns.Count - 1; i >= 0; i--)
            {
                Pawn p = pawns[i];
                if (!p.IsHashIntervalTick(Every) || !RaceMagic.IsMageRace(p)) continue;
                try { Think(p); }
                catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a mage's mind ({p}): {e}", 0x4d41 ^ p.thingIDNumber); }
            }
        }

        private static List<SpellDef> SpellsOf(Pawn pawn, out CompManaCast comp)
        {
            comp = null;
            // The player's people cast on the player's orders, but for the spells set to auto-cast; an animal of theirs (a tamed
            // creature mage) casts by itself.
            if (pawn.Faction == Faction.OfPlayer && pawn.RaceProps.Humanlike) return AutoSpells(pawn, out comp);
            if (pawn.IsPrisoner || pawn.IsSlave || pawn.Downed || !pawn.Spawned) return null;
            if (pawn.Faction != Faction.OfPlayer && !ManaOdysseySettings.Current.otherMagesCast) return null;     // the player's settings
            // A beast hunting in a rage (a manhunter) still casts; a person in a mental state does not.
            if (pawn.InMentalState && (pawn.RaceProps.Humanlike || !pawn.MentalStateDef.IsAggro)) return null;
            if (pawn.carryTracker?.CarriedThing is Pawn || pawn.CurJobDef == JobDefOf.Kidnap) return null;   // on the way to carry someone off
            Core.CompManaCore core = pawn.TryGetComp<Core.CompManaCore>();
            if (core == null || core.Sensitivity <= 0f) return null;       // mana-deaf: they cannot cast at all
            List<SpellDef> spells = Artefacts.Artefact.WithHeld(pawn, core.BattleSpells);   // an artefact's too, mage or not
            comp = pawn.TryGetComp<CompManaCast>();
            return spells == null || spells.Count == 0 || comp == null ? null : spells;
        }

        /// <summary>A spell the AI knows what to do with (attack, heal, buff, defend, summon...): it can be set to auto-cast.</summary>
        public static bool CanAutoCast(SpellDef s) => s?.cast != null && RoleOf(s) != SpellRole.None;

        // AUTO-CAST (2026-11-16, the user: "by right clicking on a spell guizmo we can toggle auto cast, which activates
        // similar to how ai fights right now", then "not only when drafted, but when fighting (even if undrafted)"): a colonist
        // casts the spells set to auto by themselves DRAFTED, as a drafted pawn fires at will (attacks only with fire at will
        // on), or UNDRAFTED in a fight (Think: a foe in sight), awake and out of bed; never over an order of the player's
        // (a move, an aimed cast) but an attack they ordered; the job they were at goes on after the cast.
        private static List<SpellDef> AutoSpells(Pawn pawn, out CompManaCast comp)
        {
            comp = pawn.TryGetComp<CompManaCast>();
            if (comp == null || comp.autoCast.Count == 0 || pawn.drafter == null || pawn.Downed || !pawn.Spawned || pawn.InMentalState || !pawn.Awake()) return null;
            // never over an order of the player's (a move, a cast they aimed); drafted, standing or fighting by themselves
            // (the game's own melee and fire at will) is fine, and so is an attack they ordered: that is the fight itself
            // (2026-11-18, the user: the game's melee "override our autocast system")
            if (pawn.CurJob?.playerForced == true && !OrderedAttack(pawn) || !pawn.Drafted && pawn.InBed()) return null;
            Core.CompManaCore core = pawn.TryGetComp<Core.CompManaCore>();
            if (core == null || core.Sensitivity <= 0f) return null;
            List<SpellDef> spells = comp.autoCast.Where(s => s?.cast != null).ToList();
            return spells.Count == 0 ? null : spells;
        }

        private static bool Attacks(Pawn pawn) => pawn.Faction != Faction.OfPlayer || pawn.drafter == null || !pawn.Drafted || pawn.drafter.FireAtWill || OrderedAttack(pawn);

        private static bool OrderedAttack(Pawn pawn) => pawn.CurJob?.playerForced == true && (pawn.CurJobDef == JobDefOf.AttackMelee || pawn.CurJobDef == JobDefOf.AttackStatic);

        private static void Think(Pawn pawn)
        {
            if (pawn.CurJobDef == ManaDefOf.MO_ManaCast)
            {
                // A held spell that does not strike is let go after a while: a hold lasts longer the greater the mage, and on
                // the bench an elder stood out most of a fight in a clock of haste, casting nothing.
                SpellRun run = pawn.TryGetComp<CompManaCast>()?.current;
                if (run != null && run.holding && !IsAttack(run.spell) && !MindOf(pawn).Recent(run.spell, HoldsAtMost)) run.EndHold();
                return;
            }
            List<SpellDef> spells = SpellsOf(pawn, out CompManaCast comp);
            if (spells == null) return;
            Map map = pawn.Map;
            int now = Find.TickManager.TicksGame;
            Mind mind = MindOf(pawn);
            Gather(pawn, map);

            // In a fight: a foe within 30 cells they can see (indoors the nearest is often behind a wall while another is in
            // the doorway). Not in a fight, nobody can shoot at them either: the time to buff, however near the foe.
            Pawn near = foes.Count > 0 ? foes.MinBy(f => f.Position.DistanceToSquared(pawn.Position)) : null;
            bool fighting = foes.Any(f => f.Position.InHorDistOf(pawn.Position, FightRange) && GenSight.LineOfSight(pawn.Position, f.Position, map, true));
            if (fighting) mind.lastFight = now;
            else if (now - mind.lastFight > FightForgets) mind.opened = false;
            // A colonist undrafted auto-casts only in the fight itself (AutoSpells).
            if (!fighting && pawn.Faction == Faction.OfPlayer && !pawn.Drafted) return;

            // 1. Someone badly hurt within reach: heal them.
            if (Heal(pawn, spells, 0.5f)) return;

            // Inside a hostile domain: one's own at once, if they have one (the answer to a domain is a domain).
            if (ManaDomain.InsideHostile(pawn) && Attacks(pawn) && Domain(pawn, spells)) return;

            if (fighting)
            {
                // 2. The opener: the strongest spell they have, the first time they see the fight, after a surge if they
                // know one and the fight is worth it (two foes in sight or more).
                bool attacks = Attacks(pawn);
                if (attacks && Domain(pawn, spells)) return;
                if (attacks && !mind.opened && Surge(pawn, spells, comp, map)) return;
                if (attacks && !mind.opened && Attack(pawn, spells, comp, opener: true)) { mind.opened = true; return; }
                // Under fire (hurt in the last 4 s, or three foes or more in sight): a dome over them, or a wall across
                // the line of fire; at most once in 20 s.
                if (now - mind.lastShelter > 1200 && UnderFire(pawn, map) && Shelter(pawn, spells, domeOnly: false)) { mind.lastShelter = now; return; }
                // Now and then (a third of their thoughts): their spirits into the fight, or a buff on a friend who lacks one.
                if (Rand.Chance(0.33f) && (near != null && Summon(pawn, spells, near) || Buff(pawn, spells))) return;
                if (attacks && Attack(pawn, spells, comp, opener: false)) return;
                return;
            }
            // 3. Enemies about but none in sight: buff themselves, then friends, and call their spirits.
            if (foes.Count > 0)
            {
                if (Buff(pawn, spells)) return;
                if (Summon(pawn, spells, near)) return;
            }
            // 4. A fight just over: mend the lightly hurt.
            if (now - mind.lastFight < FightForgets) Heal(pawn, spells, 0.85f);
        }

        // The pawns this mage fights and the ones they stand with, on the map, within what they could know of.
        private static void Gather(Pawn pawn, Map map)
        {
            foes.Clear();
            friends.Clear();
            spared.Clear();
            IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p.Dead || !p.Position.InHorDistOf(pawn.Position, AwareRange)) continue;
                if (p.HostileTo(pawn))
                {
                    if (!p.Downed && !p.IsPrisoner && (pawn.Faction == null || GenHostility.IsActiveThreatTo(p, pawn.Faction))) foes.Add(p);
                    continue;
                }
                // never under an area spell: an ally's mage spares the colonists, a creature mage the beasts that are not its foes
                if (p.RaceProps.Humanlike || p.Faction != null || !pawn.RaceProps.Humanlike) spared.Add(p);
                // the mage too, and their side's mechs (Metal's Mechanist spells are cast on mechs only)
                if (p.Faction != null && p.Faction == pawn.Faction && (p.RaceProps.Humanlike || p.RaceProps.IsMechanoid)) friends.Add(p);
            }
        }

        // ── What they do ───────────────────────────────────────────────────────────────────────

        private static bool Heal(Pawn pawn, List<SpellDef> spells, float below)
        {
            Pawn worst = null;
            float worstHealth = below;
            foreach (Pawn f in friends)
            {
                float h = f.health.summaryHealth.SummaryHealthPercent;
                if (h < worstHealth || f.health.hediffSet.BleedRateTotal > 0.3f && worstHealth >= below) { worst = f; worstHealth = Mathf.Min(h, worstHealth); }
            }
            if (worst == null) return false;
            foreach (SpellDef s in spells)
            {
                if ((RoleOf(s) & SpellRole.Heal) == 0 || MindOf(pawn).Recent(s, 300)) continue;
                if (s.cast.aim == SpellAim.Self && worst != pawn) continue;
                if (TryCast(pawn, s, s.cast.aim == SpellAim.Thing ? new LocalTargetInfo(worst) : new LocalTargetInfo(worst.Position), "heal " + worst.LabelShort)) return true;
            }
            return false;
        }

        private static bool Buff(Pawn pawn, List<SpellDef> spells)
        {
            // Themselves first (a defence before a buff, the highest tier first), then friends, for a spell cast on someone.
            foreach (SpellDef s in spells.OrderByDescending(x => (RoleOf(x) & SpellRole.Defense) != 0).ThenByDescending(x => x.tier))
            {
                SpellRole r = RoleOf(s);
                // A spell that heals is kept for healing, one that strikes for the fight.
                if ((r & (SpellRole.Buff | SpellRole.Defense)) == 0 || (r & (SpellRole.Heal | SpellRole.Attack)) != 0) continue;
                if (MindOf(pawn).Recent(s, 1200)) continue;
                HediffDef h = BuffOf(s);
                if ((h == null || !pawn.health.hediffSet.HasHediff(h)) && TryCast(pawn, s, Self(pawn, s), "buff self")) return true;
                if (s.cast.aim != SpellAim.Thing) continue;
                foreach (Pawn f in friends)
                {
                    if (f == pawn || f.Downed || h != null && f.health.hediffSet.HasHediff(h)) continue;
                    if (TryCast(pawn, s, new LocalTargetInfo(f), "buff " + f.LabelShort)) return true;
                }
            }
            return false;
        }

        private static LocalTargetInfo Self(Pawn pawn, SpellDef s) => s.cast.aim == SpellAim.Thing || s.cast.aim == SpellAim.Self ? new LocalTargetInfo(pawn) : new LocalTargetInfo(pawn.Position);

        private static bool UnderFire(Pawn pawn, Map map)
        {
            if (Find.TickManager.TicksGame - pawn.mindState.lastHarmTick < 240) return true;
            int seen = 0;
            foreach (Pawn f in foes)
                if (f.Position.InHorDistOf(pawn.Position, FightRange) && GenSight.LineOfSight(pawn.Position, f.Position, map, true) && ++seen >= 3) return true;
            return false;
        }

        // A dome or a sanctuary over them (not when they stand in one already); else, unless only a dome will do, a wall
        // raised three cells in front of them, across the way to the foes they can see.
        private static bool Shelter(Pawn pawn, List<SpellDef> spells, bool domeOnly)
        {
            Map map = pawn.Map;
            foreach (SpellDef s in spells.OrderByDescending(x => x.tier))
            {
                if ((RoleOf(s) & SpellRole.Shelter) == 0 || MindOf(pawn).Recent(s)) continue;
                SpellCast c = s.cast;
                SpellEffect_Zone sanctuary = c.effects.OfType<SpellEffect_Zone>().FirstOrDefault(z => z.hediff != null && !z.hediff.isBad);
                if (c.effects.Any(e => e is SpellEffect_Dome) || sanctuary != null)
                {
                    if (ManaDome.Covers(map, pawn.Position) || sanctuary != null && pawn.health.hediffSet.HasHediff(sanctuary.hediff)) continue;
                    // A dome stops all harm under it, the mage's own spells at a foe under it too.
                    if (sanctuary == null)
                    {
                        float dome = ManaCastUtility.ContextFor(pawn, s).Size(AreaOf(s));
                        if (foes.Any(f => f.Position.InHorDistOf(pawn.Position, dome))) continue;
                    }
                    if (TryCast(pawn, s, c.aim == SpellAim.Thing || c.aim == SpellAim.Self ? new LocalTargetInfo(pawn) : new LocalTargetInfo(pawn.Position), "dome over themselves")) return true;
                    continue;
                }
                if (domeOnly) continue;
                List<Pawn> seen = foes.Where(f => f.Position.InHorDistOf(pawn.Position, FightRange) && GenSight.LineOfSight(pawn.Position, f.Position, map, true)).ToList();
                if (seen.Count == 0) continue;
                Vector3 to = new Vector3((float)seen.Average(f => f.Position.x), 0f, (float)seen.Average(f => f.Position.z)) - pawn.Position.ToVector3();
                if (to.magnitude < 5f) continue;        // too close for a wall to stand between
                Vector3 dir = to.normalized, across = new Vector3(-dir.z, 0f, dir.x);
                IntVec3 mid = pawn.Position + (dir * 3f).ToIntVec3();
                if (c.aim == SpellAim.Line)
                {
                    SpellContext ctx = ManaCastUtility.ContextFor(pawn, s);
                    IntVec3 a = mid + (across * 3f).ToIntVec3();
                    IntVec3 b = ManaAim.ClampLine(ctx, a, mid - (across * 3f).ToIntVec3());
                    if (TryCast(pawn, s, new LocalTargetInfo(a), "wall against " + seen.Count + " foe(s)", new LocalTargetInfo(b))) return true;
                }
                else if (TryCast(pawn, s, new LocalTargetInfo(mid), "wall against " + seen.Count + " foe(s)")) return true;
            }
            return false;
        }

        // A Mana Domain: only with a foe inside the radius it would open at (the user, 2026-11-22), and not over one already open;
        // or at once inside a hostile domain (the answer to a domain is a domain: DomainClash.cs).
        private static bool Domain(Pawn pawn, List<SpellDef> spells)
        {
            if (ManaDomain.Of(pawn) != null) return false;
            foreach (SpellDef s in spells)
            {
                if ((RoleOf(s) & SpellRole.Domain) == 0) continue;
                float r = ManaDomain.RadiusFor(pawn, s);
                bool inside = ManaDomain.InsideHostile(pawn);
                if (!inside && !foes.Any(f => f.Position.InHorDistOf(pawn.Position, r))) continue;
                if (TryCast(pawn, s, Self(pawn, s), inside ? "mana domain: against a hostile domain" : "mana domain: a foe inside it")) return true;
            }
            return false;
        }

        private static bool Surge(Pawn pawn, List<SpellDef> spells, CompManaCast comp, Map map)
        {
            // Its price is a collapse: not for a mage whose reserve already pays for their greatest spell five times over.
            if (comp.Mana >= 5f * spells.Max(s => ManaCastUtility.ManaCost(pawn, s))) return false;
            int seen = 0;
            foreach (Pawn f in foes)
                if (f.Position.InHorDistOf(pawn.Position, FightRange) && GenSight.LineOfSight(pawn.Position, f.Position, map, true)) seen++;
            if (seen < 2) return false;
            foreach (SpellDef s in spells)
                if ((RoleOf(s) & SpellRole.Surge) != 0 && !pawn.health.hediffSet.HasHediff(BuffOf(s)) && TryCast(pawn, s, Self(pawn, s), "surge before the fight's great spells")) return true;
            return false;
        }

        private static bool Summon(Pawn pawn, List<SpellDef> spells, Pawn toward)
        {
            foreach (SpellDef s in spells)
            {
                if ((RoleOf(s) & SpellRole.Summon) == 0 || MindOf(pawn).Recent(s, 3600)) continue;      // once a minute: a spirit stays
                // Between them and the foe, a few cells out.
                IntVec3 at = pawn.Position + ((toward.Position - pawn.Position).ToVector3().normalized * 4f).ToIntVec3();
                LocalTargetInfo t = s.cast.aim == SpellAim.Thing ? new LocalTargetInfo(pawn) : new LocalTargetInfo(at);
                // cast on one of their own summons, it would send it back
                if (s.cast.effects.Any(e => e is SpellEffect_Summon su && Summons.MineNear(pawn, at, pawn.Map, su.kind) != null)) continue;
                // Machine God: only with two mechs or more about that no mechanitor holds
                if (s.cast.aim == SpellAim.Self && s.cast.effects.Any(e => e is SpellEffect_MachineGod))
                {
                    if (foes.Count(f => f.RaceProps.IsMechanoid && f.GetOverseer() == null) < 2) continue;
                    t = new LocalTargetInfo(pawn);
                }
                // Reforge: the nearest mech's wreck in reach
                else if (s.cast.mechs && s.cast.Allows(SpellTargetKind.Corpse))
                {
                    Thing wreck = GenClosest.ClosestThing_Global(pawn.Position, pawn.Map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse), ManaCastUtility.ContextFor(pawn, s).Range, MechMagic.IsMech);
                    if (wreck == null) continue;
                    t = new LocalTargetInfo(wreck);
                }
                if (TryCast(pawn, s, t, "summon")) return true;
            }
            return false;
        }

        private static bool Attack(Pawn pawn, List<SpellDef> spells, CompManaCast comp, bool opener)
        {
            // Mana kept for a defence they know, unless this is the opener.
            float keep = 0f;
            if (!opener)
                foreach (SpellDef s in spells)
                    if ((RoleOf(s) & (SpellRole.Defense | SpellRole.Counter | SpellRole.Escape)) != 0 && comp.CooldownLeft(s) <= 0)
                        keep = Mathf.Max(keep, ManaCastUtility.ManaCost(pawn, s));

            IEnumerable<SpellDef> attacks = spells.Where(s => IsAttack(s));
            List<SpellDef> order = opener
                ? attacks.OrderByDescending(s => s.tier).ThenByDescending(s => ManaCastUtility.ManaCost(s)).ToList()
                : attacks.OrderByDescending(s => (int)s.tier * 1.5f + Rand.Value * 3f).ToList();
            // A gun in reach is a steady stream of harm: a small spell at one foe is no better than shooting (the
            // battles on the bench: raids whose weak mages cast Mana Bolt instead of firing lost more than plain ones).
            Verb gun = pawn.equipment?.PrimaryEq?.PrimaryVerb;
            bool shoots = gun != null && !gun.verbProps.IsMeleeAttack;
            foreach (SpellDef s in order)
            {
                if (!opener && comp.Mana - ManaCastUtility.ManaCost(pawn, s) < keep) continue;
                Pawn target = TargetFor(pawn, s, out int caught);
                if (target == null) continue;
                if (!opener && shoots && pawn.Faction != Faction.OfPlayer && s.tier < SpellTier.Adept && caught < 2 && target.Position.InHorDistOf(pawn.Position, gun.verbProps.range)) continue;
                LocalTargetInfo t = s.cast.aim == SpellAim.Thing ? new LocalTargetInfo(target) : new LocalTargetInfo(target.Position);
                if (TryCast(pawn, s, t, (opener ? "opener " : "attack ") + target.LabelShort)) return true;
            }
            return false;
        }

        // Who to strike: for a spell with an area, the foe with the most foes round them and no friend in it; otherwise the
        // nearest foe in reach. Null when every choice would catch a friend.
        private static Pawn TargetFor(Pawn pawn, SpellDef s, out int caught)
        {
            SpellContext ctx = ManaCastUtility.ContextFor(pawn, s);
            float area = AreaOf(s) > 0f ? ctx.Size(AreaOf(s)) : 0f;
            Pawn best = null;
            int bestCount = -1;
            float bestDist = 9999f;
            bool council = Council.CouncilBuild.Of(pawn);      // their spells do not touch their own
            // Mechanist spells: mechs only (an Override never one a mechanitor holds), and a pulse spares everyone else
            bool mechs = MechMagic.OnlyMechs(s), takes = mechs && s.cast.effects.Any(e => e is SpellEffect_TakeMech);
            foreach (Pawn f in foes)
            {
                float d = f.Position.DistanceTo(pawn.Position);
                if (d > FightRange + 5f || AntiMagic.Unseen(f)) continue;     // out of magic's sight (Unseen Step)
                if (mechs && (!f.RaceProps.IsMechanoid || takes && f.GetOverseer() != null)) continue;
                if (s.cast.melee && pawn.Faction == Faction.OfPlayer && d > 3f) continue;      // auto-cast: a drafted mage holds its ground
                if (area > 0f && !mechs && spared.Any(a => a != pawn && !(council && Council.CouncilBuild.Of(a)) && a.Position.InHorDistOf(f.Position, area + 0.5f))) continue;
                if (area > 0f && !council && !mechs && pawn.Position.InHorDistOf(f.Position, area + 0.5f) && s.cast.aim != SpellAim.Direction) continue;   // not on themselves
                int count = area > 0f ? foes.Count(o => (!mechs || o.RaceProps.IsMechanoid) && o.Position.InHorDistOf(f.Position, area)) : 1;
                if (count > bestCount || count == bestCount && d < bestDist) { best = f; bestCount = count; bestDist = d; }
            }
            caught = Mathf.Max(0, bestCount);
            return best;
        }

        private static bool TryCast(Pawn pawn, SpellDef spell, LocalTargetInfo t, string why, LocalTargetInfo end = default)
        {
            if (!ManaCastUtility.CanCast(pawn, spell, out _)) return false;
            SpellContext ctx = ManaCastUtility.ContextFor(pawn, spell);
            if (spell.cast.aim == SpellAim.Direction && spell.cast.length > 0f && t.Cell.IsValid && !t.Cell.InHorDistOf(pawn.Position, ctx.Size(spell.cast.length))) return false;
            if (!ManaAim.CanAim(ctx, t)) return false;
            CompManaCast comp = pawn.TryGetComp<CompManaCast>();
            Job job = JobMaker.MakeJob(ManaDefOf.MO_ManaCast, t, end.IsValid ? end : LocalTargetInfo.Invalid, pawn);
            comp.Request(job, ctx);
            pawn.jobs.StartJob(job, JobCondition.InterruptForced, null, resumeCurJobAfterwards: true);
            MindOf(pawn).cast[spell] = Find.TickManager.TicksGame;
            Trace?.Add($"{Find.TickManager.TicksGame} {pawn.LabelShort}: {spell.LabelCap} ({spell.tier}) - {why}");
            return true;
        }

        // ── When a hostile spell begins on them ──────────────────────────────────────────────────

        /// <summary>
        /// A cast has begun (SpellRun.Begin): every mage it is aimed at, or whose ground it will strike, who is the caster's
        /// enemy, may answer at once: a counterspell on the caster, else a defence on themselves, else a step away.
        /// </summary>
        public static void Notify_CastBegun(SpellRun run)
        {
            if (Off || run?.caster == null || run.source != null || run.map == null) return;
            float area = AreaOf(run.spell) > 0f ? run.Size(AreaOf(run.spell)) : 0f;
            IReadOnlyList<Pawn> all = run.map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p == run.caster || !RaceMagic.IsMageRace(p) || !p.HostileTo(run.caster)) continue;
                bool aimed = run.targetThing == p || area > 0f && p.Position.InHorDistOf(run.aimPos.ToIntVec3(), area + 1.5f);
                if (!aimed) continue;
                try { React(p, run, area); }
                catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a mage's answer ({p}): {e}", 0x4d42 ^ p.thingIDNumber); }
            }
        }

        private static void React(Pawn pawn, SpellRun run, float area)
        {
            List<SpellDef> spells = SpellsOf(pawn, out _);
            if (spells == null) return;
            // Already answering one: they do not drop it for the next. Nor a greater spell of their own, half cast, for a
            // lesser one coming at them (a mage on the bench dropped a Meteor to step away from a Mana Bolt).
            if (pawn.CurJobDef == ManaDefOf.MO_ManaCast && pawn.TryGetComp<CompManaCast>()?.current?.spell is SpellDef busy
                && ((RoleOf(busy) & (SpellRole.Defense | SpellRole.Counter | SpellRole.Escape)) != 0 || run.spell.tier < busy.tier)) return;
            string from = run.spell.LabelCap + " from " + run.caster.LabelShort;
            foreach (SpellDef s in spells)
                if ((RoleOf(s) & SpellRole.Counter) != 0 && TryCast(pawn, s, new LocalTargetInfo(run.caster), "counter " + from)) return;
            if (Shelter(pawn, spells, domeOnly: true)) { MindOf(pawn).lastShelter = Find.TickManager.TicksGame; return; }
            foreach (SpellDef s in spells.OrderByDescending(x => x.tier))
            {
                if ((RoleOf(s) & SpellRole.Defense) == 0) continue;
                HediffDef h = BuffOf(s);
                if (h != null && pawn.health.hediffSet.HasHediff(h)) continue;
                if (TryCast(pawn, s, Self(pawn, s), "ward against " + from)) return;
            }
            foreach (SpellDef s in spells)
            {
                if ((RoleOf(s) & SpellRole.Escape) == 0) continue;
                // A spot out of the blow's way: away from where it lands, as far as the step goes.
                SpellContext ctx = ManaCastUtility.ContextFor(pawn, s);
                Vector3 away = (pawn.Position - run.aimPos.ToIntVec3()).ToVector3();
                if (away.sqrMagnitude < 0.5f) away = (pawn.Position - run.caster.Position).ToVector3();
                IntVec3 to = pawn.Position + (away.normalized * Mathf.Min(ctx.Range - 1f, area + 4f)).ToIntVec3();
                to = CellFinder.StandableCellNear(to, pawn.Map, 2f);
                if (to.IsValid && TryCast(pawn, s, new LocalTargetInfo(to), "step away from " + from)) return;
            }
        }
    }
}
