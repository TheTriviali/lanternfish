using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;

namespace Lanternfish.Core
{
    /// <summary>
    /// Cosmetic-only, scope confirmed 2026-08-05 (design/ui-plan-context-menu.html §03):
    /// shows the signed-in Xbox profile's gamertag next to the Settings gear. Not a step
    /// toward real multi-user support - that turns out to mostly already exist for free
    /// (ApplicationData/PasswordVault are both scoped per Windows/Xbox account by the OS
    /// itself), see the mockup's own writeup. Windows.System.User + KnownUserProperties
    /// (not the older Windows.System.UserProfile.UserInformation) because it's the API that
    /// still makes sense if real multi-user awareness is ever added later - reading a single
    /// user from it now costs nothing extra.
    ///
    /// Monogram only, no gamerpic fetch - KnownUserProperties doesn't expose an account
    /// picture on this SDK (only Windows.System.UserProfile.UserInformation's older,
    /// single-user-only API does, via GetAccountPicture(AccountPictureKind)). Not worth
    /// mixing two different user-info APIs for a cosmetic add-on; the monogram fallback is
    /// the same pattern every other art-optional surface in this app already uses (album
    /// tiles, Now Playing's art thumbnail), so it doesn't read as a missing feature.
    /// </summary>
    public static class UserProfileInfo
    {
        public static async Task<string> GetDisplayNameAsync()
        {
            try
            {
                var users = await User.FindAllAsync();
                var user = users.FirstOrDefault(u => u.Type == UserType.LocalUser && u.AuthenticationStatus == UserAuthenticationStatus.LocallyAuthenticated)
                           ?? users.FirstOrDefault();
                if (user == null) return "Player";

                var nameObj = await user.GetPropertyAsync(KnownUserProperties.DisplayName);
                return nameObj is string s && !string.IsNullOrWhiteSpace(s) ? s : "Player";
            }
            catch
            {
                // No signed-in user info available (PC dev session, denied capability, ...).
                return "Player";
            }
        }
    }
}
