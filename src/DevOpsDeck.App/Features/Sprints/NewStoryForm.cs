using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>What the New user story dialog is opened with, all read before it opens.</summary>
/// <param name="Connection">The connection it is created with.</param>
/// <param name="Backlog">The team's backlog settings.</param>
/// <param name="Type">The type created (<see cref="NewStoryRules.TypeOf"/>).</param>
/// <param name="AreaField">The field the team's areas are on (<c>System.AreaPath</c>).</param>
/// <param name="AreaPath">The team's default area.</param>
/// <param name="HasAcceptanceCriteria">Whether the type has the acceptance criteria field.</param>
/// <param name="AcceptanceNote">Why it is not offered when the type's fields could not be read, else null.</param>
/// <param name="Parents">None first, then the open items of the level above.</param>
/// <param name="ParentNote">The cap reached, or why only None is offered, else null.</param>
/// <param name="People">Nobody, me, then the people the page knows.</param>
/// <param name="Wheres">The backlog, then the current and coming sprints.</param>
/// <param name="Ends">The backlog's first and last story when the form opened.</param>
/// <param name="Level">The portfolio level it is created on; null: the requirement level.</param>
/// <param name="HasDescription">Whether the type has the description field.</param>
public sealed record NewStoryContext(
    ActiveConnection Connection,
    TeamBacklog Backlog,
    string Type,
    string AreaField,
    string AreaPath,
    bool HasAcceptanceCriteria,
    string? AcceptanceNote,
    IReadOnlyList<StoryParent> Parents,
    string? ParentNote,
    IReadOnlyList<StoryPerson> People,
    IReadOnlyList<MoveTarget> Wheres,
    BacklogEnds Ends,
    BacklogLevel? Level = null,
    bool HasDescription = true);

/// <summary>
/// The New user story dialog (a two-phase <see cref="ActionForm"/>): the fields, then a review with what is sent, a check
/// (the same create with <c>validateOnly=true</c>) and Create. Create sends the create once, then, when the story goes to
/// the top or bottom of the backlog, the reorder. Nothing is retried. No Avalonia types.
/// </summary>
public sealed partial class NewStoryForm : ActionForm
{
    /// <summary>What stands for the new item's id in the reorder shown.</summary>
    public const string NewIdPlaceholder = "<the new item's id>";

    private static readonly StoryPlaceOption[] _places =
    [
        new(StoryPlace.Top, "Top of the backlog"),
        new(StoryPlace.Bottom, "Bottom of the backlog"),
    ];

    private readonly NewStoryContext _context;
    private readonly bool _ready;
    private BacklogEnds _ends;
    private bool _backlogChanged;

    public NewStoryForm(NewStoryContext context, StoryDraft? draft = null, string? warning = null, MentionLookup? suggest = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _ends = context.Ends;
        draft ??= new StoryDraft();
        Kept = warning;
        foreach (var parent in context.Parents)
        {
            Parents.All.Add(parent);
        }

        TitleText = draft.Title;
        Where = context.Wheres.FirstOrDefault(w => string.Equals(w.Path, draft.IterationPath, StringComparison.OrdinalIgnoreCase))
            ?? context.Wheres[0];
        PlaceChoice = Places.First(p => p.Place == draft.Place);
        Parent = context.Parents.FirstOrDefault(p => p.Id == draft.Parent?.Id) ?? context.Parents[0];
        Assignee = context.People.FirstOrDefault(p => string.Equals(p.UniqueName, draft.AssigneeUniqueName, StringComparison.OrdinalIgnoreCase))
            ?? context.People[0];
        var writing = new TextWriting(suggest, null, draft.People);
        (DescriptionMentions, AcceptanceMentions) = (new TextMentions(writing), new TextMentions(writing));
        Description = DescriptionMentions.Show(context.HasDescription ? draft.Description : string.Empty);
        AcceptanceCriteria = AcceptanceMentions.Show(context.HasAcceptanceCriteria ? draft.AcceptanceCriteria : string.Empty);
        DescriptionMentions.Marked += OnMarked;
        AcceptanceMentions.Marked += OnMarked;
        _ready = true;
        BuildTexts();
    }

    /// <summary>Told the new item once it exists (placed or not), before anything else is reported.</summary>
    public Action<WorkItem>? Created { get; init; }

