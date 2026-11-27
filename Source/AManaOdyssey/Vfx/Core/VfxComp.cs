// Composition model and Def parsing.
// TWIN OF AManaOdyssey-Dev/VfxForge/core/comp.js
//
// A VfxDef is a timeline of layers, After Effects style. A layer is either a
// sprite (one element, animated by tracks), an emitter (many copies of one
// element, each a pure function of its own age), or a null (no element, there
// only to be a parent). See the authoring guide for the field reference.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;

namespace ManaOdyssey.Vfx.Core
{
    /// <summary>Every way a Def can fail to parse. The message names the def, the layer and the text at fault.</summary>
    public sealed class VfxParseException : Exception
    {
        public VfxParseException(string message) : base(message) { }
        public VfxParseException(string message, Exception inner) : base(message, inner) { }
    }

    // core/xml.js has no twin: RimWorld hands the game System.Xml nodes. These
    // read a node the way xml.js's child() and childText() do, so both sides see
    // the same logical tree: child elements by tag name, and a node's OWN
    // character data (text and CDATA, child element text not folded in), trimmed.
    internal static class VfxXml
    {
        /// <summary>First direct child element with this tag, or null.</summary>
        public static XmlNode Child(XmlNode node, string tag)
        {
            for (XmlNode c = node.FirstChild; c != null; c = c.NextSibling)
                if (c.NodeType == XmlNodeType.Element && c.Name == tag) return c;
            return null;
        }

        public static string Text(XmlNode node)
        {
            string text = "";
            for (XmlNode c = node.FirstChild; c != null; c = c.NextSibling)
            {
                switch (c.NodeType)
                {
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        text += c.Value;
                        break;
                }
            }
            return VfxJs.Trim(text);
        }

        /// <summary>Trimmed text of a direct child, or `fallback` when the child is absent.</summary>
        public static string ChildText(XmlNode node, string tag, string fallback)
        {
            XmlNode c = Child(node, tag);
            return c != null ? Text(c) : fallback;
        }
    }

    /// <summary>
    /// Element table entry, from a &lt;ManaOdyssey.Vfx.VfxElementDef&gt; node.
    /// size is the quad of ONE frame in cells at scale 1. pivot is in the frame,
    /// (0,0) bottom-left. The glow companion is a second atlas baked with padding
    /// around each frame; glowSize is the quad of one glow frame in cells at scale
    /// 1, centred on the base quad.
    /// </summary>
    public sealed class VfxElementInfo
    {
        public string name;
        public string file;
        public int cols, rows, frames;
        public double sizeX, sizeY;
        public double pivotX, pivotY;
        public string glowFile;
        public int glowCols, glowRows, glowFrames;
        public double glowSizeX, glowSizeY;

        public static VfxElementInfo FromXml(XmlNode defNode)
        {
            string name = VfxXml.ChildText(defNode, "defName", "");
            if (name == "") throw new VfxParseException("element without a defName");
            double[] grid = VfxTrack.ParseVec2(VfxXml.ChildText(defNode, "grid", "(1,1)"));
            double[] size = VfxTrack.ParseVec2(VfxXml.ChildText(defNode, "size", "(1,1)"));
            double[] pivot = VfxTrack.ParseVec2(VfxXml.ChildText(defNode, "pivot", "(0.5,0.5)"));
            var el = new VfxElementInfo();
            el.name = name;
            el.file = VfxXml.ChildText(defNode, "file", "");
            el.cols = VfxJs.ToInt32(grid[0]); el.rows = VfxJs.ToInt32(grid[1]);
            el.frames = VfxComp.Int(VfxXml.ChildText(defNode, "frames", "1"), name + " frames");
            el.sizeX = size[0]; el.sizeY = size[1];
            el.pivotX = pivot[0]; el.pivotY = pivot[1];
            el.glowFile = VfxXml.ChildText(defNode, "glowFile", "");
            el.glowCols = 1; el.glowRows = 1; el.glowFrames = 1;
            el.glowSizeX = size[0]; el.glowSizeY = size[1];
            if (el.glowFile != "")
            {
                double[] gg = VfxTrack.ParseVec2(VfxXml.ChildText(defNode, "glowGrid", "(1,1)"));
                el.glowCols = VfxJs.ToInt32(gg[0]); el.glowRows = VfxJs.ToInt32(gg[1]);
                el.glowFrames = VfxComp.Int(VfxXml.ChildText(defNode, "glowFrames", "1"), name + " glowFrames");
                string glowSize = VfxXml.ChildText(defNode, "glowSize", null);
                if (glowSize != null)
                {
                    double[] gs = VfxTrack.ParseVec2(glowSize);
                    el.glowSizeX = gs[0]; el.glowSizeY = gs[1];
                }
                else
                {
                    // The JS writes the default out as "(w,h)" and reads it back.
                    // That returns the size itself, except that a size which
                    // overflowed to Infinity cannot be read back, and -0 comes back as 0.
                    el.glowSizeX = ReadBack(size[0], size);
                    el.glowSizeY = ReadBack(size[1], size);
                }
            }
            if (el.file == "") throw new VfxParseException("element " + name + " has no <file>");
            if (el.frames < 1 || el.frames > (double)el.cols * el.rows)
                throw new VfxParseException("element " + name + ": frames does not fit its grid");
            return el;
        }

