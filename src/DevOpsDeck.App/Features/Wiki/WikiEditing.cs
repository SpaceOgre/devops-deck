using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// Writing in the wiki: opens a page to be edited, or a new one, with the text kept on this computer when there is one, saves it
/// through the action pipeline, and settles what somebody else did meanwhile. One page at a time.
/// </summary>
public sealed partial class WikiEditing : ObservableObject, IDisposable
{
    internal const string UnknownText =
        "Azure DevOps did not answer, and the page could not be read to see whether it was saved. Your text is still here: the next save looks first.";

    private readonly AppServices _services;
    private readonly WikiPages _pages;
    private readonly Action<string?> _notice;
    private readonly ConnectionWikiDrafts _drafts;
    private readonly Dictionary<Guid, string> _repositories = [];
    private readonly WikiSettling _settling;
    private int _opening;
    private IDisposable? _held;
    private Task _released = Task.CompletedTask;

    /// <param name="connection">The project.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="notice">Says something in the page's footer; null takes it away.</param>
    public WikiEditing(ActiveConnection connection, AppServices services, Action<string?> notice)
    {
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _notice = notice ?? throw new ArgumentNullException(nameof(notice));
        _pages = WikiPages.For(connection, services.Sync.Time);
        _drafts = services.WikiDrafts.For(connection.CacheKey);
        _settling = new WikiSettling(this, services, _pages);
    }

    public ActiveConnection Connection { get; }

    /// <summary>The wiki that a text of a wiki can be saved in: the same, or the one chosen when that one is not shown any more; null: none.</summary>
    internal Func<WikiPlace, WikiPlace?> PlaceFor { get; init; } = place => place;

    /// <summary>What is known of the wiki a text is of.</summary>
    internal Func<WikiPlace, WikiPlaceState> StateOf { get; init; } = _ => WikiPlaceState.Shown;

    /// <summary>The page being written; null: none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial WikiEditor? Editor { get; private set; }

    public bool IsOpen => Editor is not null;

    /// <summary>Said over the text until the next key: why nothing happened.</summary>
    [ObservableProperty]
    public partial string? Notice { get; internal set; }

    private void Say(string? text)
    {
        Notice = text;
        _notice(IsOpen ? null : text);
    }

    /// <summary>Completes once what was started last is done or waits for an answer in a dialog.</summary>
    internal Task Work { get; private set; } = Task.CompletedTask;

    /// <summary>Completes once nothing is read or sent: a page is open, a dialog waits for an answer, or nothing goes on.</summary>
    internal async Task WhenIdleAsync()
    {
        await Task.WhenAny(Work, _services.Actions.WhenConfirmingAsync());
        await (Editor?.WhenIdleAsync() ?? Task.CompletedTask);
    }

    /// <summary>A page was saved: where it is.</summary>
    public event EventHandler<WikiShown>? Saved;

    /// <summary>A new page was closed with its text kept: the tree is the one place it is found in then.</summary>
    public event EventHandler<WikiShown>? Left;

