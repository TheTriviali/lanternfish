using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Windows.Media.Audio;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace Lanternfish.Visualizer
{
    // ---------------------------------------------------------------------------------
    // STATUS (2026-08-04): SUPERSEDED as the primary plan. The Path A/B dilemma below was
    // resolved by Path C — MediaPlayer.AddAudioEffect with a custom IBasicAudioEffect
    // (src/VisualizerEffect/), which taps MediaPlayer's real output while keeping gapless
    // + SMTC for free. This file is RETAINED as the Path B fallback harness: if the
    // Path C spike fails on console hardware, AudioGraph-as-player is the documented
    // alternative. Do not wire this into the app otherwise. Historical note follows.
    // ---------------------------------------------------------------------------------
    //
    // ARCHITECTURE NOTE - read before wiring this up.
    //
    // MediaPlayer (used by PlaybackEngine.cs for its gapless MediaPlaybackList + automatic
    // SMTC integration) does not expose a documented public API for tapping its live audio
    // output sample-by-sample. AudioGraph's AudioFrameOutputNode is the real, documented
    // mechanism for that - but it taps a graph *you* built, not an arbitrary MediaPlayer's
    // internal one.
    //
    // Two honest paths:
    //   A) Keep MediaPlayer as the player. No live visualizer during playback; you can
    //      still do a one-off FFT pass over a track for a static/precomputed waveform, or
    //      use the visualizer purely for local preview/demo screens.
    //   B) Make AudioGraph the actual playback engine (AudioFileInputNode/AudioDeviceInputNode
    //      -> SubmixNode -> [DeviceOutputNode, AudioFrameOutputNode]). You get a real
    //      synchronized visualizer tap, but you take on gapless-queue and SMTC wiring
    //      yourself instead of getting them for free from MediaPlayer.
    //
    // Since visualizers are explicitly part of your pitch (marketing/social hook), Path B
    // is probably worth planning for from the start rather than retrofitting later - it's
    // a different foundation, not an add-on. This file implements Path B for a single
    // local file so you can evaluate it before committing.
    // ---------------------------------------------------------------------------------

    public sealed class SpectrumTap : IDisposable
    {
        // Power-of-two, per Microsoft's UWP AudioGraph visualization examples (needed for
        // the FFT below). 1024 is a reasonable balance of frequency resolution vs. latency
        // at 44.1/48kHz - drop to 512 if 128MB background budget ever forces a smaller tap
        // (this only matters in foreground use anyway - see README).
        private const int FftSize = 1024;

        private AudioGraph? _graph;
        private AudioFrameOutputNode? _frameOutputNode;
        private readonly float[] _sampleBuffer = new float[FftSize];
        private int _sampleBufferFill;

        /// <summary>Raised on the audio graph thread with FFT magnitude bins. Marshal to the UI thread before touching XAML.</summary>
        public event EventHandler<float[]>? SpectrumReady;

        public async System.Threading.Tasks.Task StartAsync(StorageFile file)
        {
            var settings = new AudioGraphSettings(Windows.Media.Render.AudioRenderCategory.Media);
            var graphResult = await AudioGraph.CreateAsync(settings);
            if (graphResult.Status != AudioGraphCreationStatus.Success)
            {
                throw new InvalidOperationException($"AudioGraph creation failed: {graphResult.Status}");
            }
            _graph = graphResult.Graph;

            var inputResult = await _graph.CreateFileInputNodeAsync(file);
            if (inputResult.Status != AudioFileNodeCreationStatus.Success)
            {
                throw new InvalidOperationException($"File input node failed: {inputResult.Status}");
            }

            var outputResult = await _graph.CreateDeviceOutputNodeAsync();
            if (outputResult.Status != AudioDeviceNodeCreationStatus.Success)
            {
                throw new InvalidOperationException($"Device output node failed: {outputResult.Status}");
            }

            _frameOutputNode = _graph.CreateFrameOutputNode();

            inputResult.FileInputNode.AddOutgoingConnection(outputResult.DeviceOutputNode);
            inputResult.FileInputNode.AddOutgoingConnection(_frameOutputNode);

            // QuantumStarted is synchronized with the graph thread - required for
            // GetFrame() to return valid data. QuantumProcessed is NOT synchronized and
            // will give you garbage/empty frames here.
            _graph.QuantumStarted += OnQuantumStarted;
            _graph.Start();
        }

        private unsafe void OnQuantumStarted(AudioGraph sender, object args)
        {
            if (_frameOutputNode == null) return;

            var frame = _frameOutputNode.GetFrame();
            using var buffer = frame.LockBuffer(Windows.Media.AudioBufferAccessMode.Read);
            using var reference = buffer.CreateReference();

            ((IMemoryBufferByteAccess)reference).GetBuffer(out byte* dataInBytes, out uint capacityInBytes);
            var floatCount = (int)(capacityInBytes / sizeof(float));
            var dataInFloat = (float*)dataInBytes;

            for (int i = 0; i < floatCount; i++)
            {
                _sampleBuffer[_sampleBufferFill++] = dataInFloat[i];
                if (_sampleBufferFill == FftSize)
                {
                    var magnitudes = ComputeMagnitudeSpectrum(_sampleBuffer);
                    SpectrumReady?.Invoke(this, magnitudes);
                    _sampleBufferFill = 0;
                }
            }
        }

        /// <summary>
        /// Minimal self-contained radix-2 Cooley-Tukey FFT - deliberately not pulling in a
        /// NuGet DSP library to avoid UWP package-compatibility surprises. Fine for
        /// visualizer purposes; not optimized for anything beyond that.
        /// </summary>
        private static float[] ComputeMagnitudeSpectrum(float[] samples)
        {
            int n = samples.Length;
            var buffer = new Complex[n];
            for (int i = 0; i < n; i++)
            {
                // Hann window to reduce spectral leakage on non-periodic chunks.
                double window = 0.5 * (1 - Math.Cos(2 * Math.PI * i / (n - 1)));
                buffer[i] = new Complex(samples[i] * window, 0);
            }

            Fft(buffer);

            var magnitudes = new float[n / 2];
            for (int i = 0; i < n / 2; i++)
            {
                magnitudes[i] = (float)buffer[i].Magnitude;
            }
            return magnitudes;
        }

        private static void Fft(Complex[] buffer)
        {
            int n = buffer.Length;
            if (n <= 1) return;

            var even = new Complex[n / 2];
            var odd = new Complex[n / 2];
            for (int i = 0; i < n / 2; i++)
            {
                even[i] = buffer[2 * i];
                odd[i] = buffer[2 * i + 1];
            }

            Fft(even);
            Fft(odd);

            for (int k = 0; k < n / 2; k++)
            {
                var t = Complex.FromPolarCoordinates(1.0, -2 * Math.PI * k / n) * odd[k];
                buffer[k] = even[k] + t;
                buffer[k + n / 2] = even[k] - t;
            }
        }

        public void Dispose()
        {
            if (_graph != null)
            {
                _graph.QuantumStarted -= OnQuantumStarted;
                _graph.Stop();
                _graph.Dispose();
            }
        }
    }

    [ComImport]
    [Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal unsafe interface IMemoryBufferByteAccess
    {
        void GetBuffer(out byte* buffer, out uint capacity);
    }
}
