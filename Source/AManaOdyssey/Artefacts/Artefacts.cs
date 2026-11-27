using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using Verse.Sound;

namespace ManaOdyssey.Artefacts
{
    /// <summary>
    /// An ARTEFACT (2026-11-22, the user: "relic-like weapons that allows even none magic user to cast specific spells",
    /// classed like the staffs; on my questions: charges that come back slowly or with mana crystals, a mage gets nothing more
    /// out of one than anyone, strangers who are no mages cast from theirs too, and they are very expensive). Its spells are
    /// cast at the artefact's own level, potency and damage by whoever holds it, for a charge and no mana; a spell its holder
    /// already knows is theirs as usual (their mana, their level) and is not offered again. Every number MINE.
    /// </summary>
    public class CompProperties_Artefact : CompProperties
    {
        public List<SpellDef> spells = new List<SpellDef>();
        public int level = 1;
        public float potency = 1f;
        public float damage = 1f;
        public int charges = 3;
        /// <summary>Game hours for one charge to come back by itself.</summary>
        public float rechargeHours = 24f;
        public ThingDef ammoDef;
        public int ammoPerCharge = 1;
        public int reloadTicks = 120;
        public SoundDef soundReload;
        // THE PRICE a mythic artefact takes of its wielder each time it casts (mine): a wound, a hediff (one that wears off
        // starts over, any other grows), a stun, years of their life.
        public DamageDef priceDamage;
        public float priceAmount;
        public HediffDef priceHediff;
        public float priceSeverity = 1f;
        public int priceStunTicks;
        public float priceYears;
        /// <summary>THE BLACK STANDARD (the user: "Arise and shadowkeep ... a predefined number of risen soldiers within the
        /// artefact (like 10)", the army "passes on" to whoever picks it up): soldiers Arise binds from it are the
        /// artefact's, up to this many, kept in its own Shadow Keep (a CompDeathMagic on the weapon). 0: none.</summary>
        public int army;
        public bool HasPrice => priceDamage != null || priceHediff != null || priceStunTicks > 0 || priceYears > 0f;