    /// <summary>Which text is <paramref name="path"/>'s.</summary>
    public static WikiDraftKey KeyOf(ActiveConnection connection, WikiPlace place, string path)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(place);
        return new(connection.ProjectId, place.Wiki.Id, place.Branch, path);
    }

    // ---- Opening and closing ----

    /// <summary>Opens a page to be written in, with the text kept here when there is one.</summary>
    public Task EditAsync(WikiPlace place, WikiPageRef page, Shared.Design.Markdown.IMarkdownMentions? mentions = null)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(page);
        return Work = OpenAsync(place, page.Path, null, mentions);
    }

    /// <summary>Closes the editor. The text stays on this computer.</summary>
    public void Close()
    {
        // One that is still being opened gives its page back now, not when its read is answered.
        _opening++;
        _held?.Dispose();
        _held = null;
        if (Editor is { } editor)
        {
            // First: a box that is taken away may still say that its text is another.
            editor.Dispose();
            _released = editor.Released;
            Editor = null;
        }
    }

    /// <summary>Closes the editor on the person's word.</summary>
    internal void Leave()
    {
        var left = Editor is { IsNew: true, IsUnsaved: true } editor ? new WikiShown(editor.Place, editor.Page) : null;
        Close();
        if (left is not null)
        {
            Left?.Invoke(this, left);
        }
    }

    // A new page starts with a text; one that is there never gets it.
    private async Task<Opened> OpenAsync(WikiPlace place, string path, string? newText, Shared.Design.Markdown.IMarkdownMentions? mentions)
    {
        if (Editor is { } open && open.Place == place && open.Page.Path == path)
        {
            return Opened.Open;
        }

        Close();
        var opening = _opening;
        await _released;
        if (opening != _opening)
        {
            return Opened.Overtaken;
        }

        var key = KeyOf(Connection, place, path);
        var taking = TakeAsync(key, opening);

        // The next one waits for it: it gives the page back when it was overtaken. One that failed holds nobody up.
        _released = Task.WhenAny(taking);
        var hold = await taking;
        if (opening != _opening)
        {
            return Opened.Overtaken;
        }

        if (hold.Page is not { } held)
        {
            _services.Actions.ReportFailure(hold.Problem!);
            return Opened.Refused;
        }

        Say($"Opening {TitleOf(path)}…");
        var notShown = StateOf(place).Note();
        var now = notShown is null ? await WikiNow.ReadAsync(Connection, place, path, CancellationToken.None) : default(WikiNow?);
        if (place.Wiki.IsCode && notShown is null)
        {
            await ReadRepositoryAsync(place.Wiki.RepositoryId);
        }

        if (opening != _opening)
        {
            return Opened.Overtaken;
        }

        _held = null;
        Say(null);
        return (now is { } read ? WikiOpening.Of(_drafts, key, read, newText) : WikiOpening.OfNotShown(_drafts, key, notShown!)) switch
        {
            WikiReady ready => Show(ready),
            WikiRefused refused => Refuse(refused.Why, Opened.Refused),
            WikiTaken taken => Refuse(taken.Why, Opened.Taken),
        };

        Opened Show(WikiReady ready)
        {
            Editor = new WikiEditor(this, _services, place, ready.Draft, _pages.Level(place, path) ?? [], mentions, held) { Note = WikiOpening.WithProblem(ready.Note, _drafts.ProblemOf(key)) };
            return Opened.Open;
        }

        Opened Refuse(string why, Opened end)
        {
            held.Dispose();
            _services.Actions.ReportFailure(why);
            return end;
        }
    }

    private async Task<WikiHold> TakeAsync(WikiDraftKey key, int opening)
    {
        var hold = await _drafts.OpenAsync(key, () => opening != _opening);
        if (opening == _opening)
        {
            _held = hold.Page;
        }
        else
        {
            hold.Page?.Dispose();
        }

        return hold;
    }

    // What became of opening a page to be written in.
    private enum Opened
    {
        Open,

        // Another page was opened, or this one closed, while it was read.
        Overtaken,

        // It did not open, and why is said.
        Refused,

        // The same for a new page, because there is one with its title.
        Taken,
    }

    // The dialog names the repository a save writes to; without the scope Code it only says that it is the wiki's.
    private async Task ReadRepositoryAsync(Guid id)
    {
        if (_repositories.ContainsKey(id) || _pages.IsCodeRefused)
        {
            return;
        }

        try
        {
            foreach (var repository in await Connection.Git.ListRepositoriesAsync(Connection.Project))
            {
                if (repository.Name is { } name)
                {
                    _repositories[repository.Id] = name;
                }
            }
        }
        catch (AdoApiException)
        {
            // Already logged by the client.
        }
    }

    // Each names its project: once that is taken away from the app, nothing of it is sent.
    internal Task<ActionOutcome> AskAsync(ActionRequest request) => _services.Actions.RunAsync(request.On(Connection));

    internal Task OpenInBrowserAsync(WikiPlace place, WikiPageRef page) =>
        AskAsync(WikiActions.OpenPage(Connection, new WikiShown(place, page), _services.Launcher));

    // ---- A new page ----

    /// <summary>Asks for the title and place of a new page, then opens it. Nothing is sent before it is saved.</summary>
    /// <param name="place">The wiki.</param>
    /// <param name="under">The page it goes under when nothing else is chosen.</param>
    /// <param name="copyOf">A page whose text it can start with, or null.</param>
    public Task NewPageAsync(WikiPlace place, string under, WikiPageRead? copyOf)
    {
        ArgumentNullException.ThrowIfNull(place);
        IReadOnlyList<WikiStart> starts = copyOf is null || string.IsNullOrWhiteSpace(copyOf.Content)
            ? [new WikiStart("An empty page", string.Empty)]
            : [new WikiStart("An empty page", string.Empty), new WikiStart($"A copy of {copyOf.Page.Title}", WikiContent.ToType(copyOf.Content))];
        return Work = AskNewPageAsync(place, under, string.Empty, starts, null);
    }

    // The text of a page that cannot take it: the same dialog, and the text goes on in the new page.
    internal Task AskElsewhereAsync(WikiEditor editor)
    {
        if (PlaceFor(editor.Place) is not { } place)
        {
            _services.Actions.ReportFailure("There is no wiki here to put your text in. It stays on this computer.");
            return Task.CompletedTask;
        }

        // Under the page it was under, unless that is not there either.
        var parent = editor.Page.Parent;
        var isThere = parent == WikiClient.Root || (_pages.HasPage(place, parent) ?? place == editor.Place);
        return AskNewPageAsync(place, isThere ? parent : WikiClient.Root, editor.Title, [new WikiStart("My text", editor.Text)], editor);
    }

    /// <summary>Opens the text kept here for a page, and asks which other page it is to be put on.</summary>
    public Task PutElsewhereAsync(WikiShown page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return Work = PutAsync();

        async Task PutAsync()
        {
            if (await OpenAsync(page.Place, page.Page.Path, null, null) == Opened.Open && Editor is { IsUnsaved: true } editor && editor.Place == page.Place && editor.Page.Path == page.Page.Path)
            {
                await AskElsewhereAsync(editor);
            }
        }
    }

    private async Task AskNewPageAsync(WikiPlace place, string under, string title, IReadOnlyList<WikiStart> starts, WikiEditor? from)
    {
        HashSet<string> taken = [with(StringComparer.OrdinalIgnoreCase)];
        IReadOnlyList<WikiPageRef> all = [];
        IEnumerable<string> TitlesUnder(string path) => (_pages.Level(place, path) ?? []).Concat(all.Where(p => p.Parent == path))
            .Select(p => p.Path)
            .Concat(_drafts.All.Where(d => d.IsNew && d.Page == KeyOf(Connection, place, d.Page.Path)).Select(d => d.Page.Path))
            .Concat(taken)
            .Where(p => WikiPageRef.ParentOf(p) == path)
            .Select(TitleOf);

        while (true)
        {
            var form = new WikiNewPageForm(place, ParentOf(under), starts, TitlesUnder) { Title = title };
            var reading = ShowParentsAsync(form);
            var outcome = await AskAsync(
                ActionRequest.ForForm("New page", "Nothing is sent until you save it.", form, "Start writing") with { IsQuestion = true, Name = WikiActions.NewPage.Name });
            if (outcome != ActionOutcome.Sent)
            {
                return;
            }

            await reading;
            if (await (from is null ? OpenAsync(place, form.Path, form.Start?.Text ?? string.Empty, null) : MoveAsync(from, place, form.Path)) != Opened.Taken)
            {
                return;
            }

            // Somebody made it since the titles were read: the same dialog says so now.
            taken.Add(form.Path);
            (title, under) = (form.Title, form.Under!.Path);
        }

        async Task ShowParentsAsync(WikiNewPageForm form)
        {
            try
            {
                all = await _pages.AllAsync(place, CancellationToken.None);
                form.Show([ParentOf(WikiClient.Root), .. all.Select(p => ParentOf(p.Path))]);
            }
            catch (AdoApiException)
            {
                // Already logged. The place it starts with is there, and the title is looked for before it opens.
            }
        }
    }

    private static WikiParent ParentOf(string path) =>
        path == WikiClient.Root ? new(path, "The first level") : new(path, string.Join(" / ", path.Split('/', StringSplitOptions.RemoveEmptyEntries)));

    // The text and its pictures are on disk under the new page before they are taken from the old one.
    private async Task<Opened> MoveAsync(WikiEditor from, WikiPlace place, string path)
    {
        var key = KeyOf(Connection, place, path);
        var isSame = key == from.Draft.Page;
        if (await WikiNow.ReadAsync(Connection, place, path, CancellationToken.None) is WikiThere)
        {
            _services.Actions.ReportFailure($"There is a page {TitleOf(path)} there already. Nothing was changed.");
            return Opened.Taken;
        }

        var hold = isSame ? new WikiHeld(new MemoryStream()) : await _drafts.OpenAsync(key);
        using var held = hold.Page;

        // What was typed until now goes along, and nothing is waited for from here to the end of the old one.
        await from.WhenKeptAsync();
        if (!ReferenceEquals(from, Editor))
        {
            return Opened.Overtaken;
        }

        var old = from.Draft;

        if (hold.Problem is { } problem)
        {
            _services.Actions.ReportFailure($"Your text stays where it is. {problem}");
            return Opened.Refused;
        }

        // Another text kept for that page is not written over.
        if (!isSame && _drafts.Find(key) is not null)
        {
            _services.Actions.ReportFailure($"There is a text of yours for a page {TitleOf(path)} there already. Choose another title.");
            return Opened.Refused;
        }

        List<string> pictures = [.. from.Images.Rows.Where(r => r.Address is null).Select(r => r.Name)];
        try
        {
            foreach (var name in from.Unread)
            {
                if (!isSame && _drafts.ReadPicture(old.Page, name) is { } content)
                {
                    _drafts.SavePicture(key, name, content);
                }
                else if (!isSame && _drafts.HasPicture(old.Page, name))
                {
                    _services.Actions.ReportFailure($"The picture {name} cannot be read now, so your text stays where it is. Try again in a moment.");
                    return Opened.Refused;
                }

                pictures.Add(name);
            }

            foreach (var row in from.Images.Rows.Where(r => r.Address is null))
            {
                _drafts.SavePicture(key, row.Name, row.Image.Content);
            }

            _drafts.Save(old with
            {
                Page = key,
                IsNew = true,
                Base = string.Empty,
                Version = null,
                Sent = isSame ? old.Sent : null,
                Pictures = pictures,
            });
        }
        catch (DraftsNotSavedException ex)
        {
            _services.Actions.ReportFailure($"{ex.Message} So it stays where it is.");
            return Opened.Refused;
        }

        Close();
        if (!isSame)
        {
            _drafts.Remove(old.Page);
        }

        held?.Dispose();
        return await OpenAsync(place, path, null, null);
    }

    // ---- Saving ----

    /// <summary>What a save would change, and on to it.</summary>
    public Task SeeChangesAsync() => Work = SeeAsync();

    private async Task SeeAsync()
    {
        if (Editor is not { } editor || !await CanGoOnAsync(editor))
        {
            return;
        }

        var form = new WikiChangesForm(editor.Title, "What a save would change", editor.Changes());
        var outcome = await AskAsync(ActionRequest.ForForm("Your changes", "Nothing is sent.", form, "Save…") with
        {
            IsQuestion = true,
            CancelText = "Keep writing",
            Name = WikiActions.SeeChanges.Name,
        });
        if (outcome == ActionOutcome.Sent && ReferenceEquals(editor, Editor))
        {
            await SaveCoreAsync();
        }
    }

    /// <summary>Asks, then saves the page being written.</summary>
    public Task SaveAsync() => Work = SaveCoreAsync();

    private async Task<bool> CanGoOnAsync(WikiEditor editor)
    {
        await editor.Restored;
        await editor.Images.WhenAddedAsync;
        if (editor.Problem is not { } problem)
        {
            return ReferenceEquals(editor, Editor);
        }

        Say(problem);
        return false;
    }

    internal async Task SaveCoreAsync()
    {
        if (Editor is not { } editor || !await CanGoOnAsync(editor))
        {
            return;
        }

        Say(null);
        var place = editor.Place;
        if (StateOf(place).Note() is { } notShown)
        {
            // Without the wikis there is no other page either: it is only said.
            await (PlaceFor(place) is null
                ? SayAsync(editor, notShown)
                : _settling.ElsewhereAsync(editor, notShown, notShown.Title, "It, or its branch, was taken away."));
            return;
        }

        var save = new WikiSave(Connection, place, RepositoryOf(place));
        var form = new WikiSaveForm(editor, comment => RequestsOf(editor, comment), (comment, ct) =>
        {
            // What was confirmed goes out, whatever is typed from now on.
            var draft = editor.Draft;
            return save.RunAsync(
                draft,
                comment,
                async upload =>
                {
                    try
                    {
                        return await editor.Images.UploadAsync(draft.Text, () => _services.Connection.Now(Connection) is not null, 0, upload);
                    }
                    finally
                    {
                        editor.TakeAddresses();
                    }
                },
                editor.Sending,
                ct);
        });
        var images = editor.Images.Consequence is { } uploads ? $" {uploads}" : string.Empty;
        await AskAsync(ActionRequest.ForForm(
            editor.IsNew ? "Save the new page" : "Save the page",
            $"{WhereInWords(place)}{images}",
            form,
            "Save") with
        { Name = WikiEditAccess.SaveName(place) });

        if (form.Outcome is not { } outcome)
        {
            return;
        }

        if (!ReferenceEquals(editor, Editor))
        {
            await EndClosedAsync(editor, outcome);
            return;
        }

        if (outcome.IsNothingThere)
        {
            editor.NotSent();
        }

        await (outcome switch
        {
            WikiSaved saved => FinishAsync(editor, saved),
            WikiChangedMeanwhile changed => _settling.SettleAsync(editor, changed),
            WikiGone => _settling.ElsewhereAsync(editor, WikiOpening.GoneNote, "The page is no longer in the wiki", "Somebody moved, renamed or deleted it while you wrote."),
            WikiMadeOrNot => _settling.MakeAgainAsync(editor),
            WikiNotSaved refused => SayAsync(editor, new WikiEditorNote("Not saved", refused.Reason, refused.OffersBrowser)),
            WikiSaveUnknown => SayAsync(editor, new WikiEditorNote("It is not known whether this was saved", UnknownText)),
        });
    }

    private static Task SayAsync(WikiEditor editor, WikiEditorNote note)
    {
        editor.Note = note;
        return Task.CompletedTask;
    }

    /// <summary>Who sees a save, and where it goes.</summary>
    internal string WhereInWords(WikiPlace place) => place.Wiki.IsCode
        ? $"Saving is a commit by you{(place.Branch is { } branch ? $" to the branch {branch}" : string.Empty)} in {(RepositoryOf(place) is { } name ? $"the repository {name}" : "the wiki's repository")}. Everyone who reads the wiki sees it at once."
        : "Everyone who reads the wiki sees it at once.";

    private string? RepositoryOf(WikiPlace place) => place.Wiki.IsCode ? _repositories.GetValueOrDefault(place.Wiki.RepositoryId) : null;

    private IReadOnlyList<WriteRequest> RequestsOf(WikiEditor editor, string comment)
    {
        var draft = editor.Draft;
        var content = WikiContent.ToSend(editor.Images.AsShown(draft.Text), draft.Base);
        return
        [
            .. editor.Images.Requests,
            WriteRequest.Json(
                Connection.Http,
                "PUT",
                WikiClient.PagesPath(Connection.Project, editor.Place.Wiki.Id),
                new AzureDevOps.Dtos.WikiPageText(content),
                AzureDevOps.Json.AdoJsonContext.Default.WikiPageText,
                WikiClient.SaveQuery(draft.Page.Path, editor.Place.Branch, comment)) with
            {
                // It is read once more before it goes out, and what that read says is what is named.
                IfMatch = draft.IsNew && draft.Sent is null ? null
                    : draft.Version is { } version ? $"{version} (or the one the page has when it is read right before the save)"
                    : "the version the page has when it is read right before the save",
            },
        ];
    }

    private async Task FinishAsync(WikiEditor editor, WikiSaved saved)
    {
        var (place, page) = (editor.Place, editor.Page);
        _pages.Forget(place, page.Path);
        await editor.WhenKeptAsync();
        if (!ReferenceEquals(editor, Editor))
        {
            await EndClosedAsync(editor, saved);
            return;
        }

        if (!WikiContent.AreSame(saved.Content, editor.Text))
        {
            // Something was typed after the text went out: that is not saved, and stays.
            editor.GoOnFrom(saved.Content, null, editor.Text);
            editor.Note = null;
            return;
        }

        _drafts.Remove(editor.Draft.Page);
        Close();
        Saved?.Invoke(this, new WikiShown(place, page));
    }

    // The page was closed while its save was on the way: its text goes when it is what was saved and nobody writes in it again. One that
    // was refused is known not to have arrived.
    private async Task EndClosedAsync(WikiEditor editor, WikiSaveOutcome outcome)
    {
        await editor.Released;
        var key = editor.Draft.Page;
        if (_held is not null || Editor?.Draft.Page == key || !(outcome.IsNothingThere || outcome is WikiSaved))
        {
            return;
        }

        _pages.Forget(editor.Place, key.Path);
        using var held = (await _drafts.OpenAsync(key)).Page;
        if (held is null || _drafts.Find(key) is not { } kept)
        {
            return;
        }

        if (outcome is not WikiSaved saved)
        {
            await _drafts.KeepAsync(kept with { Sent = null });
        }
        else if (kept.Pictures.Count == 0 && WikiContent.AreSame(kept.Text, saved.Content))
        {
            _drafts.Remove(key);
        }
    }

    private static string TitleOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    public void Dispose() => Close();
}