        static double ReadBack(double v, double[] size)
        {
            if (double.IsInfinity(v))
                throw new VfxParseException("bad number \"" + VfxJs.Str(v) + "\" in (" + VfxJs.Str(size[0]) + "," + VfxJs.Str(size[1]) + ")");
            return v == 0 ? 0 : v;
        }
    }

    public sealed class VfxEmitter
    {
        public int burst;
        public double rate;
        public double emitStart, emitEnd;
        // Ranges keep the two numbers as written, a~b: 0 is a, 1 is b.
        public double life0, life1;
        public int shape;
        public double shapeA, shapeB;
        public bool radial;
        public double angle0, angle1;
        public double speed0, speed1;
        public double drag;
        public double accelX, accelY;
        public double size0, size1;
        public VfxTrack sizeOverLife, opacityOverLife, colorOverLife;
        public double rotation0, rotation1;
        public double spin0, spin1;
        public bool align;
        public double stretch;
        public int frameMode;
        public double frameFps;
        public int frameHold;
        public bool attached;
        /// <summary>Thrown against its accel, a particle stops where it comes back down and lies still.</summary>
        public bool land;
        // Extra particles per spell level above 1, as a share of the count:
        // 0.25 gives 25% more at level 2 and twice as many at level 5.
        public double perLevel;
    }

    public sealed class VfxLayer
    {
        public string name;
        /// <summary>Index into the comp's element table, -1 for a null layer.</summary>
        public int slot;
        public int mode, plane;
        public double start, end;
        public string parentName;
        /// <summary>Index of the parent layer, -1 for none.</summary>
        public int parent;
        public VfxTrack position;
        // Join the position keys with one smooth curve instead of straight lines.
        public bool smoothPath;
        public VfxTrack scale, rotation;
        // Degrees per second, added on top of <rotation> for as long as the layer
        // has existed. It runs on the instance's age, not on comp time, so it
        // turns straight through a loop with no seam to hide.
        public double spin;
        public VfxTrack opacity, color;
        /// <summary>Null when the layer asks for no glow.</summary>
        public VfxTrack glow;
        public VfxTrack glowColor;
        public int frameMode;
        public double frameFps;
        public int frameHold;
        public VfxTrack frameTrack;
        public bool upright, world;
        // A beam: the sprite is stretched from the instance's origin to the end
        // of its travel vector. On an emitter, particles are born along that line.
        public bool span;
        // The spell level (1 to 5) from which this layer exists. A level-1 cast
        // skips it, so a higher level can add a ring, a burst, a second wave.
        public int fromLevel;
        /// <summary>The quad keeps its size whatever the instance scale; its place still scales.</summary>
        public bool fixedSize;
        /// <summary>
        /// How far along the travel vector (0 to 1), as a track, instead of the
        /// flight; null when unset. A span layer reaches from the origin to that
        /// point; any other layer sits at it. A body growing to its target.
        /// </summary>
        public VfxTrack along;
        public int seed;
        /// <summary>Null for a sprite or a null layer.</summary>
        public VfxEmitter emitter;
        /// <summary>An impact-frame layer (Ink, Paper, Invert): it fills the view and has no element.</summary>
        public bool screen;
    }

