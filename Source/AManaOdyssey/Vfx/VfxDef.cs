using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using ManaOdyssey.Vfx.Core;
using Verse;

namespace ManaOdyssey.Vfx
{
    /// <summary>
    /// One effect: a timeline of layers, After Effects style. Authored in XML,
    /// previewed in the Forge studio, played with <see cref="VfxPlayer"/>.
    ///
    /// The Def itself holds almost nothing. Its layers are parsed by the
    /// evaluator core (Vfx/Core), which is the same code, line for line, as the
    /// studio's JavaScript core. Keeping RimWorld's XML loader out of the layer
    /// format is what lets one parser exist in both places: each &lt;li&gt; is
    /// handed over as a raw XmlNode and read by <see cref="VfxComp"/>.
    /// </summary>
    public class VfxDef : Def
    {
        /// <summary>Length of the timeline, in seconds of game time at 1x speed.</summary>
        public float duration = 1f;

        /// <summary>
        /// Optional "start~end" in seconds. The effect plays to `end`, then
        /// cycles start to end until it is released, then plays out the rest.
        /// </summary>
        public string loop;

        /// <summary>
        /// Optional camera shakes: "time:magnitude" or "time:magnitude:seconds",
        /// comma separated, times on this effect's timeline. Magnitude is what
        /// the game's CameraShaker takes (0.2 is its ceiling); the optional
        /// seconds hold it there before it decays. The Forge studio reads the
        /// same string (VfxForge/core/shake.js) and shakes its own camera.
        /// </summary>
        public string shake;
        /// <summary>
        /// How far from its origin this effect draws, in cells. An effect is
        /// only evaluated while its origin is within a few cells of what the
        /// camera shows. One that crosses the map (the Tsunami) says here how
        /// far it reaches, so it is still drawn when the player is looking at
        /// its far end. Leave at 0 for anything of ordinary size.
        /// </summary>
        public float reach;

        public List<VfxLayerNode> layers;

        /// <summary>A floor laid round its origin (a Mana Domain's place): see <see cref="VfxGroundDef"/>.</summary>
        public VfxGroundDef ground;
        /// <summary>The pawn it is attached to, drawn lit: see <see cref="VfxFormDef"/>.</summary>
        public VfxFormDef form;

        [Unsaved] private VfxShake[] shakes;
        [Unsaved] private VfxComp comp;
        [Unsaved] private VfxElementDef[] elements;
        [Unsaved] private string parseError;

        // ITS LAYERS ARE READ THE FIRST TIME THE EFFECT IS ASKED FOR (2026-11-24). Until then they are kept as they were
        // written, as XML text (3 MB for all of them): parsed, the 2,700 effects held 64 MB and took a second and
        // a half of every launch, and a game only ever plays a corner of them (five in seven are divergents').
        // Whoever asks (Comp, Elements, Shakes) gets them read at once; a spell that is about to be cast has its effects
        // read by a worker first (VfxTextures.Warm). In dev mode the game's startup check of every Def reads them all,
        // as before, so a layer that does not parse still says so at startup.
        [Unsaved] private byte[] packed;
        [Unsaved] private XmlNode written;      // only if the layers could not be packed: the <layers> element itself
        [Unsaved] private volatile bool built;

        // A DIVERGENT'S EFFECT HAS NO LAYERS OF ITS OWN (2026-11-24): it names its parent's effect and its affinity, and
        // its layers are the parent's, renamed and recoloured when it is first asked for
        // (PatchOperationVariants.LayersOf). So an effect that is no divergent's keeps its packed layers for good.
        public string variantOf, variant;
        [Unsaved] private VfxDef parentFx;
        [Unsaved] private AffinityVariantDef variantDef;
        [Unsaved] private readonly object building = new object();

        /// <summary>True once its layers have been read (or found wrong).</summary>
        internal bool Built => built;

        /// <summary>The parsed composition, or null if the Def failed to parse.</summary>
        public VfxComp Comp { get { if (!built) EnsureBuilt(); return comp; } }

