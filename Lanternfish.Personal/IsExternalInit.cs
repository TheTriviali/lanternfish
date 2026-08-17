// Polyfill. C# 9 `init` accessors compile against
// System.Runtime.CompilerServices.IsExternalInit, which netstandard2.0's BCL doesn't ship.
// Declaring it internally is the standard, Microsoft-sanctioned workaround - the compiler
// only needs the type to exist. Same shim as XboxMusicPlayer/Core/IsExternalInit.cs, kept
// as a second copy here (rather than shared) because this project must not reference
// anything from the UWP project - that's the whole point of it being a separate,
// Windows.*-free assembly. Requires <LangVersion>9.0</LangVersion> in this csproj.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}