    public sealed class VfxComp
    {
        // Draw modes. The number is also the render-queue rank: the game draws every
        // LIT quad, then the lighting overlay, then every POST quad, then every ADD
        // quad, whatever their altitude. Read off the shipped shaders:
        //   Map/Mote                 SrcAlpha OneMinusSrcAlpha   queue 3000
        //   (lighting overlay)       DstColor SrcColor           queue 3100
        //   Map/TransparentPostLight SrcAlpha OneMinusSrcAlpha   queue 3150
        //   Map/MoteGlow             SrcAlpha One                queue 3151
        public const int ModeLit = 0;
        public const int ModePost = 1;
        public const int ModeAdd = 2;
        // Impact frames. Three SCREEN modes have no element: the layer fills the
        // view, and only its <time>, <color>, <opacity> and <fromLevel> mean anything.
        //   Ink     the whole view in one flat colour                      queue 3171
        //   Paper   the view wherever nothing stands: ground and floors.   queue 3172
        //           Pawns, buildings and trees keep what was under it, so
        //           Ink then Paper is a silhouette drawing of the real map.
        //   Invert  the negative of whatever is on screen by then          queue 3173
        // and two modes draw ordinary sprites AFTER those, so an effect can put
        // speed lines and a burst on top of its own impact frame:
        //   Over    alpha                                                  queue 3174
        //   OverAdd additive                                               queue 3174
        // All five sit after the sun shadows (3170) and before the fog of war (3175),
        // so an impact frame never shows what the fog hides.
        public const int ModeInk = 3;
        public const int ModePaper = 4;
        public const int ModeInvert = 5;
        public const int ModeOver = 6;
        public const int ModeOverAdd = 7;
        static readonly string[] ModeNames = { "Lit", "Post", "Add", "Ink", "Paper", "Invert", "Over", "OverAdd" };

        /// <summary>True for the modes that fill the screen and take no element.</summary>
        public static bool IsScreenMode(int mode) { return mode >= ModeInk && mode <= ModeInvert; }

        // Ground sits under pawns and buildings, Overhead above them.
        public const int PlaneGround = 0;
        public const int PlaneOverhead = 1;
        static readonly string[] PlaneNames = { "Ground", "Overhead" };

        public const int FrameFit = 0;     // play the flipbook once across the layer / particle life
        public const int FrameLoop = 1;    // loop at a fixed fps
        public const int FrameHold = 2;    // one fixed frame
        public const int FrameTrack = 3;   // a 0..1 track picks the frame
        public const int FrameRandom = 4;  // emitters: one random frame per particle

        public const int ShapePoint = 0;
        public const int ShapeCircle = 1;
        public const int ShapeRing = 2;
        public const int ShapeBox = 3;

        public const int MaxLayers = 256;
        public const int MaxParticlesPerLayer = 4096;

        public string name;
        public string label;
        public double duration;
        public bool hasLoop;
        public double loopStart, loopEnd;
        public VfxLayer[] layers;
        public VfxElementInfo[] elements;

        static readonly HashSet<string> LayerTags = new HashSet<string>
        {
            "name", "element", "mode", "plane", "time", "parent", "position", "scale", "rotation",
            "opacity", "color", "glow", "glowColor", "frame", "upright", "world", "seed", "emitter", "spin",
            "smoothPath", "span", "fromLevel", "fixedSize", "along",
        };
        static readonly HashSet<string> EmitterTags = new HashSet<string>
        {
            "burst", "rate", "emitTime", "life", "shape", "radial", "angle", "speed", "drag", "accel",
            "size", "sizeOverLife", "opacityOverLife", "colorOverLife", "rotation", "spin", "align",
            "stretch", "frame", "attached", "perLevel", "land",
        };

