using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Data;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;

namespace Lanternfish.Converters
{
    /// <summary>
    /// Phase 7 (see CHANGELOG.md) - small, focused XAML value converters, one file per the same
    /// "no dispatcher/UI-thread entanglement to force a split" reasoning ArtCache.cs/
    /// TrackListCache.cs already document for combining more than one small responsibility
    /// in one file. None of these hold state; all are safe to share one instance across
    /// every page (see App.xaml's resource declarations).
    /// </summary>
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        /// <summary>Set ConverterParameter="Invert" to flip the sense.</summary>
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            bool b = value is bool bb && bb;
            bool invert = string.Equals(parameter as string, "Invert", StringComparison.OrdinalIgnoreCase);
            if (invert) b = !b;
            return b ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>Null -> Collapsed, anything else -> Visible. Used for "is art loaded yet" style checks.</summary>
    public sealed class NullToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value == null ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>Empty/whitespace string -> Collapsed. Used for optional text chrome (e.g. an error line).</summary>
    public sealed class StringToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// The "N sources" duplicate badge (ui-plan.html's Library screen, top-right of a tile) -
    /// only worth showing once there's something to disambiguate. Binds directly to
    /// Album.Sources (an IReadOnlyList&lt;string&gt;, always non-empty per item 13's contract -
    /// see Track.cs's own header comment on Album.Sources).
    /// </summary>
    public sealed class SourceCountBadgeVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value is IReadOnlyList<string> { Count: > 1 } ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    // RefreshStateToSpinnerVisibilityConverter lived here until 2026-08-08. Deleted rather
    // than left unused: its whole premise - "spinner iff State == Empty" - is now known to be
    // wrong, because MusicLibrary.State collapses "crawling, nothing indexed yet" and "there
    // is nothing to crawl at all" onto the same Empty, so it put a ProgressRing over a fresh
    // install with no sources and promised music that was never coming. That decision needs
    // EnabledSourceCount and the active LibraryMode too, so it now lives in
    // LibraryViewModel.ShowLibrarySpinner / ShowLibraryEmptyMessage. A converter still named
    // "SpinnerVisibility" sitting in the palette would be an invitation to bind straight back
    // to the broken rule.

