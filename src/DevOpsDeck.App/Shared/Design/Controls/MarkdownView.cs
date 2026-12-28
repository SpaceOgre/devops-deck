using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Markdown;
using MarkView.Avalonia;
using MarkView.Avalonia.Extensions;
using MarkView.Avalonia.Rendering;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// Markdown rendered natively (MarkView, no web view): pull request descriptions, and comments later. Text is
/// selectable across blocks; colours, fonts and sizes come from the tokens (<c>Shared/Design/Markdown/MarkdownTheme.axaml</c>).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>What renders is <see cref="MarkdownText.Pipeline"/>: raw HTML shows as text, never as markup.</item>
/// <item>Every image goes through <see cref="Images"/>; without one, images show their placeholder. Only absolute
/// http(s) addresses are kept (<see cref="MarkdownLinks"/>); MarkView's own loader is never used. The one exception is
/// <see cref="Bundled"/>, which only help topics set: a picture named by a plain file name
/// (<see cref="BundledPictures.IsName"/>) comes from the app's own resources, the app's own links run
/// <see cref="LinkCommand"/>, and every other link (http(s) included) is plain text.</item>
/// <item>Nothing opens by itself: a click on an http(s) link executes <see cref="LinkCommand"/> with its
/// <see cref="Uri"/>; any other link is plain text. Even an unhandled click could launch nothing, because MarkView's
/// launchable schemes are emptied.</item>
/// <item>It does not scroll: it sits in its page's scroll viewer, which scrolls the whole pane. Long texts are
/// virtualised (only the blocks near the visible part of the page are built and attached), long code lines wrap,
/// and a wide table's columns are weighted by their content (<see cref="WeightedTablesExtension"/>).</item>
/// <item><c>&lt;details&gt;</c> sections show as <see cref="MarkdownDetails"/> (closed unless written <c>open</c>; a
/// section the user opened stays open while the text is the same), mentions as <see cref="MentionChip"/>s once
/// <see cref="Mentions"/> knows them (a click runs <see cref="MentionCommand"/>), else as written; person mentions
/// (<c>@&lt;GUID&gt;</c>) as <see cref="PersonMention"/>s, the person or <c>@unknown user</c>, never the raw id.</item>
/// <item>Copied text never holds the invisible break opportunities of long paths (<see cref="PathBreaksExtension"/>).</item>
/// <item>Fenced code blocks in a known language (<see cref="CodeLanguages"/>) get syntax colours: the blocks are
/// tokenised off the UI thread (<see cref="CodeColours"/>) and shown plain until then; once they are, a view that showed a
/// block plain renders again, once. A block over <see cref="CodeTokenizer.MaxLines"/> lines or
/// <see cref="CodeTokenizer.MaxChars"/> characters stays plain.</item>
/// <item>A Mermaid diagram is drawn (<c>Shared/Design/Diagrams</c>), or shows as its text with the reason.</item>
/// <item>A text that makes the renderer throw shows as plain selectable text with a short muted note
/// (<see cref="IsFallback"/>).</item>
/// </list>
/// </remarks>
[TemplatePart(ViewerPart, typeof(MarkdownViewer))]
public partial class MarkdownView : TemplatedControl, IMarkdownRenderHost
{
    public const string ViewerPart = "PART_Viewer";

    /// <summary>The note under a text shown as plain text because it could not be rendered.</summary>
    public const string FallbackNote = "Shown as plain text: this Markdown could not be rendered.";

    public static readonly StyledProperty<string?> MarkdownProperty =
        AvaloniaProperty.Register<MarkdownView, string?>(nameof(Markdown));

    public static readonly StyledProperty<IMarkdownImages?> ImagesProperty =
        AvaloniaProperty.Register<MarkdownView, IMarkdownImages?>(nameof(Images));

    public static readonly StyledProperty<IMarkdownAddresses?> AddressesProperty =
        AvaloniaProperty.Register<MarkdownView, IMarkdownAddresses?>(nameof(Addresses));

    public static readonly StyledProperty<ICommand?> LinkCommandProperty =
        AvaloniaProperty.Register<MarkdownView, ICommand?>(nameof(LinkCommand));

