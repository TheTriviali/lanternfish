using System;
using System.Collections.Generic;

namespace Lanternfish.Player.Logic.Audio
{
    /// <summary>
    /// Spec §10.2: "automatic headroom at least equal to the largest positive boost unless a proven
    /// limiter strategy replaces it." We have no proven limiter, so this is the strategy: attenuate
    /// the signal before the bands by exactly as much as the loudest band boosts it.
    ///
    /// The consequence is deliberate and should be visible in the UI, not hidden: a +12 dB bass
    /// preset makes everything else 12 dB quieter rather than making the bass louder. That is the
    /// honest behaviour - the alternative is clipping, and a clipped 0 dBFS stream sounds broken in
    /// a way no amount of EQ taste fixes.
    ///
    /// The user's own preamp only attenuates further (EqBand.MinPreampDb..MaxPreampDb is -12..0),
    /// so the effective value ranges -24..0 dB and is NOT clamped back into the user's range.
    /// </summary>
    public static class EqHeadroom
    {
        public static float LargestBoostDb(IReadOnlyList<float>? gainsDb)
        {
            if (gainsDb == null) return 0f;
            float max = 0f;
            for (int i = 0; i < gainsDb.Count; i++)
            {
                float g = EqBand.ClampGainDb(gainsDb[i]);
                if (g > max) max = g;
            }

            return max;
        }

        /// <summary>The pre-band gain in dB: the user's preamp, minus automatic headroom.</summary>
        public static float ComputeEffectivePreampDb(IReadOnlyList<float>? gainsDb, float preampDb)
            => EqBand.ClampPreampDb(preampDb) - LargestBoostDb(gainsDb);

        public static float DbToLinear(float db)
        {
            if (float.IsNaN(db)) return 1f;
            if (db == 0f) return 1f;
            return (float)Math.Pow(10d, db / 20d);
        }

        /// <summary>
        /// Linear left/right trim for a balance in -1..+1. Full deflection silences the far side;
        /// centre leaves both at unity. Linear rather than constant-power on purpose: this is an
        /// accessibility control for someone who hears better on one side, not a pan pot, so
        /// "centre must be bit-identical to no balance at all" matters more than a constant
        /// perceived loudness across the sweep.
        /// </summary>
        public static void ComputeBalanceGains(float balance, out float left, out float right)
        {
            float b = EqBand.ClampBalance(balance);
            left = b <= 0f ? 1f : 1f - b;
            right = b >= 0f ? 1f : 1f + b;
        }
    }
}
