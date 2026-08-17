using System;
using System.Collections.Generic;
using Lanternfish.Player.Logic.Audio;
using Xunit;

namespace Lanternfish.Player.Logic.Tests.Audio
{
    public class EqSettingsTests
    {
        [Fact]
        public void DefaultIsBypassedAndFlat()
        {
            var settings = EqSettings.CreateDefault();
            Assert.False(settings.Enabled);
            Assert.Equal(EqPresets.FlatId, settings.ActivePresetId);
            Assert.Equal(0f, settings.PreampDb);
            Assert.False(settings.NightMode);
            Assert.False(settings.Mono);
            Assert.Equal(0f, settings.Balance);
            Assert.True(settings.IsTransparent());
        }

        [Fact]
        public void NormalizePadsAndTruncatesTheCustomCurve()
        {
            var shortCurve = EqSettings.Normalize(new EqSettings(true, EqPresets.CustomId, new[] { 3f, 4f }, 0f, false, false, 0f));
            Assert.Equal(EqBand.Count, shortCurve.CustomGainsDb.Count);
            Assert.Equal(3f, shortCurve.CustomGainsDb[0]);
            Assert.Equal(0f, shortCurve.CustomGainsDb[14]);

            var longCurve = new List<float>();
            for (int i = 0; i < 40; i++) longCurve.Add(1f);
            var trimmed = EqSettings.Normalize(new EqSettings(true, EqPresets.CustomId, longCurve, 0f, false, false, 0f));
            Assert.Equal(EqBand.Count, trimmed.CustomGainsDb.Count);
        }

        [Fact]
        public void NormalizeClampsEveryRange()
        {
            var settings = EqSettings.Normalize(new EqSettings(
                true,
                EqPresets.CustomId,
                new[] { 99f, -99f, float.NaN },
                12f,       // preamp only attenuates
                false,
                false,
                7f));

            Assert.Equal(EqBand.MaxGainDb, settings.CustomGainsDb[0]);
            Assert.Equal(EqBand.MinGainDb, settings.CustomGainsDb[1]);
            Assert.Equal(0f, settings.CustomGainsDb[2]);
            Assert.Equal(EqBand.MaxPreampDb, settings.PreampDb);
            Assert.Equal(1f, settings.Balance);
        }

        [Fact]
        public void NormalizeFallsBackToFlatForAnUnknownPreset()
        {
            var settings = EqSettings.Normalize(new EqSettings(true, "no-such-preset", null, 0f, false, false, 0f));
            Assert.Equal(EqPresets.FlatId, settings.ActivePresetId);
        }

        [Fact]
        public void NormalizeOfNullIsTheDefault()
        {
            Assert.False(EqSettings.Normalize(null).Enabled);
        }

        [Fact]
        public void ResolveGainsPrefersTheBuiltInCurveUnlessCustomIsActive()
        {
            var custom = new float[EqBand.Count];
            custom[0] = 9f;

            var onBass = new EqSettings(true, "bass", custom, 0f, false, false, 0f);
            Assert.NotEqual(9f, onBass.ResolveGainsDb()[0]);

            var onCustom = new EqSettings(true, EqPresets.CustomId, custom, 0f, false, false, 0f);
            Assert.Equal(9f, onCustom.ResolveGainsDb()[0]);
        }

        [Fact]
        public void ResolveGainsReturnsACallerOwnedCopy()
        {
            var settings = new EqSettings(true, "bass", null, 0f, false, false, 0f);
            var first = settings.ResolveGainsDb();
            first[0] = -100f;
            Assert.NotEqual(-100f, settings.ResolveGainsDb()[0]);
        }

        [Fact]
        public void FlatWithNoOtherStageIsTransparentButAnyStageBreaksIt()
        {
            var flat = new EqSettings(true, EqPresets.FlatId, null, 0f, false, false, 0f);
            Assert.True(flat.IsTransparent());

            Assert.False(flat.With(nightMode: true).IsTransparent());
            Assert.False(flat.With(mono: true).IsTransparent());
            Assert.False(flat.With(balance: 0.2f).IsTransparent());
            Assert.False(flat.With(preampDb: -3f).IsTransparent());
            Assert.False(flat.With(activePresetId: "bass").IsTransparent());
        }

