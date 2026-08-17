using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Lanternfish.Core;

namespace Lanternfish.Controls
{
    /// <summary>Which of the four top-level destinations a page is.</summary>
    public enum TopNavTab
    {
        Home,
        Browse,
        Search,
        Player,
    }

    /// <summary>See this control's own XAML header - Phase G's three top-level tabs (design/ui-plan-home.html §02).</summary>
    public sealed partial class TopNavControl : UserControl
    {
        public TopNavControl()
        {
            this.InitializeComponent();
            ApplySelection();
            _ = LoadProfileAsync();
        }

        /// <summary>
        /// Points D-pad-down out of all three tabs at one element, or restores pure geometry when
        /// passed null.
        /// </summary>
        /// <remarks>
        /// ⚠ SET FROM CODE, NOT XAML, AND THAT IS THE POINT. This row's XAML header records the
        /// rule that an explicit XYFocus target which can be Collapsed is a silent dead end - so
        /// the host page recomputes this every time the thing below the row appears or
        /// disappears, and never names a target in markup that might not be there.
        ///
        /// Needed because geometry alone is not reliable here. On Browse and Search the
        /// subcategory row sits directly under the tabs at the same x, so down "just works"; on
        /// Home the status row's left zone is deliberately EMPTY, and the nearest focusable thing
        /// below is 40+ epx away inside the feature card. Noah, on hardware 2026-08-09: "its goin
        /// wrong when hitting dpad down navving away from Home... only having that issue on the
        /// home screen." Same button, same intent, different outcome per page is exactly what an
        /// explicit target removes.
        /// </remarks>
        public void SetTabsDownTarget(DependencyObject? target)
        {
            HomeTab.XYFocusDown = target;
            BrowseTab.XYFocusDown = target;
            SearchTab.XYFocusDown = target;
            PlayerTab.XYFocusDown = target;
        }

        /// <summary>Which tab this page IS. Set from the host page's constructor; drives the selected visual and makes activating the current tab a no-op.</summary>
        public TopNavTab SelectedTab
        {
            get => (TopNavTab)GetValue(SelectedTabProperty);
            set => SetValue(SelectedTabProperty, value);
        }

        public static readonly DependencyProperty SelectedTabProperty = DependencyProperty.Register(
            nameof(SelectedTab), typeof(TopNavTab), typeof(TopNavControl),
            new PropertyMetadata(TopNavTab.Home, (d, _) => ((TopNavControl)d).ApplySelection()));

        /// <summary>Page-supplied chrome for the row's right zone, left of the gear. See the XAML header for why this is a slot rather than more conditional children.</summary>
        public object? RightContent
        {
            get => GetValue(RightContentProperty);
            set => SetValue(RightContentProperty, value);
        }

        public static readonly DependencyProperty RightContentProperty = DependencyProperty.Register(
            nameof(RightContent), typeof(object), typeof(TopNavControl), new PropertyMetadata(null));

        // --- activation ---

        private void HomeTab_Click(object sender, RoutedEventArgs e) => Activate(typeof(HomePage), TopNavTab.Home);
        private void BrowseTab_Click(object sender, RoutedEventArgs e) => Activate(typeof(BrowsePage), TopNavTab.Browse);
        private void SearchTab_Click(object sender, RoutedEventArgs e) => Activate(typeof(SearchPage), TopNavTab.Search);
        private void PlayerTab_Click(object sender, RoutedEventArgs e) => Activate(typeof(NowPlayingPage), TopNavTab.Player);

        private void SettingsButton_Click(object sender, RoutedEventArgs e) => HostFrame?.Navigate(typeof(SettingsPage));

        /// <summary>
        /// Switch to a top-level tab from somewhere other than a click on the tab itself - Home's
        /// LB/RB (2026-08-09, Noah: LB is Browse, RB is Search).
        ///
        /// ⚠ Exists so a shoulder button cannot bypass <see cref="Activate"/>'s pop-don't-push
        /// rule. A bare Frame.Navigate from the page would push a new entry per press, and LB/RB
        /// are exactly the buttons a player mashes - the back stack would grow without bound,
        /// which is the thing §02's rule was written to prevent.
        /// </summary>
        public void ActivateTab(TopNavTab tab)
        {
            switch (tab)
            {
                case TopNavTab.Home: Activate(typeof(HomePage), TopNavTab.Home); break;
                case TopNavTab.Browse: Activate(typeof(BrowsePage), TopNavTab.Browse); break;
                case TopNavTab.Search: Activate(typeof(SearchPage), TopNavTab.Search); break;
                case TopNavTab.Player: Activate(typeof(NowPlayingPage), TopNavTab.Player); break;
            }
        }