    /// <summary>
    /// Told when something after an accepted create failed (the notice, the list's follow-up): the story exists, so it is
    /// not reported as a failed create.
    /// </summary>
    public Action<Exception>? AfterFailed { get; init; }

    /// <summary>Told when a create's outcome is not known, with what to warn about.</summary>
    public Action<string>? MayExist { get; init; }

    /// <summary>The notice once it was created, given the answer; the default names the type and id.</summary>
    public Func<WorkItem, string>? Success { get; init; }

    /// <summary>The created item's id once the create was answered.</summary>
    public int? CreatedId { get; private set; }

    public string Type => _context.Type;

    /// <summary>A warning carried over from an earlier attempt whose outcome is not known, else null.</summary>
    public string? Kept { get; }

    public IReadOnlyList<MoveTarget> Wheres => _context.Wheres;

    /// <summary>Whether there is a choice of sprint: only requirement-level items go into one.</summary>
    public bool HasWheres => Wheres.Count > 1;

    public IReadOnlyList<StoryPlaceOption> Places { get; } = _places;

    public SearchPickerItems<StoryParent> Parents { get; } = new(p => p.ToString());

    /// <summary>Whether the team has a level above, whose items can be its parent.</summary>
    public bool HasParents => _context.Backlog.ParentTypes is { Count: > 0 };

    public string? ParentNote => _context.ParentNote;

    public IReadOnlyList<StoryPerson> People => _context.People;

    public bool HasDescription => _context.HasDescription;

    public bool HasAcceptanceCriteria => _context.HasAcceptanceCriteria;

    public string? AcceptanceNote => _context.AcceptanceNote;

    [ObservableProperty]
    public partial string TitleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial MoveTarget? Where { get; set; }

    [ObservableProperty]
    public partial StoryPlaceOption? PlaceChoice { get; set; }

    [ObservableProperty]
    public partial StoryParent? Parent { get; set; }

