using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// How the library draws the states of a Gantt chart's task: its bar or diamond is filled; one that is done is pale with an
/// edge, and one under way has a ring around it that is not filled.
/// </summary>
internal static class GanttTask
{
    /// <summary>The bar or diamond itself.</summary>
    public static XElement? Shape(XElement task) => Shapes(task).FirstOrDefault(s => s.Attribute("fill")?.Value != "none");

    public static bool IsDone(XElement task) => Shape(task)?.Attribute("stroke") is not null;

    public static bool IsActive(XElement task) => Shapes(task).Any(s => s.Attribute("fill")?.Value == "none");

    private static IEnumerable<XElement> Shapes(XElement task) => task.Elements().Where(e => e.Name.LocalName is "rect" or "polygon");
}
