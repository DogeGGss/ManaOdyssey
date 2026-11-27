using System.Collections.Generic;
using ManaOdyssey.Vfx;
using UnityEngine;
using Verse;

namespace ManaOdyssey
{
    /// <summary>The seven tiers of magic, lowest first. A tier is how high the magic is, not how strong a mage is.</summary>
    public enum SpellTier { Novice, Adept, Expert, Saint, King, Emperor, God }

    /// <summary>What a spell is aimed at.</summary>
    public enum SpellTarget
    {
        /// <summary>The caster. No targeting.</summary>
        Self,
        /// <summary>A spot on the ground.</summary>
        Cell,
        /// <summary>Someone (or the cell they stand on).</summary>
        Pawn,
    }

    /// <summary>A place a step of a spell can be played at, or fly between.</summary>
    public enum SpellAnchor { None, Caster, Target, Sky }

    /// <summary>
    /// A spell. Its steps are how it LOOKS: which effects it plays, where and
    /// when. Its <c>cast</c> block is how it is cast and what it does to the
    /// world (Mana Cast, see <see cref="SpellCast"/>); a spell without one
    /// can only be looked at. What it costs and how it is learned are not
    /// designed yet.
    ///
    /// The Forge studio reads these same Defs (Defs/Spells) to play a whole
    /// spell in its Spells view, and <see cref="SpellCaster"/> plays them in
    /// the game. One description, two players: change a step here and both
    /// follow. The studio's reading of a step is VfxForge/core/spell.js and
    /// its staging is stageForSpell in studio.js; keep SpellCaster in step
    /// with those.
    /// </summary>
    public class SpellDef : Def
    {
        /// <summary>The affinity: "Fire". Also the prefix of its elements (Fire_...).</summary>
        public string affinity = "Fire";
        /// <summary>The path inside the affinity's tree: Blaze, Cinder, Phoenix, Hearth.</summary>
        public string path;
        public SpellTier tier = SpellTier.Novice;
        /// <summary>How far the target can be, in cells. Ignored for a Self spell.</summary>
        public float range;
        public SpellTarget target = SpellTarget.Cell;
        public List<SpellStep> steps;
        /// <summary>How it is cast and what it does. The studio does not read it.</summary>
        public SpellCast cast;
        /// <summary>
        /// What levels 2 to 5 add, written by hand: four passive effects on this spell, the last its mastery. Unset, they
        /// are worked out from its cast (<see cref="SpellLevels"/>). Every level also makes it 20% larger and stronger.
        /// </summary>
        public List<PassiveEffect> levels;

        /// <summary>The index of the step with that id, or -1.</summary>
        public int StepIndex(string id)
        {
            if (id == null || steps == null) return -1;
            for (int i = 0; i < steps.Count; i++)
                if (steps[i].id == id) return i;
            return -1;
        }