    [ObservableProperty]
    public partial StoryPerson? Assignee { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AcceptanceCriteria { get; set; } = string.Empty;

    /// <summary>The people named in the description, and what it suggests.</summary>
    public TextMentions DescriptionMentions { get; }

    /// <summary>The same for the acceptance criteria.</summary>
    public TextMentions AcceptanceMentions { get; }

    // The text an --action wrote last.
    private TextMentions? _written;

    public override MentionSession? Typing =>
        (new[] { DescriptionMentions, AcceptanceMentions }.FirstOrDefault(t => t.Session.Suggestions.IsShown)
            ?? _written ?? (HasDescription ? DescriptionMentions : HasAcceptanceCriteria ? AcceptanceMentions : null))?.Session;

    public override Task WhenCheckedAsync() => Task.WhenAll(
        base.WhenCheckedAsync(), DescriptionMentions.Session.Suggestions.WhenLoadedAsync(), AcceptanceMentions.Session.Suggestions.WhenLoadedAsync());

    /// <summary>Whether the description shows as it will read instead of its box.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWriting))]
    public partial bool IsPreviewing { get; set; }

    public bool IsWriting => !IsPreviewing;

    [RelayCommand]
    private void ShowWrite() => IsPreviewing = false;

    [RelayCommand]
    private void ShowPreview() => IsPreviewing = true;

    /// <summary>Why Place is off, or null when it can be chosen.</summary>
    public string? PlaceNote => NewStoryRules.PlaceOffReason(Target, _context.Backlog, _ends)
        ?? (PlaceChoice?.Place == StoryPlace.Bottom && _ends.MayHaveMore
            ? "Only the first items were read, so the bottom is after the last one read."
            : null);

    public bool CanPlace => NewStoryRules.PlaceOffReason(Target, _context.Backlog, _ends) is null;

    /// <summary>What the form holds, to keep when it is closed without creating.</summary>
    public StoryDraft Draft => new(
        TitleText,
        Where?.Path,
        PlaceChoice?.Place ?? StoryPlace.Top,
        Parent,
        Assignee?.UniqueName,
        DescriptionMentions.Sent,
        AcceptanceMentions.Sent)
    {
        People = DescriptionMentions.Chosen is null ? AcceptanceMentions.Chosen
            : DescriptionMentions.Chosen.Concat(AcceptanceMentions.Chosen ?? new Dictionary<Guid, string>()).DistinctBy(p => p.Key).ToDictionary(),
    };

    public override string ReviewText => "Review and create";

    public override string ReviewTitle => $"Create {Type} in {_context.Connection.Project}?";

    public override string ReviewConsequence => "It cannot be undone from the app. Azure DevOps may notify people.";

    public override string? Warning => Kept ?? (_backlogChanged
        ? "The backlog changed while this was open. The new item is now placed against the list as it is."
        : null);

    public override string DryRunText => "Check (dry run)";

    protected override string ConfirmWord => "Create";

    protected override string PassedMessage => "Azure DevOps accepted it. Nothing is created yet.";

    protected override string RefusedMessage => "Azure DevOps refused the check; nothing was created.";

    protected override string UnansweredMessage => "Azure DevOps did not answer the check; nothing was created.";

    public override string? Problem =>
        string.IsNullOrWhiteSpace(TitleText) ? "Type a title."
        : TitleText.Trim().Length > NewStoryRules.MaxTitle
            ? $"The title is longer than {NewStoryRules.MaxTitle.ToString(CultureInfo.InvariantCulture)} characters."
            : null;

    /// <summary>The review's lines: what the story will be.</summary>
    public IReadOnlyList<string> Facts
    {
        get
        {
            var facts = new List<string>
            {
                $"Title: {TitleText.Trim()}",
                $"Area: {_context.AreaPath}",
                $"Iteration: {Target.Path} ({(Target.IsBacklog ? "no sprint" : Target.Display)})",
                $"Assigned to: {(Assignee ?? People[0])}",
                $"Place: {(Placing(0) is not null ? Places.First(p => p.Place == Place).Name : "not set (Azure DevOps decides where it goes)")}",
            };
            if (HasParents)
            {
                facts.Insert(3, $"Parent: {(Parent ?? StoryParent.None)}");
            }

            return facts;
        }
    }

    /// <summary>The long texts as typed, for the review: each shortened, with all of it a click away.</summary>
    public IReadOnlyList<StoryReviewText> Texts { get; private set; } = [];

    private void BuildTexts() =>
        Texts =
        [
            .. new[] { ("Description", Description, DescriptionMentions), ("Acceptance criteria", AcceptanceCriteria, AcceptanceMentions) }
                .Where(t => !string.IsNullOrWhiteSpace(t.Item2))
                .Select(t => new StoryReviewText(t.Item1, t.Item3.InNames(string.Empty, t.Item3.Sent)(t.Item3.Sent.Trim()), t.Item3.NewlyNamed(string.Empty, t.Item3.Sent, own: 0))),
        ];

    public override string Subject => $"{Type} · {_context.Connection.Project}";

    // The review's title already says the type and the project.
    public override string? ShownSubject => null;

    public override IReadOnlyList<WriteRequest> Requests
    {
        get
        {
            var connection = _context.Connection;
            var requests = new List<WriteRequest>
            {
                WriteRequest.Json(
                    connection.Http,
                    "POST",
                    WorkItemsClient.CreatePath(connection.Project, Type),
                    Operations(),
                    AdoJsonContext.Default.IReadOnlyListJsonPatchOperation,
                    WorkItemsClient.CreateQuery(false),
                    WorkItemsClient.CreateApiVersion,
                    AdoHttp.JsonPatchMediaType),
            };
            if (Placing(0) is { } reorder)
            {
                var place = ReorderBacklogStory.Request(connection, reorder, null);
                requests.Add(place with { Body = place.Body.Replace("\"ids\":[0]", $"\"ids\":[{NewIdPlaceholder}]", StringComparison.Ordinal) });
            }

            return requests;
        }
    }

    /// <summary>
    /// The backlog's first and last story as the newest list has them. When what would be sent changes with them, a passed
    /// check no longer counts, so Create never sends a neighbour that is not shown, nor one that is no longer the end.
    /// </summary>
    public void UpdateEnds(BacklogEnds ends)
    {
        ArgumentNullException.ThrowIfNull(ends);
        if (ends == _ends || CreatedId is not null)
        {
            return;
        }

        var before = Details;
        _ends = ends;
        _backlogChanged |= !string.Equals(before, Details, StringComparison.Ordinal);
        OnPropertyChanged(nameof(PlaceNote));
        FieldChanged();
    }

    /// <summary>
    /// Sets a field by name for <c>--action</c>: <c>title:</c>, <c>where:</c> (backlog or a sprint), <c>place:</c> (top or
    /// bottom), <c>parent:</c> (an id), <c>assignee:</c> (a name as listed), <c>description:</c>, <c>acceptance:</c>
    /// (<c>\n</c> starts a new line), and <c>review</c>, <c>back</c>.
    /// </summary>
    public override bool Fill(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        switch (name)
        {
            case "review":
                Review();
                return IsReviewing;
            case "back":
                Back();
                return true;
        }

        var colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            return false;
        }

        var value = name[(colon + 1)..];
        var text = value.Replace("\\n", "\n", StringComparison.Ordinal);
        switch (name[..colon])
        {
            case "title":
                TitleText = value;
                return true;
            case "where" when Wheres.FirstOrDefault(w => string.Equals(w.Display, value, StringComparison.OrdinalIgnoreCase)) is { } where:
                Where = where;
                return true;
            case "place" when Enum.TryParse<StoryPlace>(value, ignoreCase: true, out var place) && Enum.IsDefined(place) && CanPlace:
                PlaceChoice = Places.First(p => p.Place == place);
                return true;
            case "parent" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && Parents.All.FirstOrDefault(p => p.Id == id) is { } parent:
                Parent = parent;
                return true;
            case "assignee" when People.FirstOrDefault(p => string.Equals(p.Name, value, StringComparison.OrdinalIgnoreCase)) is { } person:
                Assignee = person;
                return true;
            case "description" when HasDescription:
                _written = DescriptionMentions;
                Description = text;
                return true;
            case "acceptance" when HasAcceptanceCriteria:
                _written = AcceptanceMentions;
                AcceptanceCriteria = text;
                return true;
            default:
                return false;
        }
    }

