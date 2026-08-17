using System;
using Lanternfish.Player.Logic.Visualizer;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class SectionChangeDetectorTests
    {
        [Fact]
        public void StartupWindowSuppressesConfirmedJump()
        {
            var detector = new SectionChangeDetector();
            detector.Update(Sample(), 0.25f, TimeSpan.Zero, VisualizerSensitivity.Normal);

            var changed = detector.Update(
                Sample(shelfIndex: 0.8f, shelfAge: 0.2f, shelfJump: 0.2f),
                0.25f,
                TimeSpan.FromSeconds(9.9),
                VisualizerSensitivity.Normal);

            Assert.False(changed);
        }

        [Fact]
        public void ConfirmedShelfJumpEmitsOnce()
        {
            var detector = new SectionChangeDetector();
            detector.Update(Sample(), 0.25f, TimeSpan.FromSeconds(12), VisualizerSensitivity.Normal);
            var boundary = Sample(shelfIndex: 0.8f, shelfAge: 0.3f, shelfJump: 0.12f);

            Assert.True(detector.Update(boundary, 0.25f, TimeSpan.FromSeconds(12.25), VisualizerSensitivity.Normal));
            Assert.False(detector.Update(boundary, 0.25f, TimeSpan.FromSeconds(12.5), VisualizerSensitivity.Normal));
        }

        [Fact]
        public void LaterBoundaryAtSameShelfCanEmitAgainAfterPulseDecays()
        {
            var detector = new SectionChangeDetector();
            detector.Update(Sample(), 0.25f, TimeSpan.FromSeconds(12), VisualizerSensitivity.Normal);
            var boundary = Sample(shelfIndex: 0.8f, shelfAge: 0.3f, shelfJump: 0.12f);
            Assert.True(detector.Update(boundary, 0.25f, TimeSpan.FromSeconds(12.25), VisualizerSensitivity.Normal));
            detector.Update(
                Sample(shelfIndex: 0.8f, shelfAge: 5f, shelfJump: 0f),
                0.25f,
                TimeSpan.FromSeconds(20),
                VisualizerSensitivity.Normal);

            Assert.True(detector.Update(boundary, 0.25f, TimeSpan.FromSeconds(40), VisualizerSensitivity.Normal));
        }

        [Fact]
        public void PunchySingleFrameDoesNotTriggerSpectralFallback()
        {
            var detector = new SectionChangeDetector();
            detector.Update(Sample(), 0.25f, TimeSpan.FromSeconds(12), VisualizerSensitivity.Eager);

            Assert.False(detector.Update(
                Sample(bass: 0.95f, mid: 0.02f, treble: 0.01f, level: 1f, punch: 1f),
                0.25f,
                TimeSpan.FromSeconds(12.25),
                VisualizerSensitivity.Eager));
            Assert.False(detector.Update(
                Sample(), 0.25f, TimeSpan.FromSeconds(12.5), VisualizerSensitivity.Eager));
        }

        [Fact]
        public void SustainedSpectralRegimeChangeTriggers()
        {
            var detector = new SectionChangeDetector();
            detector.Update(Sample(), 0.25f, TimeSpan.FromSeconds(12), VisualizerSensitivity.Normal);
            bool changed = false;
            for (var i = 0; i < 6; i++)
            {
                changed |= detector.Update(
                    Sample(bass: 0.92f, mid: 0.03f, treble: 0.02f, level: 0.75f),
                    0.25f,
                    TimeSpan.FromSeconds(12.25 + (i * 0.25)),
                    VisualizerSensitivity.Normal);
            }

            Assert.True(changed);
        }

        private static SectionFeatureSample Sample(
            float bass = 0.2f,
            float mid = 0.35f,
            float treble = 0.25f,
            float level = 0.45f,
            float shelfIndex = 0.25f,
            float shelfAge = 8f,
            float shelfJump = 0f,
            float punch = 0.1f)
            => new SectionFeatureSample(
                bass, mid, treble, level, 0.5f, level, shelfIndex, shelfAge, shelfJump, punch);
    }
}
