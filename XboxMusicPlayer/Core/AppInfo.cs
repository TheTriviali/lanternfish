using System.Globalization;
using Windows.ApplicationModel;
using Windows.System.Profile;

namespace Lanternfish.Core
{
    /// <summary>
    /// Read-only facts about this build, surfaced in Settings' About pane.
    ///
    /// This exists for ONE reason: an alpha's value is its bug reports, and until 2026-08-17 a
    /// reporter had no way to answer either of the two questions the issue template asks first -
    /// "what version were you on?" and "Xbox or PC?". The app displayed its version nowhere at
    /// all, and the answer to the second is genuinely non-obvious to someone running the same
    /// UWP package on a desktop.
    ///
    /// ⚠ The version is read from the package manifest at runtime, NOT from a constant here.
    /// A hardcoded string is a second place to forget to bump, and it would silently disagree
    /// with the Store listing the moment someone bumped one and not the other. Package.appxmanifest
    /// stays the single source of truth for the version - see CLAUDE.md's versioning row.
    /// </summary>
    public static class AppInfo
    {
        /// <summary>Three-part version, e.g. "0.7.0". The manifest's fourth part is always 0 -
        /// the Store reserves the revision field - so showing it would be noise.</summary>
        public static string Version { get; } = BuildVersion();

        /// <summary>Maturity word derived from the version, e.g. "Alpha". Empty at 1.0 and above.</summary>
        public static string Stage { get; } = BuildStage();

        /// <summary>What the About pane shows, e.g. "0.7.0 Alpha".</summary>
        public static string VersionWithStage { get; } =
            Stage.Length == 0 ? Version : Version + " " + Stage;

        /// <summary>"Xbox" or "PC" - the exact distinction the issue template asks reporters for.</summary>
        public static string DeviceFamily { get; } = BuildDeviceFamily();

        private static string BuildVersion()
        {
            var v = Package.Current.Id.Version;
            return string.Format(
                CultureInfo.InvariantCulture, "{0}.{1}.{2}", v.Major, v.Minor, v.Build);
        }

        /// <summary>
        /// Noah's scheme, set 2026-08-17: major is release level (0 pre-release, 1 release),
        /// minor is maturity, build is the iteration within that maturity. So the maturity word
        /// is a pure function of the version and can never drift from it.
        /// </summary>
        private static string BuildStage()
        {
            var v = Package.Current.Id.Version;
            if (v.Major >= 1) return string.Empty;
            switch (v.Minor)
            {
                case 7: return "Alpha";
                case 8: return "Beta";
                case 9: return "Release Candidate";
                default: return "Pre-release";
            }
        }

        private static string BuildDeviceFamily()
        {
            // "Windows.Xbox", "Windows.Desktop", and friends. Anything unrecognised falls through
            // to the raw string rather than a guess - a wrong platform label on a bug report is
            // worse than an unfamiliar one, because nobody thinks to question it.
            var family = AnalyticsInfo.VersionInfo.DeviceFamily ?? string.Empty;
            if (family == "Windows.Xbox") return "Xbox";
            if (family == "Windows.Desktop") return "PC";
            return family.Length == 0 ? "Unknown" : family;
        }
    }
}
