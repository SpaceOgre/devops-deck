namespace DevOpsDeck.App.Shared.Design.Diagrams;

internal static class DiagramNames
{
    /// <summary>What a screen reader calls a diagram: "Flowchart diagram", "Pie chart: Orders".</summary>
    internal static string Of(string kind, string? title) =>
        (kind.Contains("diagram", StringComparison.OrdinalIgnoreCase) || kind.Contains("chart", StringComparison.Ordinal) && kind != "Flowchart" ? kind : $"{kind} diagram") + (title is null ? string.Empty : $": {title}");
}
