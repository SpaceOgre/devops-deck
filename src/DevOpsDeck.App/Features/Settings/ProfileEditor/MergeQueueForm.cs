using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Merge queue: on or off, every field of <see cref="MergeQueueSettings"/>, and what the queue's texts mean as rows in their
/// order (<see cref="MergeQueueStatusRow"/>), written without regular expressions (<see cref="MergeQueueTextField"/>). Beside
/// them what the form as it stands makes of the texts on the pull requests already read (<see cref="Readings"/>).
/// </summary>
public sealed partial class MergeQueueForm : ProfileSectionForm
{
    private const string StatusesKey = "statuses";

    private static readonly string[] _shown =
        ["statusContext", "priorityLabel", "runTag", "joinedBy", "priorityNote", "joinNote", "waitingActivity", StatusesKey];

    private static readonly IReadOnlyList<QueueChoice> _knownJoins =
        [new(MergeQueueSettings.AutoComplete, "Auto-complete is set"), new(null, "In another way")];

    private readonly PostedStatuses? _posted;
    private JsonNode? _removed;

    public MergeQueueForm(ProfileDraft draft, ProfileLookups? lookups = null)
        : base(draft)
    {
        Lookups = lookups;
        _posted = lookups?.Posted;
        StatusContextField = new PickField(
            lookups?.StatusContexts,
            v => Section(s => ProfileNodes.SetText(s, "statusContext", v.Trim(), removeWhenEmpty: false)),
            "the checks on your pull requests")
        {
            IsQuietWhenEmpty = true,
        };
        WaitingActivity = new MergeQueueTextField(
            v => Section(s => ProfileNodes.SetText(s, "waitingActivity", v, removeWhenEmpty: true)), [MergeQueuePieceKind.Anything])
        {
            Label = "What it is doing while it only waits its turn",
        };
        Reload();
    }

    /// <summary>The pick lists (the checks on pull requests), or null without a connection.</summary>
    public ProfileLookups? Lookups { get; }

    public override string Title => "Merge queue";

    public override string Key => "mergeQueue";

    public override string Enables => "The Merge queue page, and on pull requests where they are in the queue, read from the status it posts.";

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>The check the queue posts, with the checks on the pull requests read as a pick list.</summary>
    public PickField StatusContextField { get; }

    /// <summary>The check's name (the <see cref="StatusContextField"/>'s text).</summary>
    public string StatusContext
    {
        get => StatusContextField.Text;
        set => StatusContextField.Text = value;
    }

    [ObservableProperty]
    public partial string? StatusContextError { get; private set; }

