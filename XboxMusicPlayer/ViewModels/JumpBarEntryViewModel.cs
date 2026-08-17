using CommunityToolkit.Mvvm.ComponentModel;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase C - one letter on the jump bar rail (Controls/JumpBarControl.xaml).
    ///
    /// Every field except Letter is mutable and observable, and that is load-bearing rather
    /// than incidental: the first version of this class was immutable and
    /// LibraryViewModel.RebuildJumpBar rebuilt the whole collection with a Clear() on every
    /// pass. That was wrong twice over. RebuildJumpBar runs on every coalesced
    /// MusicLibrary.Albums change - roughly once a second for the length of a crawl - and
    /// Clear() raises a Reset, which drops every realized container in the bound ListView,
    /// which destroys gamepad focus (CLAUDE.md's "reconcile in place, never Clear()" rule;
    /// the rail is a ListView, so it is squarely subject to it). Keeping the same entry
    /// instances alive and mutating them means the rail's containers - and a player's focus
    /// on one of them - survive a crawl.
    ///
    /// FirstIndex churns constantly during a crawl (every insertion shifts it) but has no
    /// visual, so its change notification is cheap noise. HasEntries changes at most a few
    /// dozen times over a whole crawl (a letter lights up once and stays lit), which is why
    /// JumpBarControl can afford to react to it per-entry to keep container IsEnabled in
    /// sync - see that control's own header.
    /// </summary>
    public sealed partial class JumpBarEntryViewModel : ObservableObject
    {
        public string Letter { get; }

        /// <summary>False = "dim, unfocusable" per the design doc: skipped by LB/RB stepping (LibraryViewModel.StepLetter) and non-focusable on the rail (JumpBarControl sets the container's IsEnabled from this).</summary>
        [ObservableProperty]
        private bool hasEntries;

        /// <summary>Index into the active displayed collection of this letter's first row. -1 when HasEntries is false.</summary>
        [ObservableProperty]
        private int firstIndex = -1;

        /// <summary>The "you are here" marker, moved by LibraryViewModel.StepLetter/JumpToEntry.</summary>
        [ObservableProperty]
        private bool isCurrent;

        public JumpBarEntryViewModel(string letter)
        {
            Letter = letter;
        }

        public void Update(bool hasEntries, int firstIndex)
        {
            HasEntries = hasEntries;
            FirstIndex = firstIndex;
        }
    }
}
