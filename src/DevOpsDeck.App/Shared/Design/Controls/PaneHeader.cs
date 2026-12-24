using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Metadata;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The top of a detail pane: what it is (<see cref="Leading"/>, <see cref="Kind"/>, <see cref="Id"/>, <see cref="Place"/>)
/// with the time it was read at the line's end, its title, and one line of who and where (<see cref="Where"/>), which wraps
/// and may begin with a project's name. The time is always in words, "Read 10:30", and stands out while
/// <see cref="IsReadOld"/>. In a narrow pane the id line's texts are cut and the time stays.
/// </summary>
[PseudoClasses(":old", ":strong-kind")]
[TemplatePart("PART_Where", typeof(Panel))]
public class PaneHeader : TemplatedControl
{
    public static readonly StyledProperty<object?> LeadingProperty =
        AvaloniaProperty.Register<PaneHeader, object?>(nameof(Leading));

    public static readonly StyledProperty<string?> KindProperty =
        AvaloniaProperty.Register<PaneHeader, string?>(nameof(Kind));

    public static readonly StyledProperty<bool> IsKindStrongProperty =
        AvaloniaProperty.Register<PaneHeader, bool>(nameof(IsKindStrong));

    public static readonly StyledProperty<string?> IdProperty =
        AvaloniaProperty.Register<PaneHeader, string?>(nameof(Id));

    public static readonly StyledProperty<string?> PlaceProperty =
        AvaloniaProperty.Register<PaneHeader, string?>(nameof(Place));

    public static readonly StyledProperty<object?> BadgeProperty =
        AvaloniaProperty.Register<PaneHeader, object?>(nameof(Badge));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<PaneHeader, string?>(nameof(Title));

    public static readonly StyledProperty<string?> ProjectProperty =
        AvaloniaProperty.Register<PaneHeader, string?>(nameof(Project));

    public static readonly StyledProperty<string?> ReadAtProperty =
        AvaloniaProperty.Register<PaneHeader, string?>(nameof(ReadAt));

    public static readonly StyledProperty<bool> IsReadOldProperty =
        AvaloniaProperty.Register<PaneHeader, bool>(nameof(IsReadOld));

    public static readonly DirectProperty<PaneHeader, string?> ReadTextProperty =
        AvaloniaProperty.RegisterDirect<PaneHeader, string?>(nameof(ReadText), h => h.ReadText);

    private readonly TextBlock _project = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private Panel? _where;
    private string? _readText;

    public PaneHeader()
    {
        _project.Classes.Add("secondary");
        Where.CollectionChanged += (_, _) => FillWhere();
    }

    /// <summary>The kind's icon or the status, before the id line's texts.</summary>
    public object? Leading
    {
        get => GetValue(LeadingProperty);
        set => SetValue(LeadingProperty, value);
    }

    /// <summary>What it is, before the id: a work item's type, a run's state.</summary>
    public string? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>The kind is what one looks for first (a work item's type): in the text colour and semibold, beside a large icon.</summary>
    public bool IsKindStrong
    {
        get => GetValue(IsKindStrongProperty);
        set => SetValue(IsKindStrongProperty, value);
    }

    /// <summary>Its id, in monospace.</summary>
    public string? Id
    {
        get => GetValue(IdProperty);
        set => SetValue(IdProperty, value);
    }

    /// <summary>Where it belongs, after the id: a repository.</summary>
    public string? Place
    {
        get => GetValue(PlaceProperty);
        set => SetValue(PlaceProperty, value);
    }

    /// <summary>A <see cref="Controls.Badge"/> after them (Draft, Completed), or null.</summary>
    public object? Badge
    {
        get => GetValue(BadgeProperty);
        set => SetValue(BadgeProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The project's name, first in the line of who and where; null while there is only one.</summary>
    public string? Project
    {
        get => GetValue(ProjectProperty);
        set => SetValue(ProjectProperty, value);
    }

    /// <summary>When the pane was read, as a time of day (<c>10:30</c>); null while it has not been.</summary>
    public string? ReadAt
    {
        get => GetValue(ReadAtProperty);
        set => SetValue(ReadAtProperty, value);
    }

    /// <summary>The pane is older than its list, or its last read failed: the time stands out and names F5.</summary>
    public bool IsReadOld
    {
        get => GetValue(IsReadOldProperty);
        set => SetValue(IsReadOldProperty, value);
    }

    /// <summary>The time in words.</summary>
    public string? ReadText
    {
        get => _readText;
        private set => SetAndRaise(ReadTextProperty, ref _readText, value);
    }

    /// <summary>Who and where, in order: an avatar with a name, branches, ages. Each wraps to the next line as a whole.</summary>
    [Content]
    public Avalonia.Controls.Controls Where { get; } = [];

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnApplyTemplate(e);
        _where?.Children.Clear();
        _where = e.NameScope.Find<Panel>("PART_Where");
        FillWhere();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ReadAtProperty || change.Property == IsReadOldProperty)
        {
            ReadText = string.IsNullOrEmpty(ReadAt) ? null : IsReadOld ? $"Read {ReadAt}, press F5" : $"Read {ReadAt}";
            PseudoClasses.Set(":old", IsReadOld);
        }
        else if (change.Property == IsKindStrongProperty)
        {
            PseudoClasses.Set(":strong-kind", IsKindStrong);
        }
        else if (change.Property == ProjectProperty)
        {
            _project.Text = Project;
            _project.IsVisible = !string.IsNullOrEmpty(Project);
        }
    }

    private void FillWhere()
    {
        if (_where is not null)
        {
            _where.Children.Clear();
            _where.Children.Add(_project);
            _where.Children.AddRange(Where);
        }
    }
}