        /// <summary>The effect of the step with that id, or null.</summary>
        public VfxDef StepFx(string id)
        {
            int i = StepIndex(id);
            return i < 0 ? null : steps[i].fx;
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string e in base.ConfigErrors()) yield return e;
            if (target != SpellTarget.Self && range <= 0f) yield return $"a {target} spell needs a <range>";
            if (steps.NullOrEmpty()) { yield return "no <steps>"; yield break; }
            var ids = new HashSet<string>();
            for (int i = 0; i < steps.Count; i++)
            {
                SpellStep s = steps[i];
                if (s.fx == null)
                {
                    // A step with an id and no picture is a moment only (a Spellforge spell's marker): it fires when it starts.
                    if (s.id != null) ids.Add(s.id);
                    else yield return $"step {i} has no <fx>";
                    continue;
                }
                if (s.after != null && !ids.Contains(SpellStep.Moment(s.after))) yield return $"step {i} ({s.fx.defName}) starts <after> \"{s.after}\", which no earlier step is called";
                if (s.releaseAt != null && !ids.Contains(s.releaseAt)) yield return $"step {i} ({s.fx.defName}) has <releaseAt> \"{s.releaseAt}\", which no earlier step is called";
                if (s.line != null && s.line.count < 1) yield return $"step {i} ({s.fx.defName}) has a <line> with no copies";
                if (s.follow && (s.at != SpellAnchor.Target || s.to != SpellAnchor.None)) yield return $"step {i} ({s.fx.defName}) has <follow>, which only means something on a step <at> the Target";
                if (s.to == SpellAnchor.None && s.from != SpellAnchor.None) yield return $"step {i} ({s.fx.defName}) has a <from> without a <to>";
                if (s.to == SpellAnchor.None && s.span) yield return $"step {i} ({s.fx.defName}) has <span> without a <to>";
                if (s.to != SpellAnchor.None && s.line != null) yield return $"step {i} ({s.fx.defName}) has a <line> and a <to>: only a placed effect can be a row";
                bool flies = s.to != SpellAnchor.None && !s.span;
                if (!flies && (s.Curved || s.every > 0f || s.scatter > 0f)) yield return $"step {i} ({s.fx.defName}) has <curve>, <every> or <scatter>, which only mean something on a flight (a <to> without <span>)";
                if (s.curve.min < 0f || s.curve.max < s.curve.min) yield return $"step {i} ({s.fx.defName}) has a <curve> that is not \"least~most\", both 0 or more";
                if (s.every < 0f || s.scatter < 0f) yield return $"step {i} ({s.fx.defName}) has a negative <every> or <scatter>";
                if (s.every > 0f && s.hold <= 0f) yield return $"step {i} ({s.fx.defName}) is launched again <every> {s.every} s but has no <hold> to say for how long";
                if (s.stand && (s.to != SpellAnchor.None || s.line != null)) yield return $"step {i} ({s.fx.defName}) has <stand> with a <to> or a <line>: only one placed effect can stand";
                if (s.ahead < 0f || s.spread < 0f) yield return $"step {i} ({s.fx.defName}) has a negative <ahead> or <spread>";
                if (s.spread > 0f && !flies) yield return $"step {i} ({s.fx.defName}) has <spread>, which only means something on a flight (a <to> without <span>)";
                if (s.id != null) ids.Add(s.id);
            }
            if (cast != null)
            {
                foreach (string e in cast.ConfigErrors(this)) yield return e;
            }
            if (levels != null && (levels.Count != 4 || levels.Exists(l => l == null || l.MageWide)))
                yield return "<levels> must be four effects on the spell itself (levels 2 to 5), none of MaxMana or Regen";
        }
    }

    /// <summary>
    /// One effect of a spell: what to play, where, and when.
    ///
    /// When: <c>after</c> names an earlier step; this one starts at that step's
    /// moment (see <c>id</c>), plus <c>delay</c>. Without <c>after</c>, <c>delay</c>
    /// counts from the start of the cast.
    /// Where: <c>at</c> (Caster or Target), or a flight or a beam <c>from</c> one
    /// anchor <c>to</c> another.
    /// </summary>
    public class SpellStep
    {
        public VfxDef fx;

        /// <summary>
        /// A name later steps can start from. The moment it stands for: when
        /// this step arrives (a flight), is released (a held loop), or simply
        /// starts; or <c>mark</c> seconds after it starts, when that is set.
        /// </summary>
        public string id;
        public string after;

        /// <summary>
        /// The step whose moment an <c>after</c> names: "spear/end" (where a flight finally stops, once, however many it
        /// cut through on the way; ManaCastUtility.EndMark) is the spear's. A real cast tells the two apart (SpellRun).
        /// </summary>
        public static string Moment(string after) =>
            after != null && after.EndsWith("/end") ? after.Substring(0, after.Length - 4) : after;
        public float delay;
        /// <summary>Puts this step's moment a fixed time after it starts: the Meteor lands 1.8 s into its own effect.</summary>
        public float mark = -1f;

        public SpellAnchor at = SpellAnchor.Caster;
        /// <summary>
        /// For a step at the Target: ride the targeted pawn as they move (a buff
        /// on a person, a wound being closed). Without it the effect stays on the
        /// ground where the target stood when the spell was cast.
        /// </summary>
        public bool follow;
        public SpellAnchor from = SpellAnchor.None;
        public SpellAnchor to = SpellAnchor.None;
        /// <summary>Seconds a projectile takes from <c>from</c> to <c>to</c>.</summary>
        public float flight = 0.5f;
        /// <summary>A beam along the line instead of a flight.</summary>
        public bool span;
        /// <summary>Where "Sky" is, in cells east and north of the target.</summary>
        public Vector2 sky = new Vector2(7f, 11f);
        /// <summary>
        /// Cells east and north of where a step at the Target (or in the Sky) would be: one of a Spellforge burst's
        /// copies, each a little off the spot (the studio's dx, dy). Its moment is there too.
        /// </summary>
        public Vector2 offset;

        /// <summary>A looping effect is held this long past its first loop, then released at the end of the cycle it is in.</summary>
        public float hold;
        /// <summary>A looping effect is released at that step's moment instead.</summary>
        public string releaseAt;

        public float scale = 1f;
        /// <summary>Turn the effect to face from the caster to the target (a cone).</summary>
        public bool aim;
        /// <summary>Play a row of copies across the aim, centred on the spot (a wall).</summary>
        public SpellLine line;

        /// <summary>
        /// A flight that CURVES: how far it swings out to one side, as a share
        /// of its length ("0.2~0.6": each flight takes its own, between the
        /// two). Which side is drawn too, and a stream (<c>every</c>) goes left
        /// and right in turn. Unset, the flight is straight.
        /// </summary>
        public FloatRange curve;
        /// <summary>
        /// Where along its line a curved flight is pulled out, 0 to 1. 0.5 is
        /// an even arc. Nearer 0 it swings out at once and comes in almost
        /// straight: something that homes in on its target.
        /// </summary>
        public float curveAt = 0.5f;
        /// <summary>
        /// A STREAM: the flight is launched again this often, in seconds, for
        /// as long as the step is held (<c>hold</c>; when the spell is cast
        /// for real and held, for as long as the caster holds it). Every one
        /// that arrives is a moment of this step: what comes <c>after</c> it
        /// plays each time, where that one landed.
        /// </summary>
        public float every;
        /// <summary>Each flight lands within this many cells of the target, so the hits of a stream do not stack on one point.</summary>
        public float scatter;

        /// <summary>
        /// The effect STANDS: it is played upright and facing the target, as
        /// a circle held out in front of the caster is, instead of lying on
        /// the ground (<see cref="VfxHandle.Stand"/>). It turns with the aim.
        /// </summary>
        public bool stand;
        /// <summary>
        /// That many cells toward the target from the caster: where a circle
        /// held in front of the hands is, and where a flight that comes out
        /// of it starts. Only for a step at, or flying from, the Caster.
        /// It grows with the spell (level and potency), but by a third of
        /// what the picture grows by (<see cref="VfxStanding.Reach"/>): a
        /// circle drawn larger is held a little further out, so that it does
        /// not close in on its caster, and no more, so that it does not
        /// leave them either.
        /// </summary>
        public float ahead;

        /// <summary><c>ahead</c> for a spell drawn <paramref name="grow"/> times larger than written.</summary>
        public float AheadAt(float grow) => ahead * VfxStanding.Reach(grow);
        /// <summary>
        /// Each flight leaves from a point up to that many cells to either side of its start, across the aim:
        /// out of a circle, not out of one point. It grows with the spell too, as the circle does.
        /// </summary>
        public float spread;

        public bool Curved => curve.max > 0f;

        /// <summary>A copy of this step to change (a Spellforge spell is made of copies of other spells' steps).</summary>
        public SpellStep Copy()
        {
            var c = (SpellStep)MemberwiseClone();
            if (line != null) c.line = new SpellLine { count = line.count, spacing = line.spacing, stagger = line.stagger };
            return c;
        }

        /// <summary>
        /// Played without its impact frame: a copy of a step (a Spellforge spell plays its look again and again; only
        /// the first one flashes the screen).
        /// </summary>
        public bool quiet;

        /// <summary>The offset as a ground vector (x east, z north).</summary>
        public Vector3 Offset3 => new Vector3(offset.x, 0f, offset.y);

        /// <summary>
        /// Where a flight of this step that would leave from <paramref name="from"/> toward <paramref name="to"/>
        /// really leaves from: <c>ahead</c> and <c>spread</c>, grown for a spell drawn <paramref name="grow"/> times
        /// larger than written (its level and its caster's potency).
        /// </summary>
        public Vector3 LeavesFrom(Vector3 from, Vector3 to, float grow = 1f)
        {
            if (ahead <= 0f && spread <= 0f) return from;
            Vector3 line = to - from;
            line.y = 0f;
            if (line.sqrMagnitude < 0.0001f) return from;
            Vector3 dir = line.normalized;
            var right = new Vector3(dir.z, 0f, -dir.x);
            return from + dir * AheadAt(grow) + (spread > 0f ? right * (Rand.Range(-spread, spread) * grow) : Vector3.zero);
        }

        /// <summary>
        /// The bend of flight number <paramref name="n"/> of this step from
        /// <paramref name="from"/> to <paramref name="to"/>, for
        /// <see cref="VfxPlayer.PlayTravel"/>. Zero for a straight flight.
        /// </summary>
        public Vector3 BendFor(Vector3 from, Vector3 to, int n, bool rightFirst)
        {
            if (!Curved) return Vector3.zero;
            float side = curve.RandomInRange * ((n % 2 == 0) == rightFirst ? 1f : -1f);
            return VfxPlayer.Bend(from, to, side, curveAt);
        }

        /// <summary>Where one flight of this step lands, when it is meant for <paramref name="to"/>: off it by <c>scatter</c> at most.</summary>
        public Vector3 Scattered(Vector3 to)
        {
            if (scatter <= 0f) return to;
            Vector2 off = Rand.InsideUnitCircle * scatter;
            return to + new Vector3(off.x, 0f, off.y);
        }

        /// <summary>
        /// How long after one launch of a stream the next one goes: <c>every</c>, a little uneven so that
        /// the stream does not tick like a clock.
        /// </summary>
        public float NextLaunch => every * Rand.Range(0.75f, 1.25f);
    }

    public class SpellLine
    {
        public int count = 1;
        /// <summary>Cells between two copies.</summary>
        public float spacing = 1f;
        /// <summary>Seconds between the start of one copy and the next.</summary>
        public float stagger;
    }
}
