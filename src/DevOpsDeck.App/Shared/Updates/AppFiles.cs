namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The files of a published version on Windows: the exe, and beside it one folder named after the version with all else.
/// Two versions never share a file, so exchanging the exe exchanges the version.
/// </summary>
internal static class AppFiles
{
    /// <summary>The exe: all of the app's own code (Native AOT).</summary>
    public const string Exe = UpdateReader.App + ".exe";

    /// <summary>The native libraries, all of them: a start looks that they are there.</summary>
    public static readonly IReadOnlyList<string> Libraries = ["av_libglesv2.dll", "e_sqlite3.dll", "libHarfBuzzSharp.dll", "libSkiaSharp.dll"];

    /// <summary>The texts that go with them.</summary>
    public static readonly IReadOnlyList<string> Texts = ["LICENSE", "THIRD-PARTY-NOTICES.md"];

    /// <summary>The name of a version's folder. DevOpsDeck.App.csproj gives a published copy the same one.</summary>
    public static string FolderOf(string version) => $"{UpdateReader.App}-{version}";
}