    public static readonly StyledProperty<IBundledMarkdown?> BundledProperty =
        AvaloniaProperty.Register<MarkdownView, IBundledMarkdown?>(nameof(Bundled));

    public static readonly StyledProperty<ICommand?> LinkBrowserCommandProperty =
        AvaloniaProperty.Register<MarkdownView, ICommand?>(nameof(LinkBrowserCommand));

    public static readonly StyledProperty<IMarkdownMentions?> MentionsProperty =
        AvaloniaProperty.Register<MarkdownView, IMarkdownMentions?>(nameof(Mentions));

    public static readonly StyledProperty<ICommand?> MentionCommandProperty =
        AvaloniaProperty.Register<MarkdownView, ICommand?>(nameof(MentionCommand));

    public static readonly StyledProperty<ICommand?> MentionBrowserCommandProperty =
        AvaloniaProperty.Register<MarkdownView, ICommand?>(nameof(MentionBrowserCommand));

    public static readonly DirectProperty<MarkdownView, bool> IsFallbackProperty =
        AvaloniaProperty.RegisterDirect<MarkdownView, bool>(nameof(IsFallback), o => o.IsFallback);

    public static readonly DirectProperty<MarkdownView, bool> IsRenderedProperty =
        AvaloniaProperty.RegisterDirect<MarkdownView, bool>(nameof(IsRendered), o => o.IsRendered);

    // One MarkView resolver per image loader, so MarkView's image cache (keyed by resolver) is shared by every view
    // that shows the same connection's images.
    private static readonly ConditionalWeakTable<IMarkdownImages, ImagesResolver> _resolvers = [];
    private static readonly ImagesResolver _noImages = new(null);

    private readonly Dictionary<int, bool> _openDetails = [];
    private readonly CodeHighlighter _codeHighlighter;

    // One brush for each colour the text asks for, recoloured in place when the theme changes.
    private readonly Dictionary<HexColour, SolidColorBrush> _textBrushes = [];
    private MarkdownViewer? _viewer;
    private bool _isFallback;

    // The code colours job of the text shown, the text it was started for, and the text rendered again for colours.
    private CancellationTokenSource? _colouring;
    private string? _colouringText;
    private string? _colouredAgain;
    private bool _codeMissed;

    private bool _browserGesture;

