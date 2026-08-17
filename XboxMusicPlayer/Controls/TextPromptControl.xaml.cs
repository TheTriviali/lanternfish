using System;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Lanternfish.Controls
{
    /// <summary>See this control's own XAML header - Phase D's shared "name this playlist" prompt.</summary>
    public sealed partial class TextPromptControl : UserControl
    {
        private Action<string>? _onCommit;

        /// <summary>Fired when the prompt closes for any reason - the host page's cue to hand gamepad focus back, same contract as ContextMenuControl.Closed.</summary>
        public event EventHandler? Closed;

        public bool IsOpen { get; private set; }

        public TextPromptControl()
        {
            this.InitializeComponent();

            // Same leak guard, same reason, as ContextMenuControl's - see that constructor for
            // the full account. ModalOverlayState is a counter and Close() was its only decrement,
            // so a page torn down with this prompt open left back navigation dead for the rest of
            // the process, app-wide. Closed is deliberately not raised: the host is going away.
            this.Unloaded += (_, __) =>
            {
                if (!IsOpen) return;
                IsOpen = false;
                _onCommit = null;
                Root.Visibility = Visibility.Collapsed;
                Core.ModalOverlayState.Pop();
            };
        }

        /// <summary>
        /// Opens the prompt. <paramref name="onCommit"/> runs only on a non-empty commit -
        /// the caller never has to re-check for blank input, and cancel is simply "onCommit
        /// never runs."
        /// </summary>
        public void Show(string title, string initialValue, Action<string> onCommit)
        {
            _onCommit = onCommit;
            TitleText.Text = title;
            EntryBox.Text = initialValue ?? string.Empty;
            ErrorText.Visibility = Visibility.Collapsed;

            if (!IsOpen) Core.ModalOverlayState.Push(); // see that class - without it, Escape (and the literal "B" the user is trying to TYPE) navigates the page away instead of reaching this control
            IsOpen = true;
            Root.Visibility = Visibility.Visible;

            // Deferred one tick before focusing, same caveat ContextMenuControl.Show
            // documents: a control inside a subtree that just became Visible isn't reliably
            // focusable on the same tick. Focus is also what raises the Xbox on-screen
            // keyboard, so a silently-failed Focus() here would look like "the prompt opened
            // but I can't type" - the same class of silent-Focus-failure bug
            // Core/FocusHelpers.cs exists for.
            // ⚠ UpdateLayout() first, and a retry if the focus does not take. The one-tick defer
            // alone was shown insufficient for a just-uncollapsed subtree on hardware 2026-08-09
            // (the Player's menu and queue both opened un-navigable) - see
            // FocusHelpers.FocusItemWhenRealized. This control is less exposed than those two
            // because EntryBox is a named element rather than a virtualized container, so it is
            // hardening rather than a reproduced bug - but the failure mode here is worse than a
            // stuck focus rectangle: Focus() is what raises the Xbox on-screen keyboard, so
            // failing silently reads as "the prompt opened but I can't type."
            if (!TryFocusEntry())
            {
                _ = this.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => TryFocusEntry());
            }
        }

        private bool TryFocusEntry()
        {
            if (!IsOpen) return true; // closed before the retry landed - nothing to focus, and not a failure

            Root.UpdateLayout();
            if (!EntryBox.Focus(FocusState.Programmatic)) return false;

            EntryBox.SelectAll(); // rename starts with the old name selected, so typing replaces it
            return true;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Core.ModalOverlayState.Pop();
            _onCommit = null;
            Root.Visibility = Visibility.Collapsed;
            Closed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Called from App's back chain via the host page's IBackHandler.HandleBack while
        /// IsOpen, matching ContextMenuControl.HandleBack. NOT from any page's KeyDown -
        /// see Core/IBackHandler.cs, and the note on EntryBox_KeyDown below for the bug
        /// that came from this control closing itself on B locally.
        /// </summary>
        public bool HandleBack()
        {
            if (!IsOpen) return false;
            Close();
            return true;
        }

        /// <summary>
        /// Handled on the TextBox rather than at page level because a focused TextBox
        /// swallows most keys before they reach the page - and because A/Enter must mean
        /// "commit" here specifically, not whatever A means on the host page.
        /// </summary>
        private void EntryBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // NOT GamepadKeyboardMap.Normalize: that maps the literal letters A/B/X/Y to
            // gamepad buttons, which is exactly wrong inside a text field - it would make
            // typing the letter "a" commit the dialog. Only the genuine gamepad buttons and
            // Enter/Escape are accelerators here.
            if (e.Key == VirtualKey.GamepadA || e.Key == VirtualKey.Enter)
            {
                Commit();
                e.Handled = true;
            }

            // ⚠ There is deliberately NO GamepadB case here, and adding one back is a bug.
            // It used to Close() + set Handled, which reads as correct and is not: a handled
            // KeyDown does not mark the matching KeyUp handled, and KeyUp is what raises the
            // shell's BackRequested. So B closed this prompt AND popped the host page - one
            // press, two actions, on all five pages that host this control. Found by applying
            // the 2026-08-08 IBackHandler rule retroactively (that fix landed for the Now
            // Playing queue but missed this control). B is owned by App.HandleBack, which
            // reaches HandleBack() above through the host page's IBackHandler - and unlike a
            // local branch, that path runs while IsOpen is still true.
            //
            // Escape is likewise absent: App.xaml.cs's CoreWindow.KeyDown sees it before any
            // routed handler and sends it down the same back chain. Handling it here as well
            // would just close the prompt a tick before that chain gets asked, recreating the
            // same "overlay already closed, so the page pops too" race.
        }

        private void Commit()
        {
            string value = EntryBox.Text?.Trim() ?? string.Empty;
            if (value.Length == 0)
            {
                ErrorText.Text = "Enter a name.";
                ErrorText.Visibility = Visibility.Visible;
                return; // stays open - an empty name is a correctable mistake, not a cancel
            }

            var commit = _onCommit;
            Close(); // close first, so the action can navigate or open something else - same ordering ContextMenuControl.ItemsListView_ItemClick uses
            commit?.Invoke(value);
        }
    }
}
