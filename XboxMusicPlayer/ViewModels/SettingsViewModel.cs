using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Lanternfish.Core;
using Lanternfish.Core.Library;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Settings rail categories. Input is deliberately separate from Audio/Visualizer.
    ///
    /// Split twice on 2026-08-16, both Noah's call, both for the same reason - a pane whose first
    /// item is tall buries everything under it:
    /// <list type="bullet">
    /// <item>**Equalizer out of Audio.** The EQ workshop is a whole screen's worth of controls -
    /// curve preview, preset row, fifteen band sliders, preamp, night mode, mono/balance - and it
    /// led a scrolling pane, so the streaming settings behind it lived permanently below the fold.
    /// Audio keeps the preferences that are one row each; Equalizer owns the instrument.</item>
    /// <item>**Library out of Sources.** Sources is now only the source list plus its add tile, so
    /// the pane whose gamepad map is X/LB/RB/Menu-over-a-list contains nothing but that list. The
    /// four settings that were stacked above it (merge, quality badges, lyrics cache) joined the
    /// duplicate-copy preference that was stranded in Audio, which is where it always belonged -
    /// it decides which copy of an album wins, not how anything sounds.</item>
    /// </list>
    /// ⚠ Adding a category means adding its <c>Is*Selected</c> property AND raising it in
    /// <see cref="SettingsViewModel.OnSelectedCategoryOptionChanged"/> - a missed raise leaves the
    /// old pane painted under the new one, since the panes are peers in one Grid gated on
    /// visibility rather than a real page swap.
    /// </summary>
    public enum SettingsCategory
    {
        Sources,
        Library,
        Visualizer,
        Equalizer,
        Audio,
        Input,
        About,
    }

    /// <summary>
    /// One rail entry. IsSelected is genuinely reactive (not a precomputed-once value like
    /// AlbumViewModel's SourcePillViewModel) because, unlike a pill list that's rebuilt fresh
    /// every time, the rail items persist across selection changes - the same "UWP has
    /// no Style.Triggers/DataTrigger" reasoning, just needing a live property instead of a
    /// one-shot computed one, hence ObservableObject here rather than a plain class.
    /// </summary>
    public sealed partial class SettingsCategoryOption : ObservableObject
    {
        public SettingsCategory Category { get; }
        public string DisplayName { get; }

        [ObservableProperty]
        private bool isSelected;

        public SettingsCategoryOption(SettingsCategory category, string displayName)
        {
            Category = category;
            DisplayName = displayName;
        }
    }

    /// <summary>
    /// Sentinel for the "+ Add a source" tile at the end of the Sources list (7c proposal's
    /// "add tile, not a button" call - same profile-picker convention, no new hint-bar
    /// vocabulary). A distinct type rather than a flag on SettingsSourceRowViewModel so the
    /// ListView's DataTemplateSelector can tell rows and the tile apart with a plain `is`
    /// check - mixing them in one ObservableCollection&lt;object&gt; is what lets the add tile
    /// participate in the ListView's native up/down gamepad navigation for free, instead of
    /// hand-wiring XYFocus across two separate controls (the "focus behaviour a mockup can't
    /// show" §9.5 warns about, sidestepped here rather than risked).
    /// </summary>
    public sealed class AddSourceTileEntry
    {
        public static readonly AddSourceTileEntry Instance = new();
        private AddSourceTileEntry() { }
    }

    /// <summary>
    /// One row of the Sources list. Wraps a live SourceStatus - the same object BrowsePage's
    /// filter chips already bind through - plus the SourceKind looked up from the persisted
    /// SourceRegistry (SourceStatus itself deliberately carries no notion of Kind; see
    /// MusicLibrary.cs's own header on why that class stays thin). PriorityLabel is the one
    /// field that needs to be genuinely reactive (LB/RB reorders repaint every affected row's
    /// label without the ListView losing focus), hence ObservableObject here too.
    /// </summary>
    public sealed partial class SettingsSourceRowViewModel : ObservableObject
    {
        public SourceStatus Status { get; }

        // Quality-audit pass (2026-08-05): was a get-only property set once at construction -
        // RebuildRows() reuses the SAME row instance across rebuilds (by SourceId, so the
        // ListView/gamepad focus doesn't drop mid-reorder - see ReconcileRows' own comment),
        // which meant a row created before LoadRegistryAsync's disk read finished kept
        // Kind=null forever: the second RebuildRows() call after the registry loads found the
        // existing instance and reused it rather than replacing it, so the corrected Kind was
        // computed but never actually reached this object. That's the confirmed cause of the
        // "?"/"Unknown" badge Noah saw right after adding a fresh source. Now an
        // ObservableProperty, set on every RebuildRows() pass (same as PriorityLabel already
        // was) so a later-resolved Kind actually reaches an already-existing row.
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(KindBadge))]
        [NotifyPropertyChangedFor(nameof(KindLabel))]
        private SourceKind? kind;

        [ObservableProperty]
        private string priorityLabel = string.Empty;

        public SettingsSourceRowViewModel(SourceStatus status, SourceKind? kind)
        {
            Status = status;
            Kind = kind;
        }

        public string KindBadge => Kind switch
        {
            SourceKind.Subsonic => "SB",
            SourceKind.Jellyfin => "JF",
            SourceKind.Emby => "EM",
            SourceKind.Local => "LO",
            _ => "?",
        };

        public string KindLabel => Kind switch
        {
            SourceKind.Subsonic => "Subsonic",
            SourceKind.Jellyfin => "Jellyfin",
            SourceKind.Emby => "Emby",
            SourceKind.Local => "Local files",
            _ => "Unknown",
        };
    }

    /// <summary>
    /// Phase 7c (see CHANGELOG.md / PHILOSOPHY.md §8) - Settings' view-model.
    /// Mostly wiring: everything it DOES has already existed since Phase 6.5 -
    /// MusicLibrary.SourcePriorityOrder/MergeDuplicates/RemoveSourceAsync,
    /// SourceRegistry.SaveAsync, CredentialVault.Remove, AmbientVisualizerSettings - this class
    /// is what calls them from a real screen instead of a spike button. Same "wraps
    /// MusicLibrary rather than replacing it" discipline LibraryViewModel's own header
    /// documents.
    /// </summary>
    public sealed partial class SettingsViewModel : ObservableObject, IDisposable
    {
        private readonly MusicLibrary _library;

        // What SourceRegistry.SaveAsync needs to write back on every mutation - loaded once
        // at construction (LoadRegistryAsync), kept in sync locally by RemoveSourceAsync
        // rather than re-loaded from disk on every save. Keyed by SourceId so KindFor is a
        // dictionary lookup, not a linear scan.
        private readonly Dictionary<string, SourceConfig> _configsById = new();

        // Mirrors MusicLibrary.SourcePriorityOrder's own list shape - seeded from the live
        // library (already correctly defaulted by App.SilentReconnectAsync's Phase 7c fix,
        // see that method's own comment) rather than re-read from disk, so this always
        // reflects what's actually driving the current merge.
        private List<string> _priorityOrder;

        public SettingsViewModel(MusicLibrary library)
        {
            _library = library;
            _priorityOrder = new List<string>(_library.SourcePriorityOrder);
            _library.CopyPreference = PlaybackPreferences.CopyPreference;

            CategoryOptions.Add(new SettingsCategoryOption(SettingsCategory.Sources, "Sources"));
            CategoryOptions.Add(new SettingsCategoryOption(SettingsCategory.Library, "Library"));
            CategoryOptions.Add(new SettingsCategoryOption(SettingsCategory.Visualizer, "Visualizer"));
            CategoryOptions.Add(new SettingsCategoryOption(SettingsCategory.Equalizer, "Equalizer"));
            CategoryOptions.Add(new SettingsCategoryOption(SettingsCategory.Audio, "Audio"));
            CategoryOptions.Add(new SettingsCategoryOption(SettingsCategory.Input, "Input"));
            CategoryOptions.Add(new SettingsCategoryOption(SettingsCategory.About, "About"));
            SelectedCategoryOption = CategoryOptions[0];

            ((INotifyCollectionChanged)_library.Sources).CollectionChanged += OnSourcesChanged;
            InputGlyphSettings.ModeChanged += OnInputGlyphModeChanged;

            RebuildRows(); // shows what's known immediately; kind badges resolve once the load below finishes
            _ = LoadRegistryAsync();
        }

        public ObservableCollection<SettingsCategoryOption> CategoryOptions { get; } = new();

        /// <summary>The Sources pane's list - SettingsSourceRowViewModel rows, priority-ordered, plus a trailing AddSourceTileEntry.Instance.</summary>
        public ObservableCollection<object> Rows { get; } = new();

        [ObservableProperty]
        private SettingsCategoryOption? selectedCategoryOption;

        partial void OnSelectedCategoryOptionChanged(SettingsCategoryOption? value)
        {
            foreach (var opt in CategoryOptions) opt.IsSelected = ReferenceEquals(opt, value);
            OnPropertyChanged(nameof(IsSourcesSelected));
            OnPropertyChanged(nameof(IsLibrarySelected));
            OnPropertyChanged(nameof(IsVisualizerSelected));
            OnPropertyChanged(nameof(IsEqualizerSelected));
            OnPropertyChanged(nameof(IsAudioSelected));
            OnPropertyChanged(nameof(IsInputSelected));
            OnPropertyChanged(nameof(IsAboutSelected));
        }

        public bool IsSourcesSelected => SelectedCategoryOption?.Category == SettingsCategory.Sources;
        public bool IsLibrarySelected => SelectedCategoryOption?.Category == SettingsCategory.Library;
        public bool IsVisualizerSelected => SelectedCategoryOption?.Category == SettingsCategory.Visualizer;
        public bool IsEqualizerSelected => SelectedCategoryOption?.Category == SettingsCategory.Equalizer;
        public bool IsAudioSelected => SelectedCategoryOption?.Category == SettingsCategory.Audio;
        public bool IsInputSelected => SelectedCategoryOption?.Category == SettingsCategory.Input;
        public bool IsAboutSelected => SelectedCategoryOption?.Category == SettingsCategory.About;

        /// <summary>e.g. "0.7.0 Alpha". Read from the package manifest - see Core/AppInfo.cs.</summary>
        public string AppVersion => AppInfo.VersionWithStage;

        /// <summary>"Xbox" or "PC" - what the issue template asks reporters to state.</summary>
        public string AppDeviceFamily => AppInfo.DeviceFamily;

        public bool UseXboxGlyphs
        {
            get => InputGlyphSettings.Mode == InputGlyphMode.Xbox;
            set { if (value) InputGlyphSettings.Mode = InputGlyphMode.Xbox; }
        }

        public bool UseKeyboardGlyphs
        {
            get => InputGlyphSettings.Mode == InputGlyphMode.Keyboard;
            set { if (value) InputGlyphSettings.Mode = InputGlyphMode.Keyboard; }
        }

        private void OnInputGlyphModeChanged(object? sender, EventArgs e)
        {
            OnPropertyChanged(nameof(UseXboxGlyphs));
            OnPropertyChanged(nameof(UseKeyboardGlyphs));
        }

        /// <summary>
        /// Takes effect the next time the Player is opened, not retroactively on an open one -
        /// the panel's visibility is read when the scene presenter starts. That is deliberate:
        /// Settings is a different page, so there is no live Player to update anyway.
        /// </summary>
        public bool ShowVisualizerDebugPanel
        {
            get => Visualizer.VisualizerPreference.DebugPanelEnabled;
            set
            {
                if (Visualizer.VisualizerPreference.DebugPanelEnabled == value) return;
                Visualizer.VisualizerPreference.DebugPanelEnabled = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<int> RemoteBitrateOptions { get; } = new() { 128, 192, 320, 512 };

        public bool TranscodeRemoteAudio
        {
            get => PlaybackPreferences.RemoteStreamMode == RemoteStreamMode.Transcode;
            set
            {
                var mode = value ? RemoteStreamMode.Transcode : RemoteStreamMode.Direct;
                if (PlaybackPreferences.RemoteStreamMode == mode) return;
                PlaybackPreferences.RemoteStreamMode = mode;
                OnPropertyChanged();
            }
        }

        public int RemoteBitrateKbps
        {
            get => PlaybackPreferences.RemoteBitrateKbps;
            set
            {
                if (PlaybackPreferences.RemoteBitrateKbps == value) return;
                PlaybackPreferences.RemoteBitrateKbps = value;
                OnPropertyChanged();
            }
        }

        public bool PreferLocalCopies
        {
            get => PlaybackPreferences.CopyPreference == MergedCopyPreference.PreferLocal;
            set { if (value) SetCopyPreference(MergedCopyPreference.PreferLocal); }
        }

        public bool PreferHighestQualityCopies
        {
            get => PlaybackPreferences.CopyPreference == MergedCopyPreference.PreferHighestQuality;
            set { if (value) SetCopyPreference(MergedCopyPreference.PreferHighestQuality); }
        }

        private void SetCopyPreference(MergedCopyPreference preference)
        {
            if (PlaybackPreferences.CopyPreference == preference) return;
            PlaybackPreferences.CopyPreference = preference;
            _library.CopyPreference = preference;
            OnPropertyChanged(nameof(PreferLocalCopies));
            OnPropertyChanged(nameof(PreferHighestQualityCopies));
        }

        /// <summary>PHILOSOPHY.md §3's "see the unedited truth" toggle - passed straight through, same shape as LibraryViewModel.MergeDuplicates.</summary>
        public bool MergeDuplicates
        {
            get => _library.MergeDuplicates;
            set
            {
                if (_library.MergeDuplicates == value) return;
                _library.MergeDuplicates = value; // triggers MusicLibrary's own re-merge
                OnPropertyChanged();
                _ = PersistRegistryAsync();
            }
        }

        /// <summary>§6.2's sticky toggle, migrated out of BrowsePage's temporary ContentDialog - same LocalSettings-backed static, just a real settings-screen home for it now.</summary>
        public bool HighFrameRate
        {
            get => AmbientVisualizerSettings.HighFrameRate;
            set
            {
                if (AmbientVisualizerSettings.HighFrameRate == value) return;
                AmbientVisualizerSettings.HighFrameRate = value;
                OnPropertyChanged();
            }
        }

        /// <summary>Quality-audit pass (2026-08-05) - whether grid tiles show the Max/High/Standard/Low Quality badge (Converters/CommonConverters.cs's AlbumDisplay.Quality). Same sticky-LocalSettings shape as HighFrameRate above.</summary>
        public bool ShowQualityBadges
        {
            get => QualityBadgeSettings.Enabled;
            set
            {
                if (QualityBadgeSettings.Enabled == value) return;
                QualityBadgeSettings.Enabled = value;
                OnPropertyChanged();
            }
        }

        /// <summary>R5 (glm-work.md §4.3) - the off switch for LrcLibLyricsProvider. Same sticky-LocalSettings shape as ShowQualityBadges above. The fetch itself is already gated on a source-native miss plus the lyrics overlay actually opening (LyricsService.NotifyLyricsSurfaceVisible) - this is the user's separate, independent opt-out.</summary>
        public bool ExternalLyricsEnabled
        {
            get => ExternalLyricsSettings.Enabled;
            set
            {
                if (ExternalLyricsSettings.Enabled == value) return;
                ExternalLyricsSettings.Enabled = value;
                OnPropertyChanged();
            }
        }

        /// <summary>LB/RB on a focused source row (7c proposal §1/§2) - direction is -1 (up/more-preferred) or +1 (down/less-preferred). No-op at either end of the list.</summary>
        public async Task MoveAsync(string sourceId, int direction)
        {
            var order = ComputeOrder().Select(s => s.SourceId).ToList();
            int idx = order.IndexOf(sourceId);
            int newIdx = idx + direction;
            if (idx < 0 || newIdx < 0 || newIdx >= order.Count) return;

            (order[idx], order[newIdx]) = (order[newIdx], order[idx]);
            _priorityOrder = order;
            _library.SourcePriorityOrder = new List<string>(order); // triggers MusicLibrary's own re-merge
            RebuildRows();
            await PersistRegistryAsync();
        }

        /// <summary>X on a focused source row - MusicLibrary.RemoveSourceAsync already deletes the cached snapshot; this also drops the saved credential and registry entry so a removed source leaves nothing behind to silently reconnect from on the next launch.</summary>
        public async Task RemoveSourceAsync(string sourceId)
        {
            await _library.RemoveSourceAsync(sourceId);

            CredentialVault.Remove(sourceId, "password");
            CredentialVault.Remove(sourceId, "apikey");

            // Removing the local source has to survive the next launch. App auto-registers one
            // whenever a USB drive with music is plugged in, and without this the source the
            // player just deleted would silently reappear - see AutoLocalSourcePolicy.
            if (_configsById.TryGetValue(sourceId, out var removed) && removed.IsLocal) AutoLocalSourcePolicy.Suppress();

            _configsById.Remove(sourceId);
            _priorityOrder.Remove(sourceId);
            await PersistRegistryAsync();
        }

        /// <summary>
        /// The Sources row's toggle switch (2026-08-08 - HANDOFF's F5-pass punch list, design
        /// approved by Noah). No-op if this source isn't in the registry snapshot at all
        /// (shouldn't happen - every row's SourceId comes from _library.Sources, which is
        /// only ever populated from a registered, hence registry-known, source).
        /// SourceConfig has no with-expression support (plain init-only class, not a record -
        /// see its own header for why), hence the full field-by-field copy below rather than
        /// a `config with { Enabled = enabled }` one-liner.
        /// </summary>
        public async Task SetSourceEnabledAsync(string sourceId, bool enabled)
        {
            await _library.SetSourceEnabledAsync(sourceId, enabled);

            if (_configsById.TryGetValue(sourceId, out var config) && config.Enabled != enabled)
            {
                _configsById[sourceId] = new SourceConfig
                {
                    SourceId = config.SourceId,
                    DisplayName = config.DisplayName,
                    Kind = config.Kind,
                    BaseUrl = config.BaseUrl,
                    PathPrefix = config.PathPrefix,
                    AuthMethod = config.AuthMethod,
                    Username = config.Username,
                    Enabled = enabled,
                };
                await PersistRegistryAsync();
            }
        }

        /// <summary>
        /// Renames a source (2026-08-15, Noah: the auto-generated server names are long and
        /// there was no way to change them). Updates the live status so every screen repaints
        /// now, and the persisted config so it survives a relaunch - the source object itself
        /// is rebuilt from that config by SourceReconnect on the next launch.
        ///
        /// <para>Same full field-by-field copy as SetSourceEnabledAsync above, and for the same
        /// reason: SourceConfig is an init-only class, not a record, so there is no
        /// with-expression.</para>
        /// </summary>
        public async Task RenameSourceAsync(string sourceId, string displayName)
        {
            var name = (displayName ?? string.Empty).Trim();
            if (name.Length == 0) return;

            _library.SetSourceDisplayName(sourceId, name);

            if (_configsById.TryGetValue(sourceId, out var config) && config.DisplayName != name)
            {
                _configsById[sourceId] = new SourceConfig
                {
                    SourceId = config.SourceId,
                    DisplayName = name,
                    Kind = config.Kind,
                    BaseUrl = config.BaseUrl,
                    PathPrefix = config.PathPrefix,
                    AuthMethod = config.AuthMethod,
                    Username = config.Username,
                    Enabled = config.Enabled,
                };
                await PersistRegistryAsync();
            }
        }

        /// <summary>Menu overflow's "Refresh now" on a focused, enabled source row (2026-08-08, Noah's ask alongside enable/disable - "for user troubleshooting"). Straight passthrough; MusicLibrary.RefreshSourceAsync is already a no-op for an unregistered or disabled source.</summary>
        public Task RefreshSourceAsync(string sourceId) => _library.RefreshSourceAsync(sourceId);

        private async Task LoadRegistryAsync()
        {
            try
            {
                var snapshot = await SourceRegistry.LoadAsync();
                if (snapshot != null)
                {
                    foreach (var config in snapshot.Sources) _configsById[config.SourceId] = config;
                }
            }
            catch
            {
                // Best-effort, same as every other SourceRegistry caller - a failed load just
                // means kind badges show "Unknown" until the next successful save/load.
            }
            RebuildRows(); // refresh now that kinds are known
        }

        private Task PersistRegistryAsync()
            => SourceRegistry.SaveAsync(_configsById.Values.ToList(), _priorityOrder, _library.MergeDuplicates);

        private SourceKind? KindFor(string sourceId)
            => _configsById.TryGetValue(sourceId, out var config) ? config.Kind : (SourceKind?)null;

        private void OnSourcesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildRows();

        /// <summary>_priorityOrder first (missing ids sort after, same rule MusicLibrary.SourcePriorityOrder's own doc comment states), then whatever's left in MusicLibrary.Sources' own registration order.</summary>
        private List<SourceStatus> ComputeOrder()
        {
            var ordered = new List<SourceStatus>();
            foreach (var id in _priorityOrder)
            {
                foreach (var s in _library.Sources)
                {
                    if (s.SourceId == id) { ordered.Add(s); break; }
                }
            }
            foreach (var s in _library.Sources)
            {
                bool already = false;
                foreach (var o in ordered) if (ReferenceEquals(o, s)) { already = true; break; }
                if (!already) ordered.Add(s);
            }
            return ordered;
        }

        private void RebuildRows()
        {
            var order = ComputeOrder();
            var target = new List<object>(order.Count + 1);

            for (int i = 0; i < order.Count; i++)
            {
                var status = order[i];
                var existing = FindRow(status.SourceId);
                var row = existing ?? new SettingsSourceRowViewModel(status, KindFor(status.SourceId));
                row.Kind = KindFor(status.SourceId); // refresh even on a reused instance - see Kind's own doc comment for why this can't just be constructor-only
                row.PriorityLabel = Ordinal(i + 1);
                target.Add(row);
            }
            target.Add(AddSourceTileEntry.Instance);

            ReconcileRows(target);
        }

        private SettingsSourceRowViewModel? FindRow(string sourceId)
        {
            foreach (var item in Rows)
            {
                if (item is SettingsSourceRowViewModel row && row.Status.SourceId == sourceId) return row;
            }
            return null;
        }

        /// <summary>Same Remove/Insert/Move-only discipline LibraryViewModel.ReconcileAlbums documents - never Clear(), so a bound ListView never drops its containers/gamepad focus mid-reorder.</summary>
        private void ReconcileRows(List<object> target)
        {
            for (int i = Rows.Count - 1; i >= 0; i--)
            {
                if (!target.Contains(Rows[i])) Rows.RemoveAt(i);
            }

            for (int i = 0; i < target.Count; i++)
            {
                if (i < Rows.Count && ReferenceEquals(Rows[i], target[i])) continue;

                int existingIndex = Rows.IndexOf(target[i]);
                if (existingIndex >= 0) Rows.Move(existingIndex, i);
                else Rows.Insert(i, target[i]);
            }
        }

        /// <summary>Quality-audit pass (2026-08-05): "1st"/"2nd"/"3rd" read as fussier than the plain "1./2./3." Noah asked for - simpler, and doesn't need the 11th/12th/13th exception below anymore, but keeping the name (call site unchanged).</summary>
        private static string Ordinal(int n) => $"{n}.";

        public void Dispose()
        {
            ((INotifyCollectionChanged)_library.Sources).CollectionChanged -= OnSourcesChanged;
            InputGlyphSettings.ModeChanged -= OnInputGlyphModeChanged;
        }
    }
}
