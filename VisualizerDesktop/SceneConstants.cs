using System.Runtime.InteropServices;

namespace Lanternfish.VisualizerPreview;

// Byte-matched with XboxMusicPlayer/Visualizer/SceneConstants.cs and Scenes/_common.hlsli.
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SceneConstants
{
    public float ResolutionX;
    public float ResolutionY;
    public float Time;
    public float DeltaTime;

    public float Bass;
    public float Mid;
    public float Treble;
    public float Level;
    public float Beat;
    public float BeatTime;

    public float ShelfPos;
    public float ShelfLevel;
    public float ShelfIndex;
    public float ShelfAge;
    public float ShelfJump;
    public float Headroom;

    public float LoudnessMomentary;
    public float LoudnessShort;
    public float Punch;
    public float Pad1;
}
