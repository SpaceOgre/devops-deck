using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>What a draft is checked against beside the profile's own rules: the connection it belongs to.</summary>
/// <param name="Organization">The connection's organisation: a profile for another one cannot be applied here.</param>
/// <param name="Project">The connection's project: Settings › Connection switches it, not the profile.</param>
/// <param name="Team">The connection's team, likewise.</param>
/// <param name="HoldsToken">Whether a text holds the connection's saved token (<see cref="ConnectionService.ContainsSavedToken"/>).</param>
public sealed record ProfileDraftContext(AdoOrganization Organization, string Project, string Team, Func<string, bool> HoldsToken);

/// <summary>Where a change to the draft came from.</summary>
public enum ProfileDraftOrigin
{
    /// <summary>The JSON view: the text was typed.</summary>
    Text,

    /// <summary>A form changed the tree; the text was written again from it.</summary>
    Form,

    /// <summary>The draft was set back to the applied profile (Discard, Apply, a new connection).</summary>
    Reset,
}

/// <summary>One change to the draft, for the forms to read again (all but the one that made it).</summary>
/// <param name="Origin">Where it came from.</param>
/// <param name="Sender">The form that made it, or null.</param>
public sealed record ProfileDraftChange(ProfileDraftOrigin Origin, object? Sender);

/// <summary>
/// The profile being edited in Settings › Team profile: one text, as the file would be written, that the JSON view types into
/// and the forms change through its tree. Edits change the draft, never the running profile, until Apply.
/// <list type="bullet">
/// <item>Typed text is kept exactly (comments, spacing, order); whenever it reads as a JSON object its tree is what the
/// forms show.</item>
/// <item>A form changes the tree and the text is written again from it (<see cref="ProfileDocument.Write"/>): properties keep
/// their order, a new one goes last in its object, everything the forms do not know stays, and comments are dropped.</item>
/// <item>The text is checked as an import checks it (<see cref="ProfileReader.Check"/>: the reader's error with its line, and
/// every <see cref="ProfileValidation"/> problem with its path and line), and against the connection: the organisation,
/// project and team are the connection's, and the token is never in it.</item>
/// </list>
/// No Avalonia types.
/// </summary>
public sealed partial class ProfileDraft : ObservableObject
{
    /// <summary>How the draft is named in its messages (<c>Profile, line 14: …</c>).</summary>
    public const string Source = "Profile";

    private readonly ProfileDraftContext _context;
    private ProfileReading _reading;
    private List<DraftProblem> _problems = [];

    public ProfileDraft(string appliedText, ProfileDraftContext context, bool isApplied = true)
    {
        ArgumentNullException.ThrowIfNull(appliedText);
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        AppliedText = appliedText;
        IsApplied = isApplied;
        Text = appliedText;
        _reading = Check();
    }

    /// <summary>Raised after every change, with where it came from.</summary>
    public event EventHandler<ProfileDraftChange>? Changed;

    /// <summary>The applied profile's text: what Discard goes back to and what the changes are counted from.</summary>
    public string AppliedText { get; private set; }

    /// <summary>
    /// Whether <see cref="AppliedText"/> is a profile the connection has; false for "Start an empty profile" until it is
    /// applied (Discard then leaves no profile).
    /// </summary>
    public bool IsApplied { get; private set; }

    /// <summary>The text as the file would be written.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; }

    /// <summary>
    /// The environments renamed through the Environments form in this draft, and what each rename carried: kept across
    /// reloads, so a rename's targets stay its own (see <see cref="EnvironmentRenames"/>).
    /// </summary>
    public EnvironmentRenames Renames { get; } = new();

    /// <summary>The text's tree when it reads as a JSON object, else null (the forms are off then).</summary>
    public JsonObject? Root { get; private set; }

    /// <summary>The profile the text holds, when it reads as one (also with problems).</summary>
    public Profile? Profile => _reading.Profile;

    /// <summary>Whether the draft differs from the applied profile (comments and spacing alone do not count).</summary>
    public bool IsDirty => !IsApplied || !ProfileDocument.SameContent(Text, AppliedText);

    /// <summary>Whether the draft could be applied: it differs, reads cleanly and fits the connection.</summary>
    public bool CanApply => IsDirty && _reading.Profile is not null && _problems.Count == 0;

    /// <summary>Every problem, in the file's order; empty when the draft reads cleanly.</summary>
    public IReadOnlyList<DraftProblem> Problems => _problems;

    /// <summary>The first problem, or null.</summary>
    public DraftProblem? FirstProblem => _problems.Count > 0 ? _problems[0] : null;

    /// <summary>Whether the text is not JSON at all (or not an object), so the forms cannot show it.</summary>
    public bool IsUnreadable => Root is null;

