using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What happened to a changed file, as the file rows and a diff's header show it.</summary>
internal static class FileKindText
{
    public static string Name(FileChangeKind? kind) => kind switch
    {
        FileChangeKind.Added => "Added",
        FileChangeKind.Deleted => "Deleted",
        FileChangeKind.Renamed => "Renamed",
        FileChangeKind.Edited or null => "Edited",
    };

    public static string Letter(FileChangeKind? kind) => kind switch
    {
        FileChangeKind.Added => "A",
        FileChangeKind.Deleted => "D",
        FileChangeKind.Renamed => "R",
        FileChangeKind.Edited or null => "M",
    };

    public static BadgeTone Tone(FileChangeKind? kind) => kind switch
    {
        FileChangeKind.Added => BadgeTone.Succeeded,
        FileChangeKind.Deleted => BadgeTone.Failed,
        FileChangeKind.Renamed => BadgeTone.Waiting,
        FileChangeKind.Edited or null => BadgeTone.Running,
    };

    /// <summary><c>Renamed: src/New.cs (was src/Old.cs)</c>.</summary>
    public static string ToolTip(ChangedFile file) => file.OriginalPath is { } original
        ? $"{Name(file.Kind)}: {file.Path.TrimStart('/')} (was {original.TrimStart('/')})"
        : $"{Name(file.Kind)}: {file.Path.TrimStart('/')}";
}
