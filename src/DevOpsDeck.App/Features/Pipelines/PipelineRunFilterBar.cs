using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>A choice of the result box; a null value is "Any".</summary>
/// <param name="Value">The result, or null for any.</param>
/// <param name="Text">How the box shows it.</param>
public sealed record RunOutcomeOption(RunOutcome? Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A choice of the reason box; a null value is "Any".</summary>
/// <param name="Value">The reason, or null for any.</param>
/// <param name="Text">How the box shows it.</param>
public sealed record RunReasonOption(RunReasonKind? Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>An active filter as a removable chip.</summary>
/// <param name="Field">Which filter it is.</param>
/// <param name="Text">What it shows: <c>Pipeline: orders-api CI</c>.</param>
/// <param name="Remove">Removes it.</param>
public sealed record PipelineRunFilterChip(PipelineRunFilterField Field, string Text, IRelayCommand Remove);

/// <summary>
/// The Pipelines page's filter bar, as the Pull requests page's: the text box (pipeline, run number or id; <c>/</c> or
/// Ctrl+F focuses it), and behind "Filters" a picker for pipeline, branch and requested by (<see cref="SearchPickerItems{T}"/>
/// over the values the runs of the scope carry) and a box for result and reason; every filter set shows as a chip that
/// removes it, and Clear removes them all. It writes <see cref="ProjectPipelineRunPanel.Filter"/>. No Avalonia types.
/// </summary>
public sealed partial class PipelineRunFilterBar : ObservableObject, IDisposable
{
    private readonly IPipelineRunList _panel;
    private bool _syncing;

    public PipelineRunFilterBar(IPipelineRunList panel)
    {
        _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        _panel.RowsChanged += OnRowsChanged;
        _panel.PropertyChanged += OnPanelChanged;
        SelectedResult = ResultOptions[0];
        SelectedReason = ReasonOptions[0];
        FromFilter(_panel.Filter);
        UpdateChoices();
    }

    public IReadOnlyList<RunOutcomeOption> ResultOptions { get; } =
    [
        new(null, "Any"),
        .. Enum.GetValues<RunOutcome>().Select(o => new RunOutcomeOption(o, WordText.Capital(PipelineRunFilterRules.OutcomeText(o)))),
    ];

    public IReadOnlyList<RunReasonOption> ReasonOptions { get; } =
    [
        new(null, "Any"),
        .. Enum.GetValues<RunReasonKind>().Select(r => new RunReasonOption(r, WordText.Capital(PipelineRunFilterRules.ReasonText(r)))),
    ];

    public SearchPickerItems<string> PipelineChoices { get; } = new(s => s);

    public SearchPickerItems<string> BranchChoices { get; } = new(s => s);

    public SearchPickerItems<string> RequestedByChoices { get; } = new(s => s);

    /// <summary>What is typed in the text box: words that must each appear in the pipeline's name, the run number or the id.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Pipeline { get; set; }

    [ObservableProperty]
    public partial string? Branch { get; set; }

    [ObservableProperty]
    public partial string? RequestedBy { get; set; }

    [ObservableProperty]
    public partial RunOutcomeOption SelectedResult { get; set; }

    [ObservableProperty]
    public partial RunReasonOption SelectedReason { get; set; }

    /// <summary>Whether the pickers are shown (the "Filters" button).</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>The filters set, as chips.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChips), nameof(FiltersButtonText))]
    public partial IReadOnlyList<PipelineRunFilterChip> Chips { get; private set; } = [];

    public bool HasChips => Chips.Count > 0;

    /// <summary>The "Filters" button: <c>Filters</c>, or <c>Filters · 2</c> with two set besides the text.</summary>
    public string FiltersButtonText
    {
        get
        {
            var count = Chips.Count(c => c.Field != PipelineRunFilterField.Text);
            return count == 0 ? "Filters" : $"Filters · {count.ToString(CultureInfo.InvariantCulture)}";
        }
    }

    [RelayCommand]
    public void ToggleExpanded() => IsExpanded = !IsExpanded;

    /// <summary>Removes every filter.</summary>
    [RelayCommand]
    public void Clear() => _panel.Filter = PipelineRunFilter.None;

    /// <summary>Removes one filter.</summary>
    public void Remove(PipelineRunFilterField field) => _panel.Filter = field switch
    {
        PipelineRunFilterField.Pipeline => _panel.Filter with { Pipeline = null },
        PipelineRunFilterField.Branch => _panel.Filter with { Branch = null },
        PipelineRunFilterField.RequestedBy => _panel.Filter with { RequestedBy = null },
        PipelineRunFilterField.Result => _panel.Filter with { Result = null },
        PipelineRunFilterField.Reason => _panel.Filter with { Reason = null },
        PipelineRunFilterField.Text => _panel.Filter with { Text = null },
    };

    public void Dispose()
    {
        _panel.RowsChanged -= OnRowsChanged;
        _panel.PropertyChanged -= OnPanelChanged;
    }

    partial void OnTextChanged(string value) => Push();

    partial void OnPipelineChanged(string? value) => Push();

    partial void OnBranchChanged(string? value) => Push();

    partial void OnRequestedByChanged(string? value) => Push();

    partial void OnSelectedResultChanged(RunOutcomeOption value) => Push();

    partial void OnSelectedReasonChanged(RunReasonOption value) => Push();

    // A field changed in the bar: the panel's filter follows.
    private void Push()
    {
        if (_syncing)
        {
            return;
        }

        _panel.Filter = new PipelineRunFilter(
            Pipeline,
            Branch,
            RequestedBy,
            SelectedResult?.Value,
            SelectedReason?.Value,
            string.IsNullOrWhiteSpace(Text) ? null : Text);
    }

    // The panel's filter changed (here, by a chip, Clear or an action): the fields and the chips follow.
    private void FromFilter(PipelineRunFilter filter)
    {
        _syncing = true;
        try
        {
            if (!string.Equals(Text.Trim(), filter.Text?.Trim() ?? string.Empty, StringComparison.Ordinal))
            {
                Text = filter.Text ?? string.Empty;
            }

            Pipeline = filter.Pipeline;
            Branch = filter.Branch;
            RequestedBy = filter.RequestedBy;
            SelectedResult = ResultOptions.First(o => o.Value == filter.Result);
            SelectedReason = ReasonOptions.First(o => o.Value == filter.Reason);
        }
        finally
        {
            _syncing = false;
        }

        Chips = [.. PipelineRunFilterRules.Chips(filter).Select(c => new PipelineRunFilterChip(c.Field, c.Label, new RelayCommand(() => Remove(c.Field))))];
    }

    private void UpdateChoices()
    {
        var choices = PipelineRunFilterRules.Choices(_panel.ScopeRuns());
        Set(PipelineChoices, choices.Pipelines);
        Set(BranchChoices, choices.Branches);
        Set(RequestedByChoices, choices.RequestedBy);
    }

    private static void Set(SearchPickerItems<string> items, IReadOnlyList<string> values) => KeyedListDiffer.Apply(items.All, values, v => v);

    private void OnRowsChanged(object? sender, EventArgs e) => UpdateChoices();

    private void OnPanelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectPipelineRunPanel.Filter))
        {
            FromFilter(_panel.Filter);
        }
    }
}
