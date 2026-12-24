using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>"New tag…": any tag in any repository of a project, from the palette, a run or a completed pull request.</summary>
public static class NewGitTag
{
    /// <summary>The action's name on a run and on a pull request (<c>--action</c>).</summary>
    public const string Name = "new-tag";

    /// <summary>The action of <paramref name="subject"/> (<c>Pipeline run</c>). No key: it may start a deployment.</summary>
    public static ActionDescriptor On(string subject, string on) =>
        new(Name, $"{subject}: new tag…", "New tag…", string.Empty) { ToolTipLabel = $"Tag {on}: opens the dialog, sends nothing yet", Icon = KindIcons.Release };

    /// <summary>
    /// The dialog, empty or where <paramref name="start"/> says. It has sent and read nothing yet: its reads start with it.
    /// </summary>
    public static async Task<ActionRequest?> CreateAsync(TagContext context, ActiveConnection connection, TagStart? start)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(connection);
        var form = new GitTagForm(
            await context.FormAsync(
                new TagReads(connection, string.Empty, null),
                string.Empty,
                () => context.Current() is { } now && ReferenceEquals(now.Http, connection.Http) && now.ProjectId == connection.ProjectId && now.Profile == connection.Profile),
            start);
        return TagContext.Request("New tag", form);
    }
}
