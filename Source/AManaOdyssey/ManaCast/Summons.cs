using System;
using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace ManaOdyssey
{
    // SUMMONS (2026-11-15): a spell calls a creature that fights beside its mage. A real pawn (an animal race of
    // Defs/Summons, of the summoner's faction), not a turret like a Spirit: it follows its summoner, guards them and
    // fights whoever comes at them, and some throw a spell as a spirit does. It needs nothing and never dies as a pawn
    // (MO_Summoned prevents death): beaten, its time up, its summoner dead or gone, or the magic taken off it, it goes
    // back into its element and leaves nothing. The A Mana Odyssey way, no Harmony: its own think tree.

    /// <summary>
    /// Calls <c>count</c> creatures of <c>kind</c> to the spot. They last <c>duration</c> seconds (grown by summon power
    /// and potency, as a spirit's), are as strong as the spell's level (MO_Summoned's stages), and with <c>casts</c> they
    /// throw that spell every <c>interval</c> seconds at an enemy within <c>detect</c> cells (with <c>allies</c>, at a hurt
    /// ally). A mage keeps <c>limit</c> of a kind (unset: <c>count</c>); calling more sends the oldest away.
    /// </summary>
    public class SpellEffect_Summon : SpellEffect
    {
        public PawnKindDef kind;
        public int count = 1;
        public float duration = 60f;
        public int limit;
        /// <summary>A step whose picture the creature itself replaces in the game (a spirit's body, kept for the studio).</summary>
        public string step;
        /// <summary>The step whose picture plays where it goes back into its element.</summary>
        public string leaveStep = "summon";
        public SpellDef casts;
        public bool allies;
        public float detect = 14f;
        public float interval = 4f;

        public override string OwnsStep => step;

        /// <summary>A summon has just come (the Isekai bridge gives it the rank of its spell's tier).</summary>
        public static event Action<Pawn, SpellDef> Summoned;

        /// <summary>The spell's mastery (level 5): its summons stay until sent back.</summary>
        public const int ForGoodAt = 5;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            IntVec3 c = PosOf(run, moment).ToIntVec3();
            if (kind == null || map == null || !c.InBounds(map)) return;
            // Cast on one of the mage's own summons of this kind: it goes back (2026-11-19, the user: mastered summons stay
            // "and you have to cast the summon spell on the existing [one] to make it vanish")
            if (Summons.MineNear(run.caster, c, map, kind) is HediffComp_Summoned mine)
            {
                mine.Leave();
                return;
            }
            int end = run.level >= ForGoodAt ? -1 : Find.TickManager.TicksGame + Mathf.Max(60, Mathf.RoundToInt(run.SummonTime(duration) * 60f));
            int keep = (limit > 0 ? limit : count) + SpellEffect_Spawn.ExtraCount(run.potency) + Mathf.RoundToInt(run.Passive(PassiveStat.Kept));
            VfxDef leave = run.spell.StepFx(leaveStep);
            foreach (var (spell, _, _) in SummonSpell.Picks(run.spell, this)) SpellCaster.Warm(spell);
            for (int i = 0; i < count; i++)
            {
                if (!CellFinder.TryFindRandomCellNear(c, map, 1 + i, x => x.Standable(map) && !x.Fogged(map) && x.GetFirstPawn(map) == null, out IntVec3 spot))
                {
                    if (!c.Standable(map)) continue;
                    spot = c;
                }
                Pawn p = PawnGenerator.GeneratePawn(kind, run.caster?.Faction);
                GenSpawn.Spawn(p, spot, map, Rot4.South);
                if (p.Faction == Faction.OfPlayer && p.drafter == null) p.drafter = new Pawn_DraftController(p);     // SummonDraft
                Hediff h = HediffMaker.MakeHediff(Summons.Hediff, p);
                h.Severity = Mathf.Clamp(run.level, 1, 5);
                if (h.TryGetComp<HediffComp_Summoned>() is HediffComp_Summoned s)
                {
                    s.master = run.caster;
                    s.endTick = end;
                    s.leaveFx = leave;
                    s.fxScale = run.VisualScale;
                    s.level = run.level;
                    s.potency = run.potency;
                    s.damage = run.damage;
                    s.spells = SummonSpell.For(run.spell, this);
                    s.detect = Mathf.Min(run.Size(detect), Spirit.MaxDetect);
                }
                p.health.AddHediff(h);
                run.caster?.TryGetComp<CompManaCast>()?.Keep(p, keep);
                try { Summoned?.Invoke(p, run.spell); }
                catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a Summoned listener threw: {e}", 0x4d4f5355); }
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            IntVec3 c = CellOf(aim);
            if (casts != null && c.InBounds(ctx.map)) GenDraw.DrawRadiusRing(c, Mathf.Min(ctx.Size(detect), Spirit.MaxDetect), ManaCastUtility.ColorOf(ctx.spell.affinity));
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (kind == null) yield return "SpellEffect_Summon has no <kind>";
            else if (kind.RaceProps?.thinkTreeMain?.defName != "MO_Summon") yield return $"SpellEffect_Summon: {kind.defName} does not think as a summon (thinkTreeMain MO_Summon)";
            if (casts != null && casts.cast == null) yield return $"SpellEffect_Summon: {casts.defName} has no <cast> block to throw";
            else if (casts?.cast != null && casts.cast.Held) yield return $"SpellEffect_Summon: {casts.defName} is a held spell, a summon cannot throw it";
        }
    }

    public static class Summons
    {
        private static HediffDef hediff;
        public static HediffDef Hediff => hediff ?? (hediff = DefDatabase<HediffDef>.GetNamed("MO_Summoned"));

        public static HediffComp_Summoned Of(Pawn p) => p?.health?.hediffSet?.GetFirstHediffOfDef(Hediff)?.TryGetComp<HediffComp_Summoned>();
        /// <summary>
        /// A summon of the player's that can be drafted and ordered as a colonist is (2026-11-17, the user: "could we make
        /// all summon creatures draftable ? would be much easier to manage"; SummonDraft.cs). Read by Pawn.CanTakeOrder:
        /// the cheap checks first.
        /// </summary>
        public static bool Controllable(Pawn p) =>
            p != null && p.Spawned && p.Faction != null && p.Faction.IsPlayer && !p.RaceProps.Humanlike && p.MentalStateDef == null
            && (Of(p) != null || DeathMagic.RisenOf(p) != null);    // risen beasts too (2026-11-17, the user)

        /// <summary>Whom it guards: its summoner, or the mage who raised it (a risen beast thinks with the same nodes, MO_RisenBeast).</summary>
        public static Pawn MasterOf(Pawn p) => Of(p)?.master ?? DeathMagic.RisenOf(p)?.master;

        /// <summary>One of this mage's MASTERED summons (no end) of this kind within a cell and a half of a spot, or null: below
        /// mastery a summon times out, and casting near it calls another as before.</summary>
        public static HediffComp_Summoned MineNear(Pawn master, IntVec3 c, Map map, PawnKindDef kind)
        {
            if (master == null || map == null) return null;
            foreach (IntVec3 x in GenRadial.RadialCellsAround(c, 1.5f, true))
            {
                if (!x.InBounds(map)) continue;
                foreach (Thing t in x.GetThingList(map))
                    if (t is Pawn p && p.kindDef == kind && Of(p) is HediffComp_Summoned s && s.master == master && s.endTick < 0) return s;
            }
            return null;
        }

        /// <summary>Sends a summon away (or destroys any other thing a mage keeps).</summary>
        public static void Dismiss(Thing t)
        {
            if (t is Pawn p && Of(p) is HediffComp_Summoned s) s.Leave();
            else if (t != null && !t.Destroyed) t.Destroy();
        }
    }

    public class HediffCompProperties_Summoned : HediffCompProperties
    {
        public HediffCompProperties_Summoned() { compClass = typeof(HediffComp_Summoned); }
    }

    /// <summary>A summon's bond to its summoner, its time, and the spell it throws.</summary>
    public class HediffComp_Summoned : HediffComp
    {
        public Pawn master;
        public int endTick = -1;
        public VfxDef leaveFx;
        public float fxScale = 1f;
        public int level = 1;
        public float potency = 1f, damage = 1f;
        /// <summary>What it casts (2026-11-18, the user: "all summons can cast at least one spell ? up to 3 for high level
        /// summons, with auto casting toggled by default"): <see cref="SummonSpell.For"/>.</summary>
        public List<SummonSpell> spells = new List<SummonSpell>();
        public float detect;
        private int nextLook, nextAny;
        private bool leaving;

        public override void CompPostTickInterval(ref float severityAdjustment, int delta)
        {
            Pawn p = Pawn;
            if (leaving || p == null || p.Dead || !p.Spawned) return;
            // a mastered summon of the player's waits for its mage when they leave the map; any other goes with them
            bool away = master != null && master.MapHeld != p.Map && (endTick >= 0 || p.Faction != Faction.OfPlayer);
            if (p.Downed || (endTick >= 0 && Find.TickManager.TicksGame >= endTick) || master == null || master.Dead
                || away || p.health.summaryHealth.SummaryHealthPercent < 0.15f)
            {
                Leave();
                return;
            }
            Throw(p);
        }

        // The magic taken off it (Dispel, anti-magic): it does not stay as a creature of nobody's.
        public override void CompPostPostRemoved() => Leave();

        /// <summary>Goes back into its element: a tick later (never inside its own hediff's tick), where it stands.</summary>
        public void Leave()
        {
            if (leaving) return;
            leaving = true;
            Pawn p = Pawn;
            if (p == null) return;
            Action go = () =>
            {
                if (p.Destroyed) return;
                if (p.Spawned && leaveFx != null && leaveFx.Comp != null) VfxPlayer.Play(leaveFx, p.Map, p.DrawPos, 0f, fxScale * 0.75f, level);
                p.Destroy();
            };
            if (p.MapHeld?.GetComponent<MapComponent_ManaCast>() is MapComponent_ManaCast clock) clock.After(1, go);
            else go();
        }

        // As a spirit throws (Spirit.Tick): each spell set to auto, at the nearest enemy it sees (or hurt ally), led if walking,
        // held if a friend is in the burst; drafted or not (its auto toggle decides); one spell a second at most.
        private void Throw(Pawn p)
        {
            if (spells.NullOrEmpty()) return;
            int now = Find.TickManager.TicksGame;
            if (now < nextLook || now < nextAny) return;
            nextLook = now + 20;
            foreach (SummonSpell s in spells)
            {
                if (!s.auto || s.spell?.cast == null || now < s.nextShot || s.Casting) continue;
                if (s.burst < 0f)
                    SpiritAim.Read(new SpellContext { caster = master, spell = s.spell, level = level, potency = potency, damage = damage, map = p.Map }, out s.burst, out s.speed);
                if (!SpiritAim.Find(p.Map, p.Position, q => q.HostileTo(p), detect, s.allies, s.burst, s.speed, out Pawn target, out IntVec3 aim)) continue;
                if (!RunOf(s, s.allies ? new LocalTargetInfo(target) : new LocalTargetInfo(aim), p).Throw()) continue;
                s.nextShot = now + s.interval;
                s.rechargeTotal = s.interval;
                nextAny = now + 60;
                return;
            }
        }

        private SpellRun RunOf(SummonSpell s, LocalTargetInfo t, Pawn p) =>
            new SpellRun { caster = master, spell = s.spell, level = level, potency = potency, damage = damage, target = t, source = p };

        /// <summary>
        /// Its spells, cast where the player says (2026-11-17, the user: "make it so with the summon we can cast spells"): a
        /// button a spell on a summon of the player's (SummonDraft) that casts it now at a target within its reach and sight,
        /// then waits its recharge. A right click sets it to cast by itself or not (on when summoned). A healer's spell takes a
        /// friend, the others any spot or pawn.
        /// </summary>
        public IEnumerable<Gizmo> CastGizmos(Pawn p)
        {
            if (spells == null) yield break;
            foreach (SummonSpell s in spells)
                if (s.spell?.cast != null) yield return CastGizmo(p, s);
        }

        private Gizmo CastGizmo(Pawn p, SummonSpell s)
        {
            float reach = Mathf.Max(detect, s.spell.range);
            var cmd = new Command_SummonSpell
            {
                summon = this,
                entry = s,
                spell = s.spell,
                defaultLabel = s.spell.label,
                defaultDesc = "MO_Summon_CastDesc".Translate(p.LabelShortCap.Named("SUMMON"), s.spell.LabelCap.Named("SPELL"), reach.ToString("0").Named("CELLS"))
                    + "\n\n" + (s.auto ? "MO_Summon_AutoOn" : "MO_Summon_AutoOff").Translate()
                    + (s.spell.description.NullOrEmpty() ? "" : "\n\n" + s.spell.description),
                icon = Hud.SpellIcons.For(s.spell),
                targetingParams = new TargetingParameters
                {
                    canTargetPawns = true,
                    canTargetLocations = !s.allies,
                    canTargetBuildings = !s.allies,
                    validator = t => p.Spawned && t.Cell.InHorDistOf(p.Position, reach) && GenSight.LineOfSight(p.Position, t.Cell, p.Map, true)
                        && (!s.allies || (t.Thing is Pawn a && !a.HostileTo(p))),
                },
                action = t => CastAt(p, s, t),
            };
            int left = s.nextShot - Find.TickManager.TicksGame;
            if (left > 0 && !s.Casting) cmd.Disable("MO_Summon_Recovering".Translate(left.ToStringSecondsFromTicks().Named("TIME")));
            return cmd;
        }

        public void CastAt(Pawn p, SummonSpell s, LocalTargetInfo t)
        {
            if (s?.spell?.cast == null || p == null || !p.Spawned || !t.IsValid || s.Casting) return;
            SpellRun run = RunOf(s, s.allies && t.Thing is Pawn ? t : new LocalTargetInfo(t.Cell), p);
            // in its circle, as a mage casts (2026-11-18); it recharges from the moment it lets go
            if (!run.CastFromSource()) return;
            int now = Find.TickManager.TicksGame;
            s.casting = run;
            s.rechargeTotal = run.castTicks + s.interval;
            s.nextShot = now + s.rechargeTotal;
            nextAny = now + run.castTicks + 30;     // nothing else thrown while its circle is up
        }

        /// <summary>Whether one of its spells is in its circle now.</summary>
        public bool Casting => spells != null && spells.Any(s => s.Casting);

        public override string CompLabelInBracketsExtra
        {
            get
            {
                int left = endTick - Find.TickManager.TicksGame;
                return left > 0 ? left.ToStringSecondsFromTicks() : null;
            }
        }

        public override void CompExposeData()
        {
            Scribe_References.Look(ref master, "moMaster");
            Scribe_Values.Look(ref endTick, "moEnd", -1);
            Scribe_Defs.Look(ref leaveFx, "moLeaveFx");
            Scribe_Values.Look(ref fxScale, "moFxScale", 1f);
            Scribe_Values.Look(ref level, "moLevel", 1);
            Scribe_Values.Look(ref potency, "moPotency", 1f);
            Scribe_Values.Look(ref damage, "moDamage", 1f);
            Scribe_Values.Look(ref detect, "moDetect");
            Scribe_Collections.Look(ref spells, "moSpells", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.LoadingVars && spells == null)
            {
                // a summon saved before 2026-11-18 held one spell
                SpellDef old = null;
                bool oldAllies = false;
                int oldInterval = 180, oldNext = 0;
                Scribe_Defs.Look(ref old, "moCasts");
                Scribe_Values.Look(ref oldAllies, "moAllies");
                Scribe_Values.Look(ref oldInterval, "moInterval", 180);
                Scribe_Values.Look(ref oldNext, "moNextShot");
                spells = new List<SummonSpell>();
                if (old != null) spells.Add(new SummonSpell { spell = old, allies = oldAllies, interval = oldInterval, nextShot = oldNext });
            }
            if (Scribe.mode == LoadSaveMode.PostLoadInit) spells?.RemoveAll(s => s?.spell == null);
        }
    }

    /// <summary>One of a summon's spells: its recharge, and whether it casts it by itself (on when summoned).</summary>
    public class SummonSpell : IExposable
    {
        public SpellDef spell;
        public bool allies;
        public int interval = 180;
        public int nextShot;
        public bool auto = true;
        internal SpellRun casting;
        internal int rechargeTotal = 1;
        internal float burst = -1f, speed;

        public bool Casting => casting != null && !casting.released && !casting.cancelled;
        /// <summary>For its button: ticks until it can cast again (none while its circle is up: it glows), of how many.</summary>
        public int RechargeLeft => Casting ? 0 : Mathf.Max(0, nextShot - Find.TickManager.TicksGame);
        public int RechargeTotal => Mathf.Max(rechargeTotal, interval);

        public void ExposeData()
        {
            Scribe_Defs.Look(ref spell, "spell");
            Scribe_Values.Look(ref allies, "allies");
            Scribe_Values.Look(ref interval, "interval", 180);
            Scribe_Values.Look(ref nextShot, "next");
            Scribe_Values.Look(ref auto, "auto", true);
        }

        /// <summary>How many spells a summon of that tier casts: Novice and Adept one, Expert and Saint two, King and up three.</summary>
        public static int Slots(SpellTier tier) => tier <= SpellTier.Adept ? 1 : tier <= SpellTier.Saint ? 2 : 3;

        private static readonly Dictionary<SpellDef, List<(SpellDef spell, bool allies, int interval)>> picks =
            new Dictionary<SpellDef, List<(SpellDef, bool, int)>>();

        /// <summary>
        /// What the creature a spell calls will cast: the spell its summoning names (<c>casts</c>, a healer's heal), then its
        /// affinity's strongest attacks below the summoning's tier (a Novice creature: Novice ones) up to <see cref="Slots"/>,
        /// each recharging over its own cooldown. A divergent's creature takes its divergent's spells. Worked out once a spell.
        /// </summary>
        public static List<(SpellDef spell, bool allies, int interval)> Picks(SpellDef summoner, SpellEffect_Summon e)
        {
            if (picks.TryGetValue(summoner, out var got)) return got;
            var list = new List<(SpellDef, bool, int)>();
            if (e.casts?.cast != null) list.Add((e.casts, e.allies, Mathf.Max(15, Mathf.RoundToInt(e.interval * 60f))));
            int want = Slots(summoner.tier);
            var mine = DefDatabase<SpellDef>.AllDefsListForReading.Where(x => x.affinity == summoner.affinity && Throwable(x))
                .OrderByDescending(x => x.tier).ThenBy(x => x.defName).ToList();
            // below its tier first; an affinity with few attacks down there lends one of the summoning's own tier
            foreach (SpellDef s in mine.Where(x => x.tier < summoner.tier || x.tier == SpellTier.Novice)
                         .Concat(mine.Where(x => x.tier == summoner.tier)))
            {
                if (list.Count >= want) break;
                if (list.Any(l => l.Item1 == s)) continue;
                list.Add((s, false, Mathf.Max(180, Mathf.RoundToInt(s.cast.cooldown * 60f))));
            }
            picks[summoner] = list;
            return list;
        }

        public static List<SummonSpell> For(SpellDef summoner, SpellEffect_Summon e) =>
            Picks(summoner, e).Select(x => new SummonSpell { spell = x.spell, allies = x.allies, interval = x.interval }).ToList();

        /// <summary>
        /// A spell a creature can throw for its summoner: an attack let go at once from where it stands. Never one that is
        /// held, struck by hand, paid in souls or only for mechs, and nothing that moves or buffs the one who cast it (a thrown
        /// spell's caster is the mage).
        /// </summary>
        public static bool Throwable(SpellDef s)
        {
            SpellCast c = s?.cast;
            if (c?.effects == null || c.Held || c.melee || c.souls > 0 || c.mechs || c.aim == SpellAim.Self || c.aim == SpellAim.Line
                || Forge.Spellforge.IsForged(s) || s.steps.NullOrEmpty() || MechMagic.OnlyMechs(s) || ManaCastAI.RoleOf(s) != SpellRole.Attack) return false;
            return c.effects.All(x => !(x is SpellEffect_Dash || x is SpellEffect_Leap || x is SpellEffect_FlashStrike || x is SpellEffect_Teleport
                || x is SpellEffect_Recall || (x is SpellEffect_Knockback k && k.recoil > 0f)));
        }
    }

    /// <summary>How a thing that throws spells by itself (a spirit, a summon) picks its mark.</summary>
    /// <summary>
    /// A summon's spell button (2026-11-18, the user: "make the summon spell button use the spell button style"): drawn by
    /// <see cref="Hud.SpellButton.DrawSummon"/> as a mage's spell is (no mana chip: it costs none); the game's Command_Target
    /// does the aiming, tooltip and sounds, as Command_Spell leaves them to the game.
    /// </summary>
    public class Command_SummonSpell : Command_Target
    {
        public HediffComp_Summoned summon;
        public SummonSpell entry;
        public SpellDef spell;
        private bool drawing;

        public override Texture2D BGTexture => Hud.SpellButton.Ready ? BaseContent.ClearTex : base.BGTexture;
        public override Texture2D BGTextureShrunk => BGTexture;
        public override string LabelCap => drawing && Hud.SpellButton.Ready ? null : base.LabelCap;

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            // a right click sets it to cast by itself, or back, as a mage's spell button does
            Event e = Event.current;
            if (entry != null && e.type == EventType.MouseDown && e.button == 1 && Mouse.IsOver(new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), Height)))
            {
                e.Use();
                entry.auto = !entry.auto;
                (entry.auto ? SoundDefOf.Tick_High : SoundDefOf.Tick_Low).PlayOneShotOnCamera();
                return new GizmoResult(GizmoState.Clear);
            }
            drawing = true;
            try { return base.GizmoOnGUI(topLeft, maxWidth, parms); }
            finally { drawing = false; }
        }

        public override void DrawIcon(Rect rect, Material buttonMat, GizmoRenderParms parms)
        {
            if (Hud.SpellButton.Ready && summon != null && entry != null)
                Hud.SpellButton.DrawSummon(rect, spell, summon.level, buttonMat, entry.RechargeLeft, entry.RechargeTotal, entry.Casting, entry.auto);
            else base.DrawIcon(rect, buttonMat, parms);
        }
    }

    public static class SpiritAim
    {
        /// <summary>The nearest enemy within <paramref name="detect"/> it can see, aimed where they will be; or, for a
        /// healer, the nearest hurt ally (the downed too). Not when its burst would catch someone who is not an enemy.</summary>
        public static bool Find(Map map, IntVec3 here, Func<Pawn, bool> isEnemy, float detect, bool allies, float burst, float speed, out Pawn target, out IntVec3 aim)
        {
            target = null;
            aim = IntVec3.Invalid;
            var all = map.mapPawns.AllPawnsSpawned;
            float best = detect * detect;
            if (allies) return FindWounded(map, all, here, isEnemy, best, out target, out aim);
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p.Dead || p.Downed || !isEnemy(p)) continue;
                float d = (p.Position - here).LengthHorizontalSquared;
                if (d > best) continue;
                if (p.Position.Fogged(map) || p.IsPsychologicallyInvisible()) continue;
                if (!GenSight.LineOfSight(here, p.Position, map, true)) continue;
                IntVec3 at = Lead(p, here, speed);
                if (!at.InBounds(map) || FriendNear(all, at, burst, isEnemy)) continue;
                best = d;
                target = p;
                aim = at;
            }
            return target != null;
        }

        private static bool FindWounded(Map map, IReadOnlyList<Pawn> all, IntVec3 here, Func<Pawn, bool> isEnemy, float best, out Pawn target, out IntVec3 aim)
        {
            target = null;
            aim = IntVec3.Invalid;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p.Dead || p.Faction == null || isEnemy(p) || p.health == null) continue;
                if (p.health.summaryHealth.SummaryHealthPercent >= 0.999f && !p.health.HasHediffsNeedingTend()) continue;
                float d = (p.Position - here).LengthHorizontalSquared;
                if (d > best || !GenSight.LineOfSight(here, p.Position, map, true)) continue;
                best = d;
                target = p;
                aim = p.Position;
            }
            return target != null;
        }

        // Where a walking target will be when the spell lands: as many cells along their path as they cover in its flight.
        private static IntVec3 Lead(Pawn p, IntVec3 here, float speed)
        {
            IntVec3 at = p.Position;
            if (speed <= 0f || p.pather == null || !p.pather.Moving) return at;
            PawnPath path = p.pather.curPath;
            if (path == null || !path.Found) return at;
            float flight = (at - here).LengthHorizontal / speed;
            float cellsPerSecond = 60f / Mathf.Max(1f, p.TicksPerMoveCardinal);
            int ahead = Mathf.Min(Mathf.RoundToInt(flight * cellsPerSecond), path.NodesLeftCount - 1);
            return ahead > 0 ? path.Peek(ahead) : at;
        }

        private static bool FriendNear(IReadOnlyList<Pawn> all, IntVec3 at, float burst, Func<Pawn, bool> isEnemy)
        {
            if (burst <= 0f) return false;
            float reach = (burst + 1f) * (burst + 1f);
            for (int i = 0; i < all.Count; i++)
            {
                Pawn q = all[i];
                // Wild animals are nobody's: they are not waited for.
                if (q.Dead || q.Faction == null || isEnemy(q)) continue;
                if ((q.Position - at).LengthHorizontalSquared <= reach) return true;
            }
            return false;
        }

        /// <summary>Read off the spell it throws, once: how wide it bursts and how fast it flies.</summary>
        public static void Read(SpellContext ctx, out float burst, out float speed)
        {
            burst = 0f;
            speed = 0f;
            SpellCast cast = ctx.spell?.cast;
            if (cast == null) return;
            if (cast.effects != null)
                foreach (SpellEffect e in cast.effects)
                    if (e is SpellEffect_Burst b) burst = Mathf.Max(burst, ctx.Size(b.radius));
            if (cast.flights != null)
                foreach (SpellFlight f in cast.flights)
                    if (f != null && f.speed > 0f) { speed = f.speed; break; }
        }
    }

    // ── A summon's mind (Defs/Summons/Summons.xml, ThinkTreeDef MO_Summon) ──────────────────────────────────────────

    public class ThinkNode_ConditionalSummoned : ThinkNode_Conditional
    {
        protected override bool Satisfied(Pawn pawn)
        {
            Pawn m = Summons.MasterOf(pawn);
            return m != null && m.Spawned && m.Map == pawn.Map;
        }
    }

    /// <summary>Fights whoever comes at its summoner or at it, within 20 cells of them. Rooted, only what stands beside it.</summary>
    public class JobGiver_SummonDefend : JobGiver_AIDefendPawn
    {
        protected override Pawn GetDefendee(Pawn pawn) => Summons.MasterOf(pawn);
        protected override float GetFlagRadius(Pawn pawn) => 20f;

        protected override Job TryGiveJob(Pawn pawn)
        {
            if (!pawn.RaceProps.doesntMove) return base.TryGiveJob(pawn);
            foreach (IntVec3 c in GenAdj.CellsAdjacent8Way(pawn))
            {
                if (!c.InBounds(pawn.Map)) continue;
                Pawn foe = c.GetFirstPawn(pawn.Map);
                if (foe != null && !foe.Dead && !foe.Downed && foe.HostileTo(pawn))
                {
                    Job j = JobMaker.MakeJob(JobDefOf.AttackMelee, foe);
                    j.expiryInterval = 120;
                    j.checkOverrideOnExpire = true;
                    return j;
                }
            }
            return null;
        }
    }

    public class JobGiver_SummonFollow : JobGiver_AIFollowPawn
    {
        protected override Pawn GetFollowee(Pawn pawn) => Summons.MasterOf(pawn);
        protected override float GetRadius(Pawn pawn) => 3f + pawn.BodySize * 0.5f;
        protected override Job TryGiveJob(Pawn pawn) => pawn.RaceProps.doesntMove ? null : base.TryGiveJob(pawn);
    }

    public class JobGiver_WanderNearSummoner : JobGiver_Wander
    {
        protected override IntVec3 GetWanderRoot(Pawn pawn) => Summons.MasterOf(pawn)?.PositionHeld ?? pawn.Position;
        protected override Job TryGiveJob(Pawn pawn) => pawn.RaceProps.doesntMove ? null : base.TryGiveJob(pawn);
    }
}
