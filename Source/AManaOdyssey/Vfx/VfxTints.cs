using System.Collections.Generic;
using ManaOdyssey.Vfx.Core;
using UnityEngine;

namespace ManaOdyssey.Vfx
{
    /// <summary>
    /// TWO COLOURS laid on a white effect when it is played (<see cref="VfxHandle.Tint"/>): a layer whose name begins
    /// "a:" is drawn in the first, "b:" in the second, "ab:" halfway between; the others keep their own colour. Made for
    /// the spell clash (MO_Clash, 2026-11-13), whose pieces are white so that it wears the colours of the two spells that
    /// met. RimWorld side only, as standing and shaking are: the evaluator knows nothing of it. The studio's twin is a
    /// play's `tints` (studio.js, gather): CHANGE BOTH.
    /// </summary>
    public static class VfxTints
    {
        private static readonly Dictionary<VfxDef, byte[]> roles = new Dictionary<VfxDef, byte[]>();

        /// <summary>Each layer's part: 0 its own colour, 1 the first tint, 2 the second, 3 halfway.</summary>
        public static byte[] RolesOf(VfxDef def)
        {
            if (roles.TryGetValue(def, out byte[] r)) return r;
            VfxLayer[] layers = def.Comp?.layers ?? new VfxLayer[0];
            r = new byte[layers.Length];
            for (int i = 0; i < layers.Length; i++)
            {
                string n = layers[i]?.name ?? "";
                r[i] = n.StartsWith("ab:") ? (byte)3 : n.StartsWith("a:") ? (byte)1 : n.StartsWith("b:") ? (byte)2 : (byte)0;
            }
            return roles[def] = r;
        }

        /// <summary>What a draw of the layer at that order is multiplied by.</summary>
        public static Color For(byte[] roleOf, int order, Color a, Color b)
        {
            int li = order / VfxComp.MaxParticlesPerLayer;
            byte role = li >= 0 && li < roleOf.Length ? roleOf[li] : (byte)0;
            return role == 1 ? a : role == 2 ? b : role == 3 ? Color.Lerp(a, b, 0.5f) : Color.white;
        }
    }
}