        const string S = VfxJs.Ws;
        static readonly Regex IntPattern = new Regex("^[+-]?[0-9]+\\z", RegexOptions.CultureInvariant);
        static readonly Regex LoopPattern = new Regex("^loop\\(" + S + "*([^)]+)\\)\\z", RegexOptions.CultureInvariant);
        static readonly Regex HoldPattern = new Regex("^hold\\(" + S + "*([^)]+)\\)\\z", RegexOptions.CultureInvariant);
        static readonly Regex CirclePattern = new Regex("^circle\\(" + S + "*([^)]+)\\)\\z", RegexOptions.CultureInvariant);
        static readonly Regex RingPattern = new Regex("^ring\\(" + S + "*([^)]+)\\)\\z", RegexOptions.CultureInvariant);
        static readonly Regex BoxPattern = new Regex("^box(\\([^)]+\\))\\z", RegexOptions.CultureInvariant);

        // The JS keeps every number as a double, so it has no integer range. Here
        // an integer is an int: one that does not fit is refused.
        internal static int Int(string s, string what)
        {
            string t = VfxJs.Trim(s);
            if (!IntPattern.IsMatch(t)) throw new VfxParseException("bad integer \"" + s + "\" in " + what);
            int v;
            if (!int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v))
                throw new VfxParseException("integer \"" + s + "\" in " + what + " does not fit 32 bits");
            return v;
        }

        static double Float(string s, string what)
        {
            double[] r = VfxTrack.ParseRange(s);
            if (r[0] != r[1]) throw new VfxParseException(what + " wants one number, got a range \"" + s + "\"");
            return r[0];
        }

        static int Pick(string[] names, string s, string what)
        {
            for (int i = 0; i < names.Length; i++) if (names[i] == s) return i;
            throw new VfxParseException("bad " + what + " \"" + s + "\" (want " + string.Join(" | ", names) + ")");
        }

        static void CheckTags(XmlNode node, HashSet<string> allowed, string what)
        {
            for (XmlNode c = node.FirstChild; c != null; c = c.NextSibling)
            {
                if (c.NodeType == XmlNodeType.Element && !allowed.Contains(c.Name))
                    throw new VfxParseException("unknown <" + c.Name + "> in " + what);
            }
        }

        // "fit" | "random" | "loop(fps)" | "hold(n)" | a 0..1 track
        static void ParseFrame(string s, bool allowRandom, out int mode, out double fps, out int hold, out VfxTrack track)
        {
            string t = VfxJs.Trim(s);
            mode = FrameFit; fps = 0; hold = 0; track = null;
            if (t == "fit") return;
            if (t == "random")
            {
                if (!allowRandom) throw new VfxParseException("frame \"random\" is only for emitters");
                mode = FrameRandom; return;
            }
            Match m = LoopPattern.Match(t);
            if (m.Success) { mode = FrameLoop; fps = Float(m.Groups[1].Value, "frame loop(fps)"); return; }
            m = HoldPattern.Match(t);
            if (m.Success) { mode = FrameHold; hold = Int(m.Groups[1].Value, "frame hold(n)"); return; }
            if (allowRandom)
                throw new VfxParseException("bad emitter frame \"" + s + "\" (want fit | random | loop(fps) | hold(n))");
            mode = FrameTrack;
            track = VfxTrack.Parse(t, 1);
        }

        static void ParseShape(string s, VfxEmitter em)
        {
            string t = VfxJs.Trim(s);
            em.shapeA = 0; em.shapeB = 0;
            if (t == "point") { em.shape = ShapePoint; return; }
            Match m = CirclePattern.Match(t);
            if (m.Success) { em.shape = ShapeCircle; em.shapeA = Float(m.Groups[1].Value, "shape"); return; }
            m = RingPattern.Match(t);
            if (m.Success) { em.shape = ShapeRing; em.shapeA = Float(m.Groups[1].Value, "shape"); return; }
            m = BoxPattern.Match(t);
            if (m.Success)
            {
                double[] v = VfxTrack.ParseVec2(m.Groups[1].Value);
                em.shape = ShapeBox; em.shapeA = v[0]; em.shapeB = v[1];
                return;
            }
            throw new VfxParseException("bad shape \"" + s + "\" (want point | circle(r) | ring(r) | box(w,h))");
        }

