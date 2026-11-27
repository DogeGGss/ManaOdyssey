using System;
using System.Collections.Generic;
using System.Linq;
using ManaOdyssey.Core;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace ManaOdyssey
{
    /// <summary>
    /// DEATH (2026-11-13), the primordial affinity of the dead raised and of the souls they leave. The user's three
    /// gimmicks are here: ARISE (someone the mage killed stands up as their soldier), SOULS (every death near the mage
    /// leaves one; they pay for the great spells) and ANKHSERAM'S CURSE (heavy use builds a curse that a mental break
    /// can let out); and the SHADOW KEEP (CompDeathMagic: a safe place for the risen, where they heal). Every number is
    /// a placeholder of mine.
    /// </summary>
    public static class DeathMagic
    {
        public const string Key = "Death";
        /// <summary>How near a Death mage a death has to be for its soul to come to them, in cells.</summary>
        public const float SoulReach = 12f;

        private static HediffDef risen, curse;
        private static HashSet<HediffDef> reaperForms;
        private static DamageDef damage;
        public static HediffDef RisenDef => risen ?? (risen = DefDatabase<HediffDef>.GetNamedSilentFail("MO_Death_Risen"));
        public static HediffDef CurseDef => curse ?? (curse = DefDatabase<HediffDef>.GetNamedSilentFail("MO_Death_Curse"));
        public static DamageDef Damage => damage ?? (damage = DefDatabase<DamageDef>.GetNamedSilentFail("MO_Death") ?? DamageDefOf.Blunt);

        /// <summary>Death or one of its divergents (Monarch, Pestilence, Duat): the same magic in every rule here.</summary>
        public static bool IsDeath(string affinity) => affinity == Key || (affinity != null && AffinityVariantDef.Named(affinity)?.parent == Key);

        /// <summary>The first of Death's family a mage casts in, or null: whose colours their souls, keep and curse wear.</summary>
        public static string FamilyOf(Pawn p)
        {
            CompManaCore core = p?.TryGetComp<CompManaCore>();
            if (core == null || !core.IsMage) return null;
            foreach (string k in core.AttunedAffinities) if (IsDeath(k)) return k;
            return null;
        }

        public static bool IsDeathMage(Pawn p) => FamilyOf(p) != null;

        /// <summary>An effect in the colours of <paramref name="affinity"/> (a divergent's copy, MO_Monarch_Sink), else Death's.</summary>
        public static VfxDef Fx(string name, string affinity = null) =>
            (affinity != null && affinity != Key ? DefDatabase<VfxDef>.GetNamedSilentFail("MO_" + affinity + "_" + name) : null)
            ?? DefDatabase<VfxDef>.GetNamedSilentFail("MO_Death_" + name);

        /// <summary>What the risen of <paramref name="affinity"/>'s spells wear (a divergent's copy, in its colours), else Death's.</summary>
        public static HediffDef RisenFor(string affinity) =>
            (affinity != null && affinity != Key ? DefDatabase<HediffDef>.GetNamedSilentFail("MO_" + affinity + "_Risen") : null) ?? RisenDef;

        // A number of a divergent's set rules (Monarch's soldiers, Duat's curse); none for Death and every other affinity.
        private static float Rule(string affinity, string key, float none) =>
            affinity == null || affinity == Key ? none : AffinityVariantDef.Named(affinity)?.SetNumber(key, none) ?? none;

        /// <summary>Souls a mage can hold: ten, and five more a stage of their core.</summary>
        public static int SoulCap(Pawn p) => ManaOdysseySettings.Current.soulCapBase + ManaOdysseySettings.Current.soulCapPerStage * (p?.TryGetComp<CompManaCore>()?.Stage ?? 0);

        /// <summary>Soldiers a mage can keep (on the field and in the keep): two, and one more every three stages; MONARCH twice that;
        /// plus what their Arise spell is given as Kept (tree passives, its level 5 mastery).</summary>
        public static int SoldierCap(Pawn p)
        {
            CompManaCore core = p?.TryGetComp<CompManaCore>();
            float times = 1f, kept = 0f;
            if (core != null && core.IsMage)
                foreach (string k in core.AttunedAffinities)
                {
                    if (!IsDeath(k)) continue;
                    times = Mathf.Max(times, Rule(k, "soldiers", 1f));
                    SpellDef arise = DefDatabase<SpellDef>.GetNamedSilentFail("MO_Spell_" + k + "_Arise");
                    if (arise != null) kept = Mathf.Max(kept, core.SpellBonus(arise, PassiveStat.Kept));
                }
            // the tree's soldiers are multiplied too (2026-11-20, the user: Monarch's tree "gives x4 more as well")
            return Mathf.RoundToInt((ManaOdysseySettings.Current.soldierCapBase + (core?.Stage ?? 0) / 3) * times * MagicStatDefOf.Of(p, MagicStatDefOf.MO_SummonPower)) + Mathf.RoundToInt(kept * times);
        }

        /// <summary>DUAT: one of its spells as much stronger as the mage's curse is high (half again at a full curse).</summary>
        public static float CursePower(Pawn p, SpellDef spell)
        {
            float k = Rule(spell?.affinity, "cursePower", 0f);
            if (k <= 0f || CurseDef == null) return 1f;
            return 1f + k * (p?.health?.hediffSet?.GetFirstHediffOfDef(CurseDef)?.Severity ?? 0f);
        }

        /// <summary>One of the risen, of Death or a divergent (whatever hediff carries the Risen comp), or null.</summary>
        public static HediffComp_Risen RisenOf(Pawn p)
        {
            List<Hediff> hs = p?.health?.hediffSet?.hediffs;
            if (hs == null) return null;
            for (int i = 0; i < hs.Count; i++)
            {
                HediffComp_Risen r = hs[i].TryGetComp<HediffComp_Risen>();
                if (r != null) return r;
            }
            return null;
        }

        // Reaper's Form, Death's and its divergents' copies: a life taken in it is two souls.
        private static bool InReaperForm(Pawn p)
        {
            if (reaperForms == null)
                reaperForms = new HashSet<HediffDef>(DefDatabase<HediffDef>.AllDefsListForReading.Where(d =>
                    d.defName.StartsWith("MO_", StringComparison.Ordinal) && d.defName.EndsWith("_ReaperForm", StringComparison.Ordinal)));
            List<Hediff> hs = p.health.hediffSet.hediffs;
            for (int i = 0; i < hs.Count; i++) if (reaperForms.Contains(hs[i].def)) return true;
            return false;
        }

        private static MapComponent_ManaCast Clock(Map map) => map?.GetComponent<MapComponent_ManaCast>();

        // ── Deaths ────────────────────────────────────────────────────────────

        /// <summary>
        /// Every pawn's death passes here (CompManaWarded, which every pawn has). A bound soldier who dies is gone, body
        /// and all; any other death near a Death mage gives them its soul; whoever a Death mage killed, they remember
        /// (Arise).
        /// </summary>
        public static void Died(Pawn dead, Map map, DamageInfo? dinfo)
        {
            if (dead == null) return;
            // A Death mage's own death: their bound soldiers FALL with them, on the field, in a caravan and in the Shadow Keep
            // (the user, 2026-11-24: "make them fall"; they stood on as the colony's, nobody's soldiers, and those in the
            // keep were shut in the body).
            CompDeathMagic own = CompDeathMagic.Of(dead);
            if (own != null && own.SoldierCount > 0) own.FallAll(dead);
            if (map == null) return;
            ManaDomain.Died(dead, map);
            HediffComp_Risen r = RisenOf(dead);
            if (r != null)
            {
                CompDeathMagic.Of(r.master)?.Lost(dead);
                if (r.bound) Vanish(dead, map, FamilyOf(r.master));
                return;
            }
            // No one behind the death itself (bled out, burnt): the last to hurt them within a day killed them.
            Pawn killer = dinfo?.Instigator as Pawn;
            if (killer == null && dead.TryGetComp<CompManaWarded>() is CompManaWarded w && w.harmedBy != null
                && Find.TickManager.TicksGame - w.harmedAt < GenDate.TicksPerDay) killer = w.harmedBy;
            if (killer != null && (IsDeathMage(killer) || Artefacts.Artefact.ArmyOf(killer) != null)) CompDeathMagic.Of(killer)?.Killed(dead);
            IntVec3 at = dead.PositionHeld;
            bool taken = false;
            IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (p == dead || p.Dead || !p.Position.InHorDistOf(at, SoulReach) || !IsDeathMage(p)) continue;
                CompDeathMagic d = CompDeathMagic.Of(p);
                if (d == null) continue;
                d.AddSouls(p == killer && InReaperForm(p) ? 2 : 1);
                SoulTo(map, at.ToVector3Shifted(), p);
                taken = true;
            }
            if (taken) MapComponent_DeathMagic.Of(map)?.Harvest(dead);
        }

        /// <summary>A soul flying to the mage who takes it.</summary>
        public static void SoulTo(Map map, Vector3 from, Pawn to)
        {
            if (to == null || !to.Spawned) return;
            VfxDef fx = Fx("SoulWisp", FamilyOf(to));
            if (fx == null) return;
            Vector3 end = to.DrawPos;
            float seconds = Mathf.Clamp((end - from).magnitude / 14f, 0.3f, 1.4f);
            // It loops while it flies: let go of it as it arrives, or it hangs there for good.
            VfxPlayer.PlayTravel(fx, map, from, end, seconds, 1f, 1, 0, VfxPlayer.Bend(from, end, Rand.Range(-0.25f, 0.25f), 0.5f)).ReleaseAt(seconds);
        }

        /// <summary>A body that must not stay: taken away a tick later (never inside the death that made it).</summary>
        public static void Vanish(Pawn dead, Map map, string affinity = null)
        {
            Clock(map)?.After(1, () =>
            {
                Corpse c = dead.Corpse;
                if (c != null && !c.Destroyed)
                {
                    VfxDef fx = Fx("Sink", affinity);
                    if (fx != null && c.Spawned) VfxPlayer.Play(fx, c.Map, c.DrawPos);
                    c.Destroy();
                }
            });
        }

        // ── Casting ───────────────────────────────────────────────────────────

        /// <summary>Why a Death spell cannot be cast now (souls it costs, soldiers it would raise), or null.</summary>
        public static string CannotCast(Pawn caster, SpellDef spell)
        {
            SpellCast c = spell?.cast;
            if (c == null) return null;
            if (c.souls <= 0 && !IsDeath(spell.affinity)) return null;
            CompDeathMagic d = CompDeathMagic.Of(caster);
            int have = d?.souls ?? 0;
            if (c.souls > 0 && have < c.souls) return "MO_Cast_NoSouls".Translate(c.souls.Named("NEED"), have.Named("HAVE"));
            if (c.effects == null) return null;
            foreach (SpellEffect e in c.effects)
            {
                if (e is SpellEffect_SoulBurst && have <= 0) return "MO_Cast_NoSouls".Translate(1.Named("NEED"), have.Named("HAVE"));
                if (e is SpellEffect_Harvest harvest && harvest.Refusal(caster, spell) is string no) return no;
                if (e is SpellEffect_Raise raise && raise.bound && d != null && d.SoldierCount >= SoldierCap(caster))
                    return "MO_Cast_TooManySoldiers".Translate(SoldierCap(caster).Named("CAP"));
            }
            return null;
        }

        /// <summary>A Death spell let go (CompManaCore.Notify_SpellCast): its souls are paid, the curse grows.</summary>
        public static void Cast(Pawn caster, SpellDef spell)
        {
            if (caster == null || spell?.cast == null) return;
            if (spell.cast.souls > 0) CompDeathMagic.Of(caster)?.SpendSouls(spell.cast.souls);
            // The spell price softens what each cast lays on; Ankhseram's own full curse (SpellEffect_DeathWave) is not softened.
            if (IsDeath(spell.affinity)) AddCurse(caster, CurseFor(spell.tier) * Rule(spell.affinity, "curse", 1f) * Core.MagicStatDefOf.Of(caster, Core.MagicStatDefOf.MO_SpellPrice));
        }

        // A spell's weight on the curse, by its tier: Novice to God.
        private static readonly float[] CurseByTier = { 0.01f, 0.02f, 0.03f, 0.05f, 0.07f, 0.1f, 0.2f };
        private static float CurseFor(SpellTier tier) => CurseByTier[Mathf.Clamp((int)tier, 0, CurseByTier.Length - 1)] * ManaOdysseySettings.Current.curseRate;

        public static void AddCurse(Pawn p, float amount)
        {
            HediffDef def = CurseDef;
            if (def == null || p?.health == null || p.Dead || amount <= 0f) return;
            Hediff h = p.health.hediffSet.GetFirstHediffOfDef(def);
            if (h == null)
            {
                h = HediffMaker.MakeHediff(def, p);
                h.Severity = amount;
                p.health.AddHediff(h);
            }
            else h.Severity = Mathf.Min(def.maxSeverity, h.Severity + amount);
        }

        /// <summary>
        /// A WAVE OF DEATH round a spot: everything that lives within the radius dies, the nearest first, the edge
        /// <paramref name="spread"/> seconds later; the plants with it. Spared: <paramref name="spare"/> (the mage) and the
        /// risen, who do not live. Ankhseram, and the curse breaking out of a mage.
        /// </summary>
        public static void Wave(Map map, IntVec3 center, float radius, float spread, Pawn spare)
        {
            if (map == null || !center.InBounds(map)) return;
            radius = Mathf.Min(radius, GenRadial.MaxRadialPatternRadius - 1f);
            MapComponent_ManaCast clock = Clock(map);
            int rings = Mathf.CeilToInt(radius);
            for (int k = 0; k < rings; k++)
            {
                float r0 = k, r1 = Mathf.Min(radius, k + 1);
                int delay = Mathf.RoundToInt(spread * 60f * k / Mathf.Max(1f, radius));
                void Ring()
                {
                    var dying = new List<Thing>();
                    foreach (IntVec3 c in GenRadial.RadialCellsAround(center, r1, true))
                    {
                        if (!c.InBounds(map)) continue;
                        float d = c.DistanceTo(center);
                        if (d < r0 && k > 0) continue;
                        List<Thing> here = c.GetThingList(map);
                        for (int i = 0; i < here.Count; i++)
                        {
                            Thing t = here[i];
                            if (t is Pawn p && p != spare && !p.Dead && p.RaceProps.IsFlesh && RisenOf(p) == null) dying.Add(p);
                            else if (t is Plant) dying.Add(t);
                        }
                    }
                    foreach (Thing t in dying)
                    {
                        if (t.Destroyed || !t.Spawned) continue;
                        if (t is Pawn p) p.Kill(new DamageInfo(Damage, 9999f, 0f, -1f, spare));
                        else t.Kill();
                    }
                }
                if (clock == null || delay <= 0) Ring();
                else clock.After(delay, Ring);
            }
        }

        /// <summary>The curse breaking out of a mage on its own, ten cells round them (HediffComp_Curse).</summary>
        public static void BreakOut(Pawn mage)
        {
            if (mage?.Map == null) return;
            VfxDef fx = Fx("CurseWave", FamilyOf(mage));
            if (fx != null) VfxPlayer.Play(fx, mage.Map, mage.DrawPos);
            Map map = mage.Map;
            IntVec3 at = mage.Position;
            Clock(map)?.After(18, () => Wave(map, at, 10f, 1.6f, mage));
            Messages.Message("MO_Curse_BreaksOut".Translate(mage.LabelShortCap.Named("PAWN")), mage, MessageTypeDefOf.ThreatBig);
        }

        // ── The Shadow Keep ───────────────────────────────────────────────────

        /// <summary>A soldier taken into their mage's shadow: they sink, and are gone at 0.6 s.</summary>
        public static void Store(Pawn mage, Pawn soldier, CompDeathMagic army = null)
        {
            CompDeathMagic d = army ?? CompDeathMagic.Of(mage);
            if (d == null || soldier == null || !soldier.Spawned || soldier.Dead || !d.IsSoldier(soldier)) return;
            Map map = soldier.Map;
            VfxDef fx = Fx("Sink", FamilyOf(mage));
            if (fx != null) VfxPlayer.Play(fx, map, soldier.DrawPos);
            Clock(map)?.After(36, () =>
            {
                if (!soldier.Spawned || soldier.Dead || soldier.Map != map) return;
                soldier.jobs?.StopAll();
                if (soldier.drafter != null) soldier.drafter.Drafted = false;
                soldier.DeSpawn();
                if (!d.Keep.TryAdd(soldier)) GenSpawn.Spawn(soldier, soldier.PositionHeld.IsValid ? soldier.PositionHeld : mage.Position, map);
                else Rest(soldier);
            });
        }

        /// <summary>A soldier in the keep is given a job with a line of its own (the game's idle job errors when asked).</summary>
        internal static void Rest(Pawn p)
        {
            if (p?.jobs != null && !p.Spawned && !p.Dead && p.CurJobDef != ManaDefOf.MO_InShadowKeep)
                p.jobs.StartJob(JobMaker.MakeJob(ManaDefOf.MO_InShadowKeep), JobCondition.InterruptForced);
        }

        /// <summary>
        /// A soldier let go for good from the Shadow Keep (2026-11-17, the user: "in the shadow keep you can delete a pawn, cuz
        /// right now there is no way to cancel a rise"): out of the keep and the soldiers, given back to the faction they had
        /// (none for one of the colony's), and gone, body and all, as a bound soldier who falls is.
        /// </summary>
        public static void Dismiss(Pawn mage, Pawn soldier, CompDeathMagic army = null)
        {
            CompDeathMagic d = army ?? CompDeathMagic.Of(mage);
            if (d == null || soldier == null || soldier.Destroyed) return;
            d.coming.Remove(soldier);
            d.Lost(soldier);
            HediffComp_Risen r = RisenOf(soldier);
            Faction to = HediffComp_Risen.BackTo(soldier, r?.was);
            if (soldier.Faction != to) soldier.SetFaction(to);
            // on the road (their mage died in a caravan): out of it first, or the caravan carries a destroyed pawn onto its next map
            RimWorld.Planet.CaravanUtility.GetCaravan(soldier)?.RemovePawn(soldier);
            soldier.Destroy();
        }

        /// <summary>A soldier called out of the keep beside their mage: they stand there at 0.7 s.</summary>
        public static bool Summon(Pawn mage, Pawn soldier, CompDeathMagic army = null)
        {
            CompDeathMagic d = army ?? CompDeathMagic.Of(mage);
            if (d == null || soldier == null || !mage.Spawned || !d.Keep.Contains(soldier) || d.coming.Contains(soldier)) return false;
            Map map = mage.Map;
            IntVec3 cell = CellFinder.StandableCellNear(mage.Position, map, 3f, c => c != mage.Position);
            if (!cell.IsValid) cell = mage.Position;
            VfxDef fx = Fx("Emerge", FamilyOf(mage));
            if (fx != null) VfxPlayer.Play(fx, map, cell.ToVector3Shifted());
            d.coming.Add(soldier);
            Clock(map)?.After(42, () =>
            {
                d.coming.Remove(soldier);
                if (!d.Keep.Contains(soldier) || !mage.Spawned) return;
                d.Keep.Remove(soldier);
                GenSpawn.Spawn(soldier, cell, map);
            });
            return true;
        }
    }

    /// <summary>
    /// What a Death mage carries: their SOULS, their SOLDIERS (the bound risen, on the field or in the keep), the
    /// SHADOW KEEP itself (a ThingOwner of the pawn's, so whoever is in it is saved with the mage and travels with them),
    /// and who they killed (Arise needs it). On every humanlike, added at startup; costs nothing for anyone else.
    /// </summary>
    public class CompDeathMagic : ThingComp, IThingHolder
    {
        public int souls;
        private ThingOwner<Pawn> keep;
        private List<Pawn> soldiers = new List<Pawn>();
        private List<int> killed = new List<int>();
        internal readonly HashSet<Pawn> coming = new HashSet<Pawn>();

        // Kept short: Arise is cast on a body still lying there, not on someone killed a year ago.
        private const int KilledKept = 120;
        // Healing in the keep: points a 250 ticks (a rare tick), so about 10 an hour.
        private const float KeepHealPoints = 1f;
        private static readonly SpellEffect_Heal mender = new SpellEffect_Heal { tend = true, bloodLoss = 1f };

        public static CompDeathMagic Of(Pawn p) => p?.TryGetComp<CompDeathMagic>();
        private Pawn Mage => parent as Pawn;

        public ThingOwner<Pawn> Keep => keep ?? (keep = new ThingOwner<Pawn>(this, false, LookMode.Deep));
        public ThingOwner GetDirectlyHeldThings() => Keep;
        public void GetChildHolders(List<IThingHolder> outChildren) => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());

        /// <summary>
        /// Their mage is dead: every bound soldier falls. One on a map a tick later (never inside the death that causes it),
        /// given back to the faction they had and gone, body and all; one in the keep or in a caravan is gone at once.
        /// </summary>
        public void FallAll(Pawn mage)
        {
            int n = 0;
            foreach (Pawn s in soldiers.ToList())
            {
                if (s == null || s.Dead || s.Destroyed) continue;
                n++;
                HediffComp_Risen r = DeathMagic.RisenOf(s);
                if (!s.Spawned || r == null) { DeathMagic.Dismiss(mage, s, this); continue; }
                MapComponent_ManaCast clock = s.Map.GetComponent<MapComponent_ManaCast>();
                if (clock != null) clock.After(1, r.FallNow);
                else r.FallNow();
            }
            if (n > 0 && mage.Faction == Faction.OfPlayer)
                Messages.Message("MO_Death_SoldiersFall".Translate(mage.LabelShortCap.Named("PAWN"), n.Named("N")), MessageTypeDefOf.NegativeEvent, false);
        }

        public int SoldierCount { get { soldiers.RemoveAll(p => p == null || p.Dead || p.Destroyed); return soldiers.Count; } }
        public IReadOnlyList<Pawn> Soldiers { get { soldiers.RemoveAll(p => p == null || p.Dead || p.Destroyed); return soldiers; } }
        public bool IsSoldier(Pawn p) => p != null && soldiers.Contains(p);

        public void AddSoldier(Pawn p)
        {
            if (p != null && !soldiers.Contains(p)) soldiers.Add(p);
        }

        /// <summary>A soldier died: gone from the list and from the keep.</summary>
        public void Lost(Pawn p)
        {
            soldiers.Remove(p);
            if (keep != null && keep.Contains(p)) keep.Remove(p);
        }

        public void AddSouls(int n)
        {
            int was = souls;
            souls = Mathf.Clamp(souls + n, 0, DeathMagic.SoulCap(Mage));
            // a soul taken said over the mage: the count was only in the inspect panel (the user saw "nothing happened")
            Pawn p = Mage;
            if (p != null && p.Spawned && n > 0)
                MoteMaker.ThrowText(p.DrawPos + new Vector3(0f, 0f, 0.6f), p.Map, souls > was
                    ? "MO_Death_SoulGained".Translate((souls - was).Named("N"), souls.Named("SOULS"), DeathMagic.SoulCap(p).Named("CAP")).ToString()
                    : "MO_Death_SoulsFull".Translate().ToString(), new Color(0.86f, 0.9f, 1f), 2.4f);
        }

        public void SpendSouls(int n) => souls = Mathf.Max(0, souls - n);

        public int TakeAllSouls()
        {
            int n = souls;
            souls = 0;
            return n;
        }

        public void Killed(Pawn victim)
        {
            if (victim == null) return;
            killed.Add(victim.thingIDNumber);
            if (killed.Count > KilledKept) killed.RemoveRange(0, killed.Count - KilledKept);
        }

        public bool HasKilled(Pawn victim) => victim != null && killed.Contains(victim.thingIDNumber);

        public override void CompTickInterval(int delta)
        {
            if (keep == null || keep.Count == 0 || !parent.IsHashIntervalTick(250, delta)) return;
            // The keep heals whoever is in it.
            for (int i = 0; i < keep.Count; i++)
            {
                Pawn p = keep[i];
                DeathMagic.Rest(p);     // also those stored before it existed
                if (p != null && !p.Dead && p.health.hediffSet.hediffs.Any(h => h is Hediff_Injury)) mender.HealOne(p, KeepHealPoints, 1f);
            }
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            Pawn p = Mage;
            if (p == null || !p.IsColonistPlayerControlled) yield break;
            if (DeathMagic.IsDeathMage(p)) yield return new Hud.Gizmo_Souls { mage = p };
            SpellDef keepSpell = Command_ShadowKeep.SpellOf(p.TryGetComp<CompManaCore>());
            if (keepSpell != null) yield return Command_ShadowKeep.For(p, keepSpell);
        }

        public override string CompInspectStringExtra()
        {
            if (souls <= 0 && SoldierCount == 0) return null;
            if (Mage == null) return "MO_Death_ArmyInspect".Translate(SoldierCount.Named("SOLDIERS"), (keep?.Count ?? 0).Named("KEPT"));
            return "MO_Death_Inspect".Translate(souls.Named("SOULS"), DeathMagic.SoulCap(Mage).Named("CAP"),
                SoldierCount.Named("SOLDIERS"), (keep?.Count ?? 0).Named("KEPT"));
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                soldiers.RemoveAll(p => p == null || p.Dead || p.Destroyed || p.Discarded);
                if (souls == 0 && soldiers.Count == 0 && killed.Count == 0 && (keep == null || keep.Count == 0)) return;
            }
            Scribe_Values.Look(ref souls, "moSouls");
            Scribe_Deep.Look(ref keep, "moKeep", this);
            Scribe_Collections.Look(ref soldiers, "moSoldiers", LookMode.Reference);
            Scribe_Collections.Look(ref killed, "moKilled", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (soldiers == null) soldiers = new List<Pawn>();
                soldiers.RemoveAll(p => p == null);
                if (killed == null) killed = new List<int>();
            }
        }
    }

    /// <summary>What the map remembers of Death: the bodies already harvested, and a Legion's night.</summary>
    public class MapComponent_DeathMagic : MapComponent
    {
        private HashSet<int> harvested = new HashSet<int>();
        public Pawn legionOf;
        public int legionUntil = -1;

        public MapComponent_DeathMagic(Map map) : base(map) { }

        public static MapComponent_DeathMagic Of(Map map) => map?.GetComponent<MapComponent_DeathMagic>();

        public bool Harvested(Pawn dead) => dead != null && harvested.Contains(dead.thingIDNumber);
        public void Harvest(Pawn dead) { if (dead != null) harvested.Add(dead.thingIDNumber); }

        public bool LegionNight => legionOf != null && Find.TickManager.TicksGame < legionUntil;

        public override void MapComponentTick()
        {
            if (legionOf == null || Find.TickManager.TicksGame % 60 != 7) return;
            if (!LegionNight || legionOf.Dead) { legionOf = null; legionUntil = -1; return; }
            // Until dawn whoever dies on the map stands up for the mage (as Legion raised the rest).
            foreach (Thing t in map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse).ToList())
            {
                if (!(t is Corpse c) || !SpellEffect_Raise.CanStand(c.InnerPawn)) continue;
                if (Find.TickManager.TicksGame - c.timeOfDeath > 120) continue;
                SpellEffect_Raise.RaiseOne(c, legionOf, false, legionUntil, null, DeathMagic.FamilyOf(legionOf));
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref harvested, "moHarvested", LookMode.Value);
            Scribe_References.Look(ref legionOf, "moLegionOf");
            Scribe_Values.Look(ref legionUntil, "moLegionUntil", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && harvested == null) harvested = new HashSet<int>();
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Effects
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// RAISE: the body aimed at stands up as one of the mage's, RISEN (MO_Death_Risen: no pain, no needs, no breaks,
    /// fights only). For <c>duration</c> seconds, then it falls dead again; or with <c>bound</c> for good, as a soldier
    /// the mage keeps (Arise). With <c>killedOnly</c> only someone the mage killed. A person, or a beast of a race
    /// that is given <see cref="RaceMagic.raisable"/>, not too rotten to stand.
    /// </summary>
    public class SpellEffect_Raise : SpellEffect
    {
        public float duration = 60f;
        public bool bound;
        public bool killedOnly;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            if (!(Struck(run, moment) is Corpse c) || run.caster == null) return;
            if (killedOnly && CompDeathMagic.Of(run.caster)?.HasKilled(c.InnerPawn) != true)
            {
                Messages.Message("MO_Raise_NotYours".Translate(c.InnerPawn.LabelShortCap.Named("PAWN")), c, MessageTypeDefOf.RejectInput, false);
                return;
            }
            int end = bound ? -1 : Find.TickManager.TicksGame + Mathf.RoundToInt(run.SummonTime(duration) * 60f);
            RaiseOne(c, run.caster, bound, end, null, run.spell?.affinity, Artefacts.Artefact.ArmyOf(run.caster, run.spell));
        }

        /// <summary>Every body stood up, with the mage it now fights for (a bridge makes a beast of another mod answer orders).</summary>
        public static event Action<Pawn, Pawn> Raised;

        /// <summary>Can this body be stood up at all: any creature of flesh, people and beasts alike (the user, 2026-11-16:
        /// "all creatures"), or one of a race that says so (RaceMagic.raisable: skeletons, slimes). Never a machine.</summary>
        public static bool CanStand(Pawn p) => p != null && (p.RaceProps.IsFlesh || RaceMagic.Of(p.def)?.raisable == true);

        /// <summary>Stands one body up for <paramref name="mage"/>, risen in <paramref name="affinity"/>'s colours. False when it
        /// cannot be (not a person nor a raisable race, too rotten).</summary>
        public static bool RaiseOne(Corpse c, Pawn mage, bool bound, int endTick, VfxDef fx, string affinity = null, CompDeathMagic army = null)
        {
            Pawn p = c?.InnerPawn;
            HediffDef risenDef = DeathMagic.RisenFor(affinity);
            if (p == null || !p.Dead || mage == null || !CanStand(p) || risenDef == null) return false;
            if (c.GetRotStage() == RotStage.Dessicated) return false;
            Map map = c.MapHeld;
            if (fx != null && map != null) VfxPlayer.Play(fx, map, c.DrawPos);
            if (!ResurrectionUtility.TryResurrect(p, new ResurrectionParams { gettingScarsChance = 0f, canKidnap = false, canTimeoutOrFlee = false, useAvoidGridSmart = true, canSteal = false, invisibleStun = false }))
                return false;
            Hediff sick = p.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.ResurrectionSickness);
            if (sick != null) p.health.RemoveHediff(sick);
            mender.HealOne(p, 9999f, 1f);
            Faction was = p.Faction;
            if (mage.Faction != null && p.Faction != mage.Faction)
            {
                p.GetLord()?.Notify_PawnLost(p, PawnLostCondition.ChangedFaction);
                if (p.guest?.HostFaction != null) p.guest.SetGuestStatus(null);
                p.SetFaction(mage.Faction);
            }
            if (mage.Faction != Faction.OfPlayer) mage.GetLord()?.AddPawn(p);
            else if (!p.RaceProps.Humanlike && p.drafter == null) p.drafter = new Pawn_DraftController(p);     // a risen beast can be drafted (SummonDraft)
            Hediff h = HediffMaker.MakeHediff(risenDef, p);
            HediffComp_Risen r = h.TryGetComp<HediffComp_Risen>();
            if (r != null) { r.master = mage; r.bound = bound; r.endTick = endTick; r.was = was; }
            p.health.AddHediff(h);
            if (bound) (army ?? CompDeathMagic.Of(mage))?.AddSoldier(p);
            p.jobs?.StopAll();
            try { Raised?.Invoke(p, mage); }
            catch (Exception e) { Log.ErrorOnce($"{ManaOdysseyMod.LogPrefix} a Raised listener threw: {e}", 0x4d4f5241); }
            return true;
        }

        private static readonly SpellEffect_Heal mender = new SpellEffect_Heal { tend = true, bloodLoss = 1f };
    }

    /// <summary>LEGION: every body on the map stands up for the mage until dawn; until then, whoever dies does too.</summary>
    public class SpellEffect_Legion : SpellEffect
    {
        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Map map = run.map;
            if (map == null || run.caster == null) return;
            int dayTick = GenLocalDate.DayTick(map), toDawn = (15000 - dayTick + 60000) % 60000;
            if (toDawn < 2500) toDawn += 60000;
            int until = Find.TickManager.TicksGame + toDawn;
            string affinity = run.spell?.affinity;
            VfxDef fx = DeathMagic.Fx("Rise", affinity);
            int raised = 0;
            foreach (Thing t in map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse).ToList())
                if (t is Corpse c && c.Spawned && SpellEffect_Raise.RaiseOne(c, run.caster, false, until, fx, affinity)) raised++;
            MapComponent_DeathMagic m = MapComponent_DeathMagic.Of(map);
            if (m != null) { m.legionOf = run.caster; m.legionUntil = until; }
            Messages.Message("MO_Legion_Rises".Translate(run.caster.LabelShortCap.Named("PAWN"), raised.Named("N")), run.caster, MessageTypeDefOf.NeutralEvent);
        }
    }

    /// <summary>ANKHSERAM: a sphere of death from the mage; everything that lives in it dies (DeathMagic.Wave). Then the
    /// mage's curse is full.</summary>
    public class SpellEffect_DeathWave : SpellEffect
    {
        public float radius = 20f;
        public float spread = 2.6f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            DeathMagic.Wave(run.map, PosOf(run, moment).ToIntVec3(), run.Size(radius), spread, run.caster);
            DeathMagic.AddCurse(run.caster, 1f);
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, aim.from, ctx.Size(radius));
    }

    /// <summary>REQUIEM: every enemy the mage can see within the radius is struck where they stand.</summary>
    public class SpellEffect_Requiem : SpellEffect
    {
        public float radius = 40f;
        public float damage = 45f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn caster = run.caster;
            if (caster == null || !caster.Spawned) return;
            float r = run.Size(radius), amount = run.Damage(damage);
            VfxDef fx = DeathMagic.Fx("Requiem_Hit", run.spell?.affinity);
            foreach (Pawn p in run.map.mapPawns.AllPawnsSpawned.ToList())
            {
                if (p.Dead || !run.IsEnemy(p) || !p.Position.InHorDistOf(caster.Position, r)) continue;
                if (!GenSight.LineOfSight(caster.Position, p.Position, run.map, true)) continue;
                if (fx != null) VfxPlayer.Play(fx, run.map, p.DrawPos);
                SpellEffect_Strike.Hit(run, p, DeathMagic.Damage, amount, 0f, 0f, 0f, 0f, null, AffinityOf(run));
            }
        }
    }

    /// <summary>SOUL HARVEST: the bodies within the radius not harvested yet each give the mage a soul; then the mage's souls
    /// are BURNT INTO MANA (the user, 2026-11-15), <c>mana</c> a soul times the spell's power, as many as fill them.</summary>
    public class SpellEffect_Harvest : SpellEffect
    {
        public float radius = 10f;
        /// <summary>Mana a soul burnt gives (x the spell's power).</summary>
        public float mana = 10f;

        private static readonly List<Thing> found = new List<Thing>();

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            Pawn caster = run.caster;
            CompDeathMagic d = CompDeathMagic.Of(caster);
            MapComponent_DeathMagic m = MapComponent_DeathMagic.Of(run.map);
            if (d == null || m == null || !caster.Spawned) return;
            SpellArea.Things(run, caster.Position, radius, found);
            int n = 0;
            foreach (Thing t in found)
            {
                if (!(t is Corpse c) || c.InnerPawn == null || m.Harvested(c.InnerPawn)) continue;
                m.Harvest(c.InnerPawn);
                DeathMagic.SoulTo(run.map, c.DrawPos, caster);
                n++;
            }
            if (n > 0) d.AddSouls(n);
            CompManaCast mc = caster.TryGetComp<CompManaCast>();
            float per = run.Power(mana);
            if (mc == null || per <= 0f || d.souls <= 0) return;
            int burn = Mathf.Min(d.souls, Mathf.CeilToInt((mc.MaxMana - mc.Mana) / per));
            if (burn <= 0) return;
            d.SpendSouls(burn);
            mc.SetMana(Mathf.Min(mc.MaxMana, mc.Mana + per * burn));
            MoteMaker.ThrowText(caster.DrawPos + new Vector3(0f, 0f, 0.6f), caster.Map,
                "MO_Death_SoulsBurnt".Translate(burn.Named("N"), Mathf.RoundToInt(per * burn).Named("MANA")).ToString(), new Color(0.6f, 0.82f, 1f), 2.4f);
        }

        /// <summary>Why it cannot be cast now: nothing to burn and nothing to take, or nothing to fill. Null when it can.</summary>
        public string Refusal(Pawn caster, SpellDef spell)
        {
            if (AnyNear(caster, spell)) return null;
            if ((CompDeathMagic.Of(caster)?.souls ?? 0) <= 0) return "MO_Cast_NoSoulsToBurn".Translate();
            CompManaCast mc = caster.TryGetComp<CompManaCast>();
            return mc != null && mc.Mana >= mc.MaxMana - 0.5f ? "MO_Cast_ManaFull".Translate() : null;
        }

        public override void DrawPreview(SpellContext ctx, SpellAimInfo aim) => ManaCastUtility.DrawArea(ctx, aim.from, ctx.Size(radius));

        /// <summary>A body in reach whose soul no one took yet (the dead near a Death mage give theirs at once, so a harvest
        /// is for bodies that fell out of reach or before): the spell is refused without one, not cast for nothing.</summary>
        public bool AnyNear(Pawn caster, SpellDef spell)
        {
            if (caster == null || !caster.Spawned) return false;
            MapComponent_DeathMagic m = MapComponent_DeathMagic.Of(caster.Map);
            float r = Mathf.Min(ManaCastUtility.ContextFor(caster, spell).Size(radius), GenRadial.MaxRadialPatternRadius - 1f);
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(caster.Position, caster.Map, r, true))
                if (t is Corpse c && c.InnerPawn != null && m?.Harvested(c.InnerPawn) != true) return true;
            return false;
        }
    }

    /// <summary>SOUL BURST: a burst whose strength is every soul the mage holds, all of them spent on it.</summary>
    public class SpellEffect_SoulBurst : SpellEffect_Burst
    {
        public float perSoul = 15f;

        public override void Apply(SpellRun run, SpellMoment moment)
        {
            int n = CompDeathMagic.Of(run.caster)?.TakeAllSouls() ?? 0;
            if (n <= 0) return;
            // shortcut: the shared Def's damage is raised for this one call (casts run one at a time), then put back
            float was = damage;
            damage = was + perSoul * n;
            if (damageDef == null) damageDef = DeathMagic.Damage;
            try { base.Apply(run, moment); }
            finally { damage = was; }
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Hediff comps
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>A hediff comp told who laid it when it is laid by a blow (SpellOnHit), as ISpellScaled is by a cast.</summary>
    public interface IHediffCaster
    {
        void SetCaster(Pawn caster);
    }

    public class HediffCompProperties_Risen : HediffCompProperties
    {
        public HediffCompProperties_Risen() { compClass = typeof(HediffComp_Risen); }
    }

    /// <summary>
    /// One of the risen: whose they are, and when a raising for a time runs out. The risen NEVER DIE AS THE MAGE'S
    /// (their hediff prevents death: a colonist's death would bring its letter and its mourning): when they go down, or
    /// their time is up, they FALL: given back to the faction they had (none, for one of the colony's own dead), then
    /// killed. A bound soldier who falls is gone, body and all (DeathMagic.Died).
    /// </summary>
    public class HediffComp_Risen : HediffComp
    {
        public Pawn master;
        public bool bound;
        public int endTick = -1;
        public Faction was;
        private bool falling;
        private int downSince = -1;     // not saved: a load starts the minute again

        public override void CompPostTickInterval(ref float severityAdjustment, int delta) => Watch();

        private void Watch()
        {
            Pawn p = Pawn;
            if (falling || p == null || p.Dead) return;
            int now = Find.TickManager.TicksGame;
            bool timeUp = !bound && endTick >= 0 && now >= endTick;
            // Down, they fall only when BEATEN (2026-11-17, the user: a healthy soldier crumbled; heatstroke had knocked him
            // out): badly hurt, or down a whole minute (legs gone, a brain struck). A spell's sleep or a bind passes.
            if (!p.Downed) downSince = -1;
            else if (downSince < 0) downSince = now;
            bool beaten = p.Downed && (p.health.summaryHealth.SummaryHealthPercent < 0.6f || now - downSince >= 3600);
            if (!timeUp && !beaten) return;
            falling = true;
            // not killed inside its own hediff's tick
            Map map = p.MapHeld;
            if (map?.GetComponent<MapComponent_ManaCast>() is MapComponent_ManaCast clock) clock.After(1, Fall);
            else Fall();
        }

        /// <summary>
        /// The faction one of the risen goes back to when they fall: the one they had, unless it is the colony's, gone, or
        /// one that cannot hold them (a person raised out of Anomaly's entities, a shambler: the game logs an error and the
        /// player saw them vanish with it, 2026-11-17). Then none.
        /// </summary>
        public static Faction BackTo(Pawn p, Faction was) =>
            was != null && was != Faction.OfPlayer && !was.defeated && (was.def.humanlikeFaction || !p.RaceProps.Humanlike) ? was : null;

        /// <summary>Falls now: what a blow that would kill one of the risen does instead (an execution).</summary>
        public void FallNow()
        {
            falling = true;
            Fall();
        }

        private void Fall()
        {
            Pawn p = Pawn;
            if (p == null || p.Dead) return;
            Faction to = BackTo(p, was);
            if (p.Faction != to)
            {
                p.GetLord()?.Notify_PawnLost(p, PawnLostCondition.ChangedFaction);
                p.SetFaction(to);
            }
            p.Kill(null);
        }

        public override string CompLabelInBracketsExtra
        {
            get
            {
                if (bound) return "MO_Risen_Bound".Translate();
                int left = endTick - Find.TickManager.TicksGame;
                return left > 0 ? left.ToStringSecondsFromTicks() : null;
            }
        }

        public override void CompExposeData()
        {
            Scribe_References.Look(ref master, "moMaster");
            Scribe_References.Look(ref was, "moWas");
            Scribe_Values.Look(ref bound, "moBound");
            Scribe_Values.Look(ref endTick, "moEnd", -1);
        }
    }

    public class HediffCompProperties_Execute : HediffCompProperties
    {
        /// <summary>Health share at or under which they die. Below 0: the hediff's severity is the threshold.</summary>
        public float threshold = -1f;
        public VfxDef fx;
        public HediffCompProperties_Execute() { compClass = typeof(HediffComp_Execute); }
    }

    /// <summary>
    /// AN EXECUTION waiting: the moment its bearer's health is at the threshold or under, they die (Reap, Grim Harvest,
    /// Death Sentence). Credited to whoever laid it, so Arise can raise them.
    /// </summary>
    public class HediffComp_Execute : HediffComp, ISpellScaled, IHediffCaster
    {
        public Pawn caster;
        private bool done;

        private HediffCompProperties_Execute Props => (HediffCompProperties_Execute)props;
        private float Threshold => Props.threshold >= 0f ? Props.threshold : parent.Severity;

        public void Scale(SpellRun run) => caster = run.caster;
        public void SetCaster(Pawn p) => caster = p;

        public override void CompPostPostAdd(DamageInfo? dinfo) => Check();
        public override void Notify_PawnPostApplyDamage(DamageInfo dinfo, float totalDamageDealt) => Check();
        public override void CompPostTickInterval(ref float severityAdjustment, int delta) { if (Pawn.IsHashIntervalTick(60, delta)) Check(); }

        private void Check()
        {
            Pawn p = Pawn;
            if (done || p == null || p.Dead || p.health.summaryHealth.SummaryHealthPercent > Threshold) return;
            done = true;
            Map map = p.MapHeld;
            Action kill = () =>
            {
                if (p.Dead) return;
                if (Props.fx != null && p.Spawned) VfxPlayer.Play(Props.fx, p.Map, p.DrawPos);
                HediffComp_Risen risen = DeathMagic.RisenOf(p);
                if (risen != null) risen.FallNow();
                else p.Kill(new DamageInfo(DeathMagic.Damage, 9999f, 0f, -1f, caster));
            };
            if (map?.GetComponent<MapComponent_ManaCast>() is MapComponent_ManaCast clock) clock.After(1, kill);
            else kill();
        }

        public override void CompExposeData()
        {
            Scribe_References.Look(ref caster, "moCaster");
            Scribe_Values.Look(ref done, "moDone");
        }
    }

    public class HediffCompProperties_Spread : HediffCompProperties
    {
        public float damage = 4f;
        public float interval = 2f;
        /// <summary>Cells it jumps, and seconds between two jumps.</summary>
        public float jump = 3f;
        public float jumpEvery = 4f;
        /// <summary>Times it can be passed on from whoever a spell laid it on: two neighbours cannot hand it back and forth forever.</summary>
        public int generations = 3;
        public HediffCompProperties_Spread() { compClass = typeof(HediffComp_Spread); }
    }

    /// <summary>CONTAGION: Death damage now and then, and a jump to an enemy of the caster near them who has not got it.</summary>
    public class HediffComp_Spread : HediffComp, ISpellScaled, IHediffCaster
    {
        public Pawn caster;
        public float damage = -1f;
        public int generation;
        private int nextHit, nextJump;

        // the first blow and the first jump wait their time (a jump at once ran through a whole crowd in a few ticks)
        public override void CompPostPostAdd(DamageInfo? dinfo)
        {
            int now = Find.TickManager.TicksGame;
            nextHit = now + Mathf.RoundToInt(Props.interval * 60f);
            nextJump = now + Mathf.RoundToInt(Props.jumpEvery * 60f);
        }

        private HediffCompProperties_Spread Props => (HediffCompProperties_Spread)props;

        // laid by a blow (Pestilence's plague): it spreads to the striker's enemies and its kills are theirs
        public void SetCaster(Pawn p) => caster = p;

        public void Scale(SpellRun run)
        {
            caster = run.caster;
            damage = run.Damage(Props.damage);
        }

        public override void CompPostTickInterval(ref float severityAdjustment, int delta)
        {
            Pawn p = Pawn;
            int now = Find.TickManager.TicksGame;
            if (p == null || p.Dead || !p.Spawned) return;
            if (now >= nextHit)
            {
                nextHit = now + Mathf.RoundToInt(Props.interval * 60f);
                float amount = damage > 0f ? damage : Props.damage;
                Map map = p.Map;
                Pawn by = caster;
                map.GetComponent<MapComponent_ManaCast>()?.After(1, () => { if (!p.Dead && p.Spawned) using (SpellHarm.Begin()) p.TakeDamage(new DamageInfo(DeathMagic.Damage, amount, 0f, -1f, by)); });
            }
            if (now >= nextJump && generation < Props.generations)
            {
                nextJump = now + Mathf.RoundToInt(Props.jumpEvery * 60f);
                Jump(p);
            }
        }

        private void Jump(Pawn from)
        {
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(from.Position, from.Map, Props.jump, true))
            {
                if (!(t is Pawn q) || q == from || q.Dead || q == caster || q.health.hediffSet.HasHediff(parent.def)) continue;
                if (caster != null ? !q.HostileTo(caster) : q.Faction != from.Faction) continue;
                if (!GenSight.LineOfSight(from.Position, q.Position, from.Map, true)) continue;
                Hediff h = HediffMaker.MakeHediff(parent.def, q);
                HediffComp_Spread s = h.TryGetComp<HediffComp_Spread>();
                if (s != null) { s.caster = caster; s.damage = damage; s.generation = generation + 1; }
                q.health.AddHediff(h);
                return;
            }
        }

        public override void CompExposeData()
        {
            Scribe_References.Look(ref caster, "moCaster");
            Scribe_Values.Look(ref damage, "moDamage", -1f);
            Scribe_Values.Look(ref generation, "moGeneration");
            Scribe_Values.Look(ref nextHit, "moNextHit");
            Scribe_Values.Look(ref nextJump, "moNextJump");
        }
    }

    public class HediffCompProperties_SoulCage : HediffCompProperties
    {
        public int souls = 2;
        public HediffCompProperties_SoulCage() { compClass = typeof(HediffComp_SoulCage); }
    }

    /// <summary>SOUL CAGE: whoever dies in it gives their soul to the caster, twice over, and leaves no body.</summary>
    public class HediffComp_SoulCage : HediffComp, ISpellScaled
    {
        public Pawn caster;

        public void Scale(SpellRun run) => caster = run.caster;

        public override void Notify_PawnDied(DamageInfo? dinfo, Hediff culprit = null)
        {
            Pawn p = Pawn;
            Map map = p?.MapHeld;
            if (map == null) return;
            if (caster != null && !caster.Dead)
            {
                CompDeathMagic.Of(caster)?.AddSouls(((HediffCompProperties_SoulCage)props).souls);
                if (caster.Spawned && caster.Map == map) DeathMagic.SoulTo(map, p.PositionHeld.ToVector3Shifted(), caster);
            }
            MapComponent_DeathMagic.Of(map)?.Harvest(p);
            DeathMagic.Vanish(p, map);
        }

        public override void CompExposeData() => Scribe_References.Look(ref caster, "moCaster");
    }

    public class HediffCompProperties_Wither : HediffCompProperties
    {
        public float radius = 1.5f;
        /// <summary>Only from this severity on (the curse withers once it is heavy).</summary>
        public float minSeverity;
        public HediffCompProperties_Wither() { compClass = typeof(HediffComp_Wither); }
    }

    /// <summary>The plants die where its bearer walks (Lich Form, a heavy curse).</summary>
    public class HediffComp_Wither : HediffComp
    {
        private HediffCompProperties_Wither Props => (HediffCompProperties_Wither)props;

        public override void CompPostTickInterval(ref float severityAdjustment, int delta)
        {
            Pawn p = Pawn;
            if (p == null || !p.Spawned || !p.IsHashIntervalTick(90, delta) || parent.Severity < Props.minSeverity) return;
            Map map = p.Map;
            IntVec3 at = p.Position;
            map.GetComponent<MapComponent_ManaCast>()?.After(1, () =>
            {
                foreach (IntVec3 c in GenRadial.RadialCellsAround(at, Props.radius, true))
                    if (c.InBounds(map) && c.GetPlant(map) is Plant plant && !plant.Destroyed) plant.Kill();
            });
        }
    }

    public class HediffCompProperties_Curse : HediffCompProperties
    {
        /// <summary>From this severity a mental break lets it out (and it falls back to <c>after</c>).</summary>
        public float breaksAt = 0.8f;
        public float after = 0.3f;
        public HediffCompProperties_Curse() { compClass = typeof(HediffComp_Curse); }
    }

    /// <summary>ANKHSERAM'S CURSE: when its bearer breaks while it is heavy, the death wave comes out of them.</summary>
    public class HediffComp_Curse : HediffComp
    {
        private bool wasBroken;

        private HediffCompProperties_Curse Props => (HediffCompProperties_Curse)props;

        public override void CompPostTickInterval(ref float severityAdjustment, int delta)
        {
            Pawn p = Pawn;
            if (p == null || !p.Spawned || !p.IsHashIntervalTick(60, delta)) return;
            bool broken = p.InMentalState;
            if (broken && !wasBroken && parent.Severity >= Props.breaksAt)
            {
                parent.Severity = Props.after;
                DeathMagic.BreakOut(p);
            }
            wasBroken = broken;
        }

        public override void CompExposeData() => Scribe_Values.Look(ref wasBroken, "moBroken");
    }

    /// <summary>
    /// A soldier resting in the Shadow Keep: the game's idle job for a despawned pawn, with a line of its own (that one
    /// logs an error when the colonist bar asks it what the pawn is doing). Ends once the soldier is out.
    /// </summary>
    public class JobDriver_InShadowKeep : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        protected override IEnumerable<Toil> MakeNewToils()
        {
            AddEndCondition(() => pawn.Spawned ? JobCondition.Succeeded : JobCondition.Ongoing);
            Toil rest = ToilMaker.MakeToil("InShadowKeep");
            rest.defaultCompleteMode = ToilCompleteMode.Never;
            yield return rest;
        }
    }
}
