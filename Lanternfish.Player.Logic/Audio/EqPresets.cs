using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Lanternfish.Player.Logic.Audio
{
    /// <summary>
    /// The built-in curve table. Spec §10.2 asks for "Flat plus a small curated preset set and one
    /// custom state" and §16 explicitly lists preset names as refinable in implementation - so the
    /// five below are a STARTING POINT for Noah's ears, not a shipped decision. Keep the set small;
    /// a long preset list is a way of admitting none of them is right.
    ///
    /// ⚠ Preset ids are persisted keys. Renaming a <see cref="Entry.Name"/> is free; changing an
    /// <see cref="Entry.Id"/> silently drops a user back to Flat on next launch (Normalize maps an
    /// unknown id to Flat rather than failing). Same rule as visualizer scene ids.
    /// </summary>
    public static class EqPresets
    {
        public const string FlatId = "flat";
        public const string CustomId = "custom";

        public sealed class Entry
        {
            internal Entry(string id, string name, float[] gainsDb)
            {
                Id = id;
                Name = name;
                GainsDb = new ReadOnlyCollection<float>(gainsDb);
            }

            public string Id { get; }

            public string Name { get; }

            /// <summary>Empty for <see cref="CustomId"/> - the curve lives in EqSettings.</summary>
            public IReadOnlyList<float> GainsDb { get; }

            public bool IsCustom => string.Equals(Id, CustomId, StringComparison.Ordinal);
        }

        //            25    40    63   100   160   250   400   630    1k  1.6k  2.5k    4k  6.3k   10k   16k
        private static readonly Entry[] BuiltIn =
        {
            new Entry(FlatId, "Flat", new float[EqBand.Count]),
            new Entry("bass", "Bass boost", new[]
            {
                6.0f, 5.5f, 5.0f, 4.0f, 2.5f, 1.0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
            }),
            new Entry("treble", "Treble boost", new[]
            {
                0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1.0f, 2.0f, 3.0f, 4.0f, 5.0f, 5.5f,
            }),
            new Entry("vocal", "Vocal", new[]
            {
                -3.0f, -3.0f, -2.5f, -1.5f, 0f, 1.0f, 2.0f, 3.0f, 3.5f, 3.0f, 2.0f, 1.0f, 0f, -1.0f, -2.0f,
            }),
            // The classic equal-loudness smile: bass and air lifted because the ear is least
            // sensitive there at the low volume a background music player usually runs at.
            new Entry("loudness", "Loudness", new[]
            {
                6.0f, 5.5f, 4.5f, 3.0f, 1.5f, 0f, 0f, 0f, 0f, 0f, 1.0f, 2.0f, 3.0f, 4.0f, 4.5f,
            }),
            new Entry(CustomId, "Custom", new float[EqBand.Count]),
        };

        /// <summary>Display order for the UI. Flat first, Custom last.</summary>
        public static IReadOnlyList<Entry> All { get; } = new ReadOnlyCollection<Entry>(BuiltIn);

        public static bool IsKnownId(string? id)
        {
            if (id == null) return false;
            for (int i = 0; i < BuiltIn.Length; i++)
            {
                if (string.Equals(BuiltIn[i].Id, id, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        public static string DisplayName(string? id)
        {
            for (int i = 0; i < BuiltIn.Length; i++)
            {
                if (string.Equals(BuiltIn[i].Id, id, StringComparison.Ordinal)) return BuiltIn[i].Name;
            }

            return BuiltIn[0].Name;
        }

        /// <summary>
        /// Fresh caller-owned copy of a built-in curve. Returns false for <see cref="CustomId"/> and
        /// for anything unknown - the custom curve is user data, so only EqSettings can resolve it.
        /// </summary>
        public static bool TryGetGainsDb(string? presetId, out float[] gainsDb)
        {
            for (int i = 0; i < BuiltIn.Length; i++)
            {
                var entry = BuiltIn[i];
                if (!string.Equals(entry.Id, presetId, StringComparison.Ordinal)) continue;
                if (entry.IsCustom) break;

                gainsDb = new float[EqBand.Count];
                for (int b = 0; b < EqBand.Count; b++) gainsDb[b] = entry.GainsDb[b];
                return true;
            }

            gainsDb = new float[EqBand.Count];
            return false;
        }

        /// <summary>
        /// The id one step after <paramref name="currentId"/> in display order, wrapping. Used by the
        /// compact workshop, where cycling a short list beats opening a picker.
        /// </summary>
        public static string NextId(string? currentId, int direction)
        {
            int index = 0;
            for (int i = 0; i < BuiltIn.Length; i++)
            {
                if (string.Equals(BuiltIn[i].Id, currentId, StringComparison.Ordinal)) { index = i; break; }
            }

            int step = direction >= 0 ? 1 : -1;
            index = (index + step + BuiltIn.Length) % BuiltIn.Length;
            return BuiltIn[index].Id;
        }

        internal static IReadOnlyList<Entry> Entries => BuiltIn;

        // Kept so a future curve table change has an obvious place to assert its own shape.
        internal static IEnumerable<string> Ids()
        {
            for (int i = 0; i < BuiltIn.Length; i++) yield return BuiltIn[i].Id;
        }
    }
}