        [Fact]
        public void EveryPresetIsWellFormed()
        {
            Assert.Equal(EqPresets.FlatId, EqPresets.All[0].Id);
            Assert.True(EqPresets.All[EqPresets.All.Count - 1].IsCustom);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in EqPresets.All)
            {
                Assert.True(seen.Add(entry.Id), $"duplicate preset id {entry.Id}");
                Assert.False(string.IsNullOrWhiteSpace(entry.Name));
                Assert.Equal(EqBand.Count, entry.GainsDb.Count);
                foreach (float g in entry.GainsDb)
                {
                    Assert.InRange(g, EqBand.MinGainDb, EqBand.MaxGainDb);
                }
            }

            foreach (float g in EqPresets.All[0].GainsDb) Assert.Equal(0f, g);
        }

        [Fact]
        public void TryGetGainsRefusesCustomAndUnknownIds()
        {
            Assert.False(EqPresets.TryGetGainsDb(EqPresets.CustomId, out _));
            Assert.False(EqPresets.TryGetGainsDb("nope", out _));
            Assert.True(EqPresets.TryGetGainsDb("bass", out var bass));
            Assert.True(bass[0] > 0f);
        }

        [Fact]
        public void NextIdCyclesInBothDirectionsAndWraps()
        {
            string last = EqPresets.All[EqPresets.All.Count - 1].Id;
            Assert.Equal(EqPresets.All[1].Id, EqPresets.NextId(EqPresets.FlatId, 1));
            Assert.Equal(last, EqPresets.NextId(EqPresets.FlatId, -1));
            Assert.Equal(EqPresets.FlatId, EqPresets.NextId(last, 1));
            Assert.Equal(EqPresets.All[1].Id, EqPresets.NextId("unknown-id", 1));
        }

        [Fact]
        public void BandLabelsReadAsFrequencies()
        {
            Assert.Equal("25", EqBand.Label(0));
            Assert.Equal("1k", EqBand.Label(8));
            Assert.Equal("1.6k", EqBand.Label(9));
            Assert.Equal("16k", EqBand.Label(14));
            Assert.Equal(string.Empty, EqBand.Label(99));
        }

        [Fact]
        public void HeadroomCancelsTheLargestBoost()
        {
            var gains = new float[EqBand.Count];
            gains[3] = 8f;
            gains[9] = 4f;

            Assert.Equal(8f, EqHeadroom.LargestBoostDb(gains));
            Assert.Equal(-8f, EqHeadroom.ComputeEffectivePreampDb(gains, 0f));

            // The user's own preamp stacks on top, and the result deliberately leaves the
            // -12..0 user range: -12 preamp with a +12 boost is -24 dB of pre-band gain.
            Assert.Equal(-20f, EqHeadroom.ComputeEffectivePreampDb(gains, -12f));
        }

        [Fact]
        public void HeadroomIgnoresCuts()
        {
            var gains = new float[EqBand.Count];
            gains[0] = -12f;
            Assert.Equal(0f, EqHeadroom.LargestBoostDb(gains));
            Assert.Equal(0f, EqHeadroom.ComputeEffectivePreampDb(gains, 0f));
        }

        [Fact]
        public void DbToLinearIsExactlyUnityAtZero()
        {
            Assert.Equal(1f, EqHeadroom.DbToLinear(0f));
            Assert.Equal(0.5f, EqHeadroom.DbToLinear(-6.0206f), 4);
        }

        [Fact]
        public void BalanceGainsAreUnityAtCentreAndSilenceTheFarSide()
        {
            EqHeadroom.ComputeBalanceGains(0f, out float l, out float r);
            Assert.Equal(1f, l);
            Assert.Equal(1f, r);

            EqHeadroom.ComputeBalanceGains(1f, out l, out r);
            Assert.Equal(0f, l);
            Assert.Equal(1f, r);

            EqHeadroom.ComputeBalanceGains(-1f, out l, out r);
            Assert.Equal(1f, l);
            Assert.Equal(0f, r);

            EqHeadroom.ComputeBalanceGains(0.5f, out l, out r);
            Assert.Equal(0.5f, l);
            Assert.Equal(1f, r);
        }
    }
}