        /// <summary>Element Defs by composition slot, parallel to Comp.elements.</summary>
        public VfxElementDef[] Elements { get { if (!built) EnsureBuilt(); return elements; } }

        /// <summary>The parsed &lt;shake&gt;, in time order, or null when there is none.</summary>
        public VfxShake[] Shakes { get { if (!built) EnsureBuilt(); return shakes; } }

        /// <summary>Its sounds, in the order they fire (<see cref="VfxSounds"/>), or null.</summary>
        [Unsaved] internal VfxSoundCue[] sounds;
        /// <summary>A sustain held while it loops, or null.</summary>
        [Unsaved] internal Verse.SoundDef loopSound;

        /// <summary>What reading every effect's layers took at startup, for the dev log.</summary>
        internal static long parseTicks;

        public override void ResolveReferences()
        {
            base.ResolveReferences();
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            ground?.Resolve();
            form?.Resolve();
            var nodes = new List<XmlNode>();
            if (layers != null)
            {
                foreach (VfxLayerNode l in layers)
                    if (l?.node != null) nodes.Add(l.node);
            }
            if (!variantOf.NullOrEmpty() && nodes.Count == 0)
            {
                parentFx = DefDatabase<VfxDef>.GetNamedSilentFail(variantOf);
                variantDef = AffinityVariantDef.Named(variant);
            }
            else
            try { packed = Pack(nodes); }
            catch (System.Exception e)
            {
                // could not be kept for later: read now, as it always was (its divergents read the nodes themselves)
                Log.Warning($"{ManaOdysseyMod.LogPrefix} VfxDef {defName}: its layers are read at startup ({e.Message}).");
                Build(duration.ToString("R", CultureInfo.InvariantCulture), loop, nodes, shake);
                if (nodes.Count > 0) written = nodes[0].ParentNode;
            }
            // The nodes keep the whole source document alive; the packed copy (or the comp) replaces them.
            layers = null;
            parseTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started;
        }

        // The layers as written, in one small document. Not deflated: a deflater a Def took most of the quarter second
        // this cost at startup, to save 2 MB.
        private static byte[] Pack(List<XmlNode> nodes)
        {
            using (var bytes = new System.IO.MemoryStream())
            {
                using (XmlWriter w = XmlWriter.Create(bytes, new XmlWriterSettings { OmitXmlDeclaration = true, Encoding = new System.Text.UTF8Encoding(false) }))
                {
                    w.WriteStartElement("layers");
                    foreach (XmlNode n in nodes) n.WriteTo(w);
                    w.WriteEndElement();
                }
                return bytes.ToArray();
            }
        }

        // The <layers> element again, in a document of its own.
        private static XmlNode Unpack(byte[] packed)
        {
            var doc = new XmlDocument();
            using (var bytes = new System.IO.MemoryStream(packed))
                doc.Load(bytes);
            return doc.DocumentElement;
        }

        // Its layers as written, each call a fresh copy; a divergent's are its parent's made its own.
        private List<XmlNode> LayerNodes()
        {
            XmlNode root = null;
            if (parentFx != null && variantDef != null)
            {
                root = parentFx.packed != null ? Unpack(parentFx.packed) : parentFx.written?.CloneNode(true);
                if (root != null) Variants.PatchOperationVariants.LayersOf(variantDef, root, variantOf);
            }
            else if (!variantOf.NullOrEmpty() && packed == null)
                throw new System.InvalidOperationException("no effect " + variantOf + " or no divergent " + variant + " to make it from");
            else if (packed != null) root = Unpack(packed);
            var nodes = new List<XmlNode>();
            if (root != null)
                for (XmlNode c = root.FirstChild; c != null; c = c.NextSibling)
                    if (c.NodeType == XmlNodeType.Element) nodes.Add(c);
            return nodes;
        }

