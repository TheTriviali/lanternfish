using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace Lanternfish.Player.Logic.Visualizer
{
    public sealed class VisualizerScene
    {
        public VisualizerScene(
            string sceneId,
            string? displayName = null,
            bool isReleaseEligible = true,
            int? curatedFallbackRank = null)
        {
            if (string.IsNullOrWhiteSpace(sceneId))
            {
                throw new ArgumentException("A scene id is required.", nameof(sceneId));
            }

            SceneId = sceneId;
            DisplayName = string.IsNullOrWhiteSpace(displayName)
                ? ToMechanicalDisplayName(sceneId)
                : displayName!;
            IsReleaseEligible = isReleaseEligible;
            CuratedFallbackRank = curatedFallbackRank;
        }

        public string SceneId { get; }
        public string DisplayName { get; }
        public bool IsReleaseEligible { get; }
        public int? CuratedFallbackRank { get; }

        public static string ToMechanicalDisplayName(string sceneId)
        {
            if (sceneId == null) throw new ArgumentNullException(nameof(sceneId));

            var builder = new StringBuilder(sceneId.Length);
            var capitalize = true;
            for (var i = 0; i < sceneId.Length; i++)
            {
                var character = sceneId[i];
                if (character == '-' || character == '_')
                {
                    if (builder.Length > 0 && builder[builder.Length - 1] != ' ')
                    {
                        builder.Append(' ');
                    }

                    capitalize = true;
                    continue;
                }

                builder.Append(capitalize ? char.ToUpperInvariant(character) : character);
                capitalize = false;
            }

            return builder.ToString().Trim();
        }
    }

    public static class VisualizerSceneOrder
    {
        public static IReadOnlyList<VisualizerScene> Manual(IEnumerable<VisualizerScene> scenes)
        {
            if (scenes == null) throw new ArgumentNullException(nameof(scenes));
            var result = new List<VisualizerScene>(scenes);
            result.Sort(CompareManual);
            return new ReadOnlyCollection<VisualizerScene>(result);
        }

        internal static int CompareManual(VisualizerScene? left, VisualizerScene? right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left == null) return -1;
            if (right == null) return 1;

            var displayName = StringComparer.OrdinalIgnoreCase.Compare(left.DisplayName, right.DisplayName);
            if (displayName != 0) return displayName;
            return StringComparer.Ordinal.Compare(left.SceneId, right.SceneId);
        }
    }
}
