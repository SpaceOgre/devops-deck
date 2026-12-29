using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The layout of a confirmation before anything is sent to Azure DevOps: a title, a description, an optional comment
/// field (shown when <see cref="CommentLabel"/> is set), the details of what will be sent, and a primary and a cancel
/// button. It is plain content, so it can be shown inline (the gallery) or inside a modal window later. Enter in a
/// one-line comment field does not confirm (the comment is typed, then the button chosen); in a message field
/// (<see cref="IsCommentMultiline"/>) Enter starts a new line and Ctrl+Enter confirms. Esc there cancels, as elsewhere.
/// A message field may have a preview (<see cref="CanPreview"/>): Write and Preview tabs above it, and
/// Ctrl+Shift+P switches between them (free in the app: no page, the palette or a text box uses it; and the Markdown
/// preview key of common editors); the dialog shows <see cref="Preview"/> in the box's place while
/// <see cref="IsPreviewing"/>. Ctrl+Enter confirms in both.
/// </summary>
[Avalonia.Controls.Metadata.TemplatePart(CommentPart, typeof(TextBox))]
[Avalonia.Controls.Metadata.TemplatePart(WriteTabPart, typeof(TabBarItem))]
[Avalonia.Controls.Metadata.TemplatePart(PreviewTabPart, typeof(TabBarItem))]
[Avalonia.Controls.Metadata.TemplatePart(FormPart, typeof(ContentPresenter))]
[Avalonia.Controls.Metadata.TemplatePart(PrimaryPart, typeof(Button))]
[Avalonia.Controls.Metadata.TemplatePart(DangerPart, typeof(Button))]
[Avalonia.Controls.Metadata.TemplatePart(CancelPart, typeof(Button))]
public class ConfirmDialog : TemplatedControl
{
    /// <summary>The title's name in the template: it stays at the dialog's top however long the rest is.</summary>
    public const string TitlePart = "PART_Title";

    /// <summary>The scrolling middle's name in the template (what is done, the choices, the message, the requests).</summary>
    public const string BodyPart = "PART_Body";

    /// <summary>The consequence text's name in the template, the first thing in the scrolling middle.</summary>
    public const string DescriptionPart = "PART_Description";

    /// <summary>The comment field's name in the template.</summary>
    public const string CommentPart = "PART_Comment";

    /// <summary>The Write tab's name in the template.</summary>
    public const string WriteTabPart = "PART_WriteTab";

    /// <summary>The Preview tab's name in the template.</summary>
    public const string PreviewTabPart = "PART_PreviewTab";

    /// <summary>The form's place in the template (a two-phase action's choices).</summary>
    public const string FormPart = "PART_Form";

    /// <summary>The Back button's name in the template (a form's review step).</summary>
    public const string BackPart = "PART_Back";

