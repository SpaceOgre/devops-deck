using System.Globalization;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>What the runs of one project and those of all projects (<see cref="IPipelineRunList"/>) say and do the same.</summary>
public static class PipelineRunListRules
{
    /// <summary>The chip of <paramref name="count"/> hidden pipelines; null when none.</summary>
    public static string? HiddenText(int count) => count switch
    {
        0 => null,
        1 => "1 pipeline hidden",
        var n => $"{n.ToString(CultureInfo.InvariantCulture)} pipelines hidden",
    };

    /// <summary>What the button of <paramref name="picker"/> says.</summary>
    public static string PickerText(CheckListItems picker, bool hasHidden) => hasHidden
        ? $"{picker?.CheckedCount.ToString(CultureInfo.InvariantCulture)} of {picker?.Count.ToString(CultureInfo.InvariantCulture)} pipelines"
        : "All pipelines";

    /// <summary>
    /// Starts <see cref="ProjectPipelineRunPanel.ScopeAction"/> or <see cref="ProjectPipelineRunPanel.WindowAction"/> on <paramref name="list"/>, one project's runs or all
    /// projects': whether its value is one the page offers; null: <paramref name="name"/> is neither.
    /// </summary>
    public static bool? Switch(IPipelineRunList list, string name)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(ProjectPipelineRunPanel.WindowAction, StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(name.AsSpan(ProjectPipelineRunPanel.WindowAction.Length).Trim().TrimEnd('d'), NumberStyles.None, CultureInfo.InvariantCulture, out var days)
                && list.SetWindow(days);
        }

        if (!name.StartsWith(ProjectPipelineRunPanel.ScopeAction, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        PipelineRunScope? scope = name[ProjectPipelineRunPanel.ScopeAction.Length..].Trim().ToUpperInvariant() switch
        {
            "MINE" => PipelineRunScope.Mine,
            "EVERYONE" or "ALL" => PipelineRunScope.Everyone,
            _ => null,
        };
        list.Scope = scope ?? list.Scope;
        return scope is not null;
    }

    /// <summary>Whether <paramref name="name"/> selects a row, rather than doing something with the selected one.</summary>
    public static bool IsSelectAction(string name) => name is not null
        && (name.StartsWith(ProjectPipelineRunPanel.SelectRunAction, StringComparison.OrdinalIgnoreCase) || string.Equals(name, ProjectPipelineRunPanel.SelectFailedAction, StringComparison.OrdinalIgnoreCase));
}