    [ObservableProperty]
    public partial string PriorityLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RunTag { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<QueueChoice> Joins { get; private set; } = _knownJoins;

    /// <summary>What puts a pull request in the queue.</summary>
    [ObservableProperty]
    public partial QueueChoice? JoinedBy { get; set; } = _knownJoins[1];

    [ObservableProperty]
    public partial string? JoinedByError { get; private set; }

    [ObservableProperty]
    public partial string PriorityNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string JoinNote { get; set; } = string.Empty;

    /// <summary>What a placed pull request does while it only waits.</summary>
    public MergeQueueTextField WaitingActivity { get; }

    [ObservableProperty]
    public partial string? WaitingActivityError { get; private set; }

    /// <summary>What the texts mean, in the order they are tried.</summary>
    public ObservableCollection<MergeQueueStatusRow> Rows { get; } = [];

    /// <summary>Whether no text is described, so all show as posted.</summary>
    public bool IsEmpty => Rows.Count == 0;

    /// <summary>A problem of the list as a whole (too many), or null.</summary>
    [ObservableProperty]
    public partial string? RowsError { get; private set; }

    /// <summary>What else the section has: kept, and changed in Edit as JSON.</summary>
    [ObservableProperty]
    public partial string? KeptNote { get; private set; }

    /// <summary>What the pull requests already read would say.</summary>
    public MergeQueueReadings Readings { get; } = new();

    /// <summary>Whether the form is on the screen: only then it follows what is read, and reads the texts at once.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; internal set; }

    public override void Dispose()
    {
        IsShown = false;
        base.Dispose();
    }

    /// <summary>Adds a text last, to be written.</summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    public void Add() => EditRows(array => array.Add((JsonNode)new JsonObject { ["means"] = MergeQueueExpression.Waiting }));

    /// <summary>The profile holds at most <see cref="MergeQueueExpression.MaxEntries"/>.</summary>
    public bool CanAdd => Rows.Count < MergeQueueExpression.MaxEntries;

    internal void Remove(int index) => EditRows(array =>
    {
        if (index < array.Count)
        {
            array.RemoveAt(index);
        }
    });

    internal void Move(int from, int to)
    {
        if (to >= 0 && to < Rows.Count)
        {
            EditRows(array => ProfileNodes.Move(array, from, to));
        }
    }

    internal void ChangeRow(int index, Action<JsonObject> change) => Section(section =>
    {
        if (ProfileNodes.Array(section, StatusesKey) is not { } array || index >= array.Count)
        {
            return;
        }

        // An entry the file leaves null has nothing to keep: what is chosen makes it one.
        if (array[index] is null)
        {
            array[index] = new JsonObject();
        }

        if (array[index] is JsonObject entry)
        {
            change(entry);
        }
    });

    /// <summary>What <paramref name="node"/> has beside <paramref name="shown"/>, in words, or null.</summary>
    internal static string? Kept(JsonObject? node, IReadOnlyList<string> shown)
    {
        var kept = node?.Select(p => p.Key).Where(k => !shown.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList() ?? [];
        return kept.Count == 0 ? null : $"Also has {WordText.Join(kept)}: kept as it is; Edit as JSON changes it.";
    }

    protected override void Load(JsonObject? root)
    {
        var section = root is null ? null : ProfileNodes.Object(root, Key);
        IsOn = section is not null;
        StatusContextField.Load(ProfileNodes.Text(section, "statusContext"));
        PriorityLabel = ProfileNodes.Text(section, "priorityLabel");
        RunTag = ProfileNodes.Text(section, "runTag");
        (Joins, JoinedBy) = QueueChoice.For(_knownJoins, ProfileNodes.Has(section, "joinedBy") ? ProfileNodes.Text(section, "joinedBy") : null);
        PriorityNote = ProfileNodes.Text(section, "priorityNote");
        JoinNote = ProfileNodes.Text(section, "joinNote");
        WaitingActivity.Load(ProfileNodes.Text(section, "waitingActivity"));
        KeptNote = Kept(section, _shown);

        var entries = section is null ? null : ProfileNodes.Array(section, StatusesKey);
        var count = entries?.Count ?? 0;
        while (Rows.Count > count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        for (var i = 0; i < count; i++)
        {
            if (i >= Rows.Count)
            {
                Rows.Add(new MergeQueueStatusRow(this));
            }

            Rows[i].Load(entries![i], i, count);
        }

        OnPropertyChanged(nameof(IsEmpty));
        AddCommand.NotifyCanExecuteChanged();
    }

    protected override void ShowErrors()
    {
        StatusContextError = Draft.ErrorFor("mergeQueue.statusContext");
        JoinedByError = Draft.ErrorFor("mergeQueue.joinedBy");
        WaitingActivityError = Draft.ErrorFor("mergeQueue.waitingActivity");
        RowsError = Draft.ErrorFor("mergeQueue.statuses");
        foreach (var row in Rows)
        {
            row.ShowErrors(Draft);
        }

        ShowReadings();
    }

    // Only while the form is shown: the draft has all forms from the start.
    private void ShowReadings()
    {
        if (!IsShown)
        {
            return;
        }

        var fits = Readings.Show(_posted, Draft.Profile?.MergeQueue);
        foreach (var row in Rows)
        {
            var (count, example) = fits?.GetValueOrDefault(row.Index) ?? default;
            row.ShowFits(fits is null ? null : count, example);
        }
    }

    partial void OnIsShownChanged(bool value)
    {
        if (value)
        {
            _posted?.Changed += OnPosted;
            OnPosted(this, EventArgs.Empty);
        }
        else
        {
            _posted?.Changed -= OnPosted;
        }
    }

    private void OnPosted(object? sender, EventArgs e)
    {
        Lookups?.StatusContexts.LoadForForm();
        ShowReadings();
    }

    // Rows added, removed or moved: the form then shows the list again. An empty one is left out.
    private void EditRows(Action<JsonArray> change)
    {
        Section(section =>
        {
            var array = ProfileNodes.EnsureArray(section, StatusesKey);
            change(array);
            if (array.Count == 0)
            {
                ProfileNodes.Remove(section, StatusesKey);
            }
        });
        Reload();
    }

    partial void OnIsOnChanged(bool value)
    {
        if (IsLoading)
        {
            return;
        }

        Change(root => Switch(root, value));

        // The section's fields now show what it holds (what it had before it was turned off, or the start values).
        Reload();
    }

    private void Switch(JsonObject root, bool value)
    {
        if (value)
        {
            var section = _removed ?? new JsonObject { ["statusContext"] = string.Empty };
            _removed = null;
            ProfileNodes.Set(root, Key, section);
        }
        else if (ProfileNodes.Get(root, Key) is { } existing)
        {
            ProfileNodes.Remove(root, Key);
            _removed = existing;
        }
    }

    partial void OnPriorityLabelChanged(string value) => Optional("priorityLabel", value);

    partial void OnRunTagChanged(string value) => Optional("runTag", value);

    partial void OnPriorityNoteChanged(string value) => Optional("priorityNote", value);

    partial void OnJoinNoteChanged(string value) => Optional("joinNote", value);

    // A list that is replaced selects nothing for a moment: that is no choice.
    partial void OnJoinedByChanged(QueueChoice? value)
    {
        if (value is not null)
        {
            Optional("joinedBy", value.Value);
        }
    }

    private void Optional(string property, string? value) => Section(s => ProfileNodes.SetText(s, property, value?.Trim(), removeWhenEmpty: true));

    private void Section(Action<JsonObject> change) => Change(root =>
    {
        if (ProfileNodes.Object(root, Key) is { } section)
        {
            change(section);
        }
    });
}
