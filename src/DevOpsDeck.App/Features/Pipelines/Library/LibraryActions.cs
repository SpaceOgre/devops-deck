using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>
/// What can be done with a variable group, named once for the buttons, the keys and the palette. Only
/// <see cref="Edit"/> sends anything to Azure DevOps. No title and no toast holds a variable's name or value.
/// </summary>
public static class LibraryActions
{
    private const string Subject = "Variable group";

    /// <summary>Its save is <see cref="EditVariableGroup.RequestName"/>.</summary>
    public static ActionDescriptor Edit { get; } =
        new("edit", $"{Subject}: edit…", "Edit…", "Shift+E") { ToolTipLabel = "Edit the group", Icon = "Icon.Draft", Main = 1 };

    public static ActionDescriptor CopyValue { get; } =
        new("copy-value", $"{Subject}: copy the variable's value", "Copy value", CopyActions.IdShortcut) { ToolTipLabel = "Copy the value of the variable under the cursor", Icon = "Icon.Copy", Main = 2 };

    public static ActionDescriptor CopyVariableName { get; } =
        new("copy-variable-name", $"{Subject}: copy the variable's name", "Copy variable name", string.Empty) { Icon = "Icon.Copy" };

    public static ActionDescriptor CopyLines { get; } =
        new("copy-lines", $"{Subject}: copy all as name=value, without secrets", "Copy all as name=value, without secrets", string.Empty) { Icon = "Icon.Copy", Main = 3 };

    /// <summary>
    /// The name, which a pipeline refers to the group by. Not <c>copy-id</c>: that is the Ctrl+C key, which copies a value in the
    /// pane (<see cref="LibraryDetailViewModel.StartAction"/>).
    /// </summary>
    public static ActionDescriptor CopyName { get; } =
        new("copy-name", $"{Subject}: copy name", "Copy group name", string.Empty) { ToolTipLabel = "Copy the group's name", Icon = "Icon.Copy" };

    public static ActionDescriptor CopyLink { get; } = CopyActions.Link(Subject, "the group's");

    public static ActionDescriptor Open { get; } =
        new(MenuEntry.OpenAction, $"{Subject}: open in browser", "Open in browser", "O") { ToolTipLabel = "Open the variable group in the browser", Icon = "Icon.External", Main = 4 };

    /// <summary>Every action, in the palette's order.</summary>
    public static IReadOnlyList<ActionDescriptor> All { get; } = [Edit, CopyValue, CopyVariableName, CopyLines, CopyName, CopyLink, Open];

    /// <summary>The group's page on the web.</summary>
    public static Uri WebAddress(ActiveConnection connection, int id)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new Uri($"{connection.ProjectUrl}_library?itemType=VariableGroups&view=VariableGroupView&variableGroupId={id.ToString(CultureInfo.InvariantCulture)}");
    }

    /// <summary>Whether <paramref name="variable"/>'s value can be copied.</summary>
    public static ActionAvailability CheckValue(LibraryVariable? variable) => variable?.Value switch
    {
        null => ActionAvailability.Unavailable("Choose a variable first: click it, or j and k in the pane."),
        LibraryValue.Shown { Text.Length: > 0 } => ActionAvailability.Available,
        LibraryValue.Shown => ActionAvailability.Unavailable("The value is empty."),
        LibraryValue.Secret => ActionAvailability.Unavailable("Azure DevOps does not show a secret's value."),
        LibraryValue.Missing => ActionAvailability.Unavailable("Azure DevOps sent no value."),
    };

    internal static ActionAvailability CheckVariable(LibraryVariable? variable) =>
        variable is null ? CheckValue(null) : ActionAvailability.Available;

    internal static ActionAvailability CheckLines(LibraryGroup group) =>
        group.Variables.Any(LibraryRules.IsLine) ? ActionAvailability.Available
        : group.Variables.Any(v => v.Value is LibraryValue.Shown) ? ActionAvailability.Unavailable("Every value shown has line breaks, which name=value lines cannot hold.")
        : ActionAvailability.Unavailable("Azure DevOps shows no value of this group.");

    internal static ActionRequest CopyValueOf(LibraryVariable variable, Func<string, Task<bool>> copy) =>
        ActionRequest.Copy("the variable's value", variable.Value is LibraryValue.Shown shown ? shown.Text : string.Empty, "Copied the value", copy);

    internal static ActionRequest CopyNameOf(LibraryVariable variable, ITextClipboard clipboard) =>
        ActionRequest.Copy("the variable's name", variable.Name, "Copied the variable's name", clipboard.SetTextAsync);

    internal static ActionRequest CopyLinesOf(LibraryGroup group, ITextClipboard clipboard) =>
        ActionRequest.Copy("the variables", LibraryRules.Lines(group), LibraryRules.LinesCopied(group), clipboard.SetTextAsync);

    internal static ActionRequest CopyGroupName(LibraryGroup group, ITextClipboard clipboard) =>
        ActionRequest.Copy("the group's name", group.Name, "Copied the group's name", clipboard.SetTextAsync);

    internal static ActionRequest CopyLinkTo(ActiveConnection connection, LibraryGroup group, ITextClipboard clipboard) =>
        ActionRequest.Copy("the link to the variable group", WebAddress(connection, group.Id).AbsoluteUri, "Copied the link to the variable group", clipboard.SetTextAsync);

    internal static ActionRequest OpenGroup(ActiveConnection connection, LibraryGroup group, IUrlLauncher launcher) =>
        ActionRequest.OpenInBrowser("the variable group", "the group's", WebAddress(connection, group.Id), launcher.OpenAsync);
}
