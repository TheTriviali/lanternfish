// Polyfill. C# 9 `init` accessors (used throughout Core/Models) compile against
// System.Runtime.CompilerServices.IsExternalInit, which the classic UWP / .NET Standard
// 2.0 BCL doesn't ship. Declaring it internally is the standard, Microsoft-sanctioned
// workaround — the compiler only needs the type to exist. Requires <LangVersion>9.0</LangVersion>
// in the app .csproj (see CHANGELOG.md's Phase 1 entry).
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}