    public MarkdownView()
    {
        _codeHighlighter = new CodeHighlighter(() => Tokenizer, () => _codeMissed = true);
        ActualThemeVariantChanged += (_, _) => RecolourText();

        // Whether a click on a link is the browser gesture (Ctrl, Cmd on macOS): MarkView's LinkClicked does not say.
        AddHandler(PointerPressedEvent, OnPointerForLink, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnPointerForLink, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    static MarkdownView()
    {
        // A second guard behind LinkClicked's Handled: MarkView launches only these schemes by itself, so with none
        // it can never open anything, even if a click were not handled.
        MarkdownViewerDefaults.LaunchableLinkSchemes.Clear();
    }

    /// <summary>
    /// Set by <c>--screenshot</c> before any view is built: the window is rendered to a bitmap, so every block and
    /// image is built and loaded at once instead of as it comes near the visible area (MarkView's lazy rendering and
    /// virtualisation would leave everything below the first screen empty in a full-height image).
    /// </summary>
    public static bool BuildsEverything { get; set; }

    /// <summary>Where code colours come from; a test gives one of its own.</summary>
    internal CodeTokenizer Tokenizer { get; init; } = CodeTokenizer.Shared;

    /// <summary>The code colours job of the text shown, if any (tests await it).</summary>
    internal Task? Colouring { get; private set; }

    /// <summary>What turns the text into what MarkView renders; a test replaces it with one that throws.</summary>
    internal Func<string?, string> Prepare { get; init; } = MarkdownText.Prepare;

    /// <summary>Draws parts of a text in its own way, over this view's renderers: the phone app's links. The desktop has none.</summary>
    internal IMarkViewExtension? Own { get; init; }

    /// <summary>The Markdown text.</summary>
    public string? Markdown
    {
        get => GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    /// <summary>Loads the text's images; none: every image shows its placeholder.</summary>
    public IMarkdownImages? Images
    {
        get => GetValue(ImagesProperty);
        set => SetValue(ImagesProperty, value);
    }

    /// <summary>
    /// What the text's own addresses mean, for a text whose links and pictures are written relative to where it lies (a
    /// wiki page): each is turned into a web address before the rules for web addresses are asked. Set before
    /// <see cref="Markdown"/>. Null (the default): only absolute addresses are kept.
    /// </summary>
    public IMarkdownAddresses? Addresses
    {
        get => GetValue(AddressesProperty);
        set => SetValue(AddressesProperty, value);
    }

    /// <summary>
    /// The app's own content, for a text the app ships (help topics) and never for text from Azure DevOps: an image whose
    /// address is a bundled picture's plain name (<c>deploy-dialog.png</c>, <see cref="BundledPictures.IsName"/>) is read
    /// from it, and a link it calls its own (<c>help:team-profile</c>) stays a link that runs <see cref="LinkCommand"/>.
    /// Null (the default, and every view of Azure DevOps text): neither exists, as before.
    /// </summary>
    public IBundledMarkdown? Bundled
    {
        get => GetValue(BundledProperty);
        set => SetValue(BundledProperty, value);
    }

    /// <summary>Executed with the link's <see cref="Uri"/> when an http(s) link is clicked.</summary>
    public ICommand? LinkCommand
    {
        get => GetValue(LinkCommandProperty);
        set => SetValue(LinkCommandProperty, value);
    }

    /// <summary>
    /// Executed with the link's <see cref="Uri"/> (an absolute http(s) address) when a link is Ctrl+clicked (Cmd+click on
    /// macOS): the browser gesture; null: such a click runs <see cref="LinkCommand"/>.
    /// </summary>
    public ICommand? LinkBrowserCommand
    {
        get => GetValue(LinkBrowserCommandProperty);
        set => SetValue(LinkBrowserCommandProperty, value);
    }

    /// <summary>What the text's mentions name; none: every mention stays as written.</summary>
    public IMarkdownMentions? Mentions
    {
        get => GetValue(MentionsProperty);
        set => SetValue(MentionsProperty, value);
    }

    /// <summary>Executed with the <see cref="MarkdownMention"/> when a mention's chip is clicked.</summary>
    public ICommand? MentionCommand
    {
        get => GetValue(MentionCommandProperty);
        set => SetValue(MentionCommandProperty, value);
    }

    /// <summary>
    /// Executed with the <see cref="MarkdownMention"/> when a mention's chip is Ctrl+clicked (Cmd+click on macOS): the
    /// browser gesture; null: such a click runs <see cref="MentionCommand"/>.
    /// </summary>
    public ICommand? MentionBrowserCommand
    {
        get => GetValue(MentionBrowserCommandProperty);
        set => SetValue(MentionBrowserCommandProperty, value);
    }

    /// <summary>
    /// Whether some of the rendered text is selected: Ctrl+C then copies it (<c>ListKeyboard</c> leaves the key to the
    /// viewer) instead of the selected row's id.
    /// </summary>
    public bool HasTextSelection => _viewer?.HasSelection == true;

    /// <summary>Called before the text's width changes, what keeps the place read when called after it (<see cref="HeadingScroll.KeepPlace"/>).</summary>
    public Action KeepPlace() => _viewer is { } viewer ? HeadingScroll.KeepPlace(viewer) : static () => { };

    /// <summary>Scrolls the pane the text is in to its heading at <paramref name="index"/>, counted from the first.</summary>
    public void ScrollToHeading(int index)
    {
        if (_viewer is { } viewer)
        {
            HeadingScroll.To(viewer, index);
        }
    }

    /// <summary>
    /// The words of the last heading that begins at or above the top of <paramref name="pane"/>, which the text is in; null
    /// before the first.
    /// </summary>
    public string? HeadingAt(ScrollViewer pane) => _viewer is { } viewer ? HeadingScroll.At(viewer, pane) : null;

    /// <summary>Draws the same text once more, so its pictures are asked for again: <see cref="Images"/> loads them anew.</summary>
    public void RenderAgain()
    {
        if (_viewer is not null && !IsFallback)
        {
            _viewer.Markdown = string.Empty;
            Render();
        }
    }

    /// <summary>Copies the selected text, as the viewer's own Ctrl+C does (path break marks taken out).</summary>
    public Task CopySelectionAsync() => _viewer?.CopyToClipboardAsync() ?? Task.CompletedTask;

    /// <summary>The text could not be rendered and shows as plain text with <see cref="FallbackNote"/>.</summary>
    public bool IsFallback
    {
        get => _isFallback;
        private set
        {
            var wasRendered = IsRendered;
            SetAndRaise(IsFallbackProperty, ref _isFallback, value);
            RaisePropertyChanged(IsRenderedProperty, wasRendered, IsRendered);
        }
    }

    /// <summary>The text is rendered as Markdown (not <see cref="IsFallback"/>).</summary>
    public bool IsRendered => !_isFallback;

    // Draws Mermaid diagrams (Shared/Design/Diagrams).
    partial void AddDiagrams(MarkdownViewer viewer);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnApplyTemplate(e);
        if (_viewer is not null)
        {
            _viewer.LinkClicked -= OnLinkClicked;
            _viewer.CopyingToClipboard -= OnCopying;
        }

        _viewer = e.NameScope.Find<MarkdownViewer>(ViewerPart);
        if (_viewer is null)
        {
            return;
        }

        _viewer.Pipeline = MarkdownText.Pipeline;
        _viewer.UrlTransform = Transform;
        _viewer.ResourceResolver = ResolverFor(Images, Bundled);
        _viewer.WrapCodeBlockLines = true;
        _viewer.IsVirtualizationEnabled = !BuildsEverything;
        _viewer.IsLazyRenderingEnabled = !BuildsEverything;
        _viewer.IsImageZoomEnabled = false;

        // A GIF or WebP with frames stays a still picture: nothing in a text moves by itself.
        _viewer.IsImageAnimationEnabled = false;
        _viewer.ShowCodeBlockLanguage = true;
        _viewer.Extensions.Add(new WeightedTablesExtension());
        _viewer.Extensions.Add(new MarkdownRenderersExtension(this));
        _viewer.Extensions.Add(new CodeColoursExtension(_codeHighlighter));
        AddDiagrams(_viewer);
        if (Own is { } own)
        {
            _viewer.Extensions.Add(own);
        }

        _viewer.LinkClicked += OnLinkClicked;
        _viewer.CopyingToClipboard += OnCopying;
        Render();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == MarkdownProperty)
        {
            _openDetails.Clear();
            _textBrushes.Clear();
            Render();
        }
        else if (change.Property == MentionsProperty)
        {
            if (change.GetOldValue<IMarkdownMentions?>() is { } old)
            {
                old.Changed -= OnMentionsChanged;
            }

            if (change.GetNewValue<IMarkdownMentions?>() is { } mentions && IsAttachedToLogicalTree())
            {
                mentions.Changed += OnMentionsChanged;
            }

            RenderAgainForMentions();
        }
        else if (change.Property == MentionCommandProperty || change.Property == MentionBrowserCommandProperty)
        {
            RenderAgainForMentions();
        }
        else if (change.Property == ImagesProperty && _viewer is not null)
        {
            _viewer.ResourceResolver = ResolverFor(Images, Bundled);
        }
        else if (change.Property == BundledProperty && _viewer is not null)
        {
            _viewer.ResourceResolver = ResolverFor(Images, Bundled);
            Render();
        }
    }

    protected override void OnAttachedToLogicalTree(Avalonia.LogicalTree.LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        if (Mentions is { } mentions)
        {
            mentions.Changed -= OnMentionsChanged;
            mentions.Changed += OnMentionsChanged;
            RenderAgainForMentions();
        }

        // A job stopped when the view was taken away starts again.
        if (_viewer is not null && !IsFallback && _colouring is null && _colouringText is { } text)
        {
            StartColouring(text);
        }
    }

    protected override void OnDetachedFromLogicalTree(Avalonia.LogicalTree.LogicalTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromLogicalTree(e);
        Mentions?.Changed -= OnMentionsChanged;
        StopColouring();
    }

    IBrush IMarkdownRenderHost.TextBrush(HexColour colour)
    {
        if (!_textBrushes.TryGetValue(colour, out var brush))
        {
            _textBrushes[colour] = brush = new SolidColorBrush(Shown(colour, TextSurfaces()));
        }

        return brush;
    }

    private void RecolourText()
    {
        var surfaces = TextSurfaces();
        foreach (var (colour, brush) in _textBrushes)
        {
            brush.Color = Shown(colour, surfaces);
        }
    }

    // The colour as written when the tokens cannot be read (a view without the app's resources).
    private static Color Shown(HexColour colour, IReadOnlyList<HexColour> surfaces)
    {
        var shown = IconColour.Readable(colour, surfaces, Contrast.MinimumText) ?? colour;
        return Color.FromRgb(shown.R, shown.G, shown.B);
    }

    private List<HexColour> TextSurfaces()
    {
        List<HexColour> surfaces = [];
        foreach (var key in Contrast.TextSurfaces)
        {
            if (Application.Current?.TryGetResource(key, ActualThemeVariant, out var value) == true && value is ISolidColorBrush { Color: var c })
            {
                surfaces.Add(new HexColour(c.R, c.G, c.B));
            }
        }

        return surfaces;
    }

    bool IMarkdownRenderHost.IsDetailsOpen(int start, bool startsOpen) => _openDetails.GetValueOrDefault(start, startsOpen);

    void IMarkdownRenderHost.DetailsToggled(int start, bool isOpen) => _openDetails[start] = isOpen;

    private bool IsAttachedToLogicalTree() => ((Avalonia.LogicalTree.ILogical)this).IsAttachedToLogicalTree;

    private void OnMentionsChanged(object? sender, EventArgs e) => RenderAgainForMentions();

    // Mentions are decided while rendering, so a text that has some renders again when their answers change (an empty
    // text first: MarkView renders nothing for the same text). Both happen before the next layout, so the page's scroll
    // position does not see the empty one. A section the user opened stays open.
    private void RenderAgainForMentions()
    {
        if (MarkdownMentions.MayHaveMentions(Markdown))
        {
            RenderAgain();
        }
    }

    private void Render()
    {
        if (_viewer is null)
        {
            return;
        }

        StopColouring();
        _codeMissed = false;
        try
        {
            var prepared = Prepare(Markdown);
            _viewer.Markdown = prepared;
            IsFallback = false;
            _colouringText = CodeColours.MayHaveCode(prepared) ? prepared : null;
            if (_colouringText is { } text && IsAttachedToLogicalTree())
            {
                StartColouring(text);
            }
        }
#pragma warning disable CA1031 // Any failure of the parser or renderer shows the text as plain text instead.
        catch (Exception)
#pragma warning restore CA1031
        {
            _viewer.Markdown = string.Empty;
            _colouringText = null;
            IsFallback = true;
        }
    }

    private void StartColouring(string text)
    {
        var colouring = new CancellationTokenSource();
        _colouring = colouring;
        Colouring = ColourAsync(text, colouring);
    }

    private void StopColouring()
    {
        _colouring?.Cancel();
        _colouring?.Dispose();
        _colouring = null;
    }

    // Tokenises the text's code blocks off the UI thread, then renders the text again if a block was shown plain for
    // want of them (once per text, so a block that can never be coloured does not render it again and again).
    private async Task ColourAsync(string text, CancellationTokenSource colouring)
    {
        int colourable;
        try
        {
            colourable = await CodeColours.PrepareAsync(text, Tokenizer, colouring.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!ReferenceEquals(_colouring, colouring))
        {
            return;
        }

        _colouring = null;
        colouring.Dispose();
        if (colourable == 0 || !_codeMissed || _viewer is null || IsFallback || _colouredAgain == text)
        {
            return;
        }

        // The same as for mentions: an empty text first, as MarkView renders nothing for the same text.
        _colouredAgain = text;
        _codeMissed = false;
        _viewer.Markdown = string.Empty;
        _viewer.Markdown = text;
    }

    // The break opportunities of long paths are for layout only: a copied path is the path.
    private static void OnCopying(object? sender, CopyingToClipboardEventArgs e)
    {
        e.Text = PathBreaksExtension.Strip(e.Text);
        if (e.Html is { } html)
        {
            e.Html = PathBreaksExtension.Strip(html);
        }
    }

    private void OnLinkClicked(object? sender, LinkClickedEventArgs e)
    {
        // Always handled: MarkView never launches anything itself. Only an http(s) address reaches the command, and with
        // Bundled (help topics) only the app's own links (an http(s) link is plain text there, so it never gets here).
        e.Handled = true;
        if (MarkdownLinks.ToWeb(e.Url) is { } uri)
        {
            Run(_browserGesture && LinkBrowserCommand is { } browser ? browser : LinkCommand, uri);
        }
        else if (MarkdownLinks.AppLink(e.Url, Bundled) is { } app)
        {
            Run(LinkCommand, app);
        }
    }

    private void OnPointerForLink(object? sender, PointerEventArgs e) => _browserGesture = LinkButton.IsBrowserModifier(e.KeyModifiers);

    /// <summary>
    /// Runs <paramref name="command"/> with the link's <see cref="Uri"/>. A command typed for another parameter (a
    /// RelayCommand&lt;string&gt; throws <see cref="ArgumentException"/> from CanExecute) opens nothing rather than end the app.
    /// </summary>
    internal static void Run(ICommand? command, Uri uri)
    {
        if (command is not null && TakesUri(command, uri))
        {
            command.Execute(uri);
        }
    }

    private static bool TakesUri(ICommand command, Uri uri)
    {
        try
        {
            return command.CanExecute(uri);
        }
        catch (ArgumentException)
        {
            // A command typed for another parameter: nothing opens. The panes' tests click a link in every view.
            return false;
        }
    }

    private static IResourceResolver ResolverFor(IMarkdownImages? images, IBundledMarkdown? bundled) =>
        bundled is not null ? new BundledResolver(bundled, images)
        : images is null ? _noImages : _resolvers.GetValue(images, static i => new ImagesResolver(i));

    // What a link or image address becomes (MarkdownLinks.Transform: http(s) only; with Bundled, bundled pictures by name
    // and the app's own links only).
    private string? Transform(string url, MarkdownUrlKind kind)
    {
        var isImage = kind == MarkdownUrlKind.Image;
        return MarkdownLinks.Transform(Bundled is null && Addresses?.Resolve(url, isImage) is { } resolved ? resolved : url, isImage, Bundled);
    }

    /// <summary>
    /// MarkView's resolver over <see cref="IMarkdownImages"/>. It never returns null (which would hand the address
    /// back to MarkView's own HTTP client) and refuses anything but http(s).
    /// </summary>
    private sealed class ImagesResolver(IMarkdownImages? images) : IResourceResolver
    {
        public async Task<Stream?> OpenAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (!MarkdownLinks.IsWeb(uri))
            {
                throw new NotSupportedException("Only http(s) images are loaded.");
            }

            if (images is null)
            {
                throw new NotSupportedException("This view loads no images.");
            }

            return await MarkdownImageLoads.TrackAsync(() => images.OpenAsync(uri, cancellationToken));
        }
    }

    /// <summary>
    /// The resolver of a help topic (<see cref="Bundled"/>): a bundled picture's address reads the picture from the app's
    /// resources; any other address goes as without it (http(s) through <see cref="Images"/>, if any; nothing else). Never
    /// returns null.
    /// </summary>
    private sealed class BundledResolver(IBundledMarkdown bundled, IMarkdownImages? images) : IResourceResolver
    {
        public async Task<Stream?> OpenAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (BundledPictures.NameOf(uri) is not { } name)
            {
                return await ResolverFor(images, null).OpenAsync(uri, cancellationToken);
            }

            return await MarkdownImageLoads.TrackAsync(() =>
                Task.FromResult(bundled.OpenPicture(name) ?? throw new FileNotFoundException("The app has no help picture by that name.")));
        }
    }
}
