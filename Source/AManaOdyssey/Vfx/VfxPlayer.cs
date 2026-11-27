using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using ManaOdyssey.Vfx.Core;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Vfx
{
    /// <summary>
    /// The way the rest of the mod plays an effect.
    ///
    ///   VfxPlayer.Play(def, map, pos)                 a one-shot at a spot
    ///   VfxPlayer.PlayTravel(def, map, from, to, s)   a projectile's flight (straight, or bent into a curve)
    ///   VfxPlayer.PlaySpan(def, map, from, to)        a beam along a line
    ///   VfxPlayer.PlayAttached(def, thing)            follows a thing
    ///
    /// Each takes the spell's level (1 to 5). A level draws the effect larger
    /// (<see cref="VfxLevels.Scale"/>), makes its emitters throw more
    /// (&lt;perLevel&gt;) and brings in the layers that wait for it
    /// (&lt;fromLevel&gt;). The scale argument is for everything else that
    /// sizes a cast, such as the caster's potency; the two multiply.
    ///
    /// Positions are world positions (x east, z north); the y is ignored, each
    /// layer picks its own altitude. Rotation is degrees clockwise with 0
    /// north, what Vector3.AngleFlat returns, and an effect's own "forward"
    /// is north, so passing the cast direction aims it.
    ///
    /// Every call returns a <see cref="VfxHandle"/>. One-shots can ignore it.
    /// A looping effect keeps cycling until its handle is released.
    /// </summary>
    public static class VfxPlayer
    {
        public static VfxHandle Play(VfxDef def, Map map, Vector3 pos, float rotation = 0f, float scale = 1f, int level = 1, uint seed = 0)
        {
            MapComponent_Vfx comp = map?.GetComponent<MapComponent_Vfx>();
            return comp == null ? default(VfxHandle) : comp.Add(def, pos, rotation, scale * VfxLevels.Scale(level), Vector3.zero, 0f, seed, level);
        }

        /// <summary>
        /// Plays an effect that flies from one point to another in a straight
        /// line over <paramref name="seconds"/> of game time, facing its
        /// direction of travel. Embers and trails it sheds stay where they were
        /// shed. A looping effect is NOT released on arrival: do that from the
        /// projectile's impact, which is when the game knows it has landed.
        ///
        /// <paramref name="bend"/> makes the flight a CURVE: it is how far the
        /// point the path is pulled toward sits from the middle of the straight
        /// line, in cells (x east, z north). The effect follows the curve and
        /// turns to face the way it is going, and what it sheds stays along
        /// the curve. <see cref="Bend"/> works one out from a side and a place
        /// along the line.
        /// </summary>
        public static VfxHandle PlayTravel(VfxDef def, Map map, Vector3 from, Vector3 to, float seconds, float scale = 1f, int level = 1, uint seed = 0, Vector3 bend = default(Vector3))
        {
            MapComponent_Vfx comp = map?.GetComponent<MapComponent_Vfx>();
            if (comp == null) return default(VfxHandle);
            Vector3 travel = to - from;
            travel.y = 0f;
            float rotation = travel.sqrMagnitude > 0.0001f ? travel.AngleFlat() : 0f;
            bend.y = 0f;
            // It leaves the way its path leaves: toward the point it is pulled to.
            Vector3 leaves = travel + bend * 2f;
            if (bend.sqrMagnitude > 0f && leaves.sqrMagnitude > 0.0001f) rotation = leaves.AngleFlat();
            return comp.Add(def, from, rotation, scale * VfxLevels.Scale(level), travel, Mathf.Max(seconds, 0.001f), seed, level, bend);
        }

        /// <summary>
        /// The bend of a curved flight from <paramref name="from"/> to
        /// <paramref name="to"/>, for <see cref="PlayTravel"/>. The path is
        /// pulled toward a point <paramref name="side"/> of the flight's length
        /// to its right (negative: to its left), <paramref name="at"/> of the
        /// way along the line. 0.5 is an even arc; nearer 0 it swings out at
        /// once and comes in almost straight, as something that homes in does.
        /// </summary>
        public static Vector3 Bend(Vector3 from, Vector3 to, float side, float at = 0.5f)
        {
            Vector3 line = to - from;
            line.y = 0f;
            if (side == 0f || line.sqrMagnitude < 0.0001f) return Vector3.zero;
            var right = new Vector3(line.z, 0f, -line.x);
            return line * (at - 0.5f) + right * side;
        }

        /// <summary>
        /// Plays a beam: an effect laid along the line from one point to
        /// another, there from its first frame. Its &lt;span&gt; layers stretch
        /// over the whole line, every other layer stays at <paramref name="from"/>.
        /// The effect is turned to face down the line, which span layers rely on.
        /// </summary>
        public static VfxHandle PlaySpan(VfxDef def, Map map, Vector3 from, Vector3 to, float scale = 1f, int level = 1, uint seed = 0)
        {
            MapComponent_Vfx comp = map?.GetComponent<MapComponent_Vfx>();
            if (comp == null) return default(VfxHandle);
            Vector3 line = to - from;
            line.y = 0f;
            float rotation = line.sqrMagnitude > 0.0001f ? line.AngleFlat() : 0f;
            return comp.Add(def, from, rotation, scale * VfxLevels.Scale(level), line, 0f, seed, level);
        }

        /// <summary>
        /// Plays an effect that follows a thing's draw position. If the thing
        /// despawns the effect lets go where it is, and a loop is released.
        /// </summary>
        public static VfxHandle PlayAttached(VfxDef def, Thing thing, float rotation = 0f, float scale = 1f, int level = 1, uint seed = 0)
        {
            if (thing == null || !thing.Spawned) return default(VfxHandle);
            MapComponent_Vfx comp = thing.Map.GetComponent<MapComponent_Vfx>();
            if (comp == null) return default(VfxHandle);
            VfxHandle handle = comp.Add(def, thing.DrawPos, rotation, scale * VfxLevels.Scale(level), Vector3.zero, 0f, seed, level);
            comp.Attach(handle, thing);
            return handle;
        }

        /// <summary>
        /// Re-reads every VFX Def of this mod from disk and rebuilds it in
        /// place, textures included. For iterating with the game open: save
        /// the XML (or rebake), run this, play the effect again. Dev only; it
        /// goes around the Def loader, so XML patches from other mods are not
        /// reapplied.
        /// </summary>
        public static string ReloadFromDisk()
        {
            ModContentPack pack = ManaOdysseyMod.Pack;
            if (pack == null) return "mod content pack not found";
            string dir = Path.Combine(pack.RootDir, "Defs", "Vfx");
            if (!Directory.Exists(dir)) return "no Defs/Vfx folder";

            var compNodes = new List<XmlNode>();
            int elements = 0, effects = 0, failed = 0;
            foreach (string file in Directory.GetFiles(dir, "*.xml", SearchOption.AllDirectories))
            {
                var doc = new XmlDocument();
                try { doc.Load(file); }
                catch (Exception e) { Log.Error($"{ManaOdysseyMod.LogPrefix} {file}: {e.Message}"); failed++; continue; }
                if (doc.DocumentElement == null) continue;
                foreach (XmlNode node in doc.DocumentElement.ChildNodes)
                {
                    if (node.NodeType != XmlNodeType.Element) continue;
                    if (node.Name == typeof(VfxElementDef).FullName)
                    {
                        try
                        {
                            VfxElementInfo info = VfxElementInfo.FromXml(node);
                            VfxElementDef def = DefDatabase<VfxElementDef>.GetNamedSilentFail(info.name);
                            if (def == null) { Log.Warning($"{ManaOdysseyMod.LogPrefix} new element {info.name} needs a restart to register."); continue; }
                            def.Unload();
                            def.file = info.file;
                            def.grid = new IntVec2(info.cols, info.rows);
                            def.frames = info.frames;
                            def.size = new Vector2((float)info.sizeX, (float)info.sizeY);
                            def.pivot = new Vector2((float)info.pivotX, (float)info.pivotY);
                            def.glowFile = info.glowFile.NullOrEmpty() ? null : info.glowFile;
                            def.glowGrid = new IntVec2(info.glowCols, info.glowRows);
                            def.glowFrames = info.glowFrames;
                            def.glowSize = new Vector2((float)info.glowSizeX, (float)info.glowSizeY);
                            elements++;
                        }
                        catch (VfxParseException e) { Log.Error($"{ManaOdysseyMod.LogPrefix} {e.Message}"); failed++; }
                    }
                    else if (node.Name == typeof(VfxDef).FullName) compNodes.Add(node);
                }
            }

            // Effects second, so they bind to the elements as just reloaded.
            foreach (XmlNode node in compNodes)
            {
                string name = node["defName"]?.InnerText.Trim();
                VfxDef def = name == null ? null : DefDatabase<VfxDef>.GetNamedSilentFail(name);
                if (def == null) { Log.Warning($"{ManaOdysseyMod.LogPrefix} new effect {name} needs a restart to register."); continue; }
                var layers = new List<XmlNode>();
                XmlNode list = node["layers"];
                if (list != null)
                {
                    foreach (XmlNode li in list.ChildNodes)
                        if (li.NodeType == XmlNodeType.Element) layers.Add(li);
                }
                def.Build(node["duration"]?.InnerText, node["loop"]?.InnerText, layers, node["shake"]?.InnerText);
                float.TryParse(node["reach"]?.InnerText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out def.reach);
                if (def.Comp == null) failed++; else effects++;
            }
            return $"{effects} effects and {elements} elements reloaded" + (failed > 0 ? $", {failed} FAILED (see log)" : "");
        }
    }

    /// <summary>
    /// A STANDING effect: one played upright and facing the way it is aimed,
    /// as a circle held out in front of a caster is
    /// (<see cref="VfxHandle.Stand"/>). The evaluator knows nothing of it. It
    /// lays the effect out flat, as it always does, and the drawing then
    /// FLATTENS every quad along the aim, about the effect's origin.
    /// Flattening the finished picture, and not each layer, is what lets a
    /// standing circle still turn in its own plane.
    ///
    /// How flat: the camera looks down on the map from the south. A disc that
    /// faces east or west is edge on to it and is given some width so that it
    /// still reads as a circle; one that faces north or south is seen more
    /// open. Either way its long side lies ACROSS the aim.
    ///
    /// The Forge studio draws with the same numbers (VfxForge/core/stand.js).
    /// Change both together.
    /// </summary>
    public static class VfxStanding
    {
        /// <summary>How much of its depth a standing effect keeps along its aim: seen from the side, and from in front.</summary>
        public const float Side = 0.34f, Front = 0.62f;

        /// <summary>The same for one aim, in degrees clockwise from north.</summary>
        public static float Flat(float degrees)
        {
            float c = Mathf.Cos(degrees * Mathf.Deg2Rad);
            return Side + (Front - Side) * c * c;
        }

        /// <summary>
        /// Whether it is drawn OVER whoever holds it: when they face the
        /// camera (an aim with south in it) it is between them and us.
        /// </summary>
        public static bool Over(float degrees)
        {
            return Mathf.Cos(degrees * Mathf.Deg2Rad) < -0.2f;
        }

        /// <summary>
        /// SHADE. A standing effect that is only flattened still looks like
        /// what it is: a flat picture, squeezed. What stands upright is lit
        /// from above, so the part of it NEAR THE GROUND is a little darker
        /// than its top. On the screen the ground side is always the lower
        /// side, whichever way the effect faces: its light falls off down
        /// the screen, full over its upper part and then down to Low at its
        /// foot. The fall takes the lower ShadeSpan of it (in half-heights:
        /// 1.2 is the lower three fifths), so the disc as a whole is not
        /// dimmed, only its ground side shadowed.
        ///
        /// The disc is measured off the effect itself: its largest solid
        /// quad (not a glow) is taken for the disc, and everything no more
        /// than ShadeReach times as large is shaded with it, its own glow
        /// included. Wider light (the pool on the ground, the ambient light)
        /// is left alone.
        ///
        /// A quad has one colour, so a large one is drawn in Split x Split
        /// pieces, each as light as where it is (the studio shades corner by
        /// corner instead; at eight pieces a side the two cannot be told
        /// apart). Quads smaller than SplitFrom cells take one light.
        /// </summary>
        public const float Low = 0.42f, ShadeSpan = 1.2f, ShadeReach = 1.6f, SplitFrom = 0.6f;
        public const int Split = 8;

        /// <summary>How light a point is, from where it is on the disc: -1 at its foot, +1 at its top.</summary>
        public static float Light(float v)
        {
            return Low + (1f - Low) * Mathf.Clamp01((v + 1f) / ShadeSpan);
        }

        /// <summary>
        /// How much further out a circle is HELD when it is drawn
        /// <paramref name="grow"/> times larger (spell level, potency). Not
        /// as much further as it is larger: held out by the full growth, a
        /// great circle drifted away from its caster ("it does get too far
        /// away when scaling too much"). It moves out by about as much as
        /// its own depth grows, so the gap between the two stays the same.
        /// </summary>
        public const float ReachShare = 0.35f;
        public static float Reach(float grow)
        {
            return 1f + (grow - 1f) * ReachShare;
        }

        /// <summary>The flattening about <paramref name="origin"/>, to put in front of a quad's own matrix.</summary>
        public static Matrix4x4 Matrix(Vector3 origin, float degrees)
        {
            float s = Mathf.Sin(degrees * Mathf.Deg2Rad), c = Mathf.Cos(degrees * Mathf.Deg2Rad), k = Flat(degrees);
            float a = c * c + k * s * s, b = (k - 1f) * s * c, d = s * s + k * c * c;
            Matrix4x4 m = Matrix4x4.identity;
            m.m00 = a; m.m02 = b; m.m03 = origin.x - a * origin.x - b * origin.z;
            m.m20 = b; m.m22 = d; m.m23 = origin.z - b * origin.x - d * origin.z;
            return m;
        }
    }

    /// <summary>
    /// What a spell level does to an effect's size. The other two things a
    /// level does (more particles, extra layers) are the evaluator's; this one
    /// is the caller's, because an instance has a single scale.
    ///
    /// The Forge studio applies the same numbers (VfxForge/core/level.js), so
    /// its Level buttons show what the game will draw. Change both together.
    /// </summary>
    public static class VfxLevels
    {
        public const int MaxLevel = 5;

        /// <summary>How much wider an effect is drawn per level above the first.</summary>
        public static float ScaleStep => ManaOdysseySettings.Current.levelStep;     // the player's settings; shipped 0.2 (the studio keeps 0.2)

        /// <summary>1 at level 1, 1.8 at level 5.</summary>
        public static float Scale(int level)
        {
            return 1f + ScaleStep * (Mathf.Clamp(level, 1, MaxLevel) - 1);
        }
    }

    /// <summary>
    /// Startup check. Textures are NOT decoded here: one affinity's kit is
    /// 70 to 100 MB of uncompressed atlases, and most of it belongs to spells
    /// no pawn on the map can cast. <see cref="VfxTextures"/> reads an atlas
    /// when a spell that uses it is about to be cast and drops it again after
    /// a few idle minutes.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class VfxBoot
    {
        static VfxBoot()
        {
            if (Prefs.DevMode)
            {
                Log.Message($"{ManaOdysseyMod.LogPrefix} VFX: {DefDatabase<VfxDef>.DefCount} effects, {DefDatabase<VfxElementDef>.DefCount} elements, read in {VfxDef.parseTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms.");
            }
        }
    }
}
