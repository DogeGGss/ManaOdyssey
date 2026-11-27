using ManaOdyssey.Vfx.Core;
using UnityEngine;
using Verse;

namespace ManaOdyssey.Vfx
{
    /// <summary>
    /// Impact frames: for a few frames when a big spell lands, the map is drawn
    /// as flat ink on flat paper, the way anime punctuates a hit.
    ///
    /// An effect asks for them with layers in three screen modes, which the
    /// evaluator hands over as draws with no element:
    ///
    ///   Ink     the whole view in one colour.
    ///   Paper   one colour wherever nothing stands. The quad lies just under
    ///           the altitude of buildings and pawns and tests depth, and those
    ///           write depth (their Cutout shaders have ZWrite on), so it only
    ///           lands on ground and floors. Ink, then Paper, is therefore a
    ///           silhouette drawing of the actual map: every wall, tree and
    ///           pawn in ink, at full resolution, with nothing captured.
    ///   Invert  the negative of whatever is on screen by then.
    ///
    /// No shader is compiled for this. Unity ships Hidden/Internal-Colored in
    /// every player (it is in "unity default resources", checked in 1.6.4871):
    /// a flat-colour shader whose blend factors, depth test and depth write are
    /// material properties. Three materials made from it are all this needs.
    ///
    /// RimWorld 1.7 is not Unity: its engine (Waylith) only knows the game's
    /// own shaders, so that one is not there. Ink and Paper are then drawn
    /// with the shader of every post-light sprite and a white texture: the
    /// same blend and the same depth test, so the same silhouette. Nothing the
    /// game has can blend a negative, so Invert is dropped there, which is
    /// what the Soft setting does on purpose.
    ///
    /// Queues 3171 to 3173 put the passes after everything the map draws except
    /// the fog of war (3175), which therefore still covers what it hides, and
    /// the selection overlays (4000), which stay on top.
    /// </summary>
    [StaticConstructorOnStartup]   // it holds Unity assets in static fields (RimWorld 1.7 warns otherwise)
    public static class VfxScreen
    {
        public const int InkQueue = 3171;
        public const int PaperQueue = 3172;
        public const int InvertQueue = 3173;
        /// <summary>Over and OverAdd sprites: after the three passes, still under the fog.</summary>
        public const int OverQueue = 3174;

        private const string ShaderName = "Hidden/Internal-Colored";
        // How much larger than the view the quads are, so a camera shake never shows an edge.
        private const float Margin = 1.4f;

        // UnityEngine.Rendering's BlendMode, CompareFunction and CullMode, by value.
        // The enums themselves must stay out of this file: RimWorld 1.7's engine has
        // no BlendMode and no CullMode, and one type it cannot find in a signature
        // keeps these methods from running there at all.
        private const int BlendOneMinusDstColor = 4, BlendSrcAlpha = 5, BlendOneMinusSrcAlpha = 10;
        private const int ZTestLessEqual = 4, ZTestAlways = 8;
        private const int CullOff = 0;

        private static Material ink, paper, invert;
        private static Mesh quad;
        private static MaterialPropertyBlock block;
        private static bool tried;

        /// <summary>False when no pass could be made: impact frames are then skipped.</summary>
        public static bool Available
        {
            get
            {
                if (!tried) Init();
                return ink != null;
            }
        }

        /// <summary>Which passes this running game can draw, for the renderer-facts log.</summary>
        public static string Describe()
        {
            if (!Available) return "off (no shader for them)";
            return invert != null
                ? ShaderName + ": ink, paper, negative"
                : "the game's post-light shader: ink, paper, no negative";
        }

        // Ground and floors are below this, everything that stands is above:
        // halfway between the Shadows layer and the first building layer.
        private static float PaperAltitude => AltitudeLayer.Shadows.AltitudeFor() + Altitudes.AltInc * 5f;
        private static float TopAltitude => AltitudeLayer.MoteOverhead.AltitudeFor();

        private static void Init()
        {
            tried = true;
            block = new MaterialPropertyBlock();
            Shader shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                InitWithGameShader();
                return;
            }
            ink = Make(shader, "Vfx_Ink", BlendSrcAlpha, BlendOneMinusSrcAlpha, ZTestAlways, InkQueue);
            paper = Make(shader, "Vfx_Paper", BlendSrcAlpha, BlendOneMinusSrcAlpha, ZTestLessEqual, PaperQueue);
            // c*a*(1 - dst) + dst*(1 - a): the negative, cross-faded by a. The colour is sent premultiplied.
            invert = Make(shader, "Vfx_Invert", BlendOneMinusDstColor, BlendOneMinusSrcAlpha, ZTestAlways, InvertQueue);

            // The shader multiplies by vertex colour, so the quad carries one.
            quad = new Mesh { name = "VfxScreenQuad" };
            quad.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f),
            };
            quad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            quad.RecalculateBounds();
        }

        private static Material Make(Shader shader, string name, int srcBlend, int dstBlend, int depthTest, int queue)
        {
            var m = new Material(shader) { name = name, renderQueue = queue };
            m.SetInt("_SrcBlend", srcBlend);
            m.SetInt("_DstBlend", dstBlend);
            m.SetInt("_ZWrite", 0);
            m.SetInt("_ZTest", depthTest);
            m.SetInt("_Cull", CullOff);
            return m;
        }

        /// <summary>
        /// Without the built-in shader (RimWorld 1.7): the two silhouette passes as
        /// plain white sprites, drawn exactly the way this mod draws every other
        /// sprite, so they work wherever its effects do. That shader always tests
        /// depth, which is what Paper needs; Ink, which wanted no test, is at the
        /// top of the map anyway. Invert stays null and is skipped.
        /// </summary>
        private static void InitWithGameShader()
        {
            Shader shader = VfxShaders.ForMode(VfxComp.ModePost);
            Texture2D white = BaseContent.WhiteTex;
            if (shader == null || white == null)
            {
                Log.Warning($"{ManaOdysseyMod.LogPrefix} no shader to draw impact frames with: they are off.");
                return;
            }
            ink = new Material(shader) { mainTexture = white, name = "Vfx_Ink", renderQueue = InkQueue };
            paper = new Material(shader) { mainTexture = white, name = "Vfx_Paper", renderQueue = PaperQueue };
            quad = VfxMeshes.Cell(1, 1, 0);
            Log.Message($"{ManaOdysseyMod.LogPrefix} {ShaderName} is not in this engine: impact frames are drawn with the game's own shader, without the negative.");
        }

        /// <summary>
        /// Draws one screen pass this frame. `mode` is VfxComp.ModeInk, ModePaper
        /// or ModeInvert; the colour's alpha is how much of the pass shows.
        /// </summary>
        public static void Draw(int mode, Color color)
        {
            if (!Available || color.a <= 0f) return;
            Camera cam = Find.Camera;
            if (cam == null) return;

            Material mat;
            float altitude = TopAltitude;
            if (mode == VfxComp.ModePaper) { mat = paper; altitude = PaperAltitude; }
            else if (mode == VfxComp.ModeInvert)
            {
                if (invert == null) return;
                mat = invert;
                color = new Color(color.r * color.a, color.g * color.a, color.b * color.a, color.a);
            }
            else mat = ink;

            float height = cam.orthographicSize * 2f * Margin;
            Vector3 centre = cam.transform.position;
            Matrix4x4 matrix = Matrix4x4.TRS(new Vector3(centre.x, altitude, centre.z), Quaternion.identity,
                new Vector3(height * cam.aspect, 1f, height));
            block.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(quad, matrix, mat, 0, null, 0, block);
        }
    }
}
