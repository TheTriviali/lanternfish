using System;

namespace Lanternfish.Personal
{
    /// <summary>
    /// Decision 2's candidate shape (COMBINED-PLAN.md): identity only, never a resolved
    /// stream URI, token, or credential - those are re-resolved at play time via
    /// IMusicSource.ResolveStreamUriAsync in the UWP project, exactly like every other
    /// track in the app. Two TrackReferences are the same candidate iff both fields match;
    /// equality is used by TrackFailoverResolver to report which specific candidate
    /// resolved/failed, so this is a value-equality type, not identity-equality.
    /// </summary>
    public sealed class TrackReference : IEquatable<TrackReference>
    {
        public string SourceId { get; init; } = string.Empty;
        public string TrackId { get; init; } = string.Empty;

        public bool Equals(TrackReference? other)
        {
            if (other is null) return false;
            if (ReferenceEquals(this, other)) return true;
            return SourceId == other.SourceId && TrackId == other.TrackId;
        }

        public override bool Equals(object? obj) => Equals(obj as TrackReference);

        // System.HashCode isn't available on netstandard2.0 without an extra package
        // reference - a plain FNV-ish combine avoids adding one for two strings.
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + SourceId.GetHashCode();
                hash = hash * 31 + TrackId.GetHashCode();
                return hash;
            }
        }
    }
}