        static VfxEmitter ParseEmitter(XmlNode node, VfxLayer layer, string what)
        {
            CheckTags(node, EmitterTags, what + " <emitter>");
            var em = new VfxEmitter();
            double[] r;
            em.burst = Int(VfxXml.ChildText(node, "burst", "0"), "burst");
            em.rate = Float(VfxXml.ChildText(node, "rate", "0"), "rate");
            em.emitStart = layer.start; em.emitEnd = layer.end;
            r = VfxTrack.ParseRange(VfxXml.ChildText(node, "life", "1"));
            em.life0 = r[0]; em.life1 = r[1];
            em.shape = ShapePoint;
            em.radial = VfxTrack.ParseBool(VfxXml.ChildText(node, "radial", "false"));
            // Radial emitters aim outward from the shape and <angle> is the spread
            // around that; otherwise <angle> is the direction itself.
            r = VfxTrack.ParseRange(VfxXml.ChildText(node, "angle", em.radial ? "0" : "0~360"));
            em.angle0 = r[0]; em.angle1 = r[1];
            r = VfxTrack.ParseRange(VfxXml.ChildText(node, "speed", "0"));
            em.speed0 = r[0]; em.speed1 = r[1];
            em.drag = Float(VfxXml.ChildText(node, "drag", "0"), "drag");
            r = VfxTrack.ParseVec2(VfxXml.ChildText(node, "accel", "(0,0)"));
            em.accelX = r[0]; em.accelY = r[1];
            r = VfxTrack.ParseRange(VfxXml.ChildText(node, "size", "1"));
            em.size0 = r[0]; em.size1 = r[1];
            em.sizeOverLife = VfxTrack.Parse(VfxXml.ChildText(node, "sizeOverLife", "1"), 1);
            em.opacityOverLife = VfxTrack.Parse(VfxXml.ChildText(node, "opacityOverLife", "1"), 1);
            em.colorOverLife = VfxTrack.Parse(VfxXml.ChildText(node, "colorOverLife", "#ffffff"), 4);
            r = VfxTrack.ParseRange(VfxXml.ChildText(node, "rotation", "0"));
            em.rotation0 = r[0]; em.rotation1 = r[1];
            r = VfxTrack.ParseRange(VfxXml.ChildText(node, "spin", "0"));
            em.spin0 = r[0]; em.spin1 = r[1];
            em.align = VfxTrack.ParseBool(VfxXml.ChildText(node, "align", "false"));
            em.stretch = Float(VfxXml.ChildText(node, "stretch", "0"), "stretch");
            em.attached = VfxTrack.ParseBool(VfxXml.ChildText(node, "attached", "false"));
            em.land = VfxTrack.ParseBool(VfxXml.ChildText(node, "land", "false"));
            em.perLevel = Float(VfxXml.ChildText(node, "perLevel", "0"), "perLevel");

            string emitTime = VfxXml.ChildText(node, "emitTime", null);
            if (emitTime != null)
            {
                r = VfxTrack.ParseRange(emitTime);
                em.emitStart = r[0]; em.emitEnd = r[1];
            }
            ParseShape(VfxXml.ChildText(node, "shape", "point"), em);
            VfxTrack none;
            ParseFrame(VfxXml.ChildText(node, "frame", "fit"), true, out em.frameMode, out em.frameFps, out em.frameHold, out none);
            if (em.burst < 0 || em.rate < 0) throw new VfxParseException(what + ": burst and rate cannot be negative");
            if (em.burst == 0 && em.rate == 0) throw new VfxParseException(what + ": emitter needs a <burst> or a <rate>");
            if (em.life0 <= 0) throw new VfxParseException(what + ": particle life must be above 0");
            if (em.drag < 0) throw new VfxParseException(what + ": drag cannot be negative");
            if (em.perLevel < 0) throw new VfxParseException(what + ": perLevel cannot be negative");
            if (em.land && em.drag > 0) throw new VfxParseException(what + ": land needs a drag of 0");
            if (em.land && em.accelX == 0 && em.accelY == 0) throw new VfxParseException(what + ": land needs an <accel> to fall along");
            return em;
        }

