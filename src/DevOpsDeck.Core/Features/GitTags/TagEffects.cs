using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>What a new tag starts and deploys, as far as the earlier tags, the profile and what runs now tell it, in words.</summary>
/// <param name="Earlier">The earlier tags it is compared with.</param>
/// <param name="Starts">What those named like it started.</param>
/// <param name="NotShown">Why they do not show that a tag like it starts nothing (<see cref="TagTyping"/>), or null when they do.</param>
/// <param name="Deploys">Where what it starts may deploy it.</param>
public sealed record TagEffects(EarlierTagChoice Earlier, TagStarts Starts, string? NotShown, IReadOnlyList<RunDeploy> Deploys)
{
    /// <summary>What always holds, whatever is known.</summary>
    public const string General = "Pipelines that start on a new tag will start.";

    /// <summary>The earlier tags show that one like it starts nothing: what the profile says it may deploy asks for no name.</summary>
    public bool StartsNothing => NotShown is null;

    /// <summary>What the tag may start: always that it may, and the pipelines where that is known. <see cref="Lines"/> follow it.</summary>
    public string Text
    {
        get
        {
            var pipelines = WordText.Join([.. Starts.Runs.Select(r => r.Definition!.Name ?? "a pipeline").Distinct(StringComparer.Ordinal)]);
            var isOpen = pipelines.Length > 0;
            var text = StartsNothing ? $"{WordText.Join(Earlier.Judged)} started nothing."
                : Starts is TagStarts.Unread ? $"What {Starts.Tag} started could not be read."
                : isOpen ? $"{Starts.Tag} started {pipelines}"
                : Earlier.Alike.Count == 0 ? "There is no earlier tag to tell which."
                : $"{WordText.Join(Earlier.Alike)} started none that Azure DevOps still has.";
            return $"{General} {text}" + (Deploys.Count == 0 ? isOpen ? "." : string.Empty
                : Starts.IsAll ? ", which may deploy it to:"
                : $"{(isOpen ? "." : string.Empty)} It is not known what it deploys. By the profile it may be:");
        }
    }

    /// <summary>Where a pipeline that starts may deploy it, and what runs there now, a line each.</summary>
    public IReadOnlyList<string> Lines => LinesWith(static _ => null);

    /// <summary><see cref="Lines"/>, each with the mark of its environment (<c>production</c>), where it has one.</summary>
    public IReadOnlyList<string> LinesWith(Func<string, string?> markOf)
    {
        ArgumentNullException.ThrowIfNull(markOf);
        return [.. Deploys.Select(d =>
            $"{d.Target}{(markOf(d.Environment) is { } mark ? $" ({mark})" : string.Empty)}: runs {d.Now} now{(d.InFlight is { } other ? $", has {other}" : string.Empty)}")];
    }

    /// <summary>Why the name of an environment is asked for.</summary>
    public string NameWhy => Starts is { SawDeploy: true, Tag: { } tag }
        ? $"Asked because {tag}'s pipelines may deploy it there."
        : $"Asked because it is not known what it deploys: {NotShown}.";

    /// <summary>That no name is asked for, and why.</summary>
    public string NoNameText => $"{WordText.Join(Earlier.Judged)} started nothing, so no name is asked for.";

    /// <summary>That the tag may take a target back; null when it does not.</summary>
    public static string? AgeText(string tag, RunDeploy deploy)
    {
        ArgumentNullException.ThrowIfNull(deploy);
        return deploy.Age switch
        {
            RunDeployAge.NotOlder => null,
            RunDeployAge.Older => $"{tag} is older than what {deploy.Target} runs now, {deploy.Now}.",
            RunDeployAge.Unknown => $"{tag} could not be compared with what {deploy.Target} runs now, {deploy.Now}: it may be older.",
        };
    }
}
