using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>Which group a "Show more" row belongs to.</summary>
public enum ShowMoreGroup
{
    Running,
    Completed,
}

/// <summary>
/// The row at the end of a group cut short: "Show 50 more (150 left)". A stop for j/k (<see cref="ProjectPipelineRunPanel.MoveSelection"/>);
/// Enter or a click shows <see cref="ProjectPipelineRunRules.MoreStep"/> more.
/// </summary>
public sealed partial class ShowMoreRow : ObservableObject, IMoreRow
{
    private readonly ProjectPipelineRunPanel _panel;

    internal ShowMoreRow(ProjectPipelineRunPanel panel, ShowMoreGroup group)
    {
        _panel = panel;
        Group = group;
        ShowCommand = new RelayCommand(() => _panel.ShowMore(Group));
    }

    public ShowMoreGroup Group { get; }

    /// <summary>How many rows of the group are not shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(Text))]
    public partial int Left { get; private set; }

    public bool IsShown => Left > 0;

    /// <summary><c>Show 50 more (150 left)</c>, or <c>Show 12 more</c> for the last ones.</summary>
    public string Text
    {
        get
        {
            var next = Math.Min(ProjectPipelineRunRules.MoreStep, Left).ToString(CultureInfo.InvariantCulture);
            return Left > ProjectPipelineRunRules.MoreStep
                ? $"Show {next} more ({Left.ToString(CultureInfo.InvariantCulture)} left)"
                : $"Show {next} more";
        }
    }

    public IRelayCommand ShowCommand { get; }

    System.Windows.Input.ICommand IMoreRow.ShowCommand => ShowCommand;

    /// <inheritdoc />
    public bool IsStop => ReferenceEquals(_panel.MoreStop, this);

    /// <inheritdoc />
    public void SetStop(bool isStop) => _panel.StopAt(isStop ? this : null);

    internal void Update(int left) => Left = Math.Max(0, left);
}
