// =====================================================================================
// PATH C VISUALIZER TAP — the resolution of HANDOFF v1's Path A/B dilemma.
//
// MediaPlayer.AddAudioEffect lets a custom IBasicAudioEffect sit inside MediaPlayer's own
// pipeline. That gives us live per-sample access to the ACTUAL playback audio while
// keeping everything MediaPlayer does for free (gapless MediaPlaybackList, automatic
// SMTC / Xbox Guide integration). No AudioGraph rebuild, no hand-rolled gapless.
//
// HARD REQUIREMENT: this file (and SampleBus.cs) CANNOT live in the app project.
// IBasicAudioEffect implementations must be hosted in a separate Windows Runtime
// Component. In Visual Studio: Add > New Project > "Windows Runtime Component
// (Universal Windows)" — classic UWP flavor, NOT the WinUI/Windows App SDK one — named
// exactly `TrivialiVisualizerEffect` (the activation string in
// PlaybackEngine.EnableVisualizerTap is this namespace + ".AudioTapEffect").
// Enable unsafe code in that project's build settings. The APP project references the
// component project only to read SampleBus; the effect itself is activated by string.
//
// THREADING CONTRACT: ProcessFrame runs on the media pipeline's audio thread. Nothing
// here may allocate on the managed heap, lock, or block. The only work done is an
// interleaved→mono mixdown written into SampleBus's preallocated ring buffer. The
// unavoidable exceptions are the LockBuffer/CreateReference interop wrappers, which the
// official Microsoft custom-effect sample also creates per frame.
//
// STATUS: written from API documentation, compiles-unverified, NOT yet proven on
// hardware. This is a spike to validate cheaply on PC first (Phase 2 of HANDOFF v2). If
// it fails on console, Path B (SpectrumTap.cs, AudioGraph-as-player) remains the
// documented fallback.
// =====================================================================================
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Windows.Foundation.Collections;
using Windows.Media;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;

namespace TrivialiVisualizerEffect
{
    public sealed class AudioTapEffect : IBasicAudioEffect
    {
        private int _channelCount = 2;

        // Claimed once per instance. The pipeline builds a NEW effect instance per playback
        // item and closes the outgoing one AFTER the incoming one has negotiated, so both
        // instances are briefly alive and only this id distinguishes them - see
        // SampleBus.ClearFormat for the black-visualizer bug an unowned clear caused.
        private readonly long _ownerId = SampleBus.NextOwnerId();

        // Pass-through: we never modify audio, so the pipeline can reuse the input frame
        // as the output frame. This is the cheapest possible effect shape.
        public bool UseInputFrameForOutput => true;

        // Declare float PCM across every rate/channel layout we might actually be handed.
        //
        // BE GENEROUS HERE. This list is a hard filter, not a preference: if the decoded
        // source format has no match, the pipeline drops the effect entirely, and because
        // PlaybackEngine adds it with effectOptional=true that failure is SILENT — audio
        // plays fine and the visualizer just never activates. That is exactly what a
        // 24-bit/88.2kHz FLAC album did when this list was only {44100, 48000}: hi-res
        // rips, and any multichannel release, silently killed the tap with no error
        // anywhere. Adding entries is nearly free; omitting one is an invisible bug.
        //
        // Bit depth stays 32-bit float regardless of the source's depth (24-bit here) —
        // the pipeline converts up for us, and float interleaved is what the ring stores.
        public IReadOnlyList<AudioEncodingProperties> SupportedEncodingProperties
        {
            get
            {
                SampleBus.NoteNegotiation();
                var supported = new List<AudioEncodingProperties>();
                // 22.05/32k cover low-bitrate internet radio; 88.2/96/176.4/192 cover
                // hi-res. Channel counts cover mono, stereo, 5.1 and 7.1 — WriteMixdown
                // averages an arbitrary channel count down to mono, so all are handled.
                foreach (var rate in new[] { 22050u, 32000u, 44100u, 48000u, 88200u, 96000u, 176400u, 192000u })
                {
                    foreach (var channels in new[] { 1u, 2u, 6u, 8u })
                    {
                        var p = AudioEncodingProperties.CreatePcm(rate, channels, 32);
                        p.Subtype = MediaEncodingSubtypes.Float;
                        supported.Add(p);
                    }
                }
                return supported;
            }
        }

        public void SetEncodingProperties(AudioEncodingProperties encodingProperties)
        {
            _channelCount = (int)encodingProperties.ChannelCount;
            SampleBus.PublishFormat(_ownerId, (int)encodingProperties.SampleRate, _channelCount);
        }

        // No exception may cross back out of this method. It's invoked by the OS media
        // pipeline via COM interop; an unhandled throw here doesn't just drop a frame,
        // it appears to permanently disable the effect for the rest of the MediaPlayer's
        // life (observed: a FLAC file's negotiated buffer trips something on the first
        // ProcessFrame call, and even switching back to previously-good audio in the same
        // run never recovers). Swallow and record via SampleBus.ReportError (Volatile-only,
        // safe here) instead of doing I/O on this thread.
        public unsafe void ProcessFrame(ProcessAudioFrameContext context)
        {
            // Pass-through effect: hidden visualizers need neither a frame mapping
            // nor a mono mixdown. The audio itself is unchanged.
            if (!SampleBus.CaptureEnabled) return;

            try
            {
                AudioFrame frame = context.InputFrame;
                using (AudioBuffer buffer = frame.LockBuffer(AudioBufferAccessMode.Read))
                using (Windows.Foundation.IMemoryBufferReference reference = buffer.CreateReference())
                {
                    ((IMemoryBufferByteAccess)reference).GetBuffer(out byte* data, out uint capacity);

                    // GetBuffer returns the allocation CAPACITY, not the amount of audio in
                    // this frame. Reading to capacity consumes padding/stale bytes after
                    // AudioBuffer.Length. Those bytes are arbitrary float bit patterns; one
                    // NaN is enough to poison the stateful K-weighting filters and FFT, making
                    // every scene black while audio plays even though the paused baseline still
                    // renders. The retired SpectrumTap prototype made the same mistake, but it
                    // never fed persistent production filters and therefore hid the consequence.
                    uint validBytes = buffer.Length;
                    if (validBytes > capacity)
                    {
                        // Defensive only: the WinRT contract says Length <= Capacity. Refuse the
                        // impossible tail rather than walking past the mapped buffer if a platform
                        // implementation ever violates it.
                        validBytes = capacity;
                        SampleBus.ReportError("Audio buffer length exceeded its capacity.");
                    }

                    int floatCount = (int)(validBytes / sizeof(float));
                    int frames = _channelCount > 0 ? floatCount / _channelCount : 0;
                    SampleBus.WriteMixdown((float*)data, frames, _channelCount);
                }
            }
            catch (Exception ex)
            {
                SampleBus.ReportError(ex.Message);
            }
        }

        public void DiscardQueuedFrames()
        {
            // Seek/flush: nothing buffered on our side beyond the ring, and stale ring
            // content ages out within ~0.3s of real audio anyway.
        }

        public void Close(MediaEffectClosedReason reason)
        {
            // Compare-and-clear, NOT an unconditional zero: across a track change the incoming
            // instance has usually already published its format by the time we get here, and
            // retracting it would silently kill the tap for the rest of the process.
            SampleBus.ClearFormat(_ownerId); // signals "no live tap" to readers, if we are still it
        }

        public void SetProperties(IPropertySet configuration)
        {
            // No configuration. State flows through the static SampleBus because WinRT
            // property sets can't carry arbitrary shared managed objects; an in-process
            // static singleton is the established pattern for effect→app data flow.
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
