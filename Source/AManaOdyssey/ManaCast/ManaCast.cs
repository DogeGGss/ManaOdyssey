using System.Linq;
using System.Collections.Generic;
using ManaOdyssey.Vfx;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace ManaOdyssey
{
    /// <summary>
    /// The button of a spell. Clicking it starts the aiming that spell needs
    /// (<see cref="ManaAim"/>). It is drawn in the mod's own look (<see cref="Hud.SpellButton"/>: cost, level,
    /// cooldown): the game draws only the clicking, the tooltip and the sounds.
    /// </summary>
    public class Command_Spell : Command
    {
        public Pawn pawn;
        public SpellDef spell;
        public int level = 1;
        /// <summary>The dev Magic tab's looks-only cast: what a click does instead of aiming a real one (no cost, no cooldown).</summary>
        public System.Action looksOnly;

        // While the game draws the button, it is given no background and no label: SpellButton draws them.
        private bool drawing;

        public override Texture2D BGTexture => Hud.SpellButton.Ready ? BaseContent.ClearTex : base.BGTexture;
        public override Texture2D BGTextureShrunk => BGTexture;
        public override string TopRightLabel => Hud.SpellButton.Ready || level <= 1 ? null : level.ToString();
        public override string LabelCap => drawing && Hud.SpellButton.Ready ? null : base.LabelCap;

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            // A right click sets the spell to auto-cast, or back (ManaCastAI.AutoSpells).
            Event e = Event.current;
            if (looksOnly == null && e.type == EventType.MouseDown && e.button == 1 && Mouse.IsOver(new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), Height)))
            {
                e.Use();
                CompManaCast comp = pawn?.TryGetComp<CompManaCast>();
                if (comp != null && ManaCastAI.CanAutoCast(spell))
                    (comp.ToggleAuto(spell) ? SoundDefOf.Tick_High : SoundDefOf.Tick_Low).PlayOneShotOnCamera();
                else Messages.Message("MO_Auto_Cannot".Translate(spell.LabelCap.Named("SPELL")), MessageTypeDefOf.RejectInput, false);
                return new GizmoResult(GizmoState.Clear);
            }
            drawing = true;
            try { return base.GizmoOnGUI(topLeft, maxWidth, parms); }
            finally { drawing = false; }
        }

        public override void DrawIcon(Rect rect, Material buttonMat, GizmoRenderParms parms)
        {
            if (Hud.SpellButton.Ready) Hud.SpellButton.Draw(rect, pawn, spell, level, buttonMat, real: looksOnly == null);
            else base.DrawIcon(rect, buttonMat, parms);
        }

        // The mouse is on the button: its cast circle is read in, for the click that may follow.
        public override void GizmoUpdateOnMouseover()
        {
            base.GizmoUpdateOnMouseover();
            SpellCaster.WarmCircle(spell);
        }

        // Its tooltip is written when the mouse is on the button and not before (the game only reads Desc then): a mage's
        // buttons are made again every frame, and writing sixty descriptions a frame was most of what a selected mage cost.
        public override string Desc => defaultDesc ?? Describe();

        private string Describe()
        {
            if (pawn == null || spell == null) return null;
            string desc = "MO_Spell_GizmoDesc".Translate(spell.LabelCap.Named("SPELL"), Dev.CompDevMagic.TierLabel(spell.tier).Named("TIER"),
                level.Named("LEVEL"), (spell.description ?? "").Named("DESCRIPTION"),
                ManaCastUtility.CastTime(pawn, spell).ToString("0.#").Named("CAST"),
                ManaCastUtility.ManaCostOf(pawn, spell).ToString("0").Named("COST"));
            if (Artefacts.Artefact.For(pawn, spell) is Artefacts.CompArtefact art)
                desc += "\n\n" + "MO_Art_GizmoLine".Translate(art.parent.LabelShortCap.Named("ARTEFACT"), art.LabelRemaining.Named("CHARGES"));
            bool auto = pawn.TryGetComp<CompManaCast>()?.autoCast.Contains(spell) == true;
            return desc + "\n\n" + (ManaCastAI.CanAutoCast(spell)
                ? (auto ? "MO_Auto_DescOn" : "MO_Auto_DescOff").Translate().ToString() : "MO_Auto_DescNever".Translate().ToString());
        }

        /// <summary>The button of a spell this pawn can cast, at the level they cast it.</summary>
        public static Command_Spell For(Pawn pawn, SpellDef spell, int level)
        {
            var command = new Command_Spell
            {
                pawn = pawn,
                spell = spell,
                level = level,
                defaultLabel = spell.label,
                icon = Hud.SpellButton.IconFor(spell),
                groupable = false,
            };
            // A spell that needs something in hand (a blade for a slash) says so on its button.
            if (!ManaCastUtility.HoldsWeaponFor(pawn, spell)) command.Disable(ManaCastUtility.WeaponNeed(spell));
            // Down (a baby is, always): the button is off and says so, instead of answering a click with a message.
            else if (pawn.Downed) command.Disable("MO_Cast_Downed".Translate(pawn.LabelShort.Named("PAWN")));
            else if (ManaCastUtility.Peaceful(pawn, spell)) command.Disable("MO_Cast_NoViolence".Translate(pawn.LabelShort.Named("PAWN")));
            return command;
        }

        public override void ProcessInput(Event ev)
        {
            base.ProcessInput(ev);
            if (looksOnly != null) looksOnly();
            else ManaAim.Begin(pawn, spell);
        }
    }

    /// <summary>
    /// AIMING. What happens between the click on a spell's button and the
    /// order to cast it. Each <see cref="SpellAim"/> is its own way of asking
    /// the player where:
    ///
    ///   Self        nothing to ask: the order goes out at once
    ///   Point       one click on the ground
    ///   Thing       one click on someone (for a spell struck by hand, anyone
    ///               the caster can walk to: they go there first)
    ///   Direction   one click anywhere: only the way it points matters
    ///   Line        two clicks, where the line starts and where it ends
    ///
    /// While the player aims, the game's own targeting rings are drawn: how
    /// far the spell can be cast from where the caster stands, and what the
    /// spell would cover at the spot under the mouse, both at the size this
    /// caster casts it (potency and spell level included: the range grows
    /// with the area, see <see cref="SpellContext.Range"/>). A spot that cannot be
    /// chosen says why, next to the mouse.
    ///
    /// These rings are the interface of aiming and exist only while aiming.
    /// Nothing is ever drawn on the ground to mark where a cast spell will
    /// land: that stays the business of the spell's own picture.
    ///
    /// And while the player aims, the caster's circle is already there
    /// (<see cref="CompManaCast.Prepare"/>): they have begun. The cast takes
    /// it over when the target is chosen; an aiming given up lets it fade.
    /// </summary>
    public static class ManaAim
    {
        public static void Begin(Pawn pawn, SpellDef spell)
        {
            if (pawn == null || spell?.cast == null) return;
            CompManaCast comp = pawn.TryGetComp<CompManaCast>();

            // A held spell that can be steered: its button moves the aim instead of casting again.
            SpellRun running = comp?.current;
            if (running != null && running.holding && running.spell == spell && spell.cast.steer)
            {
                Pick(ManaCastUtility.ContextFor(pawn, spell), t => running.Steer(t), prepares: false);
                return;
            }

            if (!ManaCastUtility.CanCast(pawn, spell, out string why))
            {
                Messages.Message(why, pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }
            SpellContext ctx = ManaCastUtility.ContextFor(pawn, spell);
            // The player is choosing a target: read the spell's atlases in the meantime.
            SpellCaster.Warm(spell);
            switch (spell.cast.aim)
            {
                case SpellAim.Self:
                    Order(ctx, pawn, LocalTargetInfo.Invalid);
                    break;
                case SpellAim.Line:
                    comp?.Prepare(ctx);
                    PickLine(ctx);
                    break;
                default:
                    comp?.Prepare(ctx);
                    Pick(ctx, t => Order(ctx, Resolve(ctx, t), LocalTargetInfo.Invalid), prepares: true);
                    break;
            }
        }

        /// <summary>
        /// Every frame of an aiming that leads to a cast. It is what keeps the
        /// caster's circle up: when the aiming ends, however it ends, this is
        /// no longer called and the circle goes by itself.
        /// </summary>
        /// <param name="spot">Where an INSTANCED circle goes instead of under the cursor: the middle of a line being drawn.</param>
        private static void Aiming(SpellContext ctx, LocalTargetInfo over, Vector3? spot = null)
        {
            Pawn pawn = ctx.caster;
            // Downed, or the spell went on cooldown, while the player was choosing.
            if (!ManaCastUtility.CanCast(pawn, ctx.spell, out _))
            {
                Find.Targeter.StopTargeting();
                return;
            }
            // A spell cast ON someone: who the cursor is on, if they can be chosen. Its circle is under them.
            Pawn on = ctx.Cast.aim == SpellAim.Thing && over.Thing is Pawn p && Check(ctx, over, out _) ? p : null;
            pawn.TryGetComp<CompManaCast>()?.Prepare(ctx, on, spot);
            DrawReach(ctx, pawn.Position);
        }

        // ── One click ────────────────────────────────────────────────────────

        // prepares: this aiming leads to a cast (steering a spell already held does not).
        private static void Pick(SpellContext ctx, System.Action<LocalTargetInfo> chosen, bool prepares)
        {
            Pawn pawn = ctx.caster;
            Find.Targeter.BeginTargeting(ParamsFor(ctx.Cast, ctx.Cast.aim),
                action: t => { if (pawn.Spawned) chosen(t); },
                highlightAction: t =>
                {
                    if (!t.IsValid || !pawn.Spawned) return;
                    if (ctx.Cast.aim != SpellAim.Direction) GenDraw.DrawTargetHighlight(t);
                    if (Check(ctx, t, out _)) Preview(ctx, InfoFor(ctx, t, IntVec3.Invalid));
                },
                targetValidator: t => Check(ctx, t, out _),
                caster: pawn,
                onGuiAction: t => Label(ctx, t),
                onUpdateAction: t =>
                {
                    if (prepares) Aiming(ctx, t);
                    else DrawReach(ctx, pawn.Position);
                });
        }

        // ── Two clicks: a line ───────────────────────────────────────────────

        private static void PickLine(SpellContext ctx)
        {
            Pawn pawn = ctx.caster;
            Find.Targeter.BeginTargeting(ParamsFor(ctx.Cast, SpellAim.Line),
                action: first =>
                {
                    if (!pawn.Spawned) return;
                    IntVec3 start = first.Cell;
                    // The targeter stops after an action unless targeting was begun again inside it: this is the second click.
                    Find.Targeter.BeginTargeting(ParamsFor(ctx.Cast, SpellAim.Line),
                        action: second => { if (pawn.Spawned) Order(ctx, start, LineEnd(ctx, start, second.Cell)); },
                        highlightAction: second =>
                        {
                            if (!second.IsValid || !pawn.Spawned) return;
                            Preview(ctx, InfoFor(ctx, start, LineEnd(ctx, start, second.Cell)));
                        },
                        targetValidator: second => second.IsValid && second.Cell.InBounds(pawn.Map),
                        caster: pawn,
                        onGuiAction: _ => Widgets.MouseAttachedLabel("MO_Aim_LineEnd".Translate(ctx.spell.LabelCap.Named("SPELL"))),
                        // Its first end is chosen: an instanced circle (Wall of Fire's) stands in the middle of the
                        // line so far, which is where the spell will be cast, and no longer under the cursor.
                        onUpdateAction: second => Aiming(ctx, LocalTargetInfo.Invalid, LineMiddle(ctx, start, second)));
                },
                highlightAction: t =>
                {
                    if (t.IsValid && pawn.Spawned && Check(ctx, t, out _)) GenDraw.DrawTargetHighlight(t);
                },
                targetValidator: t => Check(ctx, t, out _),
                caster: pawn,
                onGuiAction: t =>
                {
                    if (Check(ctx, t, out string why)) Widgets.MouseAttachedLabel("MO_Aim_LineStart".Translate(ctx.spell.LabelCap.Named("SPELL")));
                    else if (why != null) Widgets.MouseAttachedLabel(why);
                },
                onUpdateAction: _ => Aiming(ctx, LocalTargetInfo.Invalid));
        }

        /// <summary>Where a line from a start toward a cell really ends: no longer than the spell allows.</summary>
        /// <summary>The middle of the line from start toward what the cursor is on; null when the cursor is off the map.</summary>
        private static Vector3? LineMiddle(SpellContext ctx, IntVec3 start, LocalTargetInfo toward)
        {
            Map map = ctx.caster.Map;
            if (map == null || !toward.IsValid || !toward.Cell.InBounds(map)) return null;
            Vector3 mid = (start.ToVector3Shifted() + LineEnd(ctx, start, toward.Cell).ToVector3Shifted()) * 0.5f;
            mid.y = 0f;
            return mid;
        }

        private static IntVec3 LineEnd(SpellContext ctx, IntVec3 start, IntVec3 toward)
        {
            float max = ctx.Size(ctx.Cast.length);
            if ((toward - start).LengthHorizontal <= max) return toward;
            IntVec3 end = ManaCastUtility.Toward(start, toward, max);
            return end.InBounds(ctx.map) ? end : toward;
        }

        // ── Shared ───────────────────────────────────────────────────────────

        private static TargetingParameters ParamsFor(SpellCast cast, SpellAim aim)
        {
            if (aim == SpellAim.Thing)
            {
                // A person unless the cast lists what else (<targets>); Check says which of those will do.
                bool pawns = cast.Allows(SpellTargetKind.Pawn), corpses = cast.Allows(SpellTargetKind.Corpse);
                return new TargetingParameters
                {
                    canTargetPawns = pawns,
                    canTargetSelf = pawns,
                    canTargetBuildings = cast.Allows(SpellTargetKind.Building),
                    canTargetItems = corpses || cast.Allows(SpellTargetKind.Item),
                    canTargetCorpses = corpses,
                    canTargetPlants = cast.Allows(SpellTargetKind.Plant),
                    canTargetLocations = false,
                    mapObjectTargetsMustBeAutoAttackable = false,
                };
            }
            // The ground, whatever stands on it: a spell aimed at a spot does not snap to people.
            return new TargetingParameters
            {
                canTargetLocations = true,
                canTargetPawns = false,
                canTargetBuildings = false,
                canTargetItems = false,
                canTargetSelf = false,
            };
        }

        /// <summary>A line's far end as the player's second click would make it (no longer than the spell allows).</summary>
        internal static IntVec3 ClampLine(SpellContext ctx, IntVec3 start, IntVec3 end) => LineEnd(ctx, start, end);

        /// <summary>The player's own aiming rules, for a mage the AI casts for (ManaCastAI).</summary>
        internal static bool CanAim(SpellContext ctx, LocalTargetInfo t) => Check(ctx, t, out _);

        /// <summary>Can this spot be chosen, and if not, why.</summary>
        private static bool Check(SpellContext ctx, LocalTargetInfo t, out string why)
        {
            why = null;
            Pawn pawn = ctx.caster;
            if (!t.IsValid || !pawn.Spawned || !t.Cell.InBounds(pawn.Map)) return false;
            SpellCast cast = ctx.Cast;
            if (cast.aim == SpellAim.Thing && !cast.Accepts(t.Thing)) return false;
            if (cast.mechs && !MechMagic.IsMech(t.Thing)) { why = "MO_Aim_NotMech".Translate(); return false; }
            // <who> is not a rule for the player: any spell cast on someone may be cast on anyone (the user, 2026-11-16).
            if (cast.melee)
            {
                // Struck by hand: the caster goes to them. No range and no line of sight to ask for, only a way there.
                if (t.Thing == pawn) return false;
                if (!pawn.CanReach(t, PathEndMode.Touch, Danger.Deadly)) { why = "MO_Aim_NoPath".Translate(); return false; }
                return true;
            }
            if (cast.aim == SpellAim.Direction)
            {
                // Any spot will do: it only says which way.
                return t.Cell != pawn.Position;
            }
            if (t.Cell.DistanceTo(pawn.Position) > ctx.Range + 0.5f) { why = "MO_Aim_TooFar".Translate(); return false; }
            if (cast.openSky && t.Cell.Roofed(pawn.Map)) { why = "MO_Aim_NeedsSky".Translate(); return false; }
            if (cast.lineOfSight && t.Cell != pawn.Position && !ManaDomain.Reaches(pawn, ctx.spell, t.Cell) && !GenSight.LineOfSight(pawn.Position, t.Cell, pawn.Map, true))
            {
                why = "MO_Aim_NoSight".Translate();
                return false;
            }
            // They end up on the spot: it has to be somewhere they can stand (the game's own rule for a jump).
            if (cast.landing && !JumpUtility.ValidJumpTarget(pawn, pawn.Map, t.Cell)) { why = "MO_Aim_NoFooting".Translate(); return false; }
            return true;
        }

        /// <summary>What the job is given as its target: the thing for a Thing spell, the cell for the others.</summary>
        private static LocalTargetInfo Resolve(SpellContext ctx, LocalTargetInfo t)
        {
            return ctx.Cast.aim == SpellAim.Thing && t.HasThing ? t : new LocalTargetInfo(t.Cell);
        }

        private static SpellAimInfo InfoFor(SpellContext ctx, LocalTargetInfo t, IntVec3 end)
        {
            IntVec3 from = ctx.caster.Position;
            IntVec3 cell = ctx.Cast.aim == SpellAim.Direction ? ManaCastUtility.Toward(from, t.Cell, ctx.Size(ctx.Cast.length)) : t.Cell;
            return new SpellAimInfo { from = from, cell = cell, end = end, thing = t.Thing };
        }

        private static void Preview(SpellContext ctx, SpellAimInfo info)
        {
            // How near the spot someone has to be for a spell that lands on one person.
            if (ctx.Cast.detect > 0f) ManaCastUtility.DrawArea(ctx, info.cell, ctx.Size(ctx.Cast.detect));
            List<SpellEffect> effects = ctx.Cast.effects;
            if (effects == null) return;
            for (int i = 0; i < effects.Count; i++) effects[i]?.DrawPreview(ctx, info);
        }

        /// <summary>How far the spell can be cast from where the caster stands.</summary>
        private static void DrawReach(SpellContext ctx, IntVec3 from)
        {
            // A Direction spell has no range to pick within: its reach is drawn with its cone or beam.
            if (ctx.Cast.aim == SpellAim.Direction || ctx.Cast.melee) return;
            float range = ctx.Range;
            if (range > 0f && range < GenRadial.MaxRadialPatternRadius) GenDraw.DrawRadiusRing(from, range);
        }

        private static void Label(SpellContext ctx, LocalTargetInfo t)
        {
            if (Check(ctx, t, out string why)) Widgets.MouseAttachedLabel(ctx.spell.LabelCap);
            else if (why != null) Widgets.MouseAttachedLabel(why);
        }

        private static void Order(SpellContext ctx, LocalTargetInfo a, LocalTargetInfo b)
        {
            Pawn pawn = ctx.caster;
            CompManaCast comp = pawn.TryGetComp<CompManaCast>();
            if (comp == null) return;
            // Asked again: time has passed since the button was clicked.
            if (!ManaCastUtility.CanCast(pawn, ctx.spell, out string why))
            {
                if (why != null) Messages.Message(why, pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }
            // C is the caster: the bar that shows the cast hangs on them.
            Job job = JobMaker.MakeJob(ManaDefOf.MO_ManaCast, a.IsValid ? a : new LocalTargetInfo(pawn), b, pawn);
            comp.Request(job, ctx);
            // The circle shown while aiming now waits for this cast. Should the order be queued behind
            // something else, or not taken, the circle sees it is not being cast and goes (WatchPrepared).
            comp.Commit(job, ctx.spell);
            pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
        }
    }

    /// <summary>
    /// What a pawn carries for Mana Cast: which spells are cooling down, the
    /// cast they have been ordered to make, the spell they are holding, and
    /// the things their spells have left that they can only keep so many of.
    ///
    /// Added to every humanlike race at startup. It does no work per tick and
    /// writes nothing to a save until there is something to write.
    /// </summary>
    public class CompManaCast : ThingComp, IThingHolder
    {
        private Dictionary<SpellDef, int> ready = new Dictionary<SpellDef, int>();
        // HOARD (Dark): what this mage's door into the dark held when it shut, carried with them (not ticked: it keeps),
        // and the one door they have open. See Building_Hoard.
        private ThingOwner<Thing> pocket;
        internal Building_Hoard hoard;
        public ThingOwner<Thing> Pocket => pocket ?? (pocket = new ThingOwner<Thing>(this, false, LookMode.Deep));
        public ThingOwner GetDirectlyHeldThings() => Pocket;
        public void GetChildHolders(List<IThingHolder> outChildren) => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());

        // A dead mage's pocket spills where they fell, so nothing in it is lost with the body.
        public override void Notify_Killed(Map prevMap, DamageInfo? dinfo = null)
        {
            if (pocket == null || pocket.Count == 0 || prevMap == null) return;
            IntVec3 at = parent.PositionHeld.IsValid ? parent.PositionHeld : parent.Position;
            if (at.InBounds(prevMap)) pocket.TryDropAll(at, prevMap, ThingPlaceMode.Near);
        }
        private List<Thing> kept = new List<Thing>();
        // The order waiting for its job to start. Not saved: a job that survives a load finds none and ends.
        private readonly Dictionary<int, SpellContext> requests = new Dictionary<int, SpellContext>();

        /// <summary>The cast in progress, if any.</summary>
        public SpellRun current;
        /// <summary>RECALL: the anchor this mage has left, to come back to. Null when they have none.</summary>
        public Thing recallAnchor;

        // The circle shown while the player aims. Not saved: an aiming does not survive a load.
        private VfxHandle prepared;
        private SpellDef preparedSpell;
        private SpellStep preparedStep;
        private Pawn preparedOver;          // who the cursor is on, while a spell cast ON someone is aimed
        private Vector3? preparedSpot;      // where an instanced circle goes instead of under the cursor (a line's middle)
        private float preparedAhead;        // how far in front of the caster it is held, grown as the spell is
        private int preparedFrame;          // the last frame the aiming said it was still going on
        private int preparedJob = -1;       // the order the circle waits for; -1 while the player is still aiming

        // -- Mana --------------------------------------------------------------
        // PLACEHOLDER pool: nothing spends it yet and the numbers are not
        // balanced. The pool fills back on its own, worked out from the game
        // tick when it is read, so it costs nothing per tick.

        public const float MaxManaPlaceholder = 120f;
        public const float RegenPerSecondPlaceholder = 2f;

        // The pool as of manaTick. A pool never spent is FULL, however large the mage's reserve: it started at 120, so a
        // raider whose core holds 748 came onto the map with a sixth of it.
        private const float Full = float.MaxValue;
        private float manaAt = Full;
        private int manaTick;

        // How the bar shows a loss (UI only, real time, not saved): what was lost stays a moment, then drains.
        internal float ghostFrom;
        internal float ghostStart;
        internal float lastShown = -1f;
        // How a spell's button shows the spell come back (UI only, real time, not saved): -1 while it waits, then when.
        internal readonly Dictionary<SpellDef, float> uiReady = new Dictionary<SpellDef, float>();

        /// <summary>The spells this mage casts by themselves while drafted (a right click on a spell's button; ManaCastAI).</summary>
        public HashSet<SpellDef> autoCast = new HashSet<SpellDef>();

        /// <summary>Spells whose button the player hid in the Magic Tree (2026-11-17, the user: "if a player just doesn't want
        /// to play that spell we should let him instead of surcharging the number of pawn guizmos"): still learned, no button,
        /// never auto-cast.</summary>
        public HashSet<SpellDef> hidden = new HashSet<SpellDef>();

        /// <summary>Hides the spell's button or shows it again; true when it is now hidden. Hiding also stops its auto-cast.</summary>
        public bool ToggleHidden(SpellDef spell)
        {
            if (hidden.Remove(spell)) return false;
            hidden.Add(spell);
            autoCast.Remove(spell);
            return true;
        }

        /// <summary>Sets the spell to auto-cast or back; true when it is now on.</summary>
        public bool ToggleAuto(SpellDef spell)
        {
            if (autoCast.Remove(spell)) return false;
            autoCast.Add(spell);
            return true;
        }

        private Core.CompManaCore core;
        private Core.CompManaCore CoreComp => core ?? (core = parent.TryGetComp<Core.CompManaCore>());

        /// <summary>The pool's size and how fast it fills come from the mana core's stage.</summary>
        public float MaxMana => CoreComp?.MaxMana ?? MaxManaPlaceholder;
        public float RegenPerSecond => CoreComp?.RegenPerSecond ?? RegenPerSecondPlaceholder;

        public float Mana
        {
            get
            {
                if (manaAt >= MaxMana) return MaxMana;
                int now = Find.TickManager?.TicksGame ?? manaTick;
                return Mathf.Min(MaxMana, manaAt + RegenPerSecond * (now - manaTick) / 60f);
            }
        }

        public void SetMana(float value)
        {
            manaAt = Mathf.Clamp(value, 0f, MaxMana);
            manaTick = Find.TickManager?.TicksGame ?? 0;
        }

        public bool TrySpend(float cost)
        {
            // God mode: whatever it is for, it is paid and nothing is taken.
            if (ManaCastUtility.FreeMana) return true;
            float have = Mana;
            if (have < cost) return false;
            SetMana(have - cost);
            return true;
        }

        /// <summary>Mana a point of damage costs a Mana Shield. A placeholder.</summary>
        public static float ShieldManaPerDamage => ManaOdysseySettings.Current.shieldManaPerDamage;
        private static HediffDef shieldDef;
        private static bool shieldLooked;

        /// <summary>
        /// MANA SHIELD: while the hediff is on them, what would hurt the mage
        /// is paid in mana instead. A hit they can pay for does nothing to
        /// them. One they cannot pay for in full is lessened by what mana
        /// they had, takes the rest of it, and breaks the shield.
        /// </summary>
        public override void PostPreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            base.PostPreApplyDamage(ref dinfo, out absorbed);
            if (absorbed || dinfo.Amount <= 0f || !(parent is Pawn pawn) || pawn.Dead || pawn.health == null) return;
            if (!shieldLooked)
            {
                shieldLooked = true;
                shieldDef = DefDatabase<HediffDef>.GetNamedSilentFail("MO_Mana_Shielded");
            }
            if (shieldDef == null) return;
            Hediff shield = pawn.health.hediffSet.GetFirstHediffOfDef(shieldDef);
            if (shield == null) return;
            if (TrySpend(dinfo.Amount * ShieldManaPerDamage))
            {
                absorbed = true;
                return;
            }
            float paid = Mana / ShieldManaPerDamage;
            SetMana(0f);
            dinfo.SetAmount(Mathf.Max(0f, dinfo.Amount - paid));
            pawn.health.RemoveHediff(shield);
        }

        public int CooldownLeft(SpellDef spell)
        {
            // Mana Unbound: nothing waits.
            if (ManaCastUtility.Waived(parent as Pawn, spell)) return 0;
            return ready.TryGetValue(spell, out int tick) ? Mathf.Max(0, tick - Find.TickManager.TicksGame) : 0;
        }

        public void StartCooldown(SpellDef spell)
        {
            if (ManaCastUtility.Waived(parent as Pawn, spell)) return;
            float seconds = ManaCastUtility.Cooldown(parent as Pawn, spell);
            if (seconds > 0f) ready[spell] = Find.TickManager.TicksGame + Mathf.RoundToInt(seconds * 60f);
        }

        public void Request(Job job, SpellContext ctx)
        {
            requests.Clear();           // one order at a time
            requests[job.loadID] = ctx;
            SpellCaster.Warm(ctx?.spell);     // the order is given: its atlases are read while the pawn takes the job
        }

        public SpellContext Peek(Job job)
        {
            return job != null && requests.TryGetValue(job.loadID, out SpellContext ctx) ? ctx : null;
        }

        // -- Preparing --------------------------------------------------------

        /// <summary>
        /// PREPARING. The player has clicked a spell and is choosing where: the
        /// caster's circle is already there, as if they had begun. Called on
        /// the click and then on every frame of the aiming, and that is how
        /// the circle knows the aiming goes on: however it ends (a right
        /// click, another order, the caster deselected), the calls stop and
        /// the circle fades.
        ///
        /// It is only shown. It costs the cast nothing and buys it nothing:
        /// the cast takes its whole time from the moment the target is chosen.
        /// It runs in real time while the game is paused, because it answers
        /// a click, and goes back to the game's time when the cast takes it.
        /// </summary>
        public void Prepare(SpellContext ctx, Pawn over = null, Vector3? spot = null)
        {
            // Already casting: that cast's circle is under them. The next spell's comes once this one is cast or lost.
            if (current != null && !current.released && !current.cancelled) return;
            if (prepared.Alive)
            {
                if (preparedJob >= 0) return;                               // waiting for an order that is about to cast
                if (preparedSpell == ctx.spell) { preparedFrame = Time.frameCount; preparedOver = over; preparedSpot = spot; FacePrepared(); return; }
                prepared.Dismiss();                                         // another spell is being aimed now
            }
            Forget();
            SpellStep step = ManaCastUtility.PrepareStep(ctx.spell);
            if (step == null || !(parent is Pawn pawn) || !pawn.Spawned) return;
            MapComponent_ManaCast watch = pawn.Map.GetComponent<MapComponent_ManaCast>();
            if (watch == null) return;
            // An INSTANCED spell is cast straight at a point: its circle is there, under the cursor, and not
            // under the caster.
            VfxHandle circle = step.at == SpellAnchor.Target
                ? VfxPlayer.Play(step.fx, pawn.Map, spot ?? CursorSpot(pawn), 0f, step.scale * ctx.VisualScale, ctx.level)
                : VfxPlayer.PlayAttached(step.fx, pawn, 0f, step.scale * ctx.VisualScale, ctx.level);
            if (!circle.Alive) return;
            circle.RunWhilePaused(true);
            prepared = circle;
            preparedSpell = ctx.spell;
            preparedStep = step;
            preparedOver = over;
            preparedSpot = spot;
            preparedAhead = step.AheadAt(ctx.Size(1f));
            preparedFrame = Time.frameCount;
            FacePrepared();
            watch.Watch(this);
        }

        /// <summary>True while the player is choosing where to cast this spell (its circle is up, no order given yet).</summary>
        public bool Aiming(SpellDef spell) => preparedSpell == spell && preparedJob < 0 && prepared.Alive && Time.frameCount - preparedFrame <= 2;

        /// <summary>
        /// A circle that STANDS in front of the caster (the step's &lt;stand&gt; and &lt;ahead&gt;) is held out
        /// toward wherever the player is pointing, for as long as they aim. The cast then turns it to its target.
        /// </summary>
        private void FacePrepared()
        {
            SpellStep step = preparedStep;
            if (step != null && step.at == SpellAnchor.Target)
            {
                // An instanced spell's circle goes where the player points: on the spot under the cursor, or,
                // for a spell cast ON someone (<follow>), under the one the cursor is on, wherever they walk.
                if (prepared.Alive && parent is Pawn aiming && aiming.Spawned)
                {
                    Pawn on = step.follow ? preparedOver : null;
                    prepared.SetPosition(on != null && on.Spawned && on.Map == aiming.Map ? Flat(on.DrawPos) : preparedSpot ?? CursorSpot(aiming));
                }
                return;
            }
            if (step == null || (!step.stand && step.ahead <= 0f) || !prepared.Alive || !(parent is Pawn pawn) || !pawn.Spawned) return;
            Vector3 line = UI.MouseMapPosition() - pawn.DrawPos;
            line.y = 0f;
            if (line.sqrMagnitude < 0.01f) return;
            if (step.stand) prepared.Stand(line.AngleFlat());
            if (step.ahead > 0f) prepared.SetOffset(line.normalized * preparedAhead);
        }

        /// <summary>The middle of the cell under the cursor, on the caster's map (the caster's own cell if the cursor is off it).</summary>
        private static Vector3 CursorSpot(Pawn pawn)
        {
            IntVec3 cell = UI.MouseCell();
            if (!cell.InBounds(pawn.Map)) cell = pawn.Position;
            return Flat(cell.ToVector3Shifted());
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        /// <summary>
        /// The target is chosen: the circle now waits for this order's cast to
        /// take it. The circle of a spell cast ON someone (&lt;follow&gt;) is
        /// theirs from this moment: it goes where they go, before the cast has
        /// begun and all through it.
        /// </summary>
        public void Commit(Job job, SpellDef spell)
        {
            if (job == null || !prepared.Alive || preparedJob >= 0 || preparedSpell != spell) return;
            preparedJob = job.loadID;
            if (preparedStep != null && preparedStep.at == SpellAnchor.Target && preparedStep.follow
                && job.targetA.Thing is Pawn on && on.Spawned && on.Map == parent.Map)
            {
                prepared.SetPosition(Flat(on.DrawPos));
                prepared.Follow(on);
            }
        }

        /// <summary>The cast of this order begins: it takes the circle that was waiting for it, if one was.</summary>
        public VfxHandle TakePrepared(Job job, SpellDef spell)
        {
            if (job == null || !prepared.Alive || preparedJob != job.loadID || preparedSpell != spell) return default(VfxHandle);
            VfxHandle circle = prepared;
            Forget();
            return circle;
        }

        /// <summary>
        /// Once a frame for as long as a circle is up (MapComponent_ManaCast).
        /// The one place a circle nobody wants any more is taken away. False
        /// once there is nothing left to watch.
        /// </summary>
        internal bool WatchPrepared()
        {
            if (!prepared.Alive) { Forget(); return false; }
            if (preparedJob < 0)
            {
                // Still being aimed, as of this frame or the one before (the order of the two updates is not ours to know).
                if (Time.frameCount - preparedFrame <= 1) return true;
            }
            else
            {
                // Its order is the caster's job and the cast is about to begin (they may be finishing a swing or a shot).
                Job doing = (parent as Pawn)?.CurJob;
                if (doing != null && doing.loadID == preparedJob) return true;
            }
            prepared.Dismiss();
            Forget();
            return false;
        }

        private void Forget()
        {
            prepared = default(VfxHandle);
            preparedSpell = null;
            preparedStep = null;
            preparedOver = null;
            preparedSpot = null;
            preparedJob = -1;
        }

        /// <summary>How many of this thing the caster keeps now (the Mana tab's Summons row).</summary>
        public int KeptOf(ThingDef def)
        {
            int n = 0;
            for (int i = 0; i < kept.Count; i++) if (kept[i] != null && !kept[i].Destroyed && kept[i].def == def) n++;
            return n;
        }

        /// <summary>Registers a thing the caster can only keep <paramref name="limit"/> of: the oldest goes.</summary>
        public void Keep(Thing thing, int limit)
        {
            kept.RemoveAll(t => t == null || t.Destroyed);
            kept.Add(thing);
            int same = 0;
            for (int i = kept.Count - 1; i >= 0; i--)
            {
                if (kept[i].def != thing.def) continue;
                same++;
                if (same <= limit) continue;
                Thing old = kept[i];
                kept.RemoveAt(i);
                if (!old.Destroyed) Summons.Dismiss(old);
            }
        }

        // With the summoner selected, the ground each of their spirits watches is drawn, as a turret's range is.
        public override void PostDrawExtraSelectionOverlays()
        {
            for (int i = 0; i < kept.Count; i++)
            {
                if (kept[i] is Spirit spirit && spirit.Spawned && spirit.Map == parent.Map && spirit.detect > 0f)
                    GenDraw.DrawRadiusRing(spirit.Position, Mathf.Min(spirit.detect, Spirit.MaxDetect));
            }
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            SpellRun run = current;
            if (run == null || !run.holding || !(parent is Pawn pawn) || pawn.Faction != Faction.OfPlayer) yield break;
            yield return new Command_Action
            {
                defaultLabel = "MO_Cast_Stop".Translate(run.spell.LabelCap.Named("SPELL")),
                defaultDesc = "MO_Cast_StopDesc".Translate(),
                icon = TexCommand.ClearPrioritizedWork,
                action = () => run.EndHold(),
            };
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                int now = Find.TickManager.TicksGame;
                var done = new List<SpellDef>();
                foreach (KeyValuePair<SpellDef, int> kv in ready)
                    if (kv.Key == null || kv.Value <= now) done.Add(kv.Key);
                foreach (SpellDef s in done)
                    if (s != null) ready.Remove(s);
                kept.RemoveAll(t => t == null || t.Destroyed);
                // Nothing to remember, nothing written: a save of a pawn who never cast is untouched.
                if (recallAnchor != null && recallAnchor.Destroyed) recallAnchor = null;
                if (hoard != null && hoard.Destroyed) hoard = null;
                if (ready.Count == 0 && kept.Count == 0 && Mana >= MaxMana && recallAnchor == null && autoCast.Count == 0 && hidden.Count == 0
                    && hoard == null && (pocket == null || pocket.Count == 0)) return;
                manaAt = Mana;
                manaTick = now;
            }
            Scribe_Values.Look(ref manaAt, "moMana", Full);
            Scribe_Values.Look(ref manaTick, "moManaTick");
            Scribe_Collections.Look(ref ready, "moCooldowns", LookMode.Def, LookMode.Value);
            Scribe_Collections.Look(ref kept, "moKept", LookMode.Reference);
            Scribe_References.Look(ref recallAnchor, "moRecall");
            Scribe_Collections.Look(ref autoCast, "moAutoCast", LookMode.Def);
            Scribe_Collections.Look(ref hidden, "moHidden", LookMode.Def);
            Scribe_Deep.Look(ref pocket, "moPocket", this);
            Scribe_References.Look(ref hoard, "moHoard");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (autoCast == null) autoCast = new HashSet<SpellDef>();
                autoCast.RemoveWhere(s => s == null);
                if (hidden == null) hidden = new HashSet<SpellDef>();
                hidden.RemoveWhere(s => s == null);
                if (ready == null) ready = new Dictionary<SpellDef, int>();
                if (kept == null) kept = new List<Thing>();
                kept.RemoveAll(t => t == null);
            }
        }
    }

    /// <summary>
    /// The job of casting a spell.
    ///
    ///   0. only for a spell struck by hand: they go to the target
    ///   1. the caster stops, faces the target, and the circle appears (it is
    ///      already there if the player aimed: the cast goes on with it). A
    ///      bar over them shows the cast. If they are downed, stunned or given
    ///      another order now, the spell is lost and nothing happens
    ///   2. the spell is let go
    ///   3. only for a held spell: they stand and hold it, until its time is
    ///      up, until the player stops it, or until they cannot go on
    ///
    /// Target A is what was aimed at, B the far end of a line, C the caster.
    /// </summary>
    public class JobDriver_ManaCast : JobDriver
    {
        private SpellRun run;
        // The cast toil ended because its time was up, not because it was cut short.
        private bool castDone;

        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        // Every cast is the same JobDef, so the game would take two spells aimed at one spot for one order
        // and drop the second. They are the same order only if they are the same spell.
        public override bool? IsSameJobAs(Job other)
        {
            SpellContext asked = pawn?.TryGetComp<CompManaCast>()?.Peek(other);
            if (asked != null && run != null && asked.spell != run.spell) return false;
            return null;
        }

        public override string GetReport()
        {
            if (run == null) return base.GetReport();
            return (run.holding ? "MO_Job_Holding" : "MO_Job_Casting").Translate(run.spell.label.Named("SPELL"));
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            CompManaCast comp = pawn.TryGetComp<CompManaCast>();

            // A spell struck by hand: first get within reach of whoever it is for. The circle the caster may
            // already have under them goes with them, and the cast starts where they arrive.
            SpellContext asked = comp?.Peek(job);
            if (asked != null && asked.Cast.melee && job.targetA.HasThing && job.targetA.Thing != pawn)
                yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch).FailOnDespawnedOrNull(TargetIndex.A);

            Toil cast = ToilMaker.MakeToil("ManaCast_Cast");
            cast.initAction = () =>
            {
                SpellContext ctx = comp?.Peek(job);
                if (ctx == null) { EndJobWith(JobCondition.Incompletable); return; }    // a job loaded from a save: its spell is gone
                // What the spell needs in hand was checked when it was ordered; it may have been lost on the way to the target.
                if (!ManaCastUtility.HoldsWeaponFor(pawn, ctx.spell)) { EndJobWith(JobCondition.Incompletable); return; }
                pawn.pather?.StopDead();
                // The circle the caster has had on them since the player began to aim, if they did.
                VfxHandle circle = comp.TakePrepared(job, ctx.spell);
                run = new SpellRun
                {
                    caster = pawn,
                    spell = ctx.spell,
                    level = ctx.level,
                    potency = ctx.potency,
                    damage = ctx.damage,
                    rangeFactor = ctx.rangeFactor,
                    target = ctx.Cast.aim == SpellAim.Self ? new LocalTargetInfo(pawn) : job.targetA,
                    lineEnd = job.targetB.IsValid ? job.targetB.Cell : IntVec3.Invalid,
                    prepared = circle,
                };
                if (!run.Begin()) { circle.Dismiss(); run = null; EndJobWith(JobCondition.Incompletable); return; }
                comp.current = run;
            };
            cast.tickAction = () =>
            {
                if (run == null) { EndJobWith(JobCondition.Incompletable); return; }
                Face();
                if (pawn.stances?.stunner != null && pawn.stances.stunner.Stunned) { EndJobWith(JobCondition.InterruptForced); return; }
                if (Find.TickManager.TicksGame >= run.startTick + run.castTicks) { castDone = true; ReadyForNextToil(); }
            };
            cast.handlingFacing = true;
            cast.defaultCompleteMode = ToilCompleteMode.Never;
            cast.WithProgressBar(TargetIndex.C, () => run == null ? 0f : Mathf.Clamp01((Find.TickManager.TicksGame - run.startTick) / (float)Mathf.Max(1, run.castTicks)));
            // A toil's finish actions also run when it ends as planned, just before the next toil: only an early end loses the spell.
            cast.AddFinishAction(() => { if (run != null && !castDone) run.Cancel(); });
            yield return cast;

            Toil release = ToilMaker.MakeToil("ManaCast_Release");
            release.initAction = () =>
            {
                if (run == null) return;
                // The spell is paid for as it is let go. A caster who no longer has the mana (it went while
                // they stood in the circle) loses the cast and nothing else.
                float cost = ManaCastUtility.ManaCost(pawn, run.spell);
                if (comp != null && cost > 0f && !comp.TrySpend(cost))
                {
                    Messages.Message("MO_Cast_NoMana".Translate(cost.ToString("0").Named("COST"), Mathf.FloorToInt(comp.Mana).Named("HAVE")), pawn, MessageTypeDefOf.RejectInput, false);
                    run.Cancel();
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                // An artefact's spell is paid with a charge, not mana.
                Artefacts.CompArtefact art = Artefacts.Artefact.For(pawn, run.spell);
                if (art != null && !art.Spend())
                {
                    art.CanBeUsed(out string none);
                    Messages.Message(none, pawn, MessageTypeDefOf.RejectInput, false);
                    run.Cancel();
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                art?.PayPrice(pawn);
                // A Black Flash's free spell was this one: spent as it is paid, before the spell is let go (a blow
                // of this very cast may land the next Black Flash).
                SpellCrit.Spend(pawn);
                run.Release();
                comp?.StartCooldown(run.spell);
                // Spells cast are counted: certain counts of them give the mage a spell point (not an artefact's).
                pawn.TryGetComp<Core.CompManaCore>()?.Notify_SpellCast(run.spell, points: art == null);
            };
            release.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return release;

            Toil hold = ToilMaker.MakeToil("ManaCast_Hold");
            hold.tickAction = () =>
            {
                if (run == null || !run.holding) { ReadyForNextToil(); return; }
                Face();
                if (pawn.stances?.stunner != null && pawn.stances.stunner.Stunned) { run.EndHold(); ReadyForNextToil(); return; }
                run.HoldTick();
                if (!run.holding) ReadyForNextToil();
            };
            hold.handlingFacing = true;
            hold.defaultCompleteMode = ToilCompleteMode.Never;
            hold.AddFinishAction(() => run?.EndHold());
            yield return hold;

            AddFinishAction(cond =>
            {
                if (run == null) return;
                if (ManaCastAI.Trace != null && !run.released)      // the bench's battles: who broke a cast off, and how
                    ManaCastAI.Trace.Add($"{Find.TickManager.TicksGame} {pawn.LabelShort}: {run.spell.LabelCap} LOST ({cond}) via "
                        + string.Join(" < ", new System.Diagnostics.StackTrace().GetFrames().Skip(2).Take(7).Select(f => f.GetMethod()?.Name)));
                run.Cancel();
                if (comp != null && comp.current == run) comp.current = null;
            });
        }

        private void Face()
        {
            if (run == null || run.Cast.aim == SpellAim.Self) return;
            Vector3 at = run.holding ? run.aimPos : (job.targetA.HasThing && job.targetA.Thing.Spawned ? job.targetA.Thing.DrawPos : job.targetA.Cell.ToVector3Shifted());
            if (run.Cast.aim == SpellAim.Line && job.targetB.IsValid) at = (job.targetA.Cell.ToVector3Shifted() + job.targetB.Cell.ToVector3Shifted()) * 0.5f;
            pawn.rotationTracker?.FaceCell(at.ToIntVec3());
        }
    }

    /// <summary>
    /// Gives every humanlike race, and every race of mages (RaceMagic), the Mana Cast comp. Done on the loaded Defs,
    /// not with an XML patch or Harmony: it reaches races added by other mods.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class ManaCastBoot
    {
        static ManaCastBoot()
        {
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def.race == null || !def.race.Humanlike && RaceMagic.Of(def)?.mage != true) continue;
                if (def.comps == null) def.comps = new List<CompProperties>();
                if (!def.comps.Any(c => c.compClass == typeof(CompManaCast)))
                    def.comps.Add(new CompProperties(typeof(CompManaCast)));
            }
        }
    }
}
