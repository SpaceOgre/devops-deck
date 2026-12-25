using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>A choice of the draft filter, as its box lists it.</summary>
/// <param name="Value">The filter.</param>
/// <param name="Text">How the box shows it.</param>
public sealed record DraftOption(DraftFilter Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>An active filter as a removable chip.</summary>
/// <param name="Field">Which filter it is.</param>
/// <param name="Text">What it shows: <c>Repository: orders-api</c>.</param>
/// <param name="Remove">Removes it.</param>
public sealed record FilterChipItem(PullRequestFilterField Field, string Text, IRelayCommand Remove);

/// <summary>
/// The Pull requests page's filter bar: the text box (title or id; <c>/</c> or Ctrl+F focuses it), a picker per field
/// (repository, author, reviewer, target branch, tag: <see cref="SearchPickerItems{T}"/> over the values the rows of the
/// scope carry), the draft box and "Flagged by me", behind "Filters"; every filter set shows as a chip that removes it, and Clear removes
/// them all. It writes <see cref="PullRequestPanel.Filter"/>, which the panel applies in memory, and follows it when a
/// view sets it. No Avalonia types.
/// </summary>
public sealed partial class PullRequestFilterBar : ObservableObject, IDisposable
{
    private readonly IPullRequestList _panel;
    private bool _syncing;

    public PullRequestFilterBar(IPullRequestList panel)
    {
        _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        _panel.RowsChanged += OnRowsChanged;
        _panel.PropertyChanged += OnPanelChanged;
        SelectedDraft = DraftOptions[0];
        FromFilter(_panel.Filter);
        UpdateChoices();
    }

    /// <summary>The draft box's choices.</summary>
    public IReadOnlyList<DraftOption> DraftOptions { get; } =
    [
        new(DraftFilter.Any, "Any"),
        new(DraftFilter.OnlyDrafts, "Only drafts"),
        new(DraftFilter.NoDrafts, "No drafts"),
    ];

    public SearchPickerItems<string> RepositoryChoices { get; } = new(s => s);

    public SearchPickerItems<string> AuthorChoices { get; } = new(s => s);

    public SearchPickerItems<string> ReviewerChoices { get; } = new(s => s);

    public SearchPickerItems<string> TargetBranchChoices { get; } = new(s => s);

    public SearchPickerItems<string> TagChoices { get; } = new(s => s);

    /// <summary>What is typed in the text box: words that must each appear in the title or the id.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Repository { get; set; }

    [ObservableProperty]
    public partial string? Author { get; set; }

    [ObservableProperty]
    public partial string? Reviewer { get; set; }

    [ObservableProperty]
    public partial string? TargetBranch { get; set; }

    [ObservableProperty]
    public partial string? Tag { get; set; }

    [ObservableProperty]
    public partial DraftOption SelectedDraft { get; set; }

    /// <summary>"Flagged by me": only the pull requests I flagged.</summary>
    [ObservableProperty]
    public partial bool FlaggedByMe { get; set; }

    /// <summary>"Abandoned (last 30 days)": also the group of pull requests abandoned in the last 30 days.</summary>
    [ObservableProperty]
    public partial bool Abandoned { get; set; }

    /// <summary>Whether the pickers are shown (the "Filters" button).</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>The filters set, as chips.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChips), nameof(FiltersButtonText))]
    public partial IReadOnlyList<FilterChipItem> Chips { get; private set; } = [];

    public bool HasChips => Chips.Count > 0;

    /// <summary>The "Filters" button: <c>Filters</c>, or <c>Filters · 2</c> with two set besides the text.</summary>
    public string FiltersButtonText
    {
        get
        {
            var count = Chips.Count(c => c.Field != PullRequestFilterField.Text);
            return count == 0 ? "Filters" : $"Filters · {count.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        }
    }

    [RelayCommand]
    public void ToggleExpanded() => IsExpanded = !IsExpanded;

    /// <summary>Removes every filter.</summary>
    [RelayCommand]
    public void Clear() => _panel.Filter = PullRequestFilter.None;

    /// <summary>Removes one filter.</summary>
    public void Remove(PullRequestFilterField field) => _panel.Filter = field switch
    {
        PullRequestFilterField.Repository => _panel.Filter with { Repository = null },
        PullRequestFilterField.Author => _panel.Filter with { Author = null },
        PullRequestFilterField.Reviewer => _panel.Filter with { Reviewer = null },
        PullRequestFilterField.Draft => _panel.Filter with { Draft = DraftFilter.Any },
        PullRequestFilterField.TargetBranch => _panel.Filter with { TargetBranch = null },
        PullRequestFilterField.Tag => _panel.Filter with { Tag = null },
        PullRequestFilterField.FlaggedByMe => _panel.Filter with { FlaggedByMe = false },
        PullRequestFilterField.Abandoned => _panel.Filter with { Abandoned = false },
        PullRequestFilterField.Text => _panel.Filter with { Text = null },
    };

    public void Dispose()
    {
        _panel.RowsChanged -= OnRowsChanged;
        _panel.PropertyChanged -= OnPanelChanged;
    }

    partial void OnTextChanged(string value) => Push();

    partial void OnRepositoryChanged(string? value) => Push();

    partial void OnAuthorChanged(string? value) => Push();

    partial void OnReviewerChanged(string? value) => Push();

    partial void OnTargetBranchChanged(string? value) => Push();

    partial void OnTagChanged(string? value) => Push();

    partial void OnSelectedDraftChanged(DraftOption value) => Push();

    partial void OnFlaggedByMeChanged(bool value) => Push();

    partial void OnAbandonedChanged(bool value) => Push();

    // A field changed in the bar: the panel's filter follows.
    private void Push()
    {
        if (_syncing)
        {
            return;
        }

        _panel.Filter = new PullRequestFilter(
            Repository,
            Author,
            Reviewer,
            SelectedDraft?.Value ?? DraftFilter.Any,
            TargetBranch,
            Tag,
            string.IsNullOrWhiteSpace(Text) ? null : Text,
            FlaggedByMe,
            Abandoned);
    }

    // The panel's filter changed (here, by a chip, Clear or a view): the fields and the chips follow.
    private void FromFilter(PullRequestFilter filter)
    {
        _syncing = true;
        try
        {
            if (!string.Equals(Text.Trim(), filter.Text?.Trim() ?? string.Empty, StringComparison.Ordinal))
            {
                Text = filter.Text ?? string.Empty;
            }

            Repository = filter.Repository;
            Author = filter.Author;
            Reviewer = filter.Reviewer;
            TargetBranch = filter.TargetBranch;
            Tag = filter.Tag;
            SelectedDraft = DraftOptions.First(o => o.Value == filter.Draft);
            FlaggedByMe = filter.FlaggedByMe;
            Abandoned = filter.Abandoned;
        }
        finally
        {
            _syncing = false;
        }

        UpdateChips();
    }

    // The abandoned group's chip also says where the group is and what it holds (PullRequestPanel.AbandonedCue). The chips
    // are made again only when a text changed, so a refresh keeps a focused chip.
    private void UpdateChips()
    {
        var cue = _panel.AbandonedCue;
        var chips = PullRequestFilterRules.Chips(_panel.Filter)
            .Select(c => (c.Field, Text: c.Field == PullRequestFilterField.Abandoned && cue is not null ? $"{c.Label}: {cue}" : c.Label))
            .ToList();
        if (!chips.SequenceEqual(Chips.Select(c => (c.Field, c.Text))))
        {
            Chips = [.. chips.Select(c => new FilterChipItem(c.Field, c.Text, new RelayCommand(() => Remove(c.Field))))];
        }
    }

    private void UpdateChoices()
    {
        var choices = PullRequestFilterRules.Choices(_panel.ChoiceRows());
        Set(RepositoryChoices, choices.Repositories);
        Set(AuthorChoices, choices.Authors);
        Set(ReviewerChoices, choices.Reviewers);
        Set(TargetBranchChoices, choices.TargetBranches);
        Set(TagChoices, choices.Tags);
    }

    private static void Set(SearchPickerItems<string> items, IReadOnlyList<string> values) =>
        Shared.Sync.KeyedListDiffer.Apply(items.All, values, v => v);

    private void OnRowsChanged(object? sender, EventArgs e) => UpdateChoices();

    private void OnPanelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PullRequestPanel.Filter))
        {
            FromFilter(_panel.Filter);
        }
        else if (e.PropertyName == nameof(PullRequestPanel.AbandonedCue))
        {
            UpdateChips();
        }
    }
}
