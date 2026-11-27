using System.Collections.Generic;
using ManaOdyssey.Core;
using ManaOdyssey.Vfx;
using ManaOdyssey.Vfx.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Forge
{
    /// <summary>
    /// Makes the SpellDef of a spell of one's own (<see cref="SpellRecipe"/>): how it LOOKS is built out of its looks'
    /// own steps exactly as the page builds its rehearsal (compose() in AManaOdyssey-Dev/VfxForge/studio/spellforge.html,
    /// with chainOf, repeated, fanOut, fanIn, dropFlights: CHANGE BOTH); what it DOES is made here for each link from its
    /// form and the page's numbers (<see cref="Spellforge.Hit"/>), in the damage its look deals, with its rider.
    ///
    /// The first link is cast by the mage: its circle (the first link's affinity, the spell's tier) is where its look
    /// had it. Every next link happens WHERE THE ONE BEFORE STRUCK, at the moment it did (its steps hang on that moment,
    /// and so do its effects): what its look threw from the mage is thrown out from there (a bolt splits, a beam forks),
    /// what its look played on the mage plays there. Where two links of different natures meet, the reaction of the two
    /// happens on everyone the second harms (an effect's affinity "A&gt;B", <see cref="Reactions"/>).
    /// </summary>
    public static class SpellComposer
    {
        private const string CastMark = ManaCastUtility.CastMark;
        private static readonly string[] TierNames = { "Novice", "Adept", "Expert", "Saint", "King", "Emperor", "God" };
        /// <summary>Seconds a Spellforge wall stands. MINE, a placeholder.</summary>
        private const float WallSeconds = 8f;

        public static bool IsCircle(VfxDef fx)
        {
            string n = fx?.defName;
            if (n == null || !n.StartsWith("MO_")) return false;
            foreach (string t in TierNames) if (n.EndsWith("_Cast_" + t)) return true;
            return false;
        }

        private static VfxDef CircleFor(string affinity, int tier) =>
            DefDatabase<VfxDef>.GetNamedSilentFail("MO_" + affinity + "_Cast_" + TierNames[tier])
            ?? DefDatabase<VfxDef>.GetNamedSilentFail("MO_" + (AffinityVariantDef.Named(affinity)?.parent ?? "Mana") + "_Cast_" + TierNames[tier]);

        // The page's dice(): the same jitter for the same chain.
        private static float Dice(int k)
        {
            float x = Mathf.Sin(k * 127.1f + 311.7f) * 43758.5453f;
            return x - Mathf.Floor(x);
        }

        private static float R2(float v) => Mathf.Round(v * 100f) / 100f;

        private static bool Flies(SpellStep s) => s.to != SpellAnchor.None && !s.span;
        private static bool FromMage(SpellStep s) => s.to != SpellAnchor.None && (s.from == SpellAnchor.None || s.from == SpellAnchor.Caster);
        private static bool Loops(SpellStep s) => s.fx?.Comp != null && s.fx.Comp.hasLoop;

        // ── The page's step tools ────────────────────────────────────────────

        /// <summary>The steps that follow <paramref name="root"/>, however deep, and their ids (the root's among them).</summary>
        private static List<SpellStep> ChainOf(List<SpellStep> ds, SpellStep root, out HashSet<string> ids)
        {
            var chained = new List<SpellStep>();
            ids = new HashSet<string> { root.id };
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (SpellStep s in ds)
                {
                    if (s == root || chained.Contains(s) || s.after == null || !ids.Contains(SpellStep.Moment(s.after))) continue;
                    chained.Add(s);
                    if (s.id != null) ids.Add(s.id);
                    grew = true;
                }
            }
            return chained;
        }

        // An id, renamed for copy k when it is one of those copied.
        private static string Re(string id, HashSet<string> ids, string suffix)
        {
            if (id == null) return null;
            string m = SpellStep.Moment(id);
            return ids.Contains(m) ? m + suffix + id.Substring(m.Length) : id;
        }

        /// <summary>Plays again <paramref name="n"/> times what starts at <paramref name="moment"/>, <paramref name="gap"/> seconds apart and up to <paramref name="jitter"/> cells about the spot.</summary>
        private static List<SpellStep> Repeated(List<SpellStep> ds, string moment, int n, float gap, float jitter)
        {
            var chain = new List<SpellStep>();
            var ids = new HashSet<string>();
            void Add(SpellStep s)
            {
                if (chain.Contains(s)) return;
                chain.Add(s);
                if (s.id == null) return;
                ids.Add(s.id);
                foreach (SpellStep x in ds) if (x.after != null && SpellStep.Moment(x.after) == s.id) Add(x);
            }
            foreach (SpellStep s in ds) if (s.after == moment) Add(s);
            var result = new List<SpellStep>(ds);
            for (int k = 1; k < n; k++)
            {
                float a = Dice(k) * Mathf.PI * 2f, d = jitter * Mathf.Sqrt(Dice(k + 31));
                var off = new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
                string suffix = "~" + k;
                foreach (SpellStep s in chain)
                {
                    SpellStep c = s.Copy();
                    c.quiet = true;     // the first one flashes the screen, not every copy of it
                    if (c.id != null) c.id = s.id + suffix;
                    if (s.after != null && ids.Contains(SpellStep.Moment(s.after))) c.after = Re(s.after, ids, suffix);
                    else c.delay = s.delay + k * gap;
                    if (s.releaseAt != null && ids.Contains(s.releaseAt)) c.releaseAt = s.releaseAt + suffix;
                    if (c.at == SpellAnchor.Target && c.to == SpellAnchor.None) c.offset = s.offset + off;
                    if (c.to == SpellAnchor.Target && !c.span && jitter > 0f) c.scatter = Mathf.Max(s.scatter, jitter);
                    result.Add(c);
                }
            }
            return result;
        }

        /// <summary>What flew (or reached) from the mage flies out from where the last link struck, to <paramref name="n"/> points round it.</summary>
        private static List<SpellStep> FanOut(List<SpellStep> ds, SpellStep root, int n, float radius, List<string> rootIds)
        {
            List<SpellStep> chained = ChainOf(ds, root, out HashSet<string> ids);
            var result = ds.FindAll(s => s != root && !chained.Contains(s));
            for (int k = 0; k < n; k++)
            {
                float a = 0.5f + k / (float)n * Mathf.PI * 2f;
                var off = new Vector2(R2(Mathf.Cos(a) * radius), R2(Mathf.Sin(a) * radius));
                string suffix = "~" + k;
                SpellStep fl = root.Copy();
                fl.id = Re(root.id, ids, suffix);
                fl.from = SpellAnchor.Target;
                fl.to = SpellAnchor.Sky;
                fl.sky = off;
                fl.delay = root.delay + k * 0.05f;
                fl.ahead = 0f; fl.spread = 0f; fl.every = 0f; fl.scatter = 0f; fl.curve = default(FloatRange); fl.curveAt = 0.5f;
                if (!fl.span) fl.hold = 0f;
                result.Add(fl);
                rootIds.Add(fl.id);
                foreach (SpellStep s in chained)
                {
                    SpellStep c = s.Copy();
                    c.id = Re(s.id, ids, suffix);
                    c.after = Re(s.after, ids, suffix);
                    if (s.releaseAt != null) c.releaseAt = Re(s.releaseAt, ids, suffix);
                    if (c.at == SpellAnchor.Target) { c.at = SpellAnchor.Sky; c.sky = off; }
                    result.Add(c);
                }
            }
            return result;
        }

        /// <summary>A ring of <paramref name="n"/> small circles round the target, each throwing the bolt in at it.</summary>
        private static List<SpellStep> FanIn(List<SpellStep> ds, SpellStep root, int n, float radius, SpellStep circle, List<SpellStep> circles, List<string> rootIds)
        {
            List<SpellStep> chained = ChainOf(ds, root, out HashSet<string> ids);
            var result = ds.FindAll(s => s != root && !chained.Contains(s));
            for (int k = 0; k < n; k++)
            {
                float a = Mathf.PI / 2f + k / (float)n * Mathf.PI * 2f;
                var off = new Vector2(R2(Mathf.Cos(a) * radius), R2(Mathf.Sin(a) * radius));
                string suffix = "~" + k;
                circles.Add(new SpellStep { fx = circle.fx, id = k == 0 ? CastMark : CastMark + suffix, delay = k * 0.06f, scale = 0.42f, at = SpellAnchor.Sky, sky = off, hold = circle.hold });
                SpellStep fl = root.Copy();
                fl.id = Re(root.id, ids, suffix);
                fl.from = SpellAnchor.Sky;
                fl.to = SpellAnchor.Target;
                fl.sky = off;
                fl.after = CastMark;
                fl.delay = 0.1f + k * 0.07f;
                fl.ahead = 0f; fl.spread = 0f; fl.every = 0f; fl.hold = 0f; fl.scatter = 0f; fl.curve = default(FloatRange); fl.curveAt = 0.5f;
                result.Add(fl);
                rootIds.Add(fl.id);
                foreach (SpellStep s in chained)
                {
                    SpellStep c = s.Copy();
                    c.id = Re(s.id, ids, suffix);
                    c.after = Re(s.after, ids, suffix);
                    if (s.releaseAt != null) c.releaseAt = Re(s.releaseAt, ids, suffix);
                    result.Add(c);
                }
            }
            return result;
        }

        /// <summary>A later link does not throw from the mage what it was made to throw: its flights from them go, and what followed them starts at the moment it starts.</summary>
        private static List<SpellStep> DropFlights(List<SpellStep> ds, string moment)
        {
            var gone = new Dictionary<string, string>();
            var result = new List<SpellStep>();
            foreach (SpellStep s in ds)
            {
                if (FromMage(s)) { if (s.id != null) gone[s.id] = s.after ?? moment; continue; }
                if (s.after != null && gone.TryGetValue(SpellStep.Moment(s.after), out string to)) s.after = to;
                if (s.releaseAt != null && gone.ContainsKey(s.releaseAt)) s.releaseAt = null;
                result.Add(s);
            }
            return result;
        }

        /// <summary>The first step of a link that starts at its moment, given an id when it has none (and then a moment as it starts).</summary>
        private static SpellStep Head(List<SpellStep> ds, string moment, string P)
        {
            SpellStep head = ds.Find(s => s.after == moment && !FromMage(s)) ?? ds.Find(s => s.after == moment);
            if (head != null && head.id == null) { head.id = P + ":body"; head.mark = 0f; }
            return head;
        }

        /// <summary>When a step's moment comes, in seconds after it starts, as the looks-only caster works it out.</summary>
        private static float MomentAfterStart(SpellStep s)
        {
            if (s.mark >= 0f) return s.mark;
            VfxComp comp = s.fx?.Comp;
            if (comp == null || !comp.hasLoop) return 0f;
            return (float)(s.hold > 0f ? VfxEvaluator.GracefulRelease(comp, comp.loopEnd + s.hold) : comp.loopEnd);
        }

        // ── The donor's own effect for a form ────────────────────────────────

        private static SpellEffect MainOf(SpellDef d, Form f)
        {
            if (d.cast?.effects == null) return null;
            foreach (SpellEffect e in d.cast.effects)
            {
                switch (f)
                {
                    case Form.Bolt: if (e is SpellEffect_Strike || e is SpellEffect_Burst) return e; break;
                    case Form.Burst: if (e is SpellEffect_Burst) return e; break;
                    case Form.Beam: if (e is SpellEffect_Beam || e is SpellEffect_Lance) return e; break;
                    case Form.Cone: if (e is SpellEffect_Cone) return e; break;
                    case Form.Wall: if (e is SpellEffect_Zone || e is SpellEffect_Burst || e is SpellEffect_Strike || e is SpellEffect_Sweep) return e; break;
                    case Form.Rain: if (e is SpellEffect_Barrage) return e; break;
                    case Form.Zone: if (e is SpellEffect_Zone) return e; break;
                    case Form.Strike: if (e is SpellEffect_Strike || e is SpellEffect_FlashStrike || e is SpellEffect_Flurry || e is SpellEffect_Sweep) return e; break;
                    case Form.Dash: if (e is SpellEffect_Dash || e is SpellEffect_Leap) return e; break;
                    case Form.Aura: if (e is SpellEffect_Hediff) return e; break;
                }
            }
            return null;
        }

        /// <summary>The damage a look deals: the first its cast names, else what its first harming effect deals by default.</summary>
        public static DamageDef DamageOf(SpellDef d)
        {
            DamageDef found = null;
            bool burns = false, any = false;
            void Look(List<SpellEffect> list)
            {
                if (list == null) return;
                foreach (SpellEffect e in list)
                {
                    if (found != null || e == null) return;
                    if (e is SpellEffect_Barrage b) { Look(b.effects); continue; }
                    var field = e.GetType().GetField("damageDef");
                    if (field == null) continue;
                    if (field.GetValue(e) is DamageDef def) { found = def; return; }
                    if (!any) { any = true; burns = e is SpellEffect_Zone || e is SpellEffect_Chain; }
                }
            }
            Look(d.cast?.effects);
            if (found != null) return found;
            if (any) return burns ? DamageDefOf.Burn : DamageDefOf.Flame;
            return Reactions.NatureOf(d.affinity) == Reactions.Nature.Heat ? DamageDefOf.Flame : DamageDefOf.Blunt;
        }

        // ── The riders (MINE, from each affinity's own hediffs and roles) ────

        private sealed class Rider
        {
            public SpellOnHit onHit;
            public float ignite, stagger, stun, leech, knockback;
        }

        private static HediffDef H(string name) => DefDatabase<HediffDef>.GetNamedSilentFail(name);

        private static Rider RiderOf(SpellLink l, DamageDef d)
        {
            if (l.rider <= 0 || l.form == Form.Aura) return null;
            var r = new Rider();
            string key = Spellforge.RiderKey(l.affinity) + "_" + l.rider;
            SpellOnHit Lay(string hediff, float severity = 1f) => new SpellOnHit { hediff = H(hediff), severity = severity, damageDef = d };
            switch (key)
            {
                case "Mana_1": r.onHit = Lay("MO_Mana_Silenced"); break;
                case "Mana_2": r.onHit = new SpellOnHit { mana = 6f }; break;
                case "Fire_1": r.ignite = 1f; break;
                case "Fire_2": r.onHit = Lay("MO_Fire_BurningBrand"); break;
                case "Water_1": r.onHit = Lay("MO_Water_Soaked"); break;
                case "Water_2": r.onHit = Lay("MO_HadalWater_Drowning"); break;
                case "Earth_1": r.stagger = 1.5f; break;
                case "Earth_2": r.stun = 1.5f; break;
                case "Wind_1": r.knockback = 3f; break;
                case "Wind_2": r.onHit = Lay("MO_Blood_Opened"); break;
                case "Wood_1": r.onHit = Lay("MO_Wood_Rooted"); break;
                case "Wood_2": r.onHit = new SpellOnHit { hediff = HediffDefOf.ToxicBuildup, severity = 0.08f }; break;
                case "Lightning_1": r.stun = 1f; break;
                case "Lightning_2": r.onHit = new SpellOnHit { jump = 1, damageDef = d }; break;
                case "Cloud_1": r.onHit = Lay("MO_Cloud_Lulled"); break;
                case "Cloud_2": r.onHit = Lay("MO_Light_Blinded"); break;
                case "Explosion_1": r.knockback = 4f; break;
                case "Explosion_2": r.stun = 0.8f; r.stagger = 2f; break;
                case "Metal_1": r.onHit = Lay("MO_Metal_Sundered"); break;
                case "Metal_2": r.onHit = Lay("MO_Blood_Opened"); break;
                case "Ice_1": r.onHit = Lay("MO_Ice_Chilled"); break;
                case "Ice_2": r.stun = 2.5f; break;
                case "Blood_1": r.leech = 0.3f; break;
                case "Blood_2": r.onHit = Lay("MO_Blood_Opened"); break;
                case "Light_1": r.onHit = Lay("MO_Light_Dazzled"); break;
                case "Light_2": r.onHit = new SpellOnHit { purge = true }; break;
                case "Dark_1": r.onHit = Lay("MO_Dark_Sapped"); break;
                case "Dark_2": r.onHit = Lay("MO_Dark_Withered"); break;
                case "Star_1": r.onHit = Lay("MO_Reaction_Shattered"); break;
                case "Star_2": r.onHit = new SpellOnHit { again = 0.5f, damageDef = d }; break;
                case "Time_1": r.onHit = Lay("MO_Time_Slowed"); break;
                case "Time_2": r.onHit = new SpellOnHit { years = 1f }; break;
                case "Death_1": r.onHit = Lay("MO_Death_Chill"); break;
                case "Death_2": r.onHit = Lay("MO_Death_Dread", 0.4f); break;
                case "AntiMagic_1": r.onHit = new SpellOnHit { purge = true }; break;
                case "AntiMagic_2": r.onHit = Lay("MO_AntiMagic_Silenced"); break;
            }
            if (r.onHit != null && r.onHit.hediff == null && r.onHit.mana <= 0f && !r.onHit.purge && r.onHit.jump <= 0 && r.onHit.again <= 0f && r.onHit.years <= 0f) r.onHit = null;
            return r;
        }

        // ── Composing ────────────────────────────────────────────────────────

        /// <summary>The SpellDef of the recipe, not yet in the database. Null when one of its looks is gone.</summary>
        public static SpellDef Compose(SpellRecipe R)
        {
            if (R == null || R.Count == 0) return null;
            int count = R.Count, t = Mathf.Clamp(R.tier, 0, 6);
            var donors = new SpellDef[count];
            for (int i = 0; i < count; i++)
            {
                donors[i] = R.links[i].Look;
                if (donors[i]?.steps == null || donors[i].cast == null) return null;
            }
            SpellLink first = R.links[0];
            bool nova = first.form == Form.Burst && first.style == 1, fall = first.form == Form.Bolt && first.style == 1, ring = first.form == Form.Bolt && first.style == 2;
            var cast = new SpellCast
            {
                castTime = Spellforge.CastTime(R),
                cooldown = Spellforge.Cooldown(R),
                mana = Spellforge.ManaCost(R),
                effects = new List<SpellEffect>(),
                flights = new List<SpellFlight>(),
            };
            var spell = new SpellDef
            {
                defName = R.DefName,
                label = Spellforge.NameOf(R),
                description = Spellforge.Describe(R),
                affinity = first.affinity,
                tier = (SpellTier)t,
                steps = new List<SpellStep>(),
                cast = cast,
            };
            AimFor(R, donors[0], spell, cast);

            // The cast circle: the first link's affinity, the spell's tier, where the first link's look has it.
            SpellStep donorCircle = donors[0].steps.Find(s => IsCircle(s.fx));
            SpellStep circle = donorCircle != null ? donorCircle.Copy() : new SpellStep { at = SpellAnchor.Caster };
            circle.fx = CircleFor(first.affinity, t) ?? donorCircle?.fx;
            if (circle.fx == null) return null;
            circle.id = CastMark;
            circle.hold = Mathf.Clamp(cast.castTime - 0.7f, 0f, 2.5f);
            circle.after = null;
            circle.delay = 0f;
            if (circle.stand) { circle.scale = Spellforge.Stand[t].x; circle.ahead = Spellforge.Stand[t].y; }
            if (nova || fall) { circle.stand = false; circle.ahead = 0f; circle.scale = 1f; circle.at = nova ? SpellAnchor.Caster : SpellAnchor.Target; }
            if (cast.aim == SpellAim.Self) circle.at = SpellAnchor.Caster;
            circle.follow = circle.at == SpellAnchor.Target && cast.aim == SpellAim.Thing;
            if (!ring) spell.steps.Add(circle);

            string moment = CastMark;
            var silent = new HashSet<string>();
            for (int i = 0; i < count; i++)
                moment = Link(R, i, donors[i], spell, cast, circle, moment, silent);
            return spell;
        }

        private static void AimFor(SpellRecipe R, SpellDef look, SpellDef spell, SpellCast cast)
        {
            SpellLink first = R.links[0];
            float range = Spellforge.Range(R);
            spell.range = range;
            switch (first.form)
            {
                case Form.Bolt: cast.aim = SpellAim.Thing; break;
                case Form.Burst: cast.aim = first.style == 1 ? SpellAim.Self : SpellAim.Point; break;
                case Form.Beam:
                    if (MainOf(look, Form.Beam) is SpellEffect_Lance) { cast.aim = SpellAim.Point; cast.steer = true; cast.steerSpeed = look.cast.steerSpeed; }
                    else { cast.aim = SpellAim.Direction; cast.length = range; cast.steer = look.cast.steer; cast.steerSpeed = look.cast.steerSpeed; }
                    cast.channel = Spellforge.CountOf(first, 0);
                    break;
                case Form.Cone: cast.aim = SpellAim.Direction; cast.length = range; cast.channel = Spellforge.CountOf(first, 0); break;
                case Form.Strike: cast.aim = SpellAim.Thing; cast.melee = true; cast.quick = look.cast.quick; spell.range = Mathf.Max(look.range, 1.5f); break;
                case Form.Dash: cast.aim = SpellAim.Point; cast.landing = true; spell.range = Spellforge.CountOf(first, 0); break;
                case Form.Aura: cast.aim = SpellAim.Self; break;
                default: cast.aim = SpellAim.Point; break;
            }
            spell.target = cast.aim == SpellAim.Self ? SpellTarget.Self : cast.aim == SpellAim.Thing ? SpellTarget.Pawn : SpellTarget.Cell;
            if (spell.target == SpellTarget.Self) spell.range = 0f;
            else if (spell.range <= 0f) spell.range = 1.5f;
        }

        /// <summary>Lays one link's steps and effects into the spell; returns the moment the next link starts at.</summary>
        private static string Link(SpellRecipe R, int i, SpellDef d, SpellDef spell, SpellCast cast, SpellStep circle, string moment, HashSet<string> silent)
        {
            SpellLink link = R.links[i];
            int t = Mathf.Clamp(R.tier, 0, 6), n = Spellforge.CountOf(link, i);
            string P = "L" + i;
            Reactions.Kind x = Spellforge.ReactionAt(R, i);
            float size = Spellforge.SizeOf(link, R, x);
            float grow = size / (1f + 0.12f * (int)d.tier);
            Spellforge.FormInfo F = Spellforge.Of(link.form);
            SpellLink first = R.links[0];
            bool fall = i == 0 && link.form == Form.Bolt && link.style == 1, ring = i == 0 && link.form == Form.Bolt && link.style == 2;

            // Its look's steps, its circle left out, renamed into this link and started at its moment.
            var ds = new List<SpellStep>();
            foreach (SpellStep s in d.steps) if (s.fx != null && !IsCircle(s.fx)) ds.Add(s.Copy());
            var own = new HashSet<string>();
            foreach (SpellStep s in ds) if (s.id != null) own.Add(s.id);
            SpellStep root = ds.Find(s => FromMage(s) && !s.span) ?? (link.form == Form.Beam ? ds.Find(FromMage) : null);
            string rootOriginal = root?.id;
            string Rn(string id)
            {
                if (id == null) return null;
                string m = SpellStep.Moment(id);
                return own.Contains(m) ? P + ":" + m + id.Substring(m.Length) : null;
            }
            // A look with no circle of its own (Stone Form, Rupture) starts its picture at 0: here it waits for the forged
            // circle, as a later link waits for the one before (else it played during the cast and was never repeated).
            bool hang = i > 0 || !d.steps.Exists(s => s.fx != null && IsCircle(s.fx));
            foreach (SpellStep s in ds)
            {
                if (s.id != null) s.id = P + ":" + s.id;
                if (s.after != null) s.after = Rn(s.after) ?? moment;
                else if (hang) s.after = moment;
                // A step cannot start before a moment a cast does not know yet (only the cast's own end is known ahead): a
                // look's step that began early on its circle starts at the moment of the link before instead.
                if (hang && s.after == moment && s.delay < 0f) s.delay = 0f;
                if (s.releaseAt != null) s.releaseAt = Rn(s.releaseAt);
                s.scale *= grow;
                if (i == 0 && s.ahead > 0f) s.ahead = Spellforge.Stand[t].y;
                if (i > 0) { s.ahead = 0f; s.stand = false; s.spread = 0f; s.follow = false; }
            }
            if (root != null && root.id == null) root.id = P + ":fly";
            float hold2 = link.form == Form.Zone ? Mathf.Clamp(0.8f + n / 10f, 1f, 3.5f)
                : link.form == Form.Aura ? Mathf.Clamp(1f + n / 30f, 1f, 3f)
                : link.form == Form.Beam || link.form == Form.Cone ? Mathf.Clamp(0.5f + n * 0.5f, 0.8f, 3.5f) : 0f;
            void HoldAll() { foreach (SpellStep s in ds) if (!Flies(s) && (s.hold > 0f || Loops(s))) s.hold = hold2; }

            SpellEffect main = MainOf(d, link.form);
            DamageDef dmg = DamageOf(d);
            Rider rider = RiderOf(link, dmg);
            string start = i == 0 ? null : moment;
            string onMain = main?.on == null || SpellStep.Moment(main.on) == CastMark ? start : Rn(main.on) ?? start;
            string affinity = x != Reactions.Kind.None ? R.links[i - 1].affinity + ">" + link.affinity : link.affinity;
            var effects = new List<SpellEffect>();
            var strikeIds = new List<string>();      // the moments a per-blow effect happens on
            var rootIds = new List<string>();
            // An id still among the link's steps (a later link drops what its look threw from the mage, and what hung on it).
            bool Has(string id) => id != null && ds.Exists(s => s.id == SpellStep.Moment(id));
            string Kept(string id) => Has(id) ? id : null;

            if (i == 0)
            {
                switch (link.form)
                {
                    case Form.Bolt:
                        if (root == null) break;
                        if (ring)
                        {
                            var circles = new List<SpellStep>();
                            ds = FanIn(ds, root, n, 3.2f * Mathf.Max(1f, grow), circle, circles, rootIds);
                            spell.steps.AddRange(circles);
                        }
                        else if (fall)
                        {
                            // Called down: from high over the spot, the circle on the ground under it.
                            root.from = SpellAnchor.Sky;
                            root.sky = new Vector2(1.4f, 9f);
                            root.flight *= 1.5f;
                            root.ahead = 0f; root.spread = 0f; root.curve = default(FloatRange); root.curveAt = 0.5f;
                            if (n > 1) { root.every = 0.13f; root.hold = (n - 1) * 0.13f + 0.001f; root.scatter = 1.4f * Mathf.Max(1f, grow); }
                            else { root.every = 0f; root.hold = 0f; }
                            rootIds.Add(root.id);
                        }
                        else
                        {
                            if (n > 1)
                            {
                                // A volley: launched again a tenth of a second apart, out of the whole circle, curving in from five up.
                                root.every = 0.11f;
                                root.hold = (n - 1) * 0.11f + 0.001f;
                                root.spread = Mathf.Max(root.spread, 0.32f);
                                if (n >= 5) { root.curve = new FloatRange(0.12f, 0.4f); root.curveAt = 0.3f; }
                                else if (!root.Curved) { root.curve = new FloatRange(0.02f, 0.1f); root.curveAt = 0.5f; }
                            }
                            else { root.every = 0f; root.hold = 0f; }
                            rootIds.Add(root.id);
                        }
                        break;
                    case Form.Burst:
                        if (link.style == 1) foreach (SpellStep s in ds) if (s.at == SpellAnchor.Target) { s.at = SpellAnchor.Caster; s.follow = false; }
                        strikeIds.Add(onMain ?? Head(ds, CastMark, P)?.id);
                        if (n > 1) ds = Repeated(ds, CastMark, n, 0.42f, link.style == 1 ? 0f : 1.1f * grow);
                        break;
                    case Form.Rain:
                    {
                        SpellStep st = ds.Find(s => s.every > 0f);
                        if (st != null) { st.hold = (n - 1) * st.every + 0.001f; st.scatter = Mathf.Max(st.scatter, 1.5f * grow); }
                        else if (n > 1) ds = Repeated(ds, CastMark, n, 0.14f, 2.4f * grow);
                        break;
                    }
                    case Form.Strike:
                        strikeIds.Add(onMain ?? Head(ds, CastMark, P)?.id);
                        if (n > 1) ds = Repeated(ds, CastMark, n, 0.24f, 0f);
                        break;
                    case Form.Wall:
                        foreach (SpellStep s in ds) if (s.line != null) { s.line.count = n; s.line.spacing *= Mathf.Max(0.6f, grow); }
                        break;
                    case Form.Beam: case Form.Cone: case Form.Zone: case Form.Aura: HoldAll(); break;
                }
            }
            else
            {
                // Where the one before struck: what was on the mage is there, what was thrown from the mage is thrown out from there.
                if (link.form != Form.Aura) foreach (SpellStep s in ds) if (s.at == SpellAnchor.Caster) s.at = SpellAnchor.Target;
                if ((link.form == Form.Bolt || link.form == Form.Beam) && root != null)
                    ds = FanOut(ds, root, n, (link.form == Form.Bolt ? 2.6f : 3f) * Mathf.Max(0.8f, grow), rootIds);
                else ds = DropFlights(ds, moment);
                if (onMain != start && !Has(onMain)) onMain = start;
                switch (link.form)
                {
                    case Form.Burst:
                        strikeIds.Add(onMain != start ? onMain : Head(ds, moment, P)?.id);
                        if (n > 1) ds = Repeated(ds, moment, n, 0.42f, 1.1f * grow);
                        break;
                    case Form.Rain:
                    {
                        SpellStep st = ds.Find(s => s.every > 0f);
                        if (st != null) { st.hold = (n - 1) * st.every + 0.001f; st.scatter = Mathf.Max(st.scatter, 1.8f * grow); }
                        else if (n > 1) ds = Repeated(ds, moment, n, 0.14f, 2.4f * grow);
                        break;
                    }
                    case Form.Wall:
                        foreach (SpellStep s in ds) if (s.line != null) { s.line.count = n; s.line.spacing *= Mathf.Max(0.6f, grow); }
                        break;
                    case Form.Cone: case Form.Zone: case Form.Aura: HoldAll(); break;
                }
            }
            if (onMain != start && !Has(onMain)) onMain = start;
            // The ids the copies of a repeated link carry: the head's, and its "~k".
            for (int k = 1; k < n && strikeIds.Count > 0 && strikeIds[0] != null; k++)
                if (link.form == Form.Burst || link.form == Form.Strike) strikeIds.Add(strikeIds[0] + "~" + k);

            // ── What it does ──
            float hitOne = Spellforge.HitOf(R, i, F.k, n);
            switch (link.form)
            {
                case Form.Bolt:
                    if (rootIds.Count == 0)
                    {
                        // A look with nothing thrown from the mage (it falls from the sky by itself): it strikes when its own does.
                        if (i == 0) effects.Add(Strike(onMain, hitOne, dmg, rider));
                        else effects.Add(new SpellEffect_Burst { on = onMain, spareCaster = true, radius = 1.6f * size, damage = hitOne, damageDef = dmg, onHit = rider?.onHit });
                    }
                    else if (i == 0)
                    {
                        SpellFlight given = d.cast.FlightFor(rootOriginal);
                        foreach (string id in rootIds)
                        {
                            var fl = new SpellFlight { step = id, speed = given != null && !fall && !ring ? given.speed : 0f, arc = given != null && given.arc && !fall && !ring, pierce = given?.pierce ?? 0, width = given?.width ?? 0f, homing = fall || ring || (given != null && given.homing) };
                            if (!fl.homing && fl.speed <= 0f) fl.speed = 24f;
                            cast.flights.Add(fl);
                            effects.Add(Strike(id, hitOne, dmg, rider));
                        }
                    }
                    else
                        foreach (string id in rootIds)
                            effects.Add(new SpellEffect_Burst { on = id, spareCaster = true, radius = 1f * size, damage = hitOne, damageDef = dmg, falloff = false, onHit = rider?.onHit, ignite = rider?.ignite ?? 0f, stagger = rider?.stagger ?? 0f, stun = rider?.stun ?? 0f, leech = rider?.leech ?? 0f });
                    break;
                case Form.Burst:
                    foreach (string id in strikeIds)
                        if (id != null) effects.Add(new SpellEffect_Burst { on = id, at = link.style == 1 && i == 0 ? SpellAnchor.Caster : SpellAnchor.Target, spareCaster = true, radius = 1.6f * size, damage = hitOne, damageDef = dmg, onHit = rider?.onHit, ignite = rider?.ignite ?? 0f, stagger = rider?.stagger ?? 0f, stun = rider?.stun ?? 0f, leech = rider?.leech ?? 0f });
                    if (strikeIds.Count == 0 || strikeIds[0] == null)
                        effects.Add(new SpellEffect_Burst { on = start, spareCaster = true, radius = 1.6f * size, damage = hitOne, damageDef = dmg, onHit = rider?.onHit });
                    break;
                case Form.Beam:
                    if (i == 0)
                    {
                        float perHit = Spellforge.Hit(R, i, F.k) * 0.25f;
                        if (main is SpellEffect_Lance lance)
                            effects.Add(new SpellEffect_Lance { step = Kept(Rn(lance.step)), radius = lance.radius * grow, interval = 0.25f, damage = perHit, damageDef = dmg, onHit = rider?.onHit, leech = rider?.leech ?? 0f });
                        else
                        {
                            var beam = main as SpellEffect_Beam;
                            effects.Add(new SpellEffect_Beam { step = Kept(Rn(beam?.step)) ?? Kept(root?.id), pulse = beam?.pulse ?? 1f, interval = 0.25f, damage = perHit, damageDef = dmg, onHit = rider?.onHit, leech = rider?.leech ?? 0f });
                        }
                    }
                    else
                    {
                        effects.Add(new SpellEffect_Fork { on = start, count = n, radius = 3f * size, damage = Spellforge.HitOf(R, i, F.k * 2f, n), damageDef = dmg, onHit = rider?.onHit, forks = new List<string>(rootIds) });
                        foreach (string id in rootIds) silent.Add(id);
                    }
                    break;
                case Form.Cone:
                {
                    float angle = (main as SpellEffect_Cone)?.angle ?? 50f;
                    if (i == 0)
                        effects.Add(new SpellEffect_Cone { angle = angle, interval = 0.25f, damage = Spellforge.Hit(R, i, F.k) * 0.25f, damageDef = dmg, onHit = rider?.onHit, leech = rider?.leech ?? 0f, ignite = rider?.ignite ?? 0f, stagger = rider?.stagger ?? 0f });
                    else
                        effects.Add(new SpellEffect_Zone { on = start, shape = ZoneShape.Cone, length = 6f * size, angle = angle, duration = n, interval = 0.5f, damage = Spellforge.Hit(R, i, F.k) * 0.5f, damageDef = dmg, onHit = rider?.onHit, leech = rider?.leech ?? 0f });
                    break;
                }
                case Form.Wall:
                {
                    SpellStep row = ds.Find(s => s.line != null);
                    if (row != null && row.id == null) row.id = P + ":row";
                    effects.Add(new SpellEffect_Zone { on = start, shape = ZoneShape.Across, length = n, duration = WallSeconds, interval = 0.5f, damage = Spellforge.Hit(R, i, F.k) * 0.5f, damageDef = dmg, onHit = rider?.onHit, leech = rider?.leech ?? 0f, step = row?.id, perCell = row != null, stagger = 0.04f, scaled = true });
                    if (row?.id != null) silent.Add(row.id);
                    break;
                }
                case Form.Zone:
                {
                    var zone = main as SpellEffect_Zone;
                    string step = Kept(Rn(zone?.step));
                    effects.Add(new SpellEffect_Zone { on = onMain, radius = 2.4f * size, duration = n, interval = 0.5f, damage = Spellforge.Hit(R, i, F.k) * 0.5f, damageDef = dmg, onHit = rider?.onHit, leech = rider?.leech ?? 0f, step = step, scaled = true });
                    if (step != null) silent.Add(step);
                    break;
                }
                case Form.Rain:
                {
                    var rain = main as SpellEffect_Barrage;
                    effects.Add(new SpellEffect_Barrage
                    {
                        on = onMain, radius = 1.5f * size, count = n, duration = rain?.duration ?? 2.5f, seek = 0.5f, step = Kept(Rn(rain?.step)),
                        effects = new List<SpellEffect> { Strike(null, hitOne, dmg, rider) },
                    });
                    break;
                }
                case Form.Strike:
                    foreach (string id in strikeIds)
                        if (id != null) effects.Add(Strike(id, hitOne, dmg, rider));
                    if (strikeIds.Count == 0 || strikeIds[0] == null) effects.Add(Strike(null, hitOne, dmg, rider));
                    break;
                case Form.Dash:
                    if (main is SpellEffect_Leap leap)
                    {
                        string step = Kept(Rn(leap.step));
                        effects.Add(new SpellEffect_Leap { on = onMain, flyer = leap.flyer, step = step });
                        effects.Add(new SpellEffect_Burst { on = step, at = SpellAnchor.Caster, spareCaster = true, radius = 1.5f * size, damage = Spellforge.Hit(R, i, F.k), damageDef = dmg, onHit = rider?.onHit });
                    }
                    else
                    {
                        var dash = main as SpellEffect_Dash;
                        effects.Add(new SpellEffect_Dash { on = onMain, flyer = dash?.flyer ?? ForgeDefOf.MO_SpellDash, damage = Spellforge.Hit(R, i, F.k), damageDef = dmg, trail = dash?.trail ?? 0f, trailTerrain = dash?.trailTerrain, onHit = rider?.onHit, ignite = rider?.ignite ?? 0f, stagger = rider?.stagger ?? 0f });
                    }
                    break;
                case Form.Aura:
                {
                    string step = Kept(Rn((main as SpellEffect_Hediff)?.step));
                    StatDef stat = link.style == 0 ? MagicStatDefOf.MO_MagicDamage : link.style == 1 ? MagicStatDefOf.MO_SpellPotency : link.style == 2 ? MagicStatDefOf.MO_CastSpeed : null;
                    effects.Add(new SpellEffect_Aura { on = start, at = SpellAnchor.Caster, stat = stat, gain = Spellforge.AuraGain(R, i), duration = n, step = step });
                    if (step != null) silent.Add(step);
                    break;
                }
            }
            if (rider != null && rider.knockback > 0f && link.form != Form.Aura && link.form != Form.Dash)
            {
                foreach (string id in strikeIds.Count > 0 ? strikeIds : rootIds.Count > 0 ? rootIds : new List<string> { onMain })
                    effects.Add(new SpellEffect_Knockback { on = id, distance = rider.knockback, toward = KnockTo.Out, radius = 1.6f * size });
            }
            foreach (SpellEffect e in effects) e.affinity = affinity;

            // The reaction, where this link meets the one before: its own picture as they meet (only shown: in a cast it
            // happens on whoever this link harms), and an Echo plays the link again a second later.
            if (x != Reactions.Kind.None)
            {
                VfxDef fx = ReactionFx(x, R.links[i - 1].affinity, link.affinity);
                if (fx != null)
                {
                    string id = "R" + i;
                    spell.steps.Add(new SpellStep { fx = fx, id = id, after = moment, delay = 0.02f, at = x == Reactions.Kind.Crystallize ? SpellAnchor.Caster : SpellAnchor.Target });
                    cast.effects.Add(new SpellEffect_Owns { step = id });
                }
                if (x == Reactions.Kind.Echo)
                {
                    SpellStep head = Head(ds, moment, P);
                    ds = Repeated(ds, moment, 2, 1f, 0f);
                    // What it does happens twice too: on the copies' own moments, or the head's copy for what happens at the link's start.
                    var again = new List<SpellEffect>();
                    foreach (SpellEffect e in effects)
                    {
                        string on = e.on == start ? head?.id : e.on;
                        if (on == null || !ds.Exists(s => s.id == on + "~1")) continue;
                        SpellEffect c = CopyOf(e);
                        c.on = on + "~1";
                        again.Add(c);
                    }
                    effects.AddRange(again);
                }
            }
            cast.effects.AddRange(effects);
            spell.steps.AddRange(ds);

            // Its moment, where the next link starts: the landing of what it threw, else the moment of its body. A body an
            // effect plays itself has no moment of its own: a step without a picture stands for it, when it would be.
            SpellStep mainStep = ds.Find(s => Flies(s) && s.id != null) ?? ds.Find(s => s.id != null && !s.id.Contains("~")) ?? ds.Find(s => s.id != null);
            if (mainStep == null) return moment;
            if (!silent.Contains(mainStep.id)) return mainStep.id;
            string next = P + ":next";
            spell.steps.Add(new SpellStep { fx = null, id = next, after = mainStep.after, delay = mainStep.delay + MomentAfterStart(mainStep), at = SpellAnchor.Target });
            return next;
        }

        private static SpellEffect_Strike Strike(string on, float damage, DamageDef def, Rider rider) => new SpellEffect_Strike
        {
            on = on, damage = damage, damageDef = def, onHit = rider?.onHit, ignite = rider?.ignite ?? 0f, stagger = rider?.stagger ?? 0f, stun = rider?.stun ?? 0f, leech = rider?.leech ?? 0f,
        };

        private static SpellEffect CopyOf(SpellEffect e) => (SpellEffect)typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(e, null);

        /// <summary>A reaction's picture: Swirl's and Crystallize's carry the other element's colour.</summary>
        public static VfxDef ReactionFx(Reactions.Kind x, string a, string b)
        {
            string name = "MO_Reaction_" + x;
            if (x == Reactions.Kind.Swirl || x == Reactions.Kind.Crystallize)
            {
                Reactions.Nature na = Reactions.NatureOf(a), nb = Reactions.NatureOf(b);
                Reactions.Nature skip = x == Reactions.Kind.Swirl ? Reactions.Nature.Air : Reactions.Nature.Stone;
                name += "_" + (na == skip ? nb : na);
            }
            return DefDatabase<VfxDef>.GetNamedSilentFail(name);
        }
    }
}
