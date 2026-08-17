namespace Lanternfish.Core
{
    /// <summary>
    /// Phase G (design/ui-plan-home.html §06) - the app's user-visible error codes.
    ///
    /// Noah's ask, 2026-08-08: every failure the user can see should be IDENTIFIABLE in a
    /// GitHub issue or a review, not merely visible. Today a failure surfaces as prose -
    /// "Couldn't save your playlist." - which names a category and says nothing about which of
    /// several call sites produced it.
    ///
    /// FORMAT: <c>XMP-&lt;AREA&gt;&lt;nn&gt;</c>. Areas: <c>SRC</c> connect/source ·
    /// <c>LIB</c> crawl/index · <c>PER</c> personal store · <c>PLY</c> playback ·
    /// <c>VIS</c> visualizer/GPU scenes · <c>ART</c> art cache · <c>CFG</c> settings/registry ·
    /// <c>AUT</c> auth.
    /// User-visible form appends it in parentheses: "Couldn't save your playlist. (XMP-PER03)".
    ///
    /// ⚠ APPEND-ONLY. NEVER RENUMBER, NEVER REUSE. A code retired from the codebase stays in
    /// this file marked retired rather than being deleted or recycled. The entire value of a
    /// code is that an issue filed a year ago still resolves to the same call site, and that
    /// only holds if each number is assigned by a person exactly once.
    ///
    /// ⚠ DO NOT DERIVE THEM. Not from exception type names, not from file paths, not from
    /// hashes, not from <c>[CallerMemberName]</c>. Anything derived silently changes the moment
    /// the code is refactored - which is precisely when a stale bug report is being read, and
    /// precisely when the code needed to still mean what it meant.
    ///
    /// Plain <c>const string</c>s, not an enum and not a dictionary: no reflection, nothing to
    /// go wrong under .NET Native, and the constant is inlined at every call site so a grep for
    /// the literal code in a bug report finds the source line directly.
    ///
    /// SCOPE: Phase G introduces this file and uses it for the paths G touches - the personal
    /// store's persists (including the new history and shelf-layout writes) and the
    /// crawl/publish path. Retrofitting every pre-existing error site is a separate sweep,
    /// worth doing, deliberately not smuggled into this phase. An error line with no code is
    /// therefore "not yet retrofitted", never "cannot fail".
    /// </summary>
    public static class ErrorCodes
    {
        /// <summary>
        /// Appends a code to a user-facing message in the §06 format:
        /// "Couldn't save your playlist. (XMP-PER03)". One helper rather than interpolation at
        /// each call site, so the punctuation can't drift and a grep for "(XMP-" finds every
        /// place a code reaches the screen.
        ///
        /// Moved here from PersonalLibraryService at E1, when the first non-personal-store
        /// caller appeared (search failures). PersonalLibraryService.Annotate still exists and
        /// forwards to this - the existing call sites are proven code and were not churned.
        /// </summary>
        public static string Annotate(string message, string? code)
            => string.IsNullOrEmpty(code) ? message : message + " (" + code + ")";

        // --- PER: the personal store (playlists, likes, recently played, shelf layout) ---

        /// <summary>The personal-library file exists but could not be read - I/O failure from the backend. PersonalLibraryService.LoadAsync.</summary>
        public const string PersonalLoadFailed = "XMP-PER01";

        /// <summary>The personal-library file was read but could not be decoded - corrupt bytes, or a schemaVersion outside this build's readable range. PersonalLibrarySerializer.Decode, surfaced via PersonalLibraryService.LoadWarning.</summary>
        public const string PersonalFileUnreadable = "XMP-PER02";

        /// <summary>A playlist mutation failed to persist - create, rename, delete, add entries, remove entry, reorder. PersonalLibraryService's playlist methods.</summary>
        public const string PlaylistSaveFailed = "XMP-PER03";

        /// <summary>A like/unlike failed to persist. PersonalLibraryService.ToggleLikeAsync.</summary>
        public const string LikeSaveFailed = "XMP-PER04";

        /// <summary>
        /// A "Recently played" history write failed. PersonalLibraryService.RecordRecentAsync /
        /// RemoveRecentAsync.
        ///
        /// This code exists BECAUSE the design gate's rev 1 proposed carving history writes out
        /// as the one persist failure allowed to stay silent, and Noah ruled no exception -
        /// Phase D's "every persist failure is observable" rule stays absolute, and codes are
        /// what makes an otherwise-noisy surfaced failure identifiable instead of merely visible.
        /// </summary>
        public const string RecentSaveFailed = "XMP-PER05";

        /// <summary>Home's shelf layout (move/hide/show) failed to persist. PersonalLibraryService's shelf methods.</summary>
        public const string ShelfLayoutSaveFailed = "XMP-PER06";

        // --- LIB: crawl / index ---

        /// <summary>A source's crawl failed and it fell back to whatever was cached. MusicLibrary.RefreshSourceAsync.</summary>
        public const string CrawlFailed = "XMP-LIB01";

        /// <summary>Writing a source's on-disk album snapshot failed after a successful crawl - the library is correct in memory but will re-crawl from scratch next launch. MusicLibrary's snapshot save path.</summary>
        public const string IndexSnapshotSaveFailed = "XMP-LIB02";

        /// <summary>A requested album track list could not be read or resolved. AlbumViewModel and album-backed actions.</summary>
        public const string TrackListLoadFailed = "XMP-LIB03";

        /// <summary>A visible navigation target could not be found in the current merged library. AlbumPage's Go to artist action.</summary>
        public const string NavigationTargetUnavailable = "XMP-LIB04";

        // --- SRC: connect / source ---

        /// <summary>
        /// One source's track search failed - Phase E1, MusicLibrary.BeginTrackSearch. The
        /// other sources' results and all three local sections still render; this names the
        /// source that went missing rather than blanking the page.
        /// </summary>
        public const string TrackSearchFailed = "XMP-SRC01";

        /// <summary>
        /// An UNEXPECTED exception escaped somewhere in the add-source wizard - not a connect
        /// failure (SRC03) and not a rejected sign-in (SRC04), but a fault in the wizard's own
        /// work: saving the credential, writing the source registry, registering the source,
        /// finishing the flow.
        ///
        /// C1, 2026-08-15. Every Click handler in that wizard was <c>async void</c>, so any such
        /// fault TERMINATED THE APP rather than failing the operation - during onboarding, on a
        /// Store-distributed build. This code names the guard that now catches it. If it ever
        /// appears in a report, the accompanying text carries the exception's own message (or its
        /// type name when the message is empty, which a WinRT HRESULT projection can produce).
        /// </summary>
        public const string ConnectUnexpectedFailure = "XMP-SRC02";

        /// <summary>The add-source wizard could not reach the server at all - DNS/TCP/TLS failure, or the 15s connect timeout. ConnectSourcePage.TryConnectAsync.</summary>
        public const string ServerUnreachable = "XMP-SRC03";

        /// <summary>The add-source wizard reached the server and the server refused the credentials. ConnectSourcePage.TryConnectAsync.</summary>
        public const string SignInRejected = "XMP-SRC04";

        /// <summary>Quick Connect was approved on the other device and the wizard then failed to finish registering the source. QuickConnectPage.RunQuickConnectAsync.</summary>
        public const string QuickConnectFinishFailed = "XMP-SRC05";

        /// <summary>
        /// C2. Something answered at the address, and it is not the server kind the user picked -
        /// either a different MediaBrowser family (a Jellyfin server entered as Emby) or not a
        /// MediaBrowser server at all (wrong port, a router page, a bare web server).
        /// ConnectSourcePage.ReportUnusableServerAsync, from ServerProbe.
        /// </summary>
        public const string ServerWrongKind = "XMP-SRC06";

        /// <summary>
        /// A queued track could not be OPENED for playback, and every fallback candidate was
        /// exhausted - PlaybackEngine.OnMediaFailed.
        ///
        /// Distinct from a build-time resolution failure, which never reaches the queue at all
        /// (SetQueueAsync returns QueuedCount 0 and the calling page shows its own message).
        /// This one is the case Noah hit on hardware 2026-08-09: the row appears in the queue and
        /// in Recently Played because resolution SUCCEEDED, and then the stream itself refuses to
        /// open. Until this code existed that failure was completely silent - PlaybackError had
        /// no subscriber anywhere in the app - which is why "it just doesn't play" had no way to
        /// tell anyone what went wrong.
        /// </summary>
        public const string TrackOpenFailed = "XMP-PLY01";

        /// <summary>
        /// The GPU scene layer could not start, so the Player fell back to the XAML spectrum bars
        /// - ScenePresenter/SceneRenderer's FailureDetail, surfaced by
        /// NowPlayingPage.StartSceneVisualizer.
        ///
        /// First code in the VIS area. It exists because the fallback is SILENT and looks
        /// deliberate: SceneRenderer's own header says a GPU that refuses a device "must not look
        /// like the visualizer is just black today", FailureDetail's says it is for when "the user
        /// should be told" - and then nothing displayed it, so Noah's report on hardware
        /// 2026-08-09 was the only signal it had happened at all ("what happened to the
        /// visualizers?"). The detail is worth carrying verbatim: "renderer missing from package"
        /// is a packaging fault, a raw 0x-HRESULT is a device fault, and "panel had no size yet"
        /// is a timing fault - three different fixes behind one identical black screen.
        /// </summary>
        public const string SceneStartFailed = "XMP-VIS01";

        /// <summary>
        /// The native renderer DLL would not LOAD - XmpVisualizer.dll is packaged but its own
        /// dependencies could not be satisfied on this device.
        ///
        /// Split out of VIS01 the day VIS01 was added, because VIS01 immediately proved the point
        /// against itself: it fired on hardware, and the code alone could not say which of three
        /// unrelated fixes applied. This one means a framework package, in practice
        /// Microsoft.VCLibs.140.00(.Debug) - the C++ CRT the native DLL links against. A Debug
        /// build needs the .Debug variant, which is present on a dev machine with the SDK and
        /// generally is NOT on a console; Release links the retail CRT instead. That exact gap is
        /// why the scenes rendered on the dev box and had never once rendered on Xbox.
        /// </summary>
        public const string SceneRendererLoadFailed = "XMP-VIS02";

        /// <summary>
        /// The renderer loaded and ran, and the GPU refused to give it a D3D11 device - the raw
        /// HRESULT is carried in the message. A real device/driver problem, and the only one of
        /// the three VIS causes that would need the scene layer rethought rather than provisioned.
        /// </summary>
        public const string SceneDeviceFailed = "XMP-VIS03";

        /// <summary>A packaged scene asset was missing or rejected while another scene kept rendering. NowPlayingPage.RequestSceneAsync.</summary>
        public const string SceneChangeFailed = "XMP-VIS04";

        /// <summary>Player vNext visualizer configuration could not be written to LocalFolder. VisualizerSettingsStore.SaveAsync.</summary>
        public const string VisualizerSettingsSaveFailed = "XMP-VIS05";

        // --- PLY: playback commands and their UI actions ---

        /// <summary>No usable playback candidate could be resolved for a user-initiated play or queue request.</summary>
        public const string TrackUnavailable = "XMP-PLY02";

        /// <summary>PlaybackEngine rejected a request to replace the current queue.</summary>
        public const string PlayQueueFailed = "XMP-PLY03";

        /// <summary>An unexpected exception escaped a user-initiated play action.</summary>
        public const string PlayActionFailed = "XMP-PLY04";

        /// <summary>PlaybackEngine rejected a request to append or insert tracks in the queue.</summary>
        public const string QueueRequestFailed = "XMP-PLY05";

        /// <summary>An unexpected exception escaped a user-initiated queue-edit action.</summary>
        public const string QueueActionFailed = "XMP-PLY06";

        // --- CFG: app preferences outside the personal library ---

        /// <summary>Player vNext could not save the remembered quick-add playlist target.</summary>
        public const string QuickAddTargetSaveFailed = "XMP-CFG01";

        /// <summary>Settings could not clear the locally cached lyric responses.</summary>
        public const string LyricsCacheClearFailed = "XMP-CFG02";

        /// <summary>The equalizer workshop could not write EqSettings.json to LocalFolder. EqSettingsStore.SaveAsync.</summary>
        public const string EqSettingsSaveFailed = "XMP-CFG03";

        // Next free numbers: PER07, LIB05, SRC07, PLY07, VIS06, CFG03. Do not reuse anything above, even
        // if the call site it named is deleted - mark it retired here instead.
    }
}
