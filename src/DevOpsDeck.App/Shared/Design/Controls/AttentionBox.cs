using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Threading;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// What needs attention first in a pane: an icon and an edge in the status's colour, one line in words
/// (<see cref="Title"/>), at most two more under it (<see cref="Detail"/>), and at most one button (the content), which goes
/// under the words where there is no room beside them. Neutral is a note. Not there without a title.
/// <para>A screen reader hears the status as a word before the text, and hears the text again when it changes while
/// <see cref="Subject"/> stays the same; choosing another item is not announced.</para>
/// </summary>
[PseudoClasses(":neutral", ":succeeded", ":failed", ":running", ":waiting")]
public class AttentionBox : ContentControl
{
    public static readonly StyledProperty<StatusKind> StatusProperty =
        AvaloniaProperty.Register<AttentionBox, StatusKind>(nameof(Status));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<AttentionBox, string?>(nameof(Title));

    public static readonly StyledProperty<string?> DetailProperty =
        AvaloniaProperty.Register<AttentionBox, string?>(nameof(Detail));

    public static readonly StyledProperty<object?> SubjectProperty =
        AvaloniaProperty.Register<AttentionBox, object?>(nameof(Subject));

    private object? _spokenSubject;
    private string? _spoken;
    private bool _speaks;

    static AttentionBox()
    {
        FocusableProperty.OverrideDefaultValue<AttentionBox>(false);
    }

    public AttentionBox()
    {
        IsVisible = false;
        ToneClasses.Apply(PseudoClasses, Status);
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
    }

    public StatusKind Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    /// <summary>The most important thing, in words; null or empty: no box.</summary>
    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>At most two more lines, separated by a line break.</summary>
    public string? Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    /// <summary>The item the box is about (its id): a change of it is a new selection.</summary>
    public object? Subject
    {
        get => GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }

    /// <summary>What a screen reader says: <c>Failed: 6 tests failed. …</c>.</summary>
    public string? SpokenText => string.IsNullOrEmpty(Title) ? null
        : $"{Word}: {string.Join(". ", new[] { Title }.Concat((Detail ?? string.Empty).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))}";

    private string Word => Status switch
    {
        StatusKind.Succeeded => "Done",
        StatusKind.Failed => "Failed",
        StatusKind.Running => "Running",
        StatusKind.Waiting => "Waiting",
        StatusKind.Neutral => "Note",
    };

    protected override AutomationPeer OnCreateAutomationPeer() => new AttentionBoxAutomationPeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StatusProperty)
        {
            ToneClasses.Apply(PseudoClasses, Status);
        }
        else if (change.Property == TitleProperty)
        {
            IsVisible = !string.IsNullOrEmpty(Title);
        }

        if ((change.Property == StatusProperty || change.Property == TitleProperty || change.Property == DetailProperty || change.Property == SubjectProperty)
            && !_speaks)
        {
            // Once all of them have changed: a new selection changes the words and the subject one after the other.
            _speaks = true;
            Dispatcher.UIThread.Post(Speak);
        }
    }

    private void Speak()
    {
        _speaks = false;
        var (old, text) = (_spoken, SpokenText);
        var isSame = Equals(_spokenSubject, Subject);
        (_spokenSubject, _spoken) = (Subject, text);
        if (isSame && text is not null && text != old)
        {
            ControlAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, old, text);
        }
    }
}

/// <summary>The box as one piece of text with its status as a word; its button is a child of it.</summary>
internal sealed class AttentionBoxAutomationPeer(AttentionBox owner) : ContentControlAutomationPeer(owner)
{
    protected override string? GetNameCore() => owner.SpokenText;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;
}
