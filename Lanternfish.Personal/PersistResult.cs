namespace Lanternfish.Personal
{
    /// <summary>
    /// The whole point of this store versus SourceRegistry.SaveAsync's swallow-and-forget:
    /// a failed save is observable. See PersonalLibraryStore.SaveAsync.
    /// </summary>
    public sealed class PersistResult
    {
        public bool Succeeded { get; init; }
        public string? ErrorMessage { get; init; }

        /// <summary>
        /// Phase G (design/ui-plan-home.html §06) - the <c>XMP-&lt;AREA&gt;&lt;nn&gt;</c> code
        /// identifying WHICH failing call site produced this, so a quoted code in a bug report
        /// resolves to one place in the source instead of to a category.
        ///
        /// A plain string, and this portable assembly deliberately does NOT own the catalog:
        /// the codes live in the UWP project's <c>Core/ErrorCodes.cs</c> as append-only consts,
        /// and are attached by whichever call site knows what the user was doing. This type only
        /// carries the value - the store cannot know whether the write it just failed was a
        /// like, a playlist rename, or a history append.
        ///
        /// Null on success, and null on a failure produced by a call site that has not been
        /// given a code yet (the retrofit sweep of pre-G error sites is explicitly out of Phase
        /// G's scope) - so a consumer must treat "no code" as "show the message alone", never
        /// as "this cannot have failed".
        /// </summary>
        public string? Code { get; init; }

        public static readonly PersistResult Success = new PersistResult { Succeeded = true, ErrorMessage = null };

        public static PersistResult Failure(string message) => new PersistResult { Succeeded = false, ErrorMessage = message };

        public static PersistResult Failure(string message, string code)
            => new PersistResult { Succeeded = false, ErrorMessage = message, Code = code };

        /// <summary>
        /// Returns this result carrying <paramref name="code"/>. Used where the failure is
        /// produced deep (PersonalLibraryStore, which has no idea what the caller was doing)
        /// but the code is only known shallow (PersonalLibraryService's individual mutations).
        /// A success passes through unchanged - a code on a result nobody will show is noise.
        /// </summary>
        public PersistResult WithCode(string code)
            => Succeeded ? this : new PersistResult { Succeeded = false, ErrorMessage = ErrorMessage, Code = code };
    }
}
