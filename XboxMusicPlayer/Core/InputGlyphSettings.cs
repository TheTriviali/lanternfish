using System;
using Windows.Storage;

namespace Lanternfish.Core
{
    public enum InputGlyphMode
    {
        Xbox = 0,
        Keyboard = 1,
    }

    /// <summary>One persisted, app-wide choice for the input artwork shown by every hint.</summary>
    public static class InputGlyphSettings
    {
        private const string SettingKey = "InputGlyphMode";

        public static event EventHandler? ModeChanged;

        public static InputGlyphMode Mode
        {
            get
            {
                object? value = ApplicationData.Current.LocalSettings.Values[SettingKey];
                if (value is int raw && raw == (int)InputGlyphMode.Keyboard)
                    return InputGlyphMode.Keyboard;
                return InputGlyphMode.Xbox;
            }
            set
            {
                if (Mode == value) return;
                ApplicationData.Current.LocalSettings.Values[SettingKey] = (int)value;
                ModeChanged?.Invoke(null, EventArgs.Empty);
            }
        }
    }
}
