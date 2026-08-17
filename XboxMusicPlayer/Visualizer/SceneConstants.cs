using System.Runtime.InteropServices;

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// The scene constant buffer, blitted verbatim to GPU register b0.
    ///
    /// ⚠ THIS LAYOUT IS BYTE-MATCHED BY HAND ACROSS THREE PLACES and a mismatch scrambles
    /// values SILENTLY rather than erroring:
    ///   1. this struct,
    ///   2. Visualizer/Scenes/_common.hlsli's cbuffer (which every scene includes),
    ///   3. the constant-buffer allocation, which is passed to XmpvCreate.
    /// Item 3 is the one that has actually bitten this project (see CLAUDE.md's scene
    /// section): the size used to be a hardcoded literal in two places, so a struct that grew
    /// would have left a too-small GPU buffer receiving a larger write, and every new field
    /// would have read garbage with no error anywhere. Here the size is DERIVED via
    /// Marshal.SizeOf and the native side refuses anything that is not a multiple of 16, so
    /// the failure is loud.
    ///
    /// When adding a field: edit this struct and _common.hlsli together, keep the total a
    /// multiple of 16, and verify the offsets rather than trusting the arithmetic.
    ///
    /// The native renderer has its own byte-identical allocation contract because it cannot share
    /// this managed struct. Resolution is two floats here to keep the UWP .NET Native surface
    /// explicit; the bytes must remain identical on both sides.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct SceneConstants
    {
        public float ResolutionX;   // 0
        public float ResolutionY;   // 4
        public float Time;          // 8
        public float DeltaTime;     // 12

        public float Bass;          // 16
        public float Mid;           // 20
        public float Treble;        // 24
        public float Level;         // 28

        public float Beat;          // 32 - reserved, always 0 (onset detection isn't built)
        public float BeatTime;      // 36 - reserved, always 0

        // Section-level dynamics. See the harness's ShelfAnalyzer.cs for what these mean.
        public float ShelfPos;      // 40
        public float ShelfLevel;    // 44
        public float ShelfIndex;    // 48
        public float ShelfAge;      // 52
        public float ShelfJump;     // 56
        public float Headroom;      // 60

        // ITU-R BS.1770 loudness. See the harness's LoudnessMeter.cs.
        public float LoudnessMomentary; // 64
        public float LoudnessShort;     // 68
        public float Punch;             // 72

        public float _pad1;         // 76 - 19 floats is 76; a D3D11 cbuffer must be a
                                    //      multiple of 16, so this pads to 80.
    }
}
