using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>Said over the text: a failed save, or what is to know before writing on.</summary>
/// <param name="Title">In short.</param>
/// <param name="Detail">The rest.</param>
/// <param name="OffersBrowser">Whether the page can be opened in the browser beside it.</param>
public sealed record WikiEditorNote(string Title, string Detail, bool OffersBrowser = false);

/// <summary>
/// A wiki page being written: its text, kept on this computer at every change, and how it will look. It sends nothing; saving is
/// <see cref="WikiEditing"/>'s. Holds no Avalonia type.
/// </summary>
public sealed partial class WikiEditor : ObservableObject, IDisposable
{
    /// <summary>The most a text may take as it is sent: over it the app could not read the page again (<c>WikiClient</c> reads 4 MB of JSON).</summary>
    public const int MaxBytes = 1_500_000;

    private const string NotKeptText = "Your text cannot be written to the disk now. It is still here: save it, or copy it before you close the app.";
    private const string KeptText = "Not saved. Kept on this computer as you write.";

    /// <summary>How long typing pauses before the text is drawn again.</summary>
    public static readonly TimeSpan DrawAfter = TimeSpan.FromMilliseconds(250);

    private readonly WikiEditing _owner;
    private readonly AppServices _services;
    private readonly ConnectionWikiDrafts _drafts;
    private readonly IDisposable _held;
    private readonly string _web;
    private readonly HashSet<string> _savedPictures = [];
    private WikiDraft _draft;
    private WikiDraft? _kept;
    private IReadOnlyList<WikiHeading> _headings = [];
    private readonly bool _isStarting = true;
    private bool _isRestoring = true;

    // The pictures that could not be read back: the text still has them, and the next time it is opened they may read.
    private IReadOnlyList<string> _unread = [];
    private Task _forgetting = Task.CompletedTask;
    private bool _isClosed;
    private int _keeping;
    private bool _isAsideSaid;
    private TaskCompletionSource _drawNow = new();

    /// <param name="owner">Saves and closes it.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="place">The wiki.</param>
    /// <param name="draft">The text to start with, and what it is written from.</param>
    /// <param name="subPages">The pages below it, for its list of them.</param>
    /// <param name="mentions">What the page names, as far as it was read.</param>
    /// <param name="held">Keeps another window from writing in the same page; let go when this one is done.</param>
    internal WikiEditor(
        WikiEditing owner, AppServices services, WikiPlace place, WikiDraft draft, IReadOnlyList<WikiPageRef> subPages, IMarkdownMentions? mentions, IDisposable held)
    {
        _owner = owner;
        _services = services;
        _held = held;
        _draft = draft;
        Place = place;
        Page = new WikiPageRef(draft.Page.Path, null, subPages.Count > 0);
        Mentions = mentions;
        SubPages = subPages;
        _drafts = services.WikiDrafts.For(owner.Connection.CacheKey);
        _kept = _drafts.Find(draft.Page);
        KeepProblem = _drafts.IsUnwritten(draft.Page) ? NotKeptText : null;
        _isAsideSaid = _drafts.AsideOf(draft.Page) is not null;
        var connection = owner.Connection;
        _web = new WikiShown(place, Page).WebAddress(connection).AbsoluteUri;
        OpenLinkCommand = new AsyncRelayCommand<Uri?>(OpenLinkAsync);
        var pages = WikiPages.For(connection, services.Sync.Time);
        Images = new TextImages(
            ImageTarget.ForWiki(connection, place.Wiki.Id, place.Wiki.RepositoryId, place.Wiki.MappedPath, place.Branch, "this page"),
            ImageWords.WikiPage,
            () => Text,
            text => Text = text)
        { Pick = services.Actions.Imaging.Pick };
        Preview = new WikiPreview(
            Images.Preview,
            new WikiLinks(connection, place, Page, path => pages.HasPage(place, path)),
            new WikiPictures(connection, place, new DescriptionImages(connection.Http, services.AnonymousHttp, services.Time)));
        Text = draft.Text;
        _isStarting = false;
        Images.Changed += OnImagesChanged;
        Restored = RestoreAsync();
        Draw(isFirst: true);
    }

    /// <summary>Saves it, and says why it did not.</summary>
    public WikiEditing Owner => _owner;

    public WikiPlace Place { get; }

    public WikiPageRef Page { get; }

    public IReadOnlyList<WikiPageRef> SubPages { get; }

    public IMarkdownMentions? Mentions { get; }

    public string Title => Page.Title;

    /// <summary>The pages above it, else the wiki.</summary>
    public string Where => Page.Above is { Count: > 0 } above ? string.Join(" / ", above) : Place.Name;

    public bool IsNew => _draft.IsNew;