    public static readonly StyledProperty<bool> CanGoBackProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(CanGoBack));

    public static readonly StyledProperty<ICommand?> BackCommandProperty =
        AvaloniaProperty.Register<ConfirmDialog, ICommand?>(nameof(BackCommand));

    public static readonly StyledProperty<bool> ShowDetailsProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(ShowDetails), true);

    public static readonly StyledProperty<string?> OfferTextProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(OfferText));

    public static readonly StyledProperty<ICommand?> OfferCommandProperty =
        AvaloniaProperty.Register<ConfirmDialog, ICommand?>(nameof(OfferCommand));

    public static readonly StyledProperty<string?> OfferHeadingProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(OfferHeading));

    public static readonly StyledProperty<string?> OfferLineProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(OfferLine));

    public static readonly StyledProperty<bool> OffersDraftProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(OffersDraft));

    public static readonly StyledProperty<ICommand?> SaveDraftCommandProperty =
        AvaloniaProperty.Register<ConfirmDialog, ICommand?>(nameof(SaveDraftCommand));

    public static readonly StyledProperty<string?> DraftNoteProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(DraftNote));

    private Button? _back;

    /// <summary>Whether "Save as draft" stands before the primary button.</summary>
    public bool OffersDraft
    {
        get => GetValue(OffersDraftProperty);
        set => SetValue(OffersDraftProperty, value);
    }

    /// <summary>Keeps the message on this computer (the button, and Ctrl+S in a message's dialog); the owner closes the dialog.</summary>
    public ICommand? SaveDraftCommand
    {
        get => GetValue(SaveDraftCommandProperty);
        set => SetValue(SaveDraftCommandProperty, value);
    }

    /// <summary>Where a draft is kept, in place of the line about Esc; null for a message that cannot be one.</summary>
    public string? DraftNote
    {
        get => GetValue(DraftNoteProperty);
        set => SetValue(DraftNoteProperty, value);
    }

    /// <summary>Something to do before confirming, as a button under the description; null shows none.</summary>
    public string? OfferText
    {
        get => GetValue(OfferTextProperty);
        set => SetValue(OfferTextProperty, value);
    }

    /// <summary>What to know before confirming, in a box with the offer's button; null: the button alone.</summary>
    public string? OfferHeading
    {
        get => GetValue(OfferHeadingProperty);
        set => SetValue(OfferHeadingProperty, value);
    }

    /// <summary>The line under <see cref="OfferHeading"/>.</summary>
    public string? OfferLine
    {
        get => GetValue(OfferLineProperty);
        set => SetValue(OfferLineProperty, value);
    }

    /// <summary>Does what <see cref="OfferText"/> says; the dialog stays open.</summary>
    public ICommand? OfferCommand
    {
        get => GetValue(OfferCommandProperty);
        set => SetValue(OfferCommandProperty, value);
    }

    /// <summary>Whether the Back button shows.</summary>
    public bool CanGoBack
    {
        get => GetValue(CanGoBackProperty);
        set => SetValue(CanGoBackProperty, value);
    }

    public ICommand? BackCommand
    {
        get => GetValue(BackCommandProperty);
        set => SetValue(BackCommandProperty, value);
    }

    /// <summary>Whether the details box shows (not in a form's first step).</summary>
    public bool ShowDetails
    {
        get => GetValue(ShowDetailsProperty);
        set => SetValue(ShowDetailsProperty, value);
    }

    /// <summary>Focuses the Back button.</summary>
    public void FocusBack() => _back?.Focus(NavigationMethod.Tab);

    /// <summary>Focuses the cancel button.</summary>
    public void FocusCancel() => _cancel?.Focus(NavigationMethod.Tab);

    /// <summary>The cancel button's name in the template.</summary>
    public const string CancelPart = "PART_Cancel";

    private Button? _cancel;

    /// <summary>The primary button's name in the template (shown unless <see cref="IsDestructive"/>).</summary>
    public const string PrimaryPart = "PART_Primary";

    /// <summary>The danger button's name in the template (shown while <see cref="IsDestructive"/>).</summary>
    public const string DangerPart = "PART_Danger";

    public static readonly StyledProperty<object?> FormProperty =
        AvaloniaProperty.Register<ConfirmDialog, object?>(nameof(Form));

    public static readonly StyledProperty<string?> CheckTextProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(CheckText));

    public static readonly StyledProperty<ICommand?> CheckCommandProperty =
        AvaloniaProperty.Register<ConfirmDialog, ICommand?>(nameof(CheckCommand));

    public static readonly StyledProperty<string?> CheckMessageProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(CheckMessage));

    public static readonly StyledProperty<bool> IsCheckingProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(IsChecking));

    public static readonly StyledProperty<bool> CheckPassedProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(CheckPassed));

    public static readonly StyledProperty<bool> CheckRefusedProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(CheckRefused));

    public static readonly StyledProperty<string?> NoCheckNoteProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(NoCheckNote));

    public static readonly StyledProperty<string?> TypedNameLabelProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(TypedNameLabel));

    public static readonly StyledProperty<string?> TypedNameWhyProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(TypedNameWhy));

    public static readonly StyledProperty<string?> TypedNameProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(TypedName), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> ReadyTextProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(ReadyText));

    public static readonly StyledProperty<bool> PrimaryTakesEnterProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(PrimaryTakesEnter), true);

    /// <summary>The highlights over the comment field's name in the template.</summary>
    public const string HighlightsPart = "PART_Highlights";

    /// <summary>The comment field, once the template is applied (the mention suggestions work on it).</summary>
    public TextBox? CommentBox => _comment;

    /// <summary>The tint drawn over the images named in the comment field.</summary>
    public TextHighlights? ImageHighlights { get; private set; }

    /// <summary>The tint drawn over chosen mentions in the comment field.</summary>
    public TextHighlights? CommentHighlights { get; private set; }

    private ContentPresenter? _form;
    private Button? _primary;
    private Button? _danger;

    /// <summary>A two-phase action's choices (its view model, drawn by the view the window's view map gives it), or null.</summary>
    public object? Form
    {
        get => GetValue(FormProperty);
        set => SetValue(FormProperty, value);
    }

    /// <summary>The check button's text (<c>Check (dry run)</c>); null shows no check row.</summary>
    public string? CheckText
    {
        get => GetValue(CheckTextProperty);
        set => SetValue(CheckTextProperty, value);
    }

    /// <summary>Runs the check (the dry run).</summary>
    public ICommand? CheckCommand
    {
        get => GetValue(CheckCommandProperty);
        set => SetValue(CheckCommandProperty, value);
    }

    /// <summary>The check's result in words, or null before one.</summary>
    public string? CheckMessage
    {
        get => GetValue(CheckMessageProperty);
        set => SetValue(CheckMessageProperty, value);
    }

    public bool IsChecking
    {
        get => GetValue(IsCheckingProperty);
        set => SetValue(IsCheckingProperty, value);
    }

    public bool CheckPassed
    {
        get => GetValue(CheckPassedProperty);
        set => SetValue(CheckPassedProperty, value);
    }

    public bool CheckRefused
    {
        get => GetValue(CheckRefusedProperty);
        set => SetValue(CheckRefusedProperty, value);
    }

    /// <summary>What the dialog says in the check row's place when there is no check (a stage retry has no dry run).</summary>
    public string? NoCheckNote
    {
        get => GetValue(NoCheckNoteProperty);
        set => SetValue(NoCheckNoteProperty, value);
    }

    /// <summary>The name box's label (<c>Type Prod to confirm</c>); null shows no name box.</summary>
    public string? TypedNameLabel
    {
        get => GetValue(TypedNameLabelProperty);
        set => SetValue(TypedNameLabelProperty, value);
    }

    /// <summary>One line under the name box's label that says why the name is asked for, or null.</summary>
    public string? TypedNameWhy
    {
        get => GetValue(TypedNameWhyProperty);
        set => SetValue(TypedNameWhyProperty, value);
    }

    /// <summary>What is typed in the name box (two-way).</summary>
    public string? TypedName
    {
        get => GetValue(TypedNameProperty);
        set => SetValue(TypedNameProperty, value);
    }

    /// <summary>What must happen before the primary button enables, beside the buttons; null shows nothing.</summary>
    public string? ReadyText
    {
        get => GetValue(ReadyTextProperty);
        set => SetValue(ReadyTextProperty, value);
    }

    /// <summary>
    /// Whether Enter on the focused primary button presses it (true, as for every button). False on production
    ///: Enter there does nothing; a click, or Space while it has the focus, presses it. Pseudo-class
    /// <c>:no-enter</c>.
    /// </summary>
    public bool PrimaryTakesEnter
    {
        get => GetValue(PrimaryTakesEnterProperty);
        set => SetValue(PrimaryTakesEnterProperty, value);
    }

    /// <summary>
    /// Focuses the form's first control that takes the focus (a two-phase action starts on its choice, never on Confirm), or
    /// the one the form's view gives the class <c>first</c> (one that opens again with a new button above its fields);
    /// false when there is no form or nothing in it takes the focus.
    /// </summary>
    public bool FocusFirstChoice()
    {
        var all = _form?.GetVisualDescendants().OfType<InputElement>()
            .Where(e => e.Focusable && e.IsEffectivelyEnabled && e.IsEffectivelyVisible).ToList() ?? [];
        var first = all.FirstOrDefault(e => e.Classes.Contains("first")) ?? all.FirstOrDefault();
        return first?.Focus(NavigationMethod.Tab) == true;
    }

    /// <summary>Focuses the name box; false when the dialog asks for no name.</summary>
    public bool FocusTypedName() =>
        TypedNameLabel is { Length: > 0 }
        && this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Name == "PART_TypedName")?.Focus(NavigationMethod.Tab) == true;

    public static readonly StyledProperty<bool> CanPreviewProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(CanPreview));

    public static readonly StyledProperty<bool> IsPreviewingProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(IsPreviewing), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<object?> PreviewProperty =
        AvaloniaProperty.Register<ConfirmDialog, object?>(nameof(Preview));

    private TabBarItem? _writeTab;
    private TabBarItem? _previewTab;

    public static readonly StyledProperty<string?> WarningProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(Warning));

    public static readonly StyledProperty<string?> CommentLabelProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(CommentLabel));

    public static readonly StyledProperty<string?> CommentPlaceholderProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(CommentPlaceholder));

    public static readonly StyledProperty<string?> CommentTextProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(CommentText), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> ConfirmsOnEnterProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(ConfirmsOnEnter));

    public static readonly StyledProperty<bool> IsCommentMultilineProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(IsCommentMultiline));

    private TextBox? _comment;

    static ConfirmDialog()
    {
        FormProperty.Changed.AddClassHandler<ConfirmDialog>((dialog, e) =>
        {
            dialog.PseudoClasses.Set(":form", e.NewValue is not null);
            dialog.PseudoClasses.Set(":table", e.NewValue is ITableForm);
        });
        PrimaryTakesEnterProperty.Changed.AddClassHandler<ConfirmDialog>((dialog, e) =>
        {
            dialog.PseudoClasses.Set(":no-enter", !e.GetNewValue<bool>());
            dialog.UpdateCare();
        });
        IsCommentMultilineProperty.Changed.AddClassHandler<ConfirmDialog>((dialog, e) =>
            dialog.PseudoClasses.Set(":multiline", e.GetNewValue<bool>()));
        OfferHeadingProperty.Changed.AddClassHandler<ConfirmDialog>((dialog, e) =>
            dialog.PseudoClasses.Set(":offer-box", e.NewValue is string));
        DraftNoteProperty.Changed.AddClassHandler<ConfirmDialog>((dialog, e) =>
            dialog.PseudoClasses.Set(":draft", e.NewValue is string));
        FootNoteProperty.Changed.AddClassHandler<ConfirmDialog>((dialog, e) =>
            dialog.PseudoClasses.Set(":foot-note", e.NewValue is string));
        HasDecisionProperty.Changed.AddClassHandler<ConfirmDialog>((dialog, e) =>
            dialog.PseudoClasses.Set(":decision", e.GetNewValue<bool>()));
        IsPreviewingProperty.Changed.AddClassHandler<ConfirmDialog>((dialog, _) => dialog.UpdatePreviewState());
        CanPreviewProperty.Changed.AddClassHandler<ConfirmDialog>((dialog, _) => dialog.UpdatePreviewState());
    }

    public ConfirmDialog()
    {
        ShowWriteCommand = new PreviewSwitch(this, false);
        ShowPreviewCommand = new PreviewSwitch(this, true);
        AddHandler(KeyDownEvent, OnDialogKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Whether the message has a preview: the Write and Preview tabs show.</summary>
    public bool CanPreview
    {
        get => GetValue(CanPreviewProperty);
        set => SetValue(CanPreviewProperty, value);
    }

    /// <summary>Whether <see cref="Preview"/> shows in the message box's place (two-way). Pseudo-class <c>:previewing</c>.</summary>
    public bool IsPreviewing
    {
        get => GetValue(IsPreviewingProperty);
        set => SetValue(IsPreviewingProperty, value);
    }

    /// <summary>The rendered message, shown while <see cref="IsPreviewing"/>.</summary>
    public object? Preview
    {
        get => GetValue(PreviewProperty);
        set => SetValue(PreviewProperty, value);
    }

    public static readonly StyledProperty<object?> UnderMessageProperty =
        AvaloniaProperty.Register<ConfirmDialog, object?>(nameof(UnderMessage));

    public static readonly StyledProperty<string?> FootNoteProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(FootNote));

    public static readonly StyledProperty<bool> HasDecisionProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(HasDecision));

    /// <summary>Something in <see cref="UnderMessage"/> waits for a decision: the message box is low, so both show. Pseudo-class <c>:decision</c>.</summary>
    public bool HasDecision
    {
        get => GetValue(HasDecisionProperty);
        set => SetValue(HasDecisionProperty, value);
    }

    /// <summary>What goes with a message, under its box while it is written (its images); null for nothing.</summary>
    public object? UnderMessage
    {
        get => GetValue(UnderMessageProperty);
        set => SetValue(UnderMessageProperty, value);
    }

    /// <summary>What confirming does besides (<c>Uploads 1 image</c>), in place of the line about Esc or drafts; null for nothing.</summary>
    public string? FootNote
    {
        get => GetValue(FootNoteProperty);
        set => SetValue(FootNoteProperty, value);
    }

    /// <summary>The Write tab's command.</summary>
    public ICommand ShowWriteCommand { get; }

    /// <summary>The Preview tab's command.</summary>
    public ICommand ShowPreviewCommand { get; }

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(Title));

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(Description));

    public static readonly StyledProperty<object?> DetailsProperty =
        AvaloniaProperty.Register<ConfirmDialog, object?>(nameof(Details));

    public static readonly StyledProperty<Avalonia.Controls.Templates.IDataTemplate?> DetailsTemplateProperty =
        AvaloniaProperty.Register<ConfirmDialog, Avalonia.Controls.Templates.IDataTemplate?>(nameof(DetailsTemplate));

    public static readonly StyledProperty<string?> SubjectProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(Subject));

    public static readonly StyledProperty<string?> ProjectProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(Project));

    public static readonly StyledProperty<string?> SubjectCodeProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(SubjectCode));

    public static readonly StyledProperty<string?> CommentNoteProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(CommentNote));

    public static readonly StyledProperty<string?> PrimaryTextProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(PrimaryText), "Confirm");

    public static readonly StyledProperty<string?> CancelTextProperty =
        AvaloniaProperty.Register<ConfirmDialog, string?>(nameof(CancelText), "Cancel");

    public static readonly StyledProperty<bool> IsDestructiveProperty =
        AvaloniaProperty.Register<ConfirmDialog, bool>(nameof(IsDestructive));

    public static readonly StyledProperty<ICommand?> PrimaryCommandProperty =
        AvaloniaProperty.Register<ConfirmDialog, ICommand?>(nameof(PrimaryCommand));

    public static readonly StyledProperty<ICommand?> CancelCommandProperty =
        AvaloniaProperty.Register<ConfirmDialog, ICommand?>(nameof(CancelCommand));

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    /// <summary>How <see cref="Details"/> is drawn when it is not a control of its own; null: as it is.</summary>
    public Avalonia.Controls.Templates.IDataTemplate? DetailsTemplate
    {
        get => GetValue(DetailsTemplateProperty);
        set => SetValue(DetailsTemplateProperty, value);
    }

    /// <summary>What the action is about, in plain words under the title; null shows none.</summary>
    public string? Subject
    {
        get => GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }

    /// <summary>The project the action is on, under <see cref="Subject"/>; null (the app works with one) shows none.</summary>
    public string? Project
    {
        get => GetValue(ProjectProperty);
        set => SetValue(ProjectProperty, value);
    }

    /// <summary>Code the action is about, in monospace above <see cref="Subject"/>; null shows none.</summary>
    public string? SubjectCode
    {
        get => GetValue(SubjectCodeProperty);
        set => SetValue(SubjectCodeProperty, value);
    }

    /// <summary>A line under the message box (who it mentions); null shows none.</summary>
    public string? CommentNote
    {
        get => GetValue(CommentNoteProperty);
        set => SetValue(CommentNoteProperty, value);
    }

    /// <summary>What will be sent, shown in a box under the description (often monospace text).</summary>
    public object? Details
    {
        get => GetValue(DetailsProperty);
        set => SetValue(DetailsProperty, value);
    }

    public string? PrimaryText
    {
        get => GetValue(PrimaryTextProperty);
        set => SetValue(PrimaryTextProperty, value);
    }

    public string? CancelText
    {
        get => GetValue(CancelTextProperty);
        set => SetValue(CancelTextProperty, value);
    }

    /// <summary>Shows the primary button as a danger button (abandon, delete, reject).</summary>
    public bool IsDestructive
    {
        get => GetValue(IsDestructiveProperty);
        set => SetValue(IsDestructiveProperty, value);
    }

    public ICommand? PrimaryCommand
    {
        get => GetValue(PrimaryCommandProperty);
        set => SetValue(PrimaryCommandProperty, value);
    }

    public ICommand? CancelCommand
    {
        get => GetValue(CancelCommandProperty);
        set => SetValue(CancelCommandProperty, value);
    }

    /// <summary>A warning shown prominently under the title (in the waiting tone); null shows none.</summary>
    public string? Warning
    {
        get => GetValue(WarningProperty);
        set => SetValue(WarningProperty, value);
    }

    /// <summary>The comment field's label; null shows no comment field.</summary>
    public string? CommentLabel
    {
        get => GetValue(CommentLabelProperty);
        set => SetValue(CommentLabelProperty, value);
    }

    public string? CommentPlaceholder
    {
        get => GetValue(CommentPlaceholderProperty);
        set => SetValue(CommentPlaceholderProperty, value);
    }

    /// <summary>
    /// Whether the comment field takes a message of several paragraphs (a reply): the dialog widens, the field grows with
    /// the text, Enter starts a new line and Ctrl+Enter confirms. Pseudo-class <c>:multiline</c>.
    /// </summary>
    public bool IsCommentMultiline
    {
        get => GetValue(IsCommentMultilineProperty);
        set => SetValue(IsCommentMultilineProperty, value);
    }

    /// <summary>The comment typed (two-way).</summary>
    /// <summary>
    /// Enter in a one-line field confirms (a name: Save view). Off for an action's comment, which is typed and then the
    /// button chosen.
    /// </summary>
    public bool ConfirmsOnEnter
    {
        get => GetValue(ConfirmsOnEnterProperty);
        set => SetValue(ConfirmsOnEnterProperty, value);
    }

    public string? CommentText
    {
        get => GetValue(CommentTextProperty);
        set => SetValue(CommentTextProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnApplyTemplate(e);
        _comment?.RemoveHandler(KeyDownEvent, OnCommentKeyDown);
        _comment = e.NameScope.Find<TextBox>(CommentPart);
        _comment?.AddHandler(KeyDownEvent, OnCommentKeyDown, RoutingStrategies.Tunnel);
        CommentHighlights = e.NameScope.Find<TextHighlights>(HighlightsPart);
        CommentHighlights?.Target = _comment;
        ImageHighlights = e.NameScope.Find<TextHighlights>("PART_ImageHighlights");
        ImageHighlights?.Target = _comment;
        _writeTab = e.NameScope.Find<TabBarItem>(WriteTabPart);
        _previewTab = e.NameScope.Find<TabBarItem>(PreviewTabPart);
        _form = e.NameScope.Find<ContentPresenter>(FormPart);
        _primary = e.NameScope.Find<Button>(PrimaryPart);
        _danger = e.NameScope.Find<Button>(DangerPart);
        _back = e.NameScope.Find<Button>(BackPart);
        _cancel = e.NameScope.Find<Button>(CancelPart);
        UpdatePreviewState();
        UpdateCare();
    }

    // Where Enter does not confirm, half a double click does not either.
    private void UpdateCare()
    {
        foreach (var button in new[] { _primary, _danger }.OfType<Button>())
        {
            CarefulPress.SetIsOn(button, !PrimaryTakesEnter);
        }
    }

    private void UpdatePreviewState() => PseudoClasses.Set(":previewing", CanPreview && IsPreviewing);

    /// <summary>
    /// Shows Write or Preview and keeps the keyboard in the dialog: the box takes the focus back in Write, the Preview tab
    /// takes it in Preview (the box it had is hidden), so Ctrl+Enter, Esc and the switch keep working.
    /// </summary>
    private void ShowPreview(bool preview)
    {
        if (!CanPreview)
        {
            return;
        }

        IsPreviewing = preview;
        Avalonia.Threading.Dispatcher.UIThread.Post(
            () => (preview ? (Control?)_previewTab : _comment)?.Focus(NavigationMethod.Tab),
            Avalonia.Threading.DispatcherPriority.Loaded);
    }

    // Anywhere in a message dialog: Ctrl+Shift+P switches Write and Preview, Ctrl+Enter confirms (also from the preview).
    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        // Production: Enter never presses the primary button, wherever the focus is; Space or a click does.
        if (!PrimaryTakesEnter && e.Key == Key.Enter && e.Source is Visual source
            && (IsWithin(source, _primary) || IsWithin(source, _danger)))
        {
            e.Handled = true;
            return;
        }

        // In a form's review only its confirm button sends: Ctrl+Enter from anywhere else does nothing.
        if (Form is Shared.Actions.ActionForm { ReviewText: not null, IsReviewing: true } && e.Key == Key.Enter
            && e.KeyModifiers == KeyModifiers.Control && !(e.Source is Visual at && (IsWithin(at, _primary) || IsWithin(at, _danger))))
        {
            e.Handled = true;
            return;
        }

        if (Form is Shared.Actions.ActionForm { ReviewText: not null } && e.Source is Visual typed && IsWithin(typed, _form))
        {
            // A two-step form: Ctrl+Enter anywhere in it, or Enter in a one-line box, asks for the review; Esc cancels
            // even from a box that would keep it.
            var box = typed as TextBox ?? typed.FindAncestorOfType<TextBox>();
            if (e.Key == Key.Enter && (e.KeyModifiers == KeyModifiers.Control || (e.KeyModifiers == KeyModifiers.None && box is { AcceptsReturn: false } && IsPlainBox(box))))
            {
                if (PrimaryCommand is { } review && review.CanExecute(null))
                {
                    review.Execute(null);
                }

                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && box is not null && IsPlainBox(box) && CancelCommand is { } close && close.CanExecute(null))
            {
                close.Execute(null);
                e.Handled = true;
                return;
            }
        }

        if (!IsCommentMultiline)
        {
            return;
        }

        if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control && DraftNote is not null && SaveDraftCommand is { } save)
        {
            if (save.CanExecute(null))
            {
                save.Execute(null);
            }

            e.Handled = true;
            return;
        }

        if (CanPreview && e.Key == Key.P && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            ShowPreview(!IsPreviewing);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control)
        {
            if (PrimaryCommand is { } primary && primary.CanExecute(null))
            {
                primary.Execute(null);
            }

            e.Handled = true;
        }
    }

    // In a one-line comment field, Enter types nothing and confirms nothing. In a message field Enter starts a new line
    // (Ctrl+Enter, which confirms, is the dialog's: OnDialogKeyDown). Esc cancels in both, even if the field would keep it.
    private void OnCommentKeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsCommentMultiline && e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            if (ConfirmsOnEnter && PrimaryCommand is { } primary && primary.CanExecute(null))
            {
                primary.Execute(null);
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape && CancelCommand is { } cancel && cancel.CanExecute(null))
        {
            cancel.Execute(null);
            e.Handled = true;
        }
    }

    // A box of its own, not the text part of a picker (whose Enter picks and Esc closes its list).
    private static bool IsPlainBox(TextBox box) => box.FindAncestorOfType<SearchPicker>() is null;

    private static bool IsWithin(Visual source, Visual? button) =>
        button is not null && (ReferenceEquals(source, button) || button.IsVisualAncestorOf(source));

    private sealed class PreviewSwitch(ConfirmDialog dialog, bool preview) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => dialog.ShowPreview(preview);
    }
}
