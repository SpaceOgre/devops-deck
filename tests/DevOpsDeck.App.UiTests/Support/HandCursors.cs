namespace DevOpsDeck.App.UiTests.Support;

/// <summary>What the cursor of a drag that can be let go calls itself (<c>HandCursor</c>).</summary>
internal static class HandCursors
{
    /// <summary>The drawn hand is a bitmap; macOS has its own.</summary>
    public static string Shown { get; } = OperatingSystem.IsMacOS() ? "DragMove" : "BitmapCursor";
}