    /// <summary>What was written, with what it was written from.</summary>
    internal WikiDraft Draft => _draft with { Text = Text };

    /// <summary>The text, as the box has it.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>The pictures added to it.</summary>
    public TextImages Images { get; }

    /// <summary>The names of pictures kept with the text that could not be read.</summary>
    internal IReadOnlyList<string> Unread => [.. _unread.Where(n => Text.Contains(n, StringComparison.Ordinal) && Images.Rows.All(r => r.Name != n))];

    /// <summary>What its addresses mean, and its pictures, in the preview.</summary>
    public WikiPreview Preview { get; }

    /// <summary>The text for the Markdown view.</summary>
    [ObservableProperty]
    public partial string? Markdown { get; private set; }

    /// <summary>Whether the text or how it looks is shown where there is room for one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWriting))]
    public partial bool IsPreviewing { get; set; }

    public bool IsWriting => !IsPreviewing;

    /// <summary>What a failed save says, or what is to know first; null: nothing.</summary>
    [ObservableProperty]
    public partial WikiEditorNote? Note { get; internal set; }

    /// <summary>Why the text could not be kept on this computer; null while it is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial string? KeepProblem { get; private set; }

    /// <summary>Whether there is something a save would send.</summary>
    public bool IsChanged => IsNew ? !string.IsNullOrWhiteSpace(Text) : !WikiContent.AreSame(Text, _draft.Base);

    /// <summary>Whether there is a text here that the wiki does not have.</summary>
    public bool IsUnsaved => IsChanged || _kept is not null;

    /// <summary>The page on the web, for a diagram that is not drawn.</summary>
    public string WebAddress => _web;

    /// <summary>A link in how it will look: a heading of the page is scrolled to, everything else opens in the browser, and the text stays open.</summary>
    public IAsyncRelayCommand<Uri?> OpenLinkCommand { get; }

    /// <summary>A heading, by its place in the text, is to be scrolled to.</summary>
    public event EventHandler<int>? GoToHeading;

    private Task OpenLinkAsync(Uri? uri)
    {
        if (WikiAddress.Read(_owner.Connection, uri) is { Anchor: { } anchor } link && link.IsPage(Place, Page.Path))
        {
            if (WikiHeadings.IndexOf(_headings, anchor) is { } index)
            {
                GoToHeading?.Invoke(this, index);
            }

            return Task.CompletedTask;
        }

        // A new page has no address to open before it is saved.
        return MarkdownLinks.IsWeb(uri) && !(IsNew && uri!.AbsoluteUri == _web) ? _services.Launcher.OpenAsync(uri!) : Task.CompletedTask;
    }

    /// <summary>The lines written since the page was opened; none in a new page, which is all new.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<(int Start, int Length)> ChangedRanges { get; private set; } = [];

    /// <summary>The line under the title.</summary>
    public string StateText => KeepProblem is not null ? "Not saved, and not kept on this computer."
        : IsUnsaved ? KeptText
        : IsNew ? "A new page. Nothing is sent until you save it."
        : "As it is in the wiki.";

    /// <summary>Why it cannot be saved as it is, or null.</summary>
    public string? Problem =>
        !IsChanged ? IsNew ? "Write something first." : "Nothing is changed."
        : Images.Problem
        ?? (System.Text.Encoding.UTF8.GetByteCount(Text) > MaxBytes ? "The text is too long to be saved from here. Make it shorter, or put a part of it on another page." : null);

    /// <summary>Draws the text.</summary>
    public SelectionLoad DrawLoad { get; } = new();

    /// <summary>Completes once the pictures kept with the text are there again.</summary>
    internal Task Restored { get; }

    /// <summary>Completes once the last change is on disk, or cannot be written.</summary>
    internal Task Kept { get; private set; } = Task.CompletedTask;

    /// <summary>Completes once a closed editor's last text is on disk and its page is free to be opened.</summary>
    internal Task Released { get; private set; } = Task.CompletedTask;

    /// <summary>Completes when nothing is being read or written, whatever was typed while this waited: until the next await <see cref="Draft"/> is all there is.</summary>
    internal async Task WhenKeptAsync()
    {
        await Restored;
        while (!Images.WhenAddedAsync.IsCompleted || !Kept.IsCompleted)
        {
            await Images.WhenAddedAsync;
            await Kept;
        }
    }

    /// <summary>Starts what the palette or a key names; false when it is not the editor's.</summary>
    public bool StartAction(string name)
    {
        IRelayCommand? command = WikiActions.Save.Is(name) ? SaveCommand
            : WikiActions.SeeChanges.Is(name) ? SeeChangesCommand
            : WikiActions.Close.Is(name) ? CloseCommand
            : null;
        if (command?.CanExecute(null) != true)
        {
            return false;
        }

        command.Execute(null);
        return true;
    }

