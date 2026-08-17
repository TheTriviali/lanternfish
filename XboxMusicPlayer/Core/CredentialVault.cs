using System;
using System.Collections.Generic;
using Windows.Security.Credentials;

namespace Lanternfish.Core
{
    /// <summary>
    /// Thin wrapper over Windows.Security.Credentials.PasswordVault, the platform's actual
    /// secure credential store - per CLAUDE.md's locked-decisions table, server secrets go here, never in
    /// LocalSettings (which is unencrypted, plainly readable by anything with access to
    /// ApplicationData).
    ///
    /// Resource is always "{SourceId}:{kind}" - suffixed by credential kind so one server
    /// can have both a saved API key and a saved password without colliding, e.g. while a
    /// user is trying one auth method then switching to another during setup.
    ///
    /// PasswordVault quirk worth knowing: PasswordCredential only has two string slots
    /// (UserName, Password), and Retrieve() requires knowing the UserName up front to find
    /// a match - useless when UserName IS part of what we're trying to look up. FindAllByResource
    /// sidesteps that (search by resource alone), but per the documented PasswordVault
    /// behaviour it throws when nothing matches rather than returning an empty list - both
    /// cases are handled below as "not found," not as an error.
    /// </summary>
    public static class CredentialVault
    {
        public static void SavePassword(string sourceId, string username, string password)
            => Save(ResourceFor(sourceId, "password"), username, password);

        public static (string Username, string Password)? TryGetPassword(string sourceId)
            => TryGet(ResourceFor(sourceId, "password"));

        // UserName slot is repurposed to carry the paired userId - an API key alone isn't
        // enough to use (see ApiKeyAuthStrategy), and PasswordVault only offers two string
        // slots per credential, so this is the pragmatic fit rather than a third field.
        public static void SaveApiKey(string sourceId, string userId, string apiKey)
            => Save(ResourceFor(sourceId, "apikey"), userId, apiKey);

        public static (string UserId, string ApiKey)? TryGetApiKey(string sourceId)
            => TryGet(ResourceFor(sourceId, "apikey"));

        public static void Remove(string sourceId, string kind)
        {
            var vault = new PasswordVault();
            RemoveAllForResource(vault, ResourceFor(sourceId, kind));
        }

        private static void Save(string resource, string userName, string secret)
        {
            var vault = new PasswordVault();
            // Overwriting with the same resource+userName just replaces in place, but if
            // userName differs from a prior save under this resource (re-typed a different
            // username/userId), the old entry would be orphaned rather than overwritten -
            // clear anything already stored under this resource first so there's never more
            // than one credential per resource.
            RemoveAllForResource(vault, resource);
            vault.Add(new PasswordCredential(resource, userName, secret));
        }

        private static (string, string)? TryGet(string resource)
        {
            var vault = new PasswordVault();
            IReadOnlyList<PasswordCredential> matches;
            try
            {
                matches = vault.FindAllByResource(resource);
            }
            catch (Exception)
            {
                return null; // no entry for this resource - expected, not an error
            }

            if (matches.Count == 0) return null;

            var cred = matches[0];
            cred.RetrievePassword(); // FindAllByResource doesn't populate Password - separate call required
            return (cred.UserName, cred.Password);
        }

        private static void RemoveAllForResource(PasswordVault vault, string resource)
        {
            try
            {
                foreach (var cred in vault.FindAllByResource(resource))
                {
                    vault.Remove(cred);
                }
            }
            catch (Exception)
            {
                // Nothing stored under this resource yet - nothing to remove.
            }
        }

        private static string ResourceFor(string sourceId, string kind) => $"{sourceId}:{kind}";
    }
}