        /// <summary>
        /// §02's POP-DON'T-PUSH rule, and it exists so the back stack cannot grow without bound
        /// as the player ping-pongs between tabs:
        /// <code>
        /// target already in the back stack  ->  GoBack() to it
        /// otherwise                         ->  Navigate(target)   (a push)
        /// </code>
        /// Each of the three then appears at most once and the stack stays bounded at
        /// <c>Home -> &lt;tab&gt; -> &lt;detail…&gt;</c>, with Home the root because launch
        /// navigates there first.
        ///
        /// Implemented by trimming BackStack down to the target and calling GoBack ONCE, rather
        /// than calling GoBack in a loop. A loop would run one page transition per pop - visible
        /// as a flicker through intermediate pages, and each transition constructs and
        /// immediately destroys a page whose view-model subscribes to app-lifetime singletons.
        /// Trimming the stack is a pure list operation; the single GoBack is the only navigation.
        /// </summary>
        private void Activate(Type target, TopNavTab tab)
        {
            var frame = HostFrame;
            if (frame == null) return;
            if (frame.CurrentSourcePageType == target) return; // already here - §02's "activating the current tab does nothing"

            int index = -1;
            for (int i = frame.BackStack.Count - 1; i >= 0; i--)
            {
                if (frame.BackStack[i].SourcePageType == target) { index = i; break; }
            }

            if (index < 0)
            {
                frame.Navigate(target);
                return;
            }

            while (frame.BackStack.Count > index + 1) frame.BackStack.RemoveAt(frame.BackStack.Count - 1);
            frame.GoBack();
        }

        /// <summary>
        /// The app's root navigation Frame. Resolved from <c>Window.Current.Content</c>, which
        /// App.OnLaunchedCore sets to exactly that frame - rather than walking the visual tree,
        /// which would find a Frame that happened to be nested inside a page and quietly
        /// navigate the wrong one. Null only in a design-time or headless host.
        /// </summary>
        private static Frame? HostFrame => Window.Current?.Content as Frame;

        // --- visuals ---

        private void ApplySelection()
        {
            // Resolved through Application.Current.Resources, never the bare Resources indexer -
            // in code-behind that means this control's OWN (empty) dictionary, which caused a
            // real crash once (CLAUDE.md, NowPlayingPage, 2026-08-05).
            var accent = (Brush)Application.Current.Resources["TvAccentBrush"];
            var muted = (Brush)Application.Current.Resources["TvInkMutedBrush"];
            var transparent = new SolidColorBrush(Windows.UI.Colors.Transparent);

            SetTabVisual(HomeTab, HomeGlyph, HomeLabel, SelectedTab == TopNavTab.Home, accent, muted, transparent);
            SetTabVisual(BrowseTab, BrowseGlyph, BrowseLabel, SelectedTab == TopNavTab.Browse, accent, muted, transparent);
            SetTabVisual(SearchTab, SearchGlyph, SearchLabel, SelectedTab == TopNavTab.Search, accent, muted, transparent);
            SetTabVisual(PlayerTab, PlayerGlyph, PlayerLabel, SelectedTab == TopNavTab.Player, accent, muted, transparent);
        }

        private static void SetTabVisual(Button button, TextBlock glyph, TextBlock label, bool selected, Brush accent, Brush muted, Brush transparent)
        {
            button.BorderBrush = selected ? accent : transparent;
            glyph.Foreground = selected ? accent : muted;
            label.Foreground = selected ? accent : muted;
        }

        private void SettingsButton_GotFocus(object sender, RoutedEventArgs e)
        {
            SettingsButton.BorderBrush = (Brush)Application.Current.Resources["TvAccentBrush"];
            SettingsGlyph.Foreground = (Brush)Application.Current.Resources["TvAccentBrush"];
        }

        private void SettingsButton_LostFocus(object sender, RoutedEventArgs e)
        {
            SettingsButton.BorderBrush = (Brush)Application.Current.Resources["TvChromeStrokeBrush"];
            SettingsGlyph.Foreground = (Brush)Application.Current.Resources["TvInkMutedBrush"];
        }

        private async System.Threading.Tasks.Task LoadProfileAsync()
        {
            var displayName = await UserProfileInfo.GetDisplayNameAsync();
            ProfileMonogramText.Text = string.IsNullOrEmpty(displayName) ? "?" : displayName.Substring(0, 1).ToUpperInvariant();
        }
    }
}