    /// <summary>PHILOSOPHY.md §5.5 - Offline is a small persistent marker, shown per-source on its filter chip.</summary>
    public sealed class RefreshStateToOfflineVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value is LibraryRefreshState.Offline ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>Settings Sources row's manual-refresh button (2026-08-08) - hidden while the source is Disabled, since a disabled source's crawl is deliberately skipped and a visible-but-inert button would just invite "why didn't this do anything?".</summary>
    public sealed class RefreshStateToRefreshButtonVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value is LibraryRefreshState.Disabled ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Second quality-audit pass (2026-08-05) - the settings Sources row's status DOT color.
    /// Previously a dot existed only for Offline, so every other state was bare text floating
    /// at the row's right edge with nothing tying it to the row ("just odd", per Noah). Every
    /// state now gets a dot, which gives the status a consistent left anchor and makes the
    /// three states scannable at a glance instead of requiring the word to be read.
    /// </summary>
    public sealed class RefreshStateToStatusBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var color = value is LibraryRefreshState state
                ? state switch
                {
                    LibraryRefreshState.Ready => Windows.UI.Color.FromArgb(0xFF, 0x5F, 0xB9, 0x81),   // green - indexed and current
                    LibraryRefreshState.Refreshing => Windows.UI.Color.FromArgb(0xFF, 0xE0, 0xA9, 0x5A), // amber - crawling right now
                    LibraryRefreshState.Offline => Windows.UI.Color.FromArgb(0xFF, 0xE0, 0x70, 0x5A),    // red - matches the chip's own offline marker
                    LibraryRefreshState.Disabled => Windows.UI.Color.FromArgb(0x59, 0xEA, 0xF2, 0xED),   // dimmer than the default muted ink - "off", not "no answer yet"
                    _ => Windows.UI.Color.FromArgb(0x8C, 0xEA, 0xF2, 0xED),                              // muted ink - "Not indexed yet"
                }
                : Windows.UI.Color.FromArgb(0x8C, 0xEA, 0xF2, 0xED);
            return new Windows.UI.Xaml.Media.SolidColorBrush(color);
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>Phase 7c - the settings Sources row's status text ("Ready"/"Refreshing…"/"Offline"/"Not indexed yet").</summary>
    public sealed class RefreshStateToLabelConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value is LibraryRefreshState state
                ? state switch
                {
                    LibraryRefreshState.Ready => "Ready",
                    LibraryRefreshState.Refreshing => "Refreshing…",
                    LibraryRefreshState.Offline => "Offline",
                    LibraryRefreshState.Disabled => "Disabled",
                    _ => "Not indexed yet",
                }
                : string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>Settings Sources row's ToggleSwitch.IsOn (2026-08-08) - true for every state except Disabled. One-way display only; SettingsPage.xaml.cs's Toggled handler drives the actual enable/disable call, same "bind for display, handle the event for the write" split RefreshStateToLabelConverter's own row already uses for everything else on this template.</summary>
    public sealed class RefreshStateToEnabledConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => !(value is LibraryRefreshState state && state == LibraryRefreshState.Disabled);

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>Settings Sources row dims to the same 40% BoolToUnavailableOpacityConverter uses for a Phase D unavailable-track row, while Disabled - "off" reads the same as "can't be reached right now" visually, even though the two states mean different things.</summary>
    public sealed class RefreshStateToRowOpacityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value is LibraryRefreshState state && state == LibraryRefreshState.Disabled ? 0.40 : 1.0;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Phase 7c - the settings rail's selected-vs-unselected text/bar color. Same "UWP has no
    /// Style.Triggers/DataTrigger" reasoning AlbumViewModel's SourcePillViewModel already
    /// documents, but as a converter rather than a precomputed view-model property because
    /// (unlike SourcePillViewModel, which is rebuilt fresh every time) the rail's two items
    /// persist across selection changes and need to react live.
    /// </summary>
    public sealed class BoolToAccentOrMutedBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            bool selected = value is bool b && b;
            return Application.Current.Resources[selected ? "TvAccentBrush" : "TvInkMutedBrush"];
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Queue panel row title color (design/ui-plan-nowplaying-queue.html, 2026-08-05) -
    /// same "no Style.Triggers/DataTrigger" reasoning as the converter above, but the
    /// false-case brush here is full-brightness TvInkBrush rather than TvInkMutedBrush: an
    /// upcoming (not-yet-played) row should read at normal brightness, only a PAST row gets
    /// dimmed, and that's carried separately by BoolToPastOpacityConverter on the whole row.
    /// </summary>
    public sealed class BoolToAccentOrInkBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            bool nowPlaying = value is bool b && b;
            return Application.Current.Resources[nowPlaying ? "TvAccentBrush" : "TvInkBrush"];
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Library header chip border (second quality-audit pass, 2026-08-05): accent when that
    /// source filter is selected, otherwise the same #66EAF2ED chrome stroke the sort
    /// ComboBox and the "+ Add source" button use - so an unselected chip is visually
    /// indistinguishable from its neighbours in that row, which is the consistency Noah
    /// asked for. Not TvInkMutedBrush (BoolToAccentOrMutedBrushConverter's false case) -
    /// that's a TEXT brush, noticeably brighter than a border stroke wants to be.
    /// </summary>
    public sealed class BoolToAccentOrChromeBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            bool selected = value is bool b && b;
            return selected
                ? Application.Current.Resources["TvAccentBrush"]
                : Application.Current.Resources["TvChromeStrokeBrush"];
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>Jump bar rail (Phase C, design/ui-plan-artists-songs-jumpbar.html §03) - a letter's base color: brighter ink for one with content, dimmer for an empty one ("Letters without any entries: Dim, unfocusable... Letters with ≥1 entry: Brighter"). The rail's separate "current letter" marker is a second overlaid element (see Controls/JumpBarControl.xaml's own header for why), not part of this converter.</summary>
    public sealed class BoolToMutedOrDimBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            bool hasEntries = value is bool b && b;
            return Application.Current.Resources[hasEntries ? "TvInkMutedBrush" : "TvInkDimBrush"];
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>Queue panel's already-played rows sit at 38% opacity (matches the approved mockup) - everything else stays fully opaque.</summary>
    public sealed class BoolToPastOpacityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value is bool b && b ? 0.38 : 1.0;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Phase D - a personal-library row whose every candidate source is currently
    /// unregistered dims to 40% but stays visible and focusable (Decision 2). Numerically
    /// almost the same as BoolToPastOpacityConverter above and deliberately still its own
    /// type: "already played" and "can't be played right now" are unrelated states that
    /// happen to look similar today, and collapsing them would mean a future tweak to one
    /// silently restyles the other.
    /// </summary>
    public sealed class BoolToUnavailableOpacityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value is bool b && b ? 0.40 : 1.0;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>Quality-audit pass (2026-08-05) - the grid tile's quality badge tier. Unknown means "don't show a badge" - a source that can't report quality hints at all (Track.cs's own header explains why that's a real "unknown", not a bug), never shown as if it were Low.</summary>
    public enum QualityTier
    {
        Unknown,
        Low,
        Standard,
        High,
        Max,
    }

    /// <summary>
    /// The grid tile's quality badge (originally a lossless-only "FLAC" format tag; widened
    /// in the 2026-08-05 quality-audit pass to cover every track via an approximate
    /// MP3-equivalent bitrate ladder, per Noah's ask - shared logic behind the three converters
    /// below so the classification rule lives in exactly one place.
    ///
    /// Thresholds are deliberately expressed in "MP3-equivalent kbps," not a flat number,
    /// because AAC/Vorbis are meaningfully more efficient per bit than MP3 at the same
    /// bitrate (well-established from public codec listening tests, e.g. "AAC-192 sounds
    /// about like MP3-256") - a flat cutoff would call a perfectly good 192kbps AAC file
    /// "Low Quality," which is exactly the false-negative Noah's own example flagged. These
    /// are best-guess approximations, not a citation-grade table - the Settings toggle below
    /// exists specifically so a flagged "Low Quality" false positive isn't a permanent
    /// annoyance for someone who disagrees with a specific codec's placement.
    /// </summary>
    internal static class AlbumDisplay
    {
        public static QualityTier Quality(Album album)
        {
            bool isLossless = album.Format is AudioFormat.Flac or AudioFormat.Alac or AudioFormat.Wav;
            if (isLossless) return QualityTier.Max;

            if (album.Bitrate is not int kbps) return QualityTier.Unknown; // remote album-LIST endpoints don't report this - see Album.cs's own header
            bool efficient = album.Format is AudioFormat.Aac or AudioFormat.Ogg or AudioFormat.Opus; // meaningfully better-than-MP3 per-bit codecs
            (int highCutoff, int standardCutoff) = efficient ? (256, 192) : (320, 256);

            if (kbps >= highCutoff) return QualityTier.High;
            if (kbps >= standardCutoff) return QualityTier.Standard;
            return QualityTier.Low;
        }

        public static string Label(QualityTier tier) => tier switch
        {
            QualityTier.Max => "Max Quality",
            QualityTier.High => "High Quality",
            QualityTier.Standard => "Standard Quality",
            QualityTier.Low => "Low Quality",
            _ => string.Empty,
        };

        // Max keeps the original bold accent-filled treatment (it's the one tier worth a
        // real callout); High/Standard/Low use a more subdued translucent badge - same
        // "N sources" pill style already established in SharedTemplates.xaml - so a plain
        // "Standard Quality" lossy file doesn't visually compete with a genuinely lossless one.
        public static (Windows.UI.Color Background, Windows.UI.Color Foreground) Colors(QualityTier tier) => tier switch
        {
            QualityTier.High => (Windows.UI.Color.FromArgb(0xFF, 0x3E, 0x6F, 0xA8), Windows.UI.Color.FromArgb(0xFF, 0xEA, 0xF2, 0xED)),
            QualityTier.Standard => (Windows.UI.Color.FromArgb(0xFF, 0x3A, 0x4A, 0x42), Windows.UI.Color.FromArgb(0xFF, 0xEA, 0xF2, 0xED)),
            QualityTier.Low => (Windows.UI.Color.FromArgb(0xFF, 0x6B, 0x5A, 0x44), Windows.UI.Color.FromArgb(0xFF, 0xEA, 0xF2, 0xED)),
            _ => (Windows.UI.Color.FromArgb(0xFF, 0x00, 0x00, 0x00), Windows.UI.Color.FromArgb(0xFF, 0x00, 0x00, 0x00)), // Max reads its colors straight off TvAccentBrush/TvBackgroundBrush in XAML instead - never actually bound for Max
        };
    }

    public sealed class QualityBadgeTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value is Album album ? AlbumDisplay.Label(AlbumDisplay.Quality(album)) : string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Gates BOTH the Settings toggle and which of the tile's two badge Borders (Max's bold
    /// accent style vs. High/Standard/Low's subdued style) is showing - one converter instead
    /// of two so "is the toggle off" can't be checked in one place and forgotten in the other.
    /// ConverterParameter="Max" for the accent-styled Border, "NonMax" for the subdued one.
    /// </summary>
    public sealed class QualityBadgeVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (!Core.QualityBadgeSettings.Enabled || value is not Album album) return Visibility.Collapsed;
            var tier = AlbumDisplay.Quality(album);
            if (tier == QualityTier.Unknown) return Visibility.Collapsed;

            bool wantMax = string.Equals(parameter as string, "Max", StringComparison.OrdinalIgnoreCase);
            bool isMax = tier == QualityTier.Max;
            return (isMax == wantMax) ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Phase I - the feature card's quality tag, which shows for ANY known tier rather than
    /// splitting Max from the rest.
    ///
    /// A separate converter rather than a third parameter on QualityBadgeVisibilityConverter:
    /// that one's whole job is the Max/NonMax SPLIT (two Borders, deliberately different
    /// treatments - see AlbumTileTemplate), and adding an "Any" case would mean a caller passing
    /// no parameter, or a misspelled one, silently getting the NonMax branch instead of an
    /// error. The card is one line of dim text with no tier-dependent styling at all, so it wants
    /// a different question answered.
    ///
    /// Still honours the Settings gate first, exactly as the badge converters do.
    /// </summary>
    public sealed class QualityTagVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (!Core.QualityBadgeSettings.Enabled || value is not Album album) return Visibility.Collapsed;
            return AlbumDisplay.Quality(album) == QualityTier.Unknown ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>ConverterParameter="Background" or "Foreground" selects which half of AlbumDisplay.Colors this instance returns.</summary>
    public sealed class QualityBadgeBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (value is not Album album) return new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Transparent);
            var (bg, fg) = AlbumDisplay.Colors(AlbumDisplay.Quality(album));
            bool wantForeground = string.Equals(parameter as string, "Foreground", StringComparison.OrdinalIgnoreCase);
            return new Windows.UI.Xaml.Media.SolidColorBrush(wantForeground ? fg : bg);
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Two-letter tile monogram (ui-plan.html's placeholder art glyphs, e.g. "RM" for "Remain
    /// in Light") shown while real art hasn't loaded/decoded yet or doesn't exist. The
    /// mockup's own sample monograms don't follow one consistent rule (some are the title's
    /// first two letters, some read as title+artist initials) - it's illustrative placeholder
    /// data, not a spec to reverse-engineer. First two letters/digits of the title is a
    /// simple, predictable, defensible rule that reads fine at ten feet.
    /// </summary>
    public sealed class AlbumMonogramConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            string title = (value as string) ?? string.Empty;
            var chars = new List<char>(2);
            foreach (var ch in title)
            {
                if (!char.IsLetterOrDigit(ch)) continue;
                chars.Add(char.ToUpperInvariant(ch));
                if (chars.Count == 2) break;
            }
            return chars.Count == 0 ? "?" : new string(chars.ToArray());
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// P5 lyric column: the line playback is currently on is full ink, every other line is
    /// muted. Deliberately NOT the accent green - the accent is this Player's "selected
    /// control" language, and a lyric line is not a control. Brightness is the only channel
    /// used, so a following eye tracks one moving highlight rather than a colour change.
    /// </summary>
    public sealed class LyricBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            bool active = value is bool b && b;
            return Application.Current.Resources[active ? "TvInkBrush" : "TvInkMutedBrush"];
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Companion to <see cref="LyricBrushConverter"/>. Weight, not size: a font-size change
    /// on the active line would reflow every line beneath it on every beat, which moves the
    /// scroll target out from under the follow logic mid-animation.
    /// </summary>
    public sealed class LyricWeightConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value is bool b && b ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }
}