    /// <summary>The problem about <paramref name="path"/> exactly (ignoring case), or null.</summary>
    public string? ErrorFor(string path) =>
        _problems.FirstOrDefault(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase))?.Message;

    /// <summary>The first problem about <paramref name="path"/> or anything inside it, or null.</summary>
    public DraftProblem? FirstUnder(string path) => _problems.FirstOrDefault(p => IsUnder(p.Path, path));

    /// <summary>Sets the text, as typed in the JSON view.</summary>
    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.Equals(text, Text, StringComparison.Ordinal))
        {
            return;
        }

        Text = text;
        Update(new ProfileDraftChange(ProfileDraftOrigin.Text, null));
    }

    /// <summary>
    /// Changes the tree through <paramref name="change"/> and writes the text again from it (comments are dropped). Does
    /// nothing, and returns false, while the text is not a JSON object.
    /// </summary>
    public bool Edit(object? sender, Action<JsonObject> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (Root is not { } root)
        {
            return false;
        }

        change(root);
        Text = ProfileDocument.Write(root);
        Update(new ProfileDraftChange(ProfileDraftOrigin.Form, sender));
        return true;
    }

    /// <summary>Sets the applied text and the draft to it (after Apply, or Discard with <see cref="AppliedText"/>).</summary>
    public void Reset(string appliedText, bool isApplied = true)
    {
        ArgumentNullException.ThrowIfNull(appliedText);
        AppliedText = appliedText;
        IsApplied = isApplied;
        Text = appliedText;
        Renames.Clear();
        Update(new ProfileDraftChange(ProfileDraftOrigin.Reset, null));
    }

    private void Update(ProfileDraftChange change)
    {
        _reading = Check();
        Renames.Keep(Root);
        OnPropertyChanged(nameof(Profile));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(Problems));
        OnPropertyChanged(nameof(FirstProblem));
        OnPropertyChanged(nameof(IsUnreadable));
        Changed?.Invoke(this, change);
    }

    private ProfileReading Check()
    {
        Root = ProfileDocument.TryParse(Text);
        var reading = ProfileReader.Check(Text, Source);
        var problems = new List<DraftProblem>();
        if (Root is null && Text.TrimStart() is [var first, ..] && first is not '{' and not '/')
        {
            // A list, a number or a string: the reader's "not valid JSON" would not say what is wrong.
            problems.Add(new DraftProblem(string.Empty, $"{Source} is not a JSON object: a profile starts with {{ and ends with }}.", 1));
        }
        else if (reading.JsonError is { } jsonError)
        {
            problems.Add(new DraftProblem(string.Empty, jsonError, reading.JsonErrorLine));
        }
        else if (Root is null)
        {
            problems.Add(new DraftProblem(string.Empty, $"{Source} is not a JSON object: a profile starts with {{ and ends with }}.", 1));
        }

        problems.AddRange(Connection(reading.Profile));
        problems.AddRange(reading.Problems.Select(p => new DraftProblem(p.Problem.Path, p.Problem.Message, p.Line)));
        _problems = problems;
        return reading;
    }

    // What only the editor checks: the profile belongs to this connection and never holds its token.
    private IEnumerable<DraftProblem> Connection(Profile? profile)
    {
        if (_context.HoldsToken(Text))
        {
            yield return new DraftProblem(string.Empty, $"{Source} holds your token: take it out. A profile never holds the token; it stays in the credential store.", null);
        }

        if (profile is null)
        {
            yield break;
        }

        var lines = ProfileLines.Read(Text);
        if (profile.OrganizationUrl is { } url && AdoOrganization.TryParse(url, out var organization, out _)
            && !ConnectionService.IsSameOrganization(organization, _context.Organization))
        {
            yield return new DraftProblem(
                ProfileDocument.OrganizationUrlKey,
                $"{Where(lines, ProfileDocument.OrganizationUrlKey)} names {organization.Name}, but this connection is to {_context.Organization.Name}: a profile for another organisation is imported with Import, which then connects to it.",
                lines.LineOf(ProfileDocument.OrganizationUrlKey));
        }

        if (profile.Project is { } project && !string.Equals(project, _context.Project, StringComparison.OrdinalIgnoreCase))
        {
            yield return new DraftProblem(
                ProfileDocument.ProjectKey,
                $"{Where(lines, ProfileDocument.ProjectKey)} is \"{project}\", but the connection's project is \"{_context.Project}\": put it back, and switch projects in Settings › Connection.",
                lines.LineOf(ProfileDocument.ProjectKey));
        }

        if (profile.Team is { } team && !string.Equals(team, _context.Team, StringComparison.OrdinalIgnoreCase))
        {
            yield return new DraftProblem(
                ProfileDocument.TeamKey,
                $"{Where(lines, ProfileDocument.TeamKey)} is \"{team}\", but the connection's team is \"{_context.Team}\": put it back, and switch teams in Settings › Connection.",
                lines.LineOf(ProfileDocument.TeamKey));
        }
    }

    private static string Where(ProfileLines lines, string path) => lines.LineOf(path) is { } line
        ? $"{Source}, line {line}: \"{path}\""
        : $"{Source}, \"{path}\"";

    private static bool IsUnder(string path, string section) =>
        section.Length == 0
        || string.Equals(path, section, StringComparison.OrdinalIgnoreCase)
        || (path.StartsWith(section, StringComparison.OrdinalIgnoreCase) && path.Length > section.Length && path[section.Length] is '.' or '[');
}

/// <summary>One problem of a draft: the path it is about (empty for the whole text), the sentence and its line.</summary>
/// <param name="Path">The property's path (<c>environments[1].colour</c>), or empty.</param>
/// <param name="Message">The sentence.</param>
/// <param name="Line">The 1-based line in the draft's text, when known.</param>
public sealed record DraftProblem(string Path, string Message, int? Line);