        /// <summary>Reads its layers if they have not been read yet. Any thread: the first to come reads them, the others wait.</summary>
        internal void EnsureBuilt()
        {
            if (built) return;
            lock (building)
            {
                if (built) return;
                try
                {
                    Build(duration.ToString("R", CultureInfo.InvariantCulture), loop, LayerNodes(), shake);
                }
                catch (System.Exception e)
                {
                    parseError = "its layers could not be read: " + e.Message;
                    Log.Error($"{ManaOdysseyMod.LogPrefix} VfxDef {defName}: {parseError}");
                }
                built = true;       // its packed layers stay: its divergents' effects are made from them
            }
        }

        /// <summary>Parses the layers. Also the entry point for the dev hot reload.</summary>
        public void Build(string durationText, string loopText, IList<XmlNode> layerNodes, string shakeText = null)
        {
            comp = null;
            elements = null;
            shakes = null;
            parseError = null;
            try
            {
                VfxShake[] parsedShakes = VfxShake.Parse(shakeText);
                VfxComp parsed = VfxComp.Parse(defName, label, durationText, loopText, layerNodes,
                    name => DefDatabase<VfxElementDef>.GetNamedSilentFail(name)?.Info);
                var defs = new VfxElementDef[parsed.elements.Length];
                for (int i = 0; i < defs.Length; i++)
                    defs[i] = DefDatabase<VfxElementDef>.GetNamedSilentFail(parsed.elements[i].name);
                comp = parsed;
                elements = defs;
                shakes = parsedShakes;
                duration = (float)parsed.duration;
            }
            catch (VfxParseException e)
            {
                parseError = e.Message;
                Log.Error($"{ManaOdysseyMod.LogPrefix} VfxDef {e.Message}");
            }
            built = true;
            OrderSounds();
        }

        /// <summary>
        /// Its cues in the order they fire: a time after the loop waits for the release, so it comes after all the others.
        /// That needs the effect's loop, so it is done when its layers are read, or when the cues are attached if they
        /// already have been (VfxSounds).
        /// </summary>
        internal void OrderSounds()
        {
            if (sounds == null || !built) return;
            VfxComp c = comp;
            var list = new List<VfxSoundCue>(sounds);
            list.SortBy(x => c != null && c.hasLoop && x.time > c.loopEnd ? 100000f + x.time : x.time);
            sounds = list.ToArray();
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string e in base.ConfigErrors()) yield return e;
            EnsureBuilt();      // the dev-mode startup check reads every effect, as startup itself used to
            if (parseError != null) yield return parseError;
            if (ground != null) foreach (string e in ground.Errors()) yield return e;
        }
    }

    /// <summary>One camera shake of an effect: when, how hard, held for how long.</summary>
    public struct VfxShake
    {
        public float time, magnitude, seconds;

        /// <summary>Parses a &lt;shake&gt; string. Null or empty gives null.</summary>
        public static VfxShake[] Parse(string text)
        {
            if (text.NullOrEmpty() || text.Trim().Length == 0) return null;
            string[] items = text.Split(',');
            var list = new List<VfxShake>(items.Length);
            foreach (string item in items)
            {
                string[] p = item.Split(':');
                var s = new VfxShake();
                bool ok = (p.Length == 2 || p.Length == 3)
                    && float.TryParse(p[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out s.time)
                    && float.TryParse(p[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out s.magnitude)
                    && (p.Length == 2 || float.TryParse(p[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out s.seconds));
                if (!ok || s.time < 0f || s.magnitude <= 0f || s.seconds < 0f)
                    throw new VfxParseException("bad <shake> entry '" + item.Trim() + "' (want time:magnitude or time:magnitude:seconds)");
                list.Add(s);
            }
            list.Sort((a, b) => a.time.CompareTo(b.time));
            return list.ToArray();
        }
    }

    /// <summary>
    /// A layer exactly as written. RimWorld calls LoadDataFromXmlCustom instead
    /// of mapping fields, so the node reaches the evaluator core untouched.
    /// </summary>
    public class VfxLayerNode
    {
        public XmlNode node;

        public void LoadDataFromXmlCustom(XmlNode xmlRoot)
        {
            node = xmlRoot;
        }
    }
}