    protected override Task DryRunAsync(CancellationToken cancellationToken) =>
        _context.Connection.WorkItems.ValidateCreateAsync(_context.Connection.Project, Type, Operations(), cancellationToken);

    protected override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        var connection = _context.Connection;

        // What was shown and checked: a refresh applied while the create is on its way changes nothing that is sent.
        var ends = _ends;
        var parent = Parent?.Id ?? 0;
        var place = Place;
        WorkItem created;
        try
        {
            created = await connection.WorkItems.CreateAsync(connection.Project, Type, Operations(), cancellationToken);
        }
        catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
        {
            RequireDryRunAgain();
            throw new ActionFailedException($"Nothing was created. {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // No answer, a server error, an answer that could not be read, or a cancel: it may exist.
            throw Unknown(ex is AdoApiException ? ex.Message : "No answer came back.", ex);
        }

        if (created.Id < 1)
        {
            throw Unknown("Azure DevOps accepted it but named no work item.", null);
        }

        CreatedId = created.Id;
        var id = created.Id.ToString(CultureInfo.InvariantCulture);
        if (place is { } where && NewStoryRules.Placing(created.Id, parent, where, ends) is { } reorder)
        {
            try
            {
                await connection.Work.ReorderAsync(connection.Project, connection.Team, reorder, cancellationToken);
            }
            catch (AdoApiException ex) when (ex.WriteWasAccepted)
            {
                // Placed: only the answer could not be read.
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                After(() => Created?.Invoke(created));
                var reason = ex is AdoApiException ? ex.Message : "No answer came back.";
                var placed = ex is AdoApiException { WriteMayHaveArrived: false }
                    ? "was created but not placed on the backlog. Do not create it again; move it in Azure DevOps if it should be elsewhere."
                    : "was created, but it is not known whether it was placed on the backlog. Do not create it again; look at the backlog.";
                throw new ActionFailedException($"{Type} {id} {placed} {reason}", ex)
                {
                    PartWay = true,
                };
            }
        }

        SuccessMessage = $"Created {Type} {id}.";
        After(() => SuccessMessage = Success?.Invoke(created) ?? SuccessMessage);
        After(() => Created?.Invoke(created));
    }

