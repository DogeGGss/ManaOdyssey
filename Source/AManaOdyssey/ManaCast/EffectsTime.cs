using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    // ═════════════════════════════════════════════════════════════════════════
    // TIME: going back to where one stood, to how one was, harm that comes back,
    // a spell that happens twice, a core pushed on (2026-10-24, the spell
    // integration).
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// REWIND: the one it is cast on, or everyone within &lt;radius&gt; of the moment (&lt;allies&gt;, &lt;enemies&gt;),
    /// is back where they stood &lt;seconds&gt; ago. The map remembers the last thirty seconds of everyone
    /// (<see cref="MapComponent_SpellWorld.WhereWas"/>). A spot that can no longer be stood on gives the nearest that can.
    /// </summary>
    public class SpellEffect_Rewind : SpellEffect
    {
        public float seconds = 3f;
        public float radius;
        public bool allies;
        public bool enemies = true;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            MapComponent_SpellWorld world = MapComponent_SpellWorld.Of(map);
            if (world == null) return;
            var who = new List<Pawn>(SpellPeople.Find(run, moment, PosOf(run, moment), radius, allies, enemies));
            float back = run.Time(seconds);
            foreach (Pawn p in who)
            {
                if (!p.Spawned || p.Map != map) continue;
                IntVec3 c = world.WhereWas(p, back);
                if (!c.IsValid || c == p.Position || !c.InBounds(map)) continue;
                if (!c.Standable(map)) c = CellFinder.StandableCellNear(c, map, 3f);
                if (!c.IsValid) continue;
                p.Position = c;
                // Whoever was going somewhere is no longer where they thought. The caster's own job is the cast.
                p.Notify_Teleported(p != run.caster, true);
            }
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim)
        {
            if (radius > 0f) ManaCastUtility.DrawArea(ctx, CellOf(aim), ctx.Size(radius));
        }
    }

    public class HediffCompProperties_Moment : HediffCompProperties
    {
        public HediffCompProperties_Moment() { compClass = typeof(HediffComp_Moment); }
    }

    /// <summary>
    /// A MOMENT kept: where its bearer stood, the wounds they had and their mana, when it was laid
    /// (<see cref="SpellEffect_Moment"/>). <see cref="SpellEffect_Return"/> sends them back to it.
    /// </summary>
    public class HediffComp_Moment : HediffComp
    {
        public Pawn caster;
        public IntVec3 cell = IntVec3.Invalid;
        public float mana = -1f;
        public float bloodLoss;
        public List<int> wounds = new List<int>();

        public void Keep(Pawn by)
        {
            Pawn p = Pawn;
            caster = by;
            cell = p.Position;
            mana = p.TryGetComp<CompManaCast>()?.Mana ?? -1f;
            bloodLoss = p.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.BloodLoss)?.Severity ?? 0f;
            wounds.Clear();
            foreach (Hediff h in p.health.hediffSet.hediffs)
                if (h is Hediff_Injury || h is Hediff_MissingPart) wounds.Add(h.loadID);
        }

        /// <summary>Back to the moment: to its spot, every wound taken since closed, the mana it had. The moment is spent.</summary>
        public void Return()
        {
            Pawn p = Pawn;
            if (p == null || p.Dead) return;
            if (p.Spawned && cell.IsValid && cell.InBounds(p.Map))
            {
                IntVec3 to = cell.Standable(p.Map) ? cell : CellFinder.StandableCellNear(cell, p.Map, 3f);
                if (to.IsValid && to != p.Position)
                {
                    p.Position = to;
                    p.Notify_Teleported(true, true);
                }
            }
            var since = new List<Hediff>();
            foreach (Hediff h in p.health.hediffSet.hediffs)
                if ((h is Hediff_Injury || h is Hediff_MissingPart) && !wounds.Contains(h.loadID)) since.Add(h);
            foreach (Hediff h in since)
            {
                if (!p.health.hediffSet.hediffs.Contains(h)) continue;       // a part given back took its wounds with it
                if (h is Hediff_MissingPart missing && missing.Part != null) p.health.RestorePart(missing.Part);
                else p.health.RemoveHediff(h);
            }
            Hediff loss = p.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.BloodLoss);
            if (loss != null && loss.Severity > bloodLoss)
            {
                if (bloodLoss <= 0.001f) p.health.RemoveHediff(loss);
                else loss.Severity = bloodLoss;
            }
            if (mana >= 0f) p.TryGetComp<CompManaCast>()?.SetMana(mana);
            p.health.RemoveHediff(parent);
        }

        public override void CompExposeData()
        {
            Scribe_References.Look(ref caster, "moCaster");
            Scribe_Values.Look(ref cell, "moCell", IntVec3.Invalid);
            Scribe_Values.Look(ref mana, "moMana", -1f);
            Scribe_Values.Look(ref bloodLoss, "moBloodLoss");
            Scribe_Collections.Look(ref wounds, "moWounds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && wounds == null) wounds = new List<int>();
        }
    }

    /// <summary>
    /// A MOMENT: the one it is cast on (or the caster) keeps this moment for &lt;duration&gt; seconds: where they stand,
    /// their wounds, their mana. The &lt;hediff&gt; must have a <see cref="HediffCompProperties_Moment"/> (and a
    /// Disappears comp for the duration; a SpellFx comp shows it).
    /// </summary>
    public class SpellEffect_Moment : SpellEffect
    {
        public HediffDef hediff;
        public float duration = 600f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn p = at == SpellAnchor.Caster ? run.caster : Struck(run, moment) as Pawn;
            if (hediff == null || p == null || p.Dead) return;
            Hediff old = p.health.hediffSet.GetFirstHediffOfDef(hediff);
            if (old != null) p.health.RemoveHediff(old);
            Hediff h = p.health.AddHediff(hediff);
            h.TryGetComp<HediffComp_Moment>()?.Keep(run.caster);
            HediffComp_Disappears gone = h.TryGetComp<HediffComp_Disappears>();
            if (gone != null)
            {
                gone.disappearsAfterTicks = Mathf.Max(60, Mathf.RoundToInt(run.Time(duration) * 60f));
                gone.ticksToDisappear = gone.disappearsAfterTicks;
            }
            HediffComp_SpellFx fx = h.TryGetComp<HediffComp_SpellFx>();
            if (fx != null) { fx.level = run.level; fx.scale = 1f; }
        }

        public override IEnumerable<string> ConfigErrors(SpellDef spell)
        {
            if (hediff == null) yield return "SpellEffect_Moment has no <hediff>";
            else if (hediff.CompProps<HediffCompProperties_Moment>() == null) yield return $"SpellEffect_Moment: {hediff.defName} has no HediffCompProperties_Moment";
        }
    }

    /// <summary>RETURN: everyone on the map who carries one of the caster's Moments goes back to it.</summary>
    public class SpellEffect_Return : SpellEffect
    {
        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (run.caster == null || run.map == null) return;
            var back = new List<HediffComp_Moment>();
            foreach (Pawn p in run.map.mapPawns.AllPawnsSpawned)
            {
                foreach (Hediff h in p.health.hediffSet.hediffs)
                {
                    HediffComp_Moment m = h.TryGetComp<HediffComp_Moment>();
                    if (m != null && m.caster == run.caster) back.Add(m);
                }
            }
            foreach (HediffComp_Moment m in back) m.Return();
        }
    }

    /// <summary>
    /// A TIME BOMB on someone: while the hediff lasts the harm they take is counted, and when it ends all of it comes
    /// again (x &lt;factor&gt;), as &lt;damageDef&gt; or as what each blow was, in blows no bigger than the biggest
    /// they took. &lt;fx&gt; plays on them when it goes off.
    /// </summary>
    public class HediffCompProperties_TimeBomb : HediffCompProperties
    {
        public float factor = 1f;
        public DamageDef damageDef;
        public VfxDef fx;

        public HediffCompProperties_TimeBomb() { compClass = typeof(HediffComp_TimeBomb); }
    }

    public class HediffComp_TimeBomb : HediffComp, ISpellScaled
    {
        public Thing instigator;
        public int level = 1;
        public float scale = 1f;
        private List<DamageDef> defs = new List<DamageDef>();
        private List<float> totals = new List<float>();
        private List<float> biggest = new List<float>();
        private bool gone;

        private HediffCompProperties_TimeBomb Props => (HediffCompProperties_TimeBomb)props;

        public void Scale(SpellRun run)
        {
            instigator = run.caster;
            level = run.level;
            scale = run.VisualScale;
        }

        public override string CompLabelInBracketsExtra
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < totals.Count; i++) sum += totals[i];
                return sum > 0f ? Mathf.RoundToInt(sum * Props.factor).ToString() : null;
            }
        }

        public override void Notify_PawnPostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            if (gone || totalDamageDealt <= 0f || dinfo.Def == null || !dinfo.Def.harmsHealth) return;
            DamageDef def = Props.damageDef ?? dinfo.Def;
            int i = defs.IndexOf(def);
            if (i < 0)
            {
                defs.Add(def);
                totals.Add(0f);
                biggest.Add(0f);
                i = defs.Count - 1;
            }
            totals[i] += totalDamageDealt;
            biggest[i] = Mathf.Max(biggest[i], totalDamageDealt);
        }

        public override void CompPostPostRemoved()
        {
            if (gone) return;
            gone = true;
            Pawn p = Pawn;
            if (p == null || p.Dead || !p.Spawned) return;
            MapComponent_ManaCast clock = p.Map.GetComponent<MapComponent_ManaCast>();
            var d = new List<DamageDef>(defs);
            var t = new List<float>(totals);
            var b = new List<float>(biggest);
            float factor = Props.factor;
            VfxDef fx = Props.fx;
            Thing by = instigator;
            int lv = level;
            float sc = scale;
            // A tick later: not while the game is taking the hediff off.
            System.Action boom = () =>
            {
                if (p.Dead || !p.Spawned) return;
                if (fx != null) VfxPlayer.Play(fx, p.Map, p.DrawPos, 0f, sc, lv);
                for (int i = 0; i < d.Count; i++)
                {
                    float left = t[i] * factor, blow = Mathf.Max(1f, b[i] * factor);
                    for (int n = 0; left > 0.5f && n < 20 && !p.Dead; n++)
                    {
                        float now = Mathf.Min(blow, left);
                        using (SpellHarm.Begin()) p.TakeDamage(new DamageInfo(d[i], now, 0f, -1f, by));
                        left -= now;
                    }
                }
            };
            if (clock != null) clock.After(1, boom);
            else boom();
        }

        public override void CompExposeData()
        {
            Scribe_References.Look(ref instigator, "moBy");
            Scribe_Values.Look(ref level, "moLevel", 1);
            Scribe_Values.Look(ref scale, "moScale", 1f);
            Scribe_Collections.Look(ref defs, "moDefs", LookMode.Def);
            Scribe_Collections.Look(ref totals, "moTotals", LookMode.Value);
            Scribe_Collections.Look(ref biggest, "moBiggest", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (defs == null) defs = new List<DamageDef>();
                if (totals == null) totals = new List<float>();
                if (biggest == null) biggest = new List<float>();
                // A Def gone since the save takes its count with it.
                for (int i = defs.Count - 1; i >= 0; i--)
                    if (defs[i] == null || i >= totals.Count || i >= biggest.Count) { defs.RemoveAt(i); if (i < totals.Count) totals.RemoveAt(i); if (i < biggest.Count) biggest.RemoveAt(i); }
            }
        }
    }

    /// <summary>
    /// AN ECHO on a mage: the next &lt;casts&gt; spells they cast happen twice, the second &lt;delay&gt; seconds after the
    /// first, at the same spot, as if thrown again (no circle, no cost). Not a held spell, which needs holding.
    /// </summary>
    public class HediffCompProperties_Echo : HediffCompProperties
    {
        public int casts = 1;
        public float delay = 1f;

        public HediffCompProperties_Echo() { compClass = typeof(HediffComp_Echo); }
    }

    public class HediffComp_Echo : HediffComp
    {
        public int left = -1;
        private int laid = -1;     // the tick it was laid: the cast that laid it is not one it echoes

        private HediffCompProperties_Echo Props => (HediffCompProperties_Echo)props;

        public override void CompPostPostAdd(DamageInfo? dinfo) => laid = Find.TickManager.TicksGame;

        public override bool CompShouldRemove => left == 0;

        public override string CompLabelInBracketsExtra => Left.ToString();

        private int Left => left < 0 ? Props.casts : left;

        /// <summary>A spell was just let go by the bearer: if an echo is left, it happens again a little later.</summary>
        internal static void Heard(SpellRun run)
        {
            Pawn caster = run.caster;
            if (run.echo || run.source != null || run.Cast.Held || caster == null) return;
            List<Hediff> hediffs = caster.health?.hediffSet?.hediffs;
            if (hediffs == null) return;
            for (int i = 0; i < hediffs.Count; i++)
            {
                HediffComp_Echo echo = hediffs[i].TryGetComp<HediffComp_Echo>();
                if (echo == null || echo.Left <= 0 || echo.laid == Find.TickManager.TicksGame) continue;
                echo.left = echo.Left - 1;
                Again(run, Mathf.RoundToInt(echo.Props.delay * 60f), 1f);
                return;
            }
        }

        /// <summary>A spell its caster has MASTERED with an echo (<see cref="SpellLevels"/>): it happens again a second later, weaker.</summary>
        internal static void Mastered(SpellRun run)
        {
            if (run.echo || run.source != null || run.Cast.Held || run.caster == null) return;
            float strength = run.Passive(PassiveStat.Echo) / 100f;
            if (strength > 0f) Again(run, 60, strength);
        }

        /// <summary>The same spell thrown again from its caster at the same spot, that many ticks later (no circle, no cost), at that share of its strength.</summary>
        private static void Again(SpellRun run, int ticks, float strength)
        {
            Pawn caster = run.caster;
            var again = new SpellRun
            {
                caster = caster,
                spell = run.spell,
                level = run.level,
                potency = run.potency * strength,
                damage = run.damage * strength,
                rangeFactor = run.rangeFactor,
                target = run.target,
                lineEnd = run.lineEnd,
                source = caster,
                echo = true,
            };
            run.Later(Mathf.Max(1, ticks), () =>
            {
                if (caster.Spawned && !caster.Dead && caster.Map == run.map) again.Throw();
            });
        }

        public override void CompExposeData()
        {
            Scribe_Values.Look(ref left, "moEchoes", -1);
        }
    }

    /// <summary>
    /// BORROWED FROM ONE'S FUTURE: while it lasts the bearer's skills are higher (`skillLevels`, and `perLevel` more a
    /// spell level above the first; `bestOnly`: their best skill alone) and their core is `coreStages` stages on (lent:
    /// no spell points, no message). All of it is given back when it ends.
    /// </summary>
    public class HediffCompProperties_Borrowed : HediffCompProperties
    {
        public int skillLevels;
        public int perLevel;
        public bool bestOnly;
        public int coreStages;

        public HediffCompProperties_Borrowed() { compClass = typeof(HediffComp_Borrowed); }
    }

    public class HediffComp_Borrowed : HediffComp, ISpellScaled
    {
        private Dictionary<SkillDef, int> raised = new Dictionary<SkillDef, int>();
        private float lentHours;
        private bool applied;

        private HediffCompProperties_Borrowed Props => (HediffCompProperties_Borrowed)props;

        public void Scale(SpellRun run)
        {
            if (applied) return;
            applied = true;
            Pawn p = Pawn;
            int n = Props.skillLevels + Props.perLevel * Mathf.Max(0, run.level - 1);
            if (n > 0 && p.skills != null)
            {
                IEnumerable<SkillRecord> which = p.skills.skills.Where(sk => !sk.TotallyDisabled);
                if (Props.bestOnly) which = which.OrderByDescending(sk => sk.levelInt).Take(1);
                foreach (SkillRecord sk in which.ToList())
                {
                    int add = Mathf.Min(n, SkillRecord.MaxLevel - sk.levelInt);
                    if (add <= 0) continue;
                    sk.levelInt += add;
                    raised[sk.def] = add;
                }
            }
            if (Props.coreStages > 0) lentHours = p.TryGetComp<Core.CompManaCore>()?.LendStages(Props.coreStages) ?? 0f;
        }

        public override void CompPostPostRemoved()
        {
            Pawn p = Pawn;
            if (p?.skills != null)
                foreach (KeyValuePair<SkillDef, int> kv in raised)
                {
                    SkillRecord sk = p.skills.GetSkill(kv.Key);
                    if (sk != null) sk.levelInt = Mathf.Max(0, sk.levelInt - kv.Value);
                }
            raised.Clear();
            if (lentHours > 0f) p?.TryGetComp<Core.CompManaCore>()?.TakeBackStages(lentHours);
            lentHours = 0f;
        }

        public override void CompExposeData()
        {
            Scribe_Collections.Look(ref raised, "moRaised", LookMode.Def, LookMode.Value);
            Scribe_Values.Look(ref lentHours, "moLentHours");
            Scribe_Values.Look(ref applied, "moApplied");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && raised == null) raised = new Dictionary<SkillDef, int>();
        }
    }

    /// <summary>
    /// STASIS: while the hediff lasts, nothing about its bearer moves on. Every other hediff that is not a wound stays
    /// at the severity it had (infection, disease, toxic buildup, blood loss), and food and rest stay where they were.
    /// (Bleeding, harm and the rest are the hediff's own stages and ward.)
    /// </summary>
    public class HediffCompProperties_Stasis : HediffCompProperties
    {
        public HediffCompProperties_Stasis() { compClass = typeof(HediffComp_Stasis); }
    }

    public class HediffComp_Stasis : HediffComp
    {
        private readonly Dictionary<int, float> held = new Dictionary<int, float>();
        private float food = -1f, rest = -1f;

        public override void CompPostPostAdd(DamageInfo? dinfo) => Snapshot();

        private void Snapshot()
        {
            Pawn p = Pawn;
            if (p == null) return;
            foreach (Hediff h in p.health.hediffSet.hediffs)
                if (Holds(h)) held[h.loadID] = h.Severity;
            food = p.needs?.food?.CurLevel ?? -1f;
            rest = p.needs?.rest?.CurLevel ?? -1f;
        }

        private bool Holds(Hediff h) => h != parent && !(h is Hediff_Injury) && !(h is Hediff_MissingPart) && h.def.isBad;

        public override void CompPostTick(ref float severityAdjustment)
        {
            Pawn p = Pawn;
            if (p == null || !p.Spawned || !p.IsHashIntervalTick(5)) return;
            if (held.Count == 0 && food < 0f && rest < 0f) Snapshot();
            foreach (Hediff h in p.health.hediffSet.hediffs)
            {
                if (!Holds(h)) continue;
                if (!held.TryGetValue(h.loadID, out float was)) { held[h.loadID] = h.Severity; continue; }
                if (h.Severity > was) h.Severity = was;
            }
            if (food >= 0f && p.needs?.food != null && p.needs.food.CurLevel < food) p.needs.food.CurLevel = food;
            if (rest >= 0f && p.needs?.rest != null && p.needs.rest.CurLevel < rest) p.needs.rest.CurLevel = rest;
        }
    }

    /// <summary>
    /// QUICKER MAGIC while the hediff lasts: the bearer's spells take &lt;castTime&gt; times as long to cast and their
    /// cooldowns &lt;cooldown&gt; times as long (a mantle of lightning, a quickened mind). With &lt;perSeverity&gt; the
    /// factors are raised to the hediff's severity (a stage a spell level: 0.9 at level 1, 0.81 at level 2...).
    /// </summary>
    public class HediffCompProperties_CastSpeed : HediffCompProperties
    {
        public float castTime = 1f;
        public float cooldown = 1f;
        public bool perSeverity;

        public HediffCompProperties_CastSpeed() { compClass = typeof(HediffComp_CastSpeed); }
    }

    public class HediffComp_CastSpeed : HediffComp
    {
        public HediffCompProperties_CastSpeed Props => (HediffCompProperties_CastSpeed)props;

        /// <summary>The product of every such hediff on the pawn: of their cast times, or of their cooldowns.</summary>
        public static float Factor(Pawn pawn, bool cooldown)
        {
            List<Hediff> hediffs = pawn?.health?.hediffSet?.hediffs;
            if (hediffs == null) return 1f;
            float f = 1f;
            for (int i = 0; i < hediffs.Count; i++)
            {
                if (!(hediffs[i] is HediffWithComps h) || h.comps == null) continue;
                for (int k = 0; k < h.comps.Count; k++)
                {
                    if (!(h.comps[k] is HediffComp_CastSpeed c)) continue;
                    float v = cooldown ? c.Props.cooldown : c.Props.castTime;
                    f *= c.Props.perSeverity ? Mathf.Pow(v, Mathf.Max(0f, h.Severity)) : v;
                }
            }
            return Mathf.Max(0.05f, f);
        }
    }

    /// <summary>
    /// The caster's mana core is pushed &lt;stages&gt; stages on, for good, as if they had sat for it (its spell points and
    /// its message come with it). With &lt;at&gt;Target&lt;/at&gt; on a spell cast on someone, theirs.
    /// </summary>
    public class SpellEffect_CoreStage : SpellEffect
    {
        public int stages = 1;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn who = at == SpellAnchor.Target && run.Cast.aim == SpellAim.Thing && Struck(run, moment) is Pawn p ? p : run.caster;
            who?.TryGetComp<Core.CompManaCore>()?.PushStages(stages);
        }
    }
}
