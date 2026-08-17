using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Sources;

namespace Lanternfish
{
    /// <summary>One row of the kind picker - a plain display-only class, not a ViewModel, since this list never changes after construction (matches CLAUDE.md's "classic {Binding}, not x:Bind, for data-bound properties" - this is neither, it's a static ItemsSource set once in code-behind).</summary>
    public sealed class SourceKindOption
    {
        public SourceKind Kind { get; }
        public string Badge { get; }
        public string Name { get; }
        public string Description { get; }

        public SourceKindOption(SourceKind kind, string badge, string name, string description)
        {
            Kind = kind;
            Badge = badge;
            Name = name;
            Description = description;
        }
    }

    /// <summary>Phase 7c - add-source wizard step 1. See SettingsPage's own header for the wizard-as-pages rationale.</summary>
    public sealed partial class AddSourcePage : Page
    {
        public AddSourcePage()
        {
            this.InitializeComponent();
            KindListView.ItemsSource = new List<SourceKindOption>
            {
                new(SourceKind.Local, "LO", "Local files", "Play music stored on this Xbox or a USB drive"),
                new(SourceKind.Subsonic, "SB", "Subsonic", "Airsonic, Navidrome, or any Subsonic-compatible server"),
                new(SourceKind.Jellyfin, "JF", "Jellyfin", "Self-hosted, with Quick Connect support"),
                new(SourceKind.Emby, "EM", "Emby", "Self-hosted media server"),
            };
        }

        private async void KindListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not SourceKindOption option) return;

            if (option.Kind == SourceKind.Local)
            {
                // C1: this is an `async void` handler, so anything escaping AddLocalSourceAsync
                // terminates the app rather than failing the add. The picker itself is already
                // guarded; the registration work after it (source-registry write, library
                // registration) is not, and it runs during onboarding.
                ErrorText.Visibility = Visibility.Collapsed;
                try
                {
                    await AddLocalSourceAsync();
                }
                catch (Exception ex)
                {
                    ErrorText.Text = ErrorCodes.Annotate(
                        "Couldn't add local files: " +
                        (string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message),
                        ErrorCodes.ConnectUnexpectedFailure);
                    ErrorText.Visibility = Visibility.Visible;
                }
                return;
            }

            Frame.Navigate(typeof(ConnectSourcePage), option.Kind);
        }

        /// <summary>
        /// No connect form for Local - it has no URL/auth at all. Reuses the already-registered
        /// LocalFileSource if one exists (picking "Local files" again just adds more files to
        /// the same source, rather than creating a second one), otherwise registers a new one.
        /// </summary>
        private async System.Threading.Tasks.Task AddLocalSourceAsync()
        {
            var app = (App)Application.Current;
            var library = app.Library!;

            var existing = library.TryGetSource("usb") as LocalFileSource;
            var source = existing ?? new LocalFileSource();

            int added;
            try
            {
                added = await source.PickFilesAsync();
            }
            catch
            {
                return; // picker failed - stay on this page, nothing changed
            }

            // Cancelled, or picked nothing new: for a brand-new source, register nothing
            // rather than leaving an empty "Local files" entry behind from a cancelled picker.
            if (added == 0) return;

            if (existing == null)
            {
                // Adding a local source by hand is an unambiguous "yes, I want this", so it
                // clears any earlier removal that stood auto-registration down.
                AutoLocalSourcePolicy.Allow();
                await source.ConnectAsync(); // LocalFileSource.ConnectAsync always returns true
                await SourceReconnect.UpsertSourceConfigAsync(new SourceConfig
                {
                    SourceId = source.SourceId,
                    DisplayName = source.DisplayName,
                    Kind = SourceKind.Local,
                });
                await library.AddSourceAsync(source);
                app.PlaybackEngine.AddSource(source);
            }

            // Not awaited - same reasoning as ConnectSourcePage's identical line. Local file
            // crawls are fast, but a big USB folder is exactly the "large library" case the
            // incremental path exists for.
            _ = library.RefreshSourceAsync(source.SourceId);
            // Phase H (§4): unwinds to Settings as it always did, EXCEPT inside onboarding,
            // where there is no Settings behind this page and it lands on "All set" instead.
            // The branch lives in App so all three wizard pages share one copy of it.
            app.FinishWizard(Frame, SourceKind.Local, source.DisplayName, source.SourceId);
        }
    }
}