    private void After(Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AfterFailed?.Invoke(ex);
        }
    }

    partial void OnTitleTextChanged(string value) => FieldChanged();

    partial void OnWhereChanged(MoveTarget? value) => FieldChanged();

    partial void OnPlaceChoiceChanged(StoryPlaceOption? value) => FieldChanged();

    partial void OnParentChanged(StoryParent? value) => FieldChanged();

    partial void OnAssigneeChanged(StoryPerson? value) => FieldChanged();

    partial void OnDescriptionChanged(string value)
    {
        DescriptionMentions.Update(value);
        FieldChanged();
        OnPropertyChanged(nameof(DescriptionRanges));
    }

    partial void OnAcceptanceCriteriaChanged(string value)
    {
        AcceptanceMentions.Update(value);
        FieldChanged();
        OnPropertyChanged(nameof(AcceptanceRanges));
    }

    /// <summary>Where the names stand in the description that are sent as mentions.</summary>
    public IReadOnlyList<(int Start, int Length)> DescriptionRanges => DescriptionMentions.Ranges;

    /// <summary>The same in the acceptance criteria.</summary>
    public IReadOnlyList<(int Start, int Length)> AcceptanceRanges => AcceptanceMentions.Ranges;

    // The text in the box is the same, what is sent is not.
    private void OnMarked()
    {
        FieldChanged();
        OnPropertyChanged(nameof(DescriptionRanges));
        OnPropertyChanged(nameof(AcceptanceRanges));
    }

    private MoveTarget Target => Where ?? Wheres[0];

    private StoryPlace? Place => CanPlace ? PlaceChoice?.Place ?? StoryPlace.Top : null;

    private ReorderOperation? Placing(int id) =>
        Place is { } place ? NewStoryRules.Placing(id, Parent?.Id ?? 0, place, _ends) : null;

    private IReadOnlyList<JsonPatchOperation> Operations() => NewStoryRules.Operations(
        Draft,
        _context.AreaField,
        _context.AreaPath,
        Target.Path,
        Parent is { Id: > 0 } parent ? _context.Connection.WorkItems.WorkItemUrl(parent.Id) : null);

    private ActionFailedException Unknown(string why, Exception? inner)
    {
        RequireDryRunAgain();
        var warning = $"It is not known whether the last attempt created the {Type}. Look at the backlog before creating it again.";
        MayExist?.Invoke(warning);
        var message = $"The {Type} may have been created: look at the backlog before trying again. {why}";
        return inner is null ? new ActionFailedException(message) : new ActionFailedException(message, inner);
    }

    // Not before the constructor has set every field. A picker may write null later (it reads as the default: Target,
    // Place, None, Nobody), and the check must still stop counting.
    private void FieldChanged()
    {
        if (!_ready)
        {
            return;
        }

        OnPropertyChanged(nameof(CanPlace));
        OnPropertyChanged(nameof(PlaceNote));
        OnPropertyChanged(nameof(Facts));
        BuildTexts();
        OnPropertyChanged(nameof(Texts));
        ChoicesChanged();
    }
}

/// <summary>One long text of the new story in its review: its start, and all of it when asked.</summary>
public sealed partial class StoryReviewText(string name, string text, string? note = null) : ObservableObject
{
    private const int Lines = 3;
    private const int Characters = 240;

    /// <summary>The heading: <c>Description (sent as Markdown)</c>.</summary>
    public string Heading { get; } = $"{name} (sent as Markdown)";

    /// <summary>Who it mentions and which work items it names, or null.</summary>
    public string? Note { get; } = note;

    /// <summary>Whether there is more than the start shows.</summary>
    public bool IsLong { get; } = !string.Equals(Start(text), text, StringComparison.Ordinal);

    /// <summary>Whether all of it shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Shown), nameof(ToggleText), nameof(ToggleName))]
    public partial bool IsExpanded { get; set; }

    public string Shown => IsExpanded || !IsLong ? text : $"{Start(text)}…";

    public string ToggleText => IsExpanded ? "Show less" : "Show all";

    public string ToggleName => $"{ToggleText} of the {name.ToLowerInvariant()}";

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;

    private static string Start(string value)
    {
        var lines = value.ReplaceLineEndings("\n").Split('\n');
        var start = lines.Length > Lines ? string.Join('\n', lines.Take(Lines)) : value;
        return start.Length > Characters ? start[..Characters] : start;
    }
}