        public CompProperties_Artefact() => compClass = typeof(CompArtefact);

        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string e in base.ConfigErrors(parentDef)) yield return e;
            if (spells.NullOrEmpty()) yield return "an artefact with no spell";
            foreach (SpellDef s in spells) if (s?.cast == null) yield return "artefact spell " + s?.defName + " cannot be cast";
            if (charges < 1) yield return "an artefact with no charge";
        }
    }

    /// <summary>
    /// An artefact's comp, on a weapon held or a jewel worn (amulet, ring, orb): its spells' buttons come from the pawn
    /// (CompManaCore, <see cref="Artefact.All"/>). Mana crystals fill it through a Reload menu option and job of its own
    /// (<see cref="JobDriver_ReloadArtefact"/>): the game's Reload job only knows the game's own reloadable comps. Charges
    /// come back by themselves too, worked out from the tick when read: a weapon or a jewel never ticks.
    /// </summary>
    public class CompArtefact : ThingComp
    {
        private int charges = -1;           // -1: never read, full
        private int nextChargeTick = -1;    // when the next charge comes back by itself (-1: full)

        public CompProperties_Artefact Props => (CompProperties_Artefact)props;
        private int RechargeTicks => Mathf.Max(1, Mathf.RoundToInt(Props.rechargeHours * GenDate.TicksPerHour));

        public int RemainingCharges
        {
            get { CatchUp(); return charges; }
            set { charges = Mathf.Clamp(value, 0, MaxCharges); nextChargeTick = charges < MaxCharges ? Find.TickManager.TicksGame + RechargeTicks : -1; }
        }

        private void CatchUp()
        {
            if (charges < 0) charges = MaxCharges;
            if (charges >= MaxCharges || nextChargeTick < 0 || Current.Game == null) return;
            int now = Find.TickManager.TicksGame;
            while (charges < MaxCharges && now >= nextChargeTick)
            {
                charges++;
                nextChargeTick += RechargeTicks;
            }
            if (charges >= MaxCharges) nextChargeTick = -1;
        }

        /// <summary>One charge, as a spell is let go.</summary>
        public bool Spend()
        {
            CatchUp();
            if (charges <= 0) return false;
            bool wasFull = charges >= MaxCharges;
            charges--;
            if (wasFull) nextChargeTick = Find.TickManager.TicksGame + RechargeTicks;
            return true;
        }

        public bool Gives(SpellDef spell) => spell != null && Props.spells.Contains(spell);

        public override void PostPostMake()
        {
            base.PostPostMake();
            if (Props.level >= ArtefactSources.DivineLevel) GameComponent_Artefacts.Note(parent.def);   // one of each a game
        }

        /// <summary>The artefact's own army (the Black Standard's), or null.</summary>
        public ManaOdyssey.CompDeathMagic Army => Props.army > 0 ? parent.TryGetComp<ManaOdyssey.CompDeathMagic>() : null;

        /// <summary>Why this spell cannot be cast from the artefact now (its army is full), or null.</summary>
        public string Refusal(SpellDef spell)
        {
            ManaOdyssey.CompDeathMagic army = Army;
            if (army == null || spell?.cast?.effects == null || army.SoldierCount < Props.army) return null;
            foreach (SpellEffect e in spell.cast.effects)
                if (e is SpellEffect_Raise r && r.bound) return "MO_Cast_TooManySoldiers".Translate(Props.army.Named("CAP"));
            return null;
        }

        /// <summary>The army passes to whoever takes up the Standard: their soldiers now, of their side.</summary>
        public override void Notify_Equipped(Pawn pawn)
        {
            base.Notify_Equipped(pawn);
            ManaOdyssey.CompDeathMagic army = Army;
            if (army == null || pawn == null) return;
            foreach (Pawn s in army.Soldiers.ToList())
            {
                HediffComp_Risen r = DeathMagic.RisenOf(s);
                if (r != null) r.master = pawn;
                if (s.Faction == pawn.Faction || pawn.Faction == null) continue;
                if (s.Spawned) s.GetLord()?.Notify_PawnLost(s, PawnLostCondition.ChangedFaction);
                s.SetFaction(pawn.Faction);
                if (s.Spawned && pawn.Faction != Faction.OfPlayer) pawn.GetLord()?.AddPawn(s);
            }
        }

        /// <summary>The Standard destroyed: its army falls, those in the field as the risen do, those in its keep with it.</summary>
        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            ManaOdyssey.CompDeathMagic army = Army;
            if (army != null)
                foreach (Pawn s in army.Soldiers.ToList())
                {
                    if (army.Keep.Contains(s)) { army.Keep.Remove(s); if (!s.Destroyed) s.Destroy(); }
                    else if (!s.Dead) DeathMagic.RisenOf(s)?.FallNow();
                }
            base.PostDestroy(mode, previousMap);
        }

        /// <summary>What the artefact takes of whoever cast from it (<see cref="CompProperties_Artefact.priceDamage"/>...).</summary>
        public void PayPrice(Pawn p)
        {
            var pr = Props;
            if (p?.health == null || p.Dead || !pr.HasPrice) return;
            if (pr.priceDamage != null && pr.priceAmount > 0f) p.TakeDamage(new DamageInfo(pr.priceDamage, pr.priceAmount, 0f, -1f, parent));
            if (pr.priceHediff != null && !p.Dead)
            {
                Hediff h = p.health.hediffSet.GetFirstHediffOfDef(pr.priceHediff);
                if (h != null && h.TryGetComp<HediffComp_Disappears>() != null) { p.health.RemoveHediff(h); h = null; }
                if (h == null) { h = HediffMaker.MakeHediff(pr.priceHediff, p); h.Severity = pr.priceSeverity; p.health.AddHediff(h); }
                else h.Severity += pr.priceSeverity;
            }
            if (pr.priceStunTicks > 0 && !p.Dead) p.stances?.stunner?.StunFor(pr.priceStunTicks, p, false);
            if (pr.priceYears > 0f && p.ageTracker != null) p.ageTracker.AgeBiologicalTicks += (long)(pr.priceYears * GenDate.TicksPerYear);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref charges, "moArtCharges", -1);
            Scribe_Values.Look(ref nextChargeTick, "moArtNext", -1);
        }

        // -- The spells' buttons, for whoever holds it ------------------------------------------------------------

        /// <summary>Who holds or wears it, or null.</summary>
        public Pawn Holder => (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn ?? (parent.ParentHolder as Pawn_ApparelTracker)?.pawn;

        /// <summary>Its spells' buttons for whoever holds or wears it (a colonist of the player's): from CompManaCore.</summary>
        public IEnumerable<Gizmo> SpellGizmos(Pawn p)
        {
            if (p == null || !p.IsColonistPlayerControlled) yield break;
            Core.CompManaCore core = p.TryGetComp<Core.CompManaCore>();
            foreach (SpellDef s in Props.spells)
                if (s?.cast != null && (core == null || core.LevelOf(s) == 0))
                    yield return Command_Spell.For(p, s, Props.level);
            if (Army is ManaOdyssey.CompDeathMagic army && Command_ShadowKeep.Spell != null)
                yield return Command_ShadowKeep.For(p, Command_ShadowKeep.Spell, army, Props.army);
            if (DebugSettings.ShowDevGizmos && RemainingCharges < MaxCharges)
                yield return new Command_Action { defaultLabel = "DEV: Fill charges", action = () => RemainingCharges = MaxCharges };
        }

        private string PriceText()
        {
            var pr = Props;
            var parts = new List<string>();
            if (pr.priceDamage != null) parts.Add("MO_Art_PriceDamage".Translate(pr.priceAmount.ToString("0").Named("AMOUNT"), pr.priceDamage.label.Named("DAMAGE")));
            if (pr.priceHediff != null) parts.Add(pr.priceHediff.label);
            if (pr.priceStunTicks > 0) parts.Add("MO_Art_PriceStun".Translate(pr.priceStunTicks.ToStringSecondsFromTicks().Named("TIME")));
            if (pr.priceYears > 0f) parts.Add("MO_Art_PriceYears".Translate(pr.priceYears.ToString("0.#").Named("YEARS")));
            return string.Join(", ", parts).CapitalizeFirst();
        }

        public override string CompInspectStringExtra() => "MO_Art_Charges".Translate(LabelRemaining.Named("CHARGES"));

        public override IEnumerable<StatDrawEntry> SpecialDisplayStats()
        {
            foreach (StatDrawEntry e in base.SpecialDisplayStats() ?? Enumerable.Empty<StatDrawEntry>()) yield return e;
            foreach (SpellDef s in Props.spells)
                if (s != null)
                    yield return new StatDrawEntry(StatCategoryDefOf.Weapon, "MO_Art_Spell".Translate(), s.LabelCap + " (" + Dev.CompDevMagic.TierLabel(s.tier) + ")",
                        "MO_Art_SpellDesc".Translate(s.LabelCap.Named("SPELL"), Props.level.Named("LEVEL")) + "\n\n" + s.description, 5450);
            if (Props.HasPrice) yield return new StatDrawEntry(StatCategoryDefOf.Weapon, "MO_Art_PriceStat".Translate(), PriceText(), "MO_Art_PriceDesc".Translate(), 5430);
            yield return new StatDrawEntry(StatCategoryDefOf.Weapon, "MO_Art_ChargesStat".Translate(), LabelRemaining,
                "MO_Art_ChargesDesc".Translate(Props.rechargeHours.ToString("0").Named("HOURS"), NamedArgumentUtility.Named(Props.ammoDef, "AMMO"), Props.ammoPerCharge.Named("COUNT")), 5440);
        }

        // -- Reloading: mana crystals put charges back (the game's reloadable comps' shape) ----------------------------

        public Thing ReloadableThing => parent;
        public ThingDef AmmoDef => Props.ammoDef;
        public int BaseReloadTicks => Props.reloadTicks;
        public int MaxCharges => Props.charges;
        public string LabelRemaining => $"{RemainingCharges} / {MaxCharges}";

        public bool NeedsReload(bool allowForcedReload) => Props.ammoDef != null && (allowForcedReload ? RemainingCharges < MaxCharges : RemainingCharges == 0);

        public int MinAmmoNeeded(bool allowForcedReload) => NeedsReload(allowForcedReload) ? Props.ammoPerCharge : 0;

        public int MaxAmmoNeeded(bool allowForcedReload) => NeedsReload(allowForcedReload) ? Props.ammoPerCharge * (MaxCharges - RemainingCharges) : 0;

        public int MaxAmmoAmount() => Props.ammoDef == null ? 0 : Props.ammoPerCharge * MaxCharges;

        public void ReloadFrom(Thing ammo)
        {
            if (!NeedsReload(true) || ammo == null || ammo.stackCount < Props.ammoPerCharge) return;
            int n = Mathf.Clamp(ammo.stackCount / Props.ammoPerCharge, 0, MaxCharges - RemainingCharges);
            ammo.SplitOff(n * Props.ammoPerCharge).Destroy();
            RemainingCharges += n;
            Props.soundReload?.PlayOneShot(new TargetInfo(parent.PositionHeld, parent.MapHeld));
        }

        public bool CanBeUsed(out string reason)
        {
            reason = RemainingCharges > 0 ? null : DisabledReason(MinAmmoNeeded(false), MaxAmmoNeeded(false));
            return reason == null;
        }

        public string DisabledReason(int minNeeded, int maxNeeded) => "MO_Art_NoCharges".Translate(parent.LabelShortCap.Named("ARTEFACT"),
            NamedArgumentUtility.Named(Props.ammoDef, "AMMO"), ((nextChargeTick - Find.TickManager.TicksGame).ToStringTicksToPeriod()).Named("TIME"));
    }

    /// <summary>Right-clicking mana crystals with the holder of an artefact that is not full: "Reload".</summary>
    public class FloatMenuOptionProvider_ReloadArtefact : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;
        protected override bool Undrafted => true;
        protected override bool Multiselect => false;

        public override IEnumerable<FloatMenuOption> GetOptionsFor(Thing clickedThing, FloatMenuContext context)
        {
            Pawn pawn = context.FirstSelectedPawn;
            CompArtefact art = Artefact.All(pawn).FirstOrDefault(a => a.AmmoDef != null && clickedThing.def == a.AmmoDef);
            if (art == null) yield break;
            string text = "Reload".Translate(art.parent.Named("GEAR"), NamedArgumentUtility.Named(art.AmmoDef, "AMMO")) + " (" + art.LabelRemaining + ")";
            if (!pawn.CanReach(clickedThing, PathEndMode.ClosestTouch, Danger.Deadly)) { yield return new FloatMenuOption(text + ": " + "NoPath".Translate().CapitalizeFirst(), null); yield break; }
            if (!art.NeedsReload(true)) { yield return new FloatMenuOption(text + ": " + "ReloadFull".Translate(), null); yield break; }
            List<Thing> ammo = JobDriver_ReloadArtefact.FindAmmo(pawn, clickedThing.Position, art);
            if (ammo == null) { yield return new FloatMenuOption(text + ": " + "ReloadNotEnough".Translate(), null); yield break; }
            yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(text,
                () => pawn.jobs.TryTakeOrderedJob(JobDriver_ReloadArtefact.MakeJob(art, ammo), JobTag.Misc)), pawn, clickedThing);
        }
    }

    /// <summary>The game's JobDriver_Reload, for an artefact: go and pick up the crystals, then load them.</summary>
    public class JobDriver_ReloadArtefact : JobDriver
    {
        private static JobDef def;
        private CompArtefact Art => job.GetTarget(TargetIndex.A).Thing?.TryGetComp<CompArtefact>();

        public static List<Thing> FindAmmo(Pawn pawn, IntVec3 root, CompArtefact art) =>
            RefuelWorkGiverUtility.FindEnoughReservableThings(pawn, root, new IntRange(art.MinAmmoNeeded(true), art.MaxAmmoNeeded(true)), t => t.def == art.AmmoDef);

        public static Job MakeJob(CompArtefact art, List<Thing> ammo)
        {
            def = def ?? DefDatabase<JobDef>.GetNamed("MO_ReloadArtefact");
            Job job = JobMaker.MakeJob(def, art.parent);
            job.targetQueueB = ammo.ConvertAll(t => new LocalTargetInfo(t));
            job.count = Mathf.Min(ammo.Sum(t => t.stackCount), art.MaxAmmoNeeded(true));
            return job;
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            pawn.ReserveAsManyAsPossible(job.GetTargetQueue(TargetIndex.B), job);
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOn(() => Art == null || Art.Holder != pawn || !Art.NeedsReload(true));
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            Toil next = Toils_General.Label();
            yield return next;
            yield return Toils_JobTransforms.ExtractNextTargetFromQueue(TargetIndex.B);
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.ClosestTouch).FailOnDespawnedNullOrForbidden(TargetIndex.B);
            yield return Toils_Haul.StartCarryThing(TargetIndex.B, putRemainderInQueue: false, subtractNumTakenFromJobCount: true).FailOnDestroyedNullOrForbidden(TargetIndex.B);
            yield return Toils_Jump.JumpIf(next, () => !job.GetTargetQueue(TargetIndex.B).NullOrEmpty());
            yield return Toils_General.Wait(Mathf.Max(1, Art?.BaseReloadTicks ?? 60)).WithProgressBarToilDelay(TargetIndex.A);
            Toil load = ToilMaker.MakeToil("MO_ReloadArtefact");
            load.initAction = () =>
            {
                Thing carried = pawn.carryTracker.CarriedThing;
                if (carried != null) Art?.ReloadFrom(carried);
                carried = pawn.carryTracker.CarriedThing;
                if (carried != null && !carried.Destroyed) pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
            };
            load.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return load;
        }
    }

    public static class Artefact
    {
        /// <summary>Every artefact a pawn carries in use: the weapon in hand, then what they wear.</summary>
        public static IEnumerable<CompArtefact> All(Pawn pawn)
        {
            CompArtefact held = pawn?.equipment?.Primary?.TryGetComp<CompArtefact>();
            if (held != null) yield return held;
            List<Apparel> worn = pawn?.apparel?.WornApparel;
            if (worn == null) yield break;
            for (int i = 0; i < worn.Count; i++)
                if (worn[i].TryGetComp<CompArtefact>() is CompArtefact a) yield return a;
        }

        /// <summary>
        /// The artefact this pawn casts this spell from, or null: one they hold that gives it, when they do not know the spell
        /// themselves (a spell they know is cast as their own).
        /// </summary>
        public static CompArtefact For(Pawn pawn, SpellDef spell)
        {
            // All(pawn)'s order, without its enumerator: this is asked several times a spell, a frame
            if (pawn == null) return null;
            CompArtefact art = pawn.equipment?.Primary?.TryGetComp<CompArtefact>();
            if (art != null && !art.Gives(spell)) art = null;
            if (art == null)
            {
                List<Apparel> worn = pawn.apparel?.WornApparel;
                if (worn != null)
                    for (int i = 0; i < worn.Count; i++)
                        if (worn[i].TryGetComp<CompArtefact>() is CompArtefact a && a.Gives(spell)) { art = a; break; }
            }
            if (art == null) return null;
            Core.CompManaCore core = pawn.TryGetComp<Core.CompManaCore>();
            return core != null && core.LevelOf(spell) > 0 ? null : art;
        }

        /// <summary>A stranger's battle spells with those of the artefact they hold (the AI, ManaCastAI). The same list when none.</summary>
        /// <summary>The army a holder carries (the Black Standard's); with a spell, only when that spell is cast from it.</summary>
        public static ManaOdyssey.CompDeathMagic ArmyOf(Pawn pawn, SpellDef spell = null)
        {
            CompArtefact art = spell != null ? For(pawn, spell) : pawn?.equipment?.Primary?.TryGetComp<CompArtefact>();
            return art?.Army;
        }

        public static List<SpellDef> WithHeld(Pawn pawn, List<SpellDef> spells)
        {
            List<SpellDef> all = null;
            foreach (CompArtefact art in All(pawn))
                foreach (SpellDef s in art.Props.spells)
                {
                    if (s?.cast == null || ManaCastAI.RoleOf(s) == SpellRole.None) continue;
                    if (all == null) all = spells != null ? new List<SpellDef>(spells) : new List<SpellDef>();
                    if (!all.Contains(s)) all.Add(s);
                }
            return all ?? spells;
        }
    }
}