        // The comp's element table as it fills: a layer's slot is the index of its
        // element here, each element listed once in order of first use.
        sealed class Slots
        {
            public readonly List<VfxElementInfo> list = new List<VfxElementInfo>();
            public Func<string, VfxElementInfo> lookup;

            public int Index(string elName)
            {
                for (int i = 0; i < list.Count; i++) if (list[i].name == elName) return i;
                VfxElementInfo el = lookup != null ? lookup(elName) : null;
                if (el == null) throw new VfxParseException("unknown element \"" + elName + "\"");
                list.Add(el);
                return list.Count - 1;
            }
        }

        static VfxLayer ParseLayer(XmlNode node, int index, double duration, Slots slots)
        {
            string what = "layer " + VfxJs.Str(index) + " \"" + VfxXml.ChildText(node, "name", "") + "\"";
            CheckTags(node, LayerTags, what);

            var layer = new VfxLayer();
            layer.name = VfxXml.ChildText(node, "name", "");
            layer.slot = -1;
            layer.mode = Pick(ModeNames, VfxXml.ChildText(node, "mode", "Post"), "mode");
            layer.plane = Pick(PlaneNames, VfxXml.ChildText(node, "plane", "Overhead"), "plane");
            layer.start = 0; layer.end = duration;
            layer.parentName = VfxXml.ChildText(node, "parent", ""); layer.parent = -1;
            layer.position = VfxTrack.Parse(VfxXml.ChildText(node, "position", "(0,0)"), 2);
            layer.smoothPath = VfxTrack.ParseBool(VfxXml.ChildText(node, "smoothPath", "false"));
            layer.scale = VfxTrack.Parse(VfxXml.ChildText(node, "scale", "1"), 2);
            layer.rotation = VfxTrack.Parse(VfxXml.ChildText(node, "rotation", "0"), 1);
            layer.spin = Float(VfxXml.ChildText(node, "spin", "0"), "spin");
            layer.opacity = VfxTrack.Parse(VfxXml.ChildText(node, "opacity", "1"), 1);
            layer.color = VfxTrack.Parse(VfxXml.ChildText(node, "color", "#ffffff"), 4);
            string glow = VfxXml.ChildText(node, "glow", null);
            layer.glow = glow != null ? VfxTrack.Parse(glow, 1) : null;
            layer.glowColor = VfxTrack.Parse(VfxXml.ChildText(node, "glowColor", "#ffffff"), 4);
            layer.upright = VfxTrack.ParseBool(VfxXml.ChildText(node, "upright", "false"));
            layer.world = VfxTrack.ParseBool(VfxXml.ChildText(node, "world", "false"));
            layer.span = VfxTrack.ParseBool(VfxXml.ChildText(node, "span", "false"));
            layer.fromLevel = Int(VfxXml.ChildText(node, "fromLevel", "1"), "fromLevel");
            layer.fixedSize = VfxTrack.ParseBool(VfxXml.ChildText(node, "fixedSize", "false"));
            layer.seed = Int(VfxXml.ChildText(node, "seed", "0"), "seed");
            string along = VfxXml.ChildText(node, "along", null);
            layer.along = along != null ? VfxTrack.Parse(along, 1) : null;

            string time = VfxXml.ChildText(node, "time", null);
            if (time != null)
            {
                double[] r = VfxTrack.ParseRange(time);
                layer.start = r[0]; layer.end = r[1];
                if (layer.end <= layer.start) throw new VfxParseException(what + ": <time> must end after it starts");
            }
            if (layer.fromLevel < 1) throw new VfxParseException(what + ": fromLevel starts at 1");
            string elName = VfxXml.ChildText(node, "element", "");
            layer.screen = IsScreenMode(layer.mode);
            if (layer.screen && elName != "") throw new VfxParseException(what + ": an Ink, Paper or Invert layer fills the screen and takes no <element>");
            if (elName != "") layer.slot = slots.Index(elName);
            ParseFrame(VfxXml.ChildText(node, "frame", "fit"), false,
                out layer.frameMode, out layer.frameFps, out layer.frameHold, out layer.frameTrack);
            XmlNode em = VfxXml.Child(node, "emitter");
            if (em != null)
            {
                if (layer.slot < 0) throw new VfxParseException(what + ": an emitter needs an <element>");
                layer.emitter = ParseEmitter(em, layer, what);
            }
            return layer;
        }

