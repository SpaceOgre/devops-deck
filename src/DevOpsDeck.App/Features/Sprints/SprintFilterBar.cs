using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>A choice of the scope box.</summary>
/// <param name="Value">The scope.</param>
/// <param name="Text">How the box shows it.</param>
public sealed record SprintScopeOption(SprintsScope Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A choice of the sprint box: one relevant sprint, or all of them (<paramref name="Name"/> null).</summary>
/// <param name="Name">The sprint's name, or null for all relevant sprints.</param>
/// <param name="Text">How the box shows it.</param>
public sealed record SprintOption(string? Name, string Text)
{
    public override string ToString() => Text;
}

/// <summary>An active filter as a chip that removes it.</summary>
/// <param name="Field">Which filter it is.</param>
/// <param name="Text">What it shows: <c>Assignee: Unassigned</c>.</param>
/// <param name="Remove">Removes it.</param>
public sealed record SprintFilterChipItem(SprintFilterField Field, string Text, IRelayCommand Remove);

/// <summary>
/// The Sprints page's scope and filter bar: Everyone or Mine (saved in settings), the text box (title or id; <c>/</c> or
/// Ctrl+F focuses it) and, behind "Filters", the sprint box and the assignee, type and state pickers over the values the
/// loaded items carry. Every filter set shows as a chip that removes it; Clear removes them all. It writes the board's
/// <see cref="SprintBoard.Scope"/> and <see cref="SprintBoard.Filter"/> and follows them. No Avalonia types.
/// </summary>
public sealed partial class SprintFilterBar : ObservableObject, IDisposable
{
    private static readonly SprintOption _allSprints = new(null, "All relevant sprints");

    private readonly SprintBoard _board;
    private readonly SettingsStore _settings;
    private bool _syncing;

    public SprintFilterBar(SprintBoard board, SettingsStore settings)
    {
        _board = board ?? throw new ArgumentNullException(nameof(board));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        SelectedSprint = _allSprints;
        SprintOptions = [_allSprints];
        var saved = settings.Current.SprintsOptions.Scope;
        SelectedScope = ScopeOptions.First(o => o.Value == saved);
        _board.Scope = saved;
        _board.RowsChanged += OnRowsChanged;
        _board.PropertyChanged += OnBoardChanged;
        FromFilter(_board.Filter);
        UpdateChoices();
    }

    /// <summary>The scope box's choices.</summary>
    public IReadOnlyList<SprintScopeOption> ScopeOptions { get; } =
    [
        new(SprintsScope.Everyone, "Everyone"),
        new(SprintsScope.Mine, "Mine"),
    ];

    [ObservableProperty]
    public partial SprintScopeOption SelectedScope { get; set; }

    /// <summary>The sprint box's choices: all relevant sprints, then each.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SprintOption> SprintOptions { get; private set; }

    [ObservableProperty]
    public partial SprintOption SelectedSprint { get; set; }

    public SearchPickerItems<string> AssigneeChoices { get; } = new(s => s);

    public SearchPickerItems<string> TypeChoices { get; } = new(s => s);

    public SearchPickerItems<string> StateChoices { get; } = new(s => s);

    /// <summary>What is typed in the text box: words that must each appear in the title or the id.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Assignee { get; set; }

    [ObservableProperty]
    public partial string? Type { get; set; }

    [ObservableProperty]
    public partial string? State { get; set; }

    /// <summary>Whether the pickers are shown (the "Filters" button).</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>The filters set, as chips.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChips), nameof(FiltersButtonText))]
    public partial IReadOnlyList<SprintFilterChipItem> Chips { get; private set; } = [];

    public bool HasChips => Chips.Count > 0;

    /// <summary>The "Filters" button: <c>Filters</c>, or <c>Filters · 2</c> with two set besides the text.</summary>
    public string FiltersButtonText
    {
        get
        {
            var count = Chips.Count(c => c.Field != SprintFilterField.Text);
            return count == 0 ? "Filters" : $"Filters · {count.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        }
    }

    [RelayCommand]
    public void ToggleExpanded() => IsExpanded = !IsExpanded;

    /// <summary>Removes every filter (the scope stays).</summary>
    [RelayCommand]
    public void Clear() => _board.Filter = SprintFilter.None;

    /// <summary>Shows <paramref name="scope"/> and remembers it.</summary>
    public void SetScope(SprintsScope scope) => SelectedScope = ScopeOptions.First(o => o.Value == scope);

    public void Dispose()
    {
        _board.RowsChanged -= OnRowsChanged;
        _board.PropertyChanged -= OnBoardChanged;
    }

    partial void OnSelectedScopeChanged(SprintScopeOption value)
    {
        if (value is null || _board is null)
        {
            return;
        }

        _board.Scope = value.Value;
        if (_settings.Current.SprintsOptions.Scope != value.Value)
        {
            _settings.Update(s => s with { Sprints = s.SprintsOptions with { Scope = value.Value } });
        }
    }

    partial void OnTextChanged(string value) => Push();

    partial void OnAssigneeChanged(string? value) => Push();

    partial void OnTypeChanged(string? value) => Push();

    partial void OnStateChanged(string? value) => Push();

    partial void OnSelectedSprintChanged(SprintOption value) => Push();

    // A field changed in the bar: the board's filter follows.
    private void Push()
    {
        if (_syncing || _board is null)
        {
            return;
        }

        _board.Filter = new SprintFilter(
            SelectedSprint?.Name,
            Assignee,
            Type,
            State,
            string.IsNullOrWhiteSpace(Text) ? null : Text);
    }

    // The board's filter changed (a chip, Clear, --action): the fields and the chips follow.
    private void FromFilter(SprintFilter filter)
    {
        _syncing = true;
        try
        {
            if (!string.Equals(Text.Trim(), filter.Text?.Trim() ?? string.Empty, StringComparison.Ordinal))
            {
                Text = filter.Text ?? string.Empty;
            }

            Assignee = filter.Assignee;
            Type = filter.Type;
            State = filter.State;
            SelectedSprint = OptionFor(filter.Sprint);
        }
        finally
        {
            _syncing = false;
        }

        Chips = [.. SprintFilterRules.Chips(filter).Select(c => new SprintFilterChipItem(
            c.Field,
            c.Label,
            new RelayCommand(() => _board.Filter = SprintFilterRules.Without(_board.Filter, c.Field))))];
    }

    // A sprint filter names a sprint that may not be listed (yet): it is kept as its own option.
    private SprintOption OptionFor(string? name) => name is null
        ? _allSprints
        : SprintOptions.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) ?? new SprintOption(name, name);

    private void UpdateChoices()
    {
        var choices = _board.Choices();
        Set(AssigneeChoices, choices.Assignees);
        Set(TypeChoices, choices.Types);
        Set(StateChoices, choices.States);
        var options = (IReadOnlyList<SprintOption>)[_allSprints, .. choices.Sprints.Select(n => new SprintOption(n, n))];
        if (!options.Select(o => o.Name).SequenceEqual(SprintOptions.Select(o => o.Name)))
        {
            _syncing = true;
            try
            {
                SprintOptions = options;
                SelectedSprint = OptionFor(_board.Filter.Sprint);
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    private static void Set(SearchPickerItems<string> items, IReadOnlyList<string> values) =>
        KeyedListDiffer.Apply(items.All, values, v => v);

    private void OnRowsChanged(object? sender, EventArgs e) => UpdateChoices();

    private void OnBoardChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SprintBoard.Filter))
        {
            FromFilter(_board.Filter);
        }
        else if (e.PropertyName == nameof(SprintBoard.Scope) && SelectedScope.Value != _board.Scope)
        {
            SetScope(_board.Scope);
        }
    }
}
