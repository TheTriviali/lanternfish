namespace Lanternfish.Visualizer
{
    /// <summary>
    /// One frame's worth of everything a human needs to tell WHY a scene looks the way it does.
    ///
    /// Deliberately a plain snapshot object rather than the debug panel reading AudioPipeline
    /// directly: the pipeline is stepped from ScenePresenter.OnRendering, so anything reading it
    /// on a different tick would sample values mid-update and show numbers that never actually
    /// fed a frame. The panel is meant to answer "what did the GPU just get", and that is only
    /// true if it reads the same values the constants were built from.
    ///
    /// Nothing here is derived or prettied up - formatting is the panel's job. Every field maps
    /// to something already sent to the shader (SceneConstants) or to the tap's own health, so
    /// this class adds no analysis of its own and cannot drift from what the scene sees.
    /// </summary>
    public sealed class VisualizerDebugSnapshot
    {
        // --- frame ---
        public double Fps { get; init; }
        public float DeltaMs { get; init; }
        public int ResolutionX { get; init; }
        public int ResolutionY { get; init; }
        public string SceneId { get; init; } = string.Empty;
        public long PresentedFrames { get; init; }

        // --- tap health. SampleRateHz 0 while audio is audibly playing is the exact signature
        // of the 2026-08-15 track-change race; having it on screen makes that diagnosable in
        // seconds instead of by reading the renderer. ---
        public int TapSampleRateHz { get; init; }
        public int TapChannelCount { get; init; }
        public int TapNegotiations { get; init; }
        public string? TapLastError { get; init; }
        public double StarvedSeconds { get; init; }
        public int SamplesLastFrame { get; init; }

        // --- intensity ---
        public float Bass { get; init; }
        public float Mid { get; init; }
        public float Treble { get; init; }
        public float Level { get; init; }

        // --- loudness (ITU-R BS.1770) ---
        public double MomentaryLufs { get; init; }
        public double ShortTermLufs { get; init; }
        public float Punch { get; init; }

        // --- section / shelf detection: the thing D3 exists to calibrate ---
        public float ShelfLevel { get; init; }
        public float ShelfPos { get; init; }
        public float ShelfIndex { get; init; }
        public float ShelfAge { get; init; }
        public float ShelfJump { get; init; }
        public float Headroom { get; init; }
    }
}