    [RelayCommand]
    private Task SaveAsync() => _owner.SaveAsync();

    [RelayCommand]
    private Task SeeChangesAsync() => _owner.SeeChangesAsync();

    [RelayCommand]
    private void Close() => _owner.Leave();

    [RelayCommand]
    private Task OpenInBrowserAsync() => _owner.OpenInBrowserAsync(Place, Page);

    [RelayCommand]
    private void ShowWrite() => IsPreviewing = false;

    [RelayCommand]
    private void ShowPreview() => IsPreviewing = true;

    partial void OnTextChanged(string value)
    {
        if (value is null)
        {
            Text = string.Empty; // what a box says when all of it is deleted
            return;
        }

        if (_isStarting || _isClosed)
        {
            return;
        }

        Images.TextChanged();
        Draw(isFirst: false);
    }

    // Every change of the text comes here too, through the images.
    private void OnImagesChanged(object? sender, EventArgs e)
    {
        Keep();
        Tell();
    }

    private void Tell()
    {
        OnPropertyChanged(nameof(IsChanged));
        OnPropertyChanged(nameof(IsUnsaved));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(Problem));
    }

    /// <summary>Puts the text on disk, or takes it away when it is the page's own again.</summary>
    private void Keep()
    {
        if (_isClosed)
        {
            return;
        }

        if (!_isRestoring && !IsChanged && Images.Rows.Count == 0 && _draft.Sent is null)
        {
            _keeping++;
            KeepProblem = null;
            _savedPictures.Clear();
            if (_kept is not null)
            {
                _kept = null;
                Kept = _forgetting = _drafts.ForgetAsync(_draft.Page);
            }

            return;
        }

        // While its pictures are read back the text has every one it had.
        var others = _isRestoring ? _draft.Pictures : Unread;
        List<string> rows = [.. Images.Rows.Where(r => r.Address is null).Select(r => r.Name)];
        _draft = _draft with { Text = Text, Pictures = [.. rows, .. others.Except(rows)] };
        if (KeepProblem is null && _kept is { } kept && IsSame(kept, _draft))
        {
            return;
        }

        _kept = _draft = _draft with { At = _services.Time.GetUtcNow() };
        Kept = KeepAsync(_draft, ++_keeping);
    }

    private static bool IsSame(WikiDraft a, WikiDraft b) =>
        a.Pictures.SequenceEqual(b.Pictures) && a with { Pictures = [], At = default } == b with { Pictures = [], At = default };

    private async Task KeepAsync(WikiDraft draft, int number)
    {
        // What is taken away goes first: it would take this one's pictures with it.
        await _forgetting;

        // A picture first: a text on disk never names one that is not there.
        var problem = await SavePicturesAsync(draft);
        if (number != _keeping)
        {
            // Another change came: that one is kept, with what this one had.
            return;
        }

        var isWritten = await _drafts.KeepAsync(draft);
        if (number == _keeping)
        {
            KeepProblem = isWritten && problem is null ? null
                : problem ?? NotKeptText;
        }

        if (!_isAsideSaid && _drafts.AsideOf(draft.Page) is { } aside)
        {
            _isAsideSaid = true;
            Note = WikiOpening.WithProblem(Note, aside);
        }
    }

    private async Task<string?> SavePicturesAsync(WikiDraft draft)
    {
        foreach (var row in Images.Rows.Where(r => draft.Pictures.Contains(r.Name) && !_savedPictures.Contains(r.Name)).ToList())
        {
            try
            {
                await Task.Run(() => _drafts.SavePicture(draft.Page, row.Name, row.Image.Content));
                _savedPictures.Add(row.Name);
            }
            catch (DraftsNotSavedException)
            {
                return $"{row.Name} cannot be written to the disk now. It is still here: save the page before you close the app.";
            }
        }

        return null;
    }

    private async Task RestoreAsync()
    {
        if (_draft.Pictures.Count > 0)
        {
            var page = _draft.Page;
            var names = _draft.Pictures;
            var kept = await Task.Run(() => names.Select(n => (n, _drafts.ReadPicture(page, n))).ToList());
            _savedPictures.UnionWith(kept.Where(k => k.Item2 is not null && !_drafts.IsUnwritten(page, k.n)).Select(k => k.n));
            await Images.RestoreAsync([.. kept.Where(k => k.Item2 is not null).Select(k => (k.n, k.Item2!))]);
            _unread = [.. names.Except(Images.Rows.Select(r => r.Name))];
        }

        _isRestoring = false;
        Images.TextChanged();
        if (Images.Rows.Count > 0)
        {
            Draw(isFirst: false);
        }
    }

    private void Draw(bool isFirst)
    {
        var now = _drawNow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        DrawLoad.StartQuiet(
        async ct =>
        {
            if (!isFirst)
            {
                await await Task.WhenAny(Task.Delay(DrawAfter, _services.Time, ct), now.Task);
            }

            var (raw, before) = (Text, IsNew ? null : _draft.Base);
            return await Task.Run(() => (WikiText.Of(_owner.Connection, Place, new WikiPageRead(Page, null, WikiContent.ToType(raw), SubPages, default)), before is null ? [] : RangesOf(before, raw)), ct);
        },
        drawn => (_headings, Markdown, ChangedRanges) = (drawn.Item1.Headings, drawn.Item1.Markdown, drawn.Item2),
        "Could not draw the text");
    }

    // The new lines, as they stand in the box: neighbours are one range.
    internal static IReadOnlyList<(int Start, int Length)> RangesOf(string before, string text)
    {
        var was = WikiContent.ToType(before);
        List<(int Start, int Length)> ranges = [];
        var at = 0;
        foreach (var part in LineMerge.Of(was, WikiContent.ToType(text), was).Parts)
        {
            var start = at;
            foreach (var _ in part.Mine)
            {
                at = NextLine(text, at);
            }

            if (part.IsMine && at > start)
            {
                ranges.Add((start, Math.Min(at, text.Length) - start));
            }
        }

        return ranges;
    }

    // Where the line after the one at a place starts, however the lines of the box end (a lone CR too); one past the end after the last.
    private static int NextLine(string text, int at) =>
        text.AsSpan(at).IndexOfAny('\r', '\n') is >= 0 and var end ? at + end + (text.AsSpan(at + end).StartsWith("\r\n") ? 2 : 1) : text.Length + 1;

    /// <summary>The pictures are uploaded: the text names them where they are, on disk too, whatever becomes of the save.</summary>
    internal void TakeAddresses()
    {
        var there = Images.Rows.Where(r => r.Address is not null).ToList();
        if (there.Count == 0)
        {
            return;
        }

        Text = Images.WithAddresses(Text);
        foreach (var row in there)
        {
            Images.Rows.Remove(row);
        }

        Images.TextChanged();
    }

    /// <summary><paramref name="content"/> goes out now: on disk before it does, so the app knows after a crash what it sent.</summary>
    /// <exception cref="ActionNotSentException">The page was closed: another editor may have its text by now, so nothing is written or sent.</exception>
    internal void Sending(string content)
    {
        if (_isClosed)
        {
            throw new ActionNotSentException($"{Title} was not saved: it was closed before it was sent. Your text is kept on this computer.");
        }

        _keeping++;
        _draft = _draft with { Text = Text, Sent = content, At = _services.Time.GetUtcNow() };
        _kept = _draft;
        try
        {
            _drafts.Save(_draft);
        }
        catch (DraftsNotSavedException ex)
        {
            // The save goes on: the wiki is then the one place that has the text.
            KeepProblem = ex.Message;
        }
    }

    /// <summary>Nothing of what was sent is there.</summary>
    internal void NotSent()
    {
        _draft = _draft with { Sent = null };
        Keep();
    }

    /// <summary>The text goes on from another one of the page: that of somebody else, which it now holds or was compared with.</summary>
    internal void GoOnFrom(string content, string? version, string text)
    {
        _draft = _draft with { IsNew = false, Base = content, Version = version, Sent = null };
        Text = text;
        Keep();
        Tell();
        OnPropertyChanged(nameof(IsNew));
    }

    /// <summary>What a save would change.</summary>
    internal TextChanges Changes() => TextChanges.Between(WikiContent.ToType(_draft.Base), WikiContent.ToType(Images.AsShown(Text)));

    /// <summary>Completes once the text is drawn, without the pause, and on disk.</summary>
    internal async Task WhenIdleAsync()
    {
        await Restored;
        await Images.WhenAddedAsync;
        await Kept;
        _drawNow.TrySetResult();
        await DrawLoad.Loaded;
    }

    public void Dispose()
    {
        if (_isClosed)
        {
            return;
        }

        _isClosed = true;
        Images.Changed -= OnImagesChanged;
        Images.Close();
        DrawLoad.Dispose();
        Released = ReleaseAsync();
    }

    private async Task ReleaseAsync()
    {
        try
        {
            await Kept;
            if (_drafts.IsUnwritten(_draft.Page))
            {
                // Once more, before the page is another's.
                await Task.Run(() => _drafts.TryAgain(_draft.Page));
            }
        }
        finally
        {
            _held.Dispose();
        }
    }
}