        /// <summary>
        /// Builds a composition from a &lt;ManaOdyssey.Vfx.VfxDef&gt; node.
        /// `elementLookup` maps an element defName to its table entry, null when there is none.
        /// </summary>
        public static VfxComp ParseDef(XmlNode defNode, Func<string, VfxElementInfo> elementLookup)
        {
            var items = new List<XmlNode>();
            XmlNode layersNode = VfxXml.Child(defNode, "layers");
            if (layersNode != null)
            {
                for (XmlNode c = layersNode.FirstChild; c != null; c = c.NextSibling)
                    if (c.NodeType == XmlNodeType.Element && c.Name == "li") items.Add(c);
            }
            return Parse(
                VfxXml.ChildText(defNode, "defName", ""),
                VfxXml.ChildText(defNode, "label", null),
                VfxXml.ChildText(defNode, "duration", null),
                VfxXml.ChildText(defNode, "loop", null),
                items, elementLookup);
        }

        /// <summary>
        /// The same, from the fields a Def has already been read into. A null
        /// label is the def name, a null durationText is "1", a null or empty
        /// loopText is no loop. layerNodes are the &lt;li&gt; nodes of &lt;layers&gt;.
        /// </summary>
        public static VfxComp Parse(string defName, string label, string durationText, string loopText,
            IList<XmlNode> layerNodes, Func<string, VfxElementInfo> elementLookup)
        {
            string name = defName == null ? "" : VfxJs.Trim(defName);
            if (name == "") throw new VfxParseException("VfxDef without a defName");
            try
            {
                var comp = new VfxComp();
                comp.name = name;
                comp.label = label == null ? name : VfxJs.Trim(label);
                comp.duration = Float(durationText == null ? "1" : VfxJs.Trim(durationText), "duration");
                if (comp.duration <= 0) throw new VfxParseException("duration must be above 0");
                string loop = loopText == null ? "" : VfxJs.Trim(loopText);
                if (loop != "")
                {
                    double[] r = VfxTrack.ParseRange(loop);
                    if (!(r[0] >= 0 && r[1] > r[0] && r[1] <= comp.duration))
                        throw new VfxParseException("<loop> " + loop + " must sit inside 0~" + VfxJs.Str(comp.duration));
                    comp.hasLoop = true; comp.loopStart = r[0]; comp.loopEnd = r[1];
                }

                var slots = new Slots();
                slots.lookup = elementLookup;

                int count = layerNodes == null ? 0 : layerNodes.Count;
                if (count == 0) throw new VfxParseException("no layers");
                if (count > MaxLayers) throw new VfxParseException("more than " + VfxJs.Str(MaxLayers) + " layers");
                var layers = new VfxLayer[count];
                for (int i = 0; i < count; i++) layers[i] = ParseLayer(layerNodes[i], i, comp.duration, slots);

                foreach (VfxLayer layer in layers)
                {
                    if (layer.parentName == "") continue;
                    layer.parent = -1;
                    for (int i = 0; i < count; i++) if (layers[i].name == layer.parentName) { layer.parent = i; break; }
                    if (layer.parent < 0)
                        throw new VfxParseException("layer \"" + layer.name + "\": unknown parent \"" + layer.parentName + "\"");
                }
                for (int i = 0; i < count; i++)
                {
                    int p = layers[i].parent, hops = 0;
                    while (p >= 0)
                    {
                        if (p == i || ++hops > MaxLayers)
                            throw new VfxParseException("layer \"" + layers[i].name + "\": parent chain loops");
                        p = layers[p].parent;
                    }
                }
                comp.layers = layers;
                comp.elements = slots.list.ToArray();
                return comp;
            }
            catch (VfxParseException err)
            {
                throw new VfxParseException(name + ": " + err.Message, err);
            }
        }
    }
}
