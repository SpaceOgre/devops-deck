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
    private int _opening;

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
    }

    public ActiveConnection Connection { get; }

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
        _opening++;
        if (Editor is { } editor)
        {
            // First: a box that is taken away may still say that its text is another.
            editor.Dispose();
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

    // False: it did not open, and why is said. A new page starts with a text; one that is there never gets it.
    private async Task<bool> OpenAsync(WikiPlace place, string path, string? newText, Shared.Design.Markdown.IMarkdownMentions? mentions)
    {
        if (Editor is { } open)
        {
            if (open.Place == place && open.Page.Path == path)
            {
                return true;
            }

            Close();
        }

        var opening = ++_opening;
        var key = KeyOf(Connection, place, path);
        if (_drafts.Open(key) is not { } held)
        {
            _services.Actions.ReportFailure("This page is being written in another window of the app. Close it there first.");
            return false;
        }

        Say($"Opening {TitleOf(path)}…");
        var now = await WikiNow.ReadAsync(Connection, place, path, CancellationToken.None);
        if (place.Wiki.IsCode)
        {
            await ReadRepositoryAsync(place.Wiki.RepositoryId);
        }

        if (opening != _opening)
        {
            held.Dispose();
            return false;
        }

        Say(null);
        switch (StartOf(key, now, newText))
        {
            case Ready ready:
                Editor = new WikiEditor(this, _services, place, ready.Draft, _pages.Level(place, path) ?? [], mentions, held) { Note = ready.Note };
                return true;
            case Refused refused:
                held.Dispose();
                _services.Actions.ReportFailure(refused.Why);
                return false;
            default:
                throw new System.Diagnostics.UnreachableException();
        }
    }

    // What the editor starts with: the text kept here before the page's own, unless the page already says it.
    private Opened StartOf(WikiDraftKey key, WikiNow now, string? newText)
    {
        var kept = _drafts.Find(key);
        if (kept is not null && now is WikiThere same && WikiContent.AreSame(same.Content, kept.Text) && kept.Pictures.Count == 0)
        {
            _drafts.Remove(key);
            kept = null;
        }

        return now switch
        {
            WikiThere when newText is not null => new Refused($"There is a page {TitleOf(key.Path)} there already. Nothing was changed."),
            WikiThere { Version: null } when kept is null =>
                new Refused("Azure DevOps did not say which version of the page this is. Without it a save could overwrite somebody's work, so the page cannot be edited here."),
            WikiThere there when kept is null => new Ready(new WikiDraft { Page = key, Base = there.Content, Version = there.Version, Text = WikiContent.ToType(there.Content) }, null),
            WikiThere there when !kept.IsNew && there.Content == kept.Base => new Ready(kept with { Version = there.Version ?? kept.Version, Sent = null }, null),
            WikiThere there when kept.Sent is { } sent && WikiContent.AreSame(there.Content, sent) =>
                new Ready(kept with { IsNew = false, Base = there.Content, Version = there.Version, Sent = null }, null),
            WikiThere => new Ready(kept, new WikiEditorNote(
                kept.IsNew ? "Someone made this page meanwhile" : "The page was changed after you wrote this",
                "This is your text. Saving compares the two first: nothing of either is overwritten.")),
            WikiMissing when kept is { IsNew: false } => new Ready(kept, GoneNote),
            WikiMissing when kept is not null => new Ready(kept with { Sent = null }, null),
            WikiMissing when newText is not null => new Ready(new WikiDraft { Page = key, IsNew = true, Base = string.Empty, Text = newText }, null),
            WikiMissing => new Refused("The page is no longer in the wiki."),
            WikiUnread unread when kept is not null => new Ready(kept, new WikiEditorNote(
                "The page could not be read now", $"This is the text you wrote before. {unread.Error.Message}")),
            WikiUnread unread => new Refused($"The page could not be opened. {unread.Error.Message}"),
        };
    }

    private static WikiEditorNote GoneNote { get; } =
        new("This page is no longer in the wiki", "Somebody moved, renamed or deleted it. Your text is still here: Save lets you put it on another page.");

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

    /// <summary>Asks, then deletes the text kept here for a page; nothing is sent.</summary>
    public static ActionRequest Discard(ConnectionWikiDrafts drafts, WikiDraftKey page)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        ArgumentNullException.ThrowIfNull(page);
        var title = TitleOf(page.Path);
        return ActionRequest.ForLocalChoice(
            "Discard your text?",
            "What you wrote and did not save is deleted from this computer. It cannot be brought back. The wiki stays as it is.",
            title,
            "Discard my text",
            _ =>
            {
                // Another window may be writing in it now.
                using var held = drafts.Open(page) ?? throw new ActionFailedException("The page is being written in another window of the app, so your text was not discarded.");
                return drafts.Remove(page) ? Task.CompletedTask : throw new ActionFailedException("Your text is still on this computer: its file could not be deleted.");
            },
            "Discarding…",
            "Your text was discarded.") with
        { Name = WikiActions.Discard.Name, IsDestructive = true };
    }

    // Each names its project: once that is taken away from the app, nothing of it is sent.
    private Task<ActionOutcome> AskAsync(ActionRequest request) => _services.Actions.RunAsync(request.On(Connection));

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
    private Task AskElsewhereAsync(WikiEditor editor) =>
        AskNewPageAsync(editor.Place, editor.Page.Parent, editor.Title, [new WikiStart("My text", editor.Text)], editor);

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
            if (from is null ? await OpenAsync(place, form.Path, form.Start?.Text ?? string.Empty, null) : await MoveAsync(from, place, form.Path))
            {
                return;
            }

            // Somebody made it since the titles were read: the same dialog says so now.
            if (await WikiNow.ReadAsync(Connection, place, form.Path, CancellationToken.None) is not WikiThere)
            {
                return;
            }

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
    private async Task<bool> MoveAsync(WikiEditor from, WikiPlace place, string path)
    {
        var key = KeyOf(Connection, place, path);
        var old = from.Draft;
        var isSame = key == old.Page;
        if (await WikiNow.ReadAsync(Connection, place, path, CancellationToken.None) is WikiThere)
        {
            _services.Actions.ReportFailure($"There is a page {TitleOf(path)} there already. Nothing was changed.");
            return false;
        }

        // Another text kept for that page is not written over.
        using var held = isSame ? null : _drafts.Open(key);
        if (!isSame && (held is null || _drafts.Find(key) is not null))
        {
            _services.Actions.ReportFailure($"There is a text of yours for a page {TitleOf(path)} there already. Choose another title.");
            return true;
        }

        try
        {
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
                Sent = null,
                Pictures = [.. from.Images.Rows.Where(r => r.Address is null).Select(r => r.Name)],
            });
        }
        catch (DraftsNotSavedException ex)
        {
            _services.Actions.ReportFailure($"{ex.Message} So it stays where it is.");
            return true;
        }

        await from.Kept;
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

    private async Task SaveCoreAsync()
    {
        if (Editor is not { } editor || !await CanGoOnAsync(editor))
        {
            return;
        }

        Say(null);
        var place = editor.Place;
        var save = new WikiSave(Connection, place, RepositoryOf(place));
        var form = new WikiSaveForm(editor, comment => RequestsOf(editor, comment), (comment, ct) => save.RunAsync(
            editor.Draft,
            comment,
            async upload =>
            {
                try
                {
                    return await editor.Images.UploadAsync(editor.Text, () => _services.Connection.Now(Connection) is not null, 0, upload);
                }
                finally
                {
                    editor.TakeAddresses();
                }
            },
            editor.Sending,
            ct));
        var images = editor.Images.Consequence is { } uploads ? $" {uploads}" : string.Empty;
        await AskAsync(ActionRequest.ForForm(
            editor.IsNew ? "Save the new page" : "Save the page",
            $"{WhereInWords(place)}{images}",
            form,
            "Save") with
        { Name = WikiEditAccess.SaveName(place) });

        if (!ReferenceEquals(editor, Editor) || form.Outcome is not { } outcome)
        {
            return;
        }

        await (outcome switch
        {
            WikiSaved => FinishAsync(editor),
            WikiChangedMeanwhile changed => SettleAsync(NotSent(editor), changed),
            WikiGone => GoneAsync(NotSent(editor)),
            WikiNotSaved refused => SayAsync(refused.IsUnseen ? editor : NotSent(editor), new WikiEditorNote("Not saved", refused.Reason, refused.OffersBrowser)),
            WikiSaveUnknown => SayAsync(editor, new WikiEditorNote("It is not known whether this was saved", UnknownText)),
        });
    }

    private static WikiEditor NotSent(WikiEditor editor)
    {
        editor.NotSent();
        return editor;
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
            { IfMatch = draft.Version },
        ];
    }

    private async Task FinishAsync(WikiEditor editor)
    {
        var (place, page) = (editor.Place, editor.Page);
        if (editor.Draft.Sent is { } sent && !WikiContent.AreSame(sent, editor.Text))
        {
            // Something was typed after the text went out: that is not saved, and stays.
            _pages.Forget(place, page.Path);
            editor.GoOnFrom(sent, null, editor.Text);
            editor.Note = null;
            return;
        }

        await editor.Kept;
        _drafts.Remove(editor.Draft.Page);
        if (ReferenceEquals(editor, Editor))
        {
            Close();
        }

        _pages.Forget(place, page.Path);
        Saved?.Invoke(this, new WikiShown(place, page));
    }

    // ---- Somebody else ----

    private async Task GoneAsync(WikiEditor editor)
    {
        editor.Note = GoneNote;
        var outcome = await AskAsync(ActionRequest.ForQuestion(
            "The page is no longer in the wiki", "Somebody moved, renamed or deleted it while you wrote. Your text is still here, and can go on another page.", editor.Title, "Put it on another page…") with
        { CancelText = "Keep writing", Name = "wiki-page-gone" });
        if (outcome == ActionOutcome.Sent && ReferenceEquals(editor, Editor))
        {
            await AskElsewhereAsync(editor);
        }
    }

    private async Task SettleAsync(WikiEditor editor, WikiChangedMeanwhile changed)
    {
        var isNew = editor.IsNew;
        var draft = editor.Draft;
        var (before, theirs) = (WikiContent.ToType(draft.Base), WikiContent.ToType(changed.Content));
        var merge = LineMerge.Of(before, WikiContent.ToType(draft.Text), theirs);
        _pages.Forget(editor.Place, draft.Page.Path);
        var change = await _pages.LastChangeAsync(editor.Place, editor.Page with { File = WikiPageNames.FileOf(editor.Place.Wiki, draft.Page.Path) }, CancellationToken.None);
        if (!ReferenceEquals(editor, Editor))
        {
            return;
        }

        var who = change?.Author ?? "Somebody else";
        var title = isNew ? "Someone made this page while you wrote" : "Someone changed the page while you wrote";
        var safe = changed.MayHoldMine
            ? "Azure DevOps did not say whether yours was saved before that. Your text is still here."
            : "Yours was not saved, and your text is still here.";
        editor.Note = new WikiEditorNote(title, $"{safe} Save to compare the two.");
        var saved = change is null ? $"{who} saved it." : $"{who} saved it {TimeText.Ago(change.At, _services.Time.GetUtcNow())}.";
        var form = new WikiChangesForm(
            editor.Title,
            isNew ? $"Written by {who}" : $"Changed by {who}",
            TextChanges.Between(before, theirs),
            isNew ? "Their page is not overwritten: yours can be another page, or the two can be put together."
                : merge.IsClean ? $"Your changes and {who}'s are in different places, so both can be kept."
                : $"You and {who} changed the same place, so you choose what to keep.");

        var compares = false;
        var request = ActionRequest.ForForm(title, $"{saved} {safe}", form, isNew ? "Save as another page…" : merge.IsClean ? "Put mine into the new version" : "Compare both") with
        {
            IsQuestion = true,
            CancelText = "Keep writing",
            Name = "wiki-page-changed",
            Offer = !isNew && !merge.IsClean ? null : new ActionOffer("Compare both", () =>
            {
                compares = true;
                _services.Actions.Cancel();
                return Task.CompletedTask;
            }),
        };
        var outcome = await AskAsync(request);
        if (!ReferenceEquals(editor, Editor))
        {
            return;
        }

        if (compares || (outcome == ActionOutcome.Sent && !isNew && !merge.IsClean))
        {
            await CompareAsync(editor, changed, merge, who);
        }
        else if (outcome == ActionOutcome.Sent)
        {
            if (isNew)
            {
                await AskElsewhereAsync(editor);
            }
            else if (merge.Clean() is { } both)
            {
                PutTogether(editor, changed, both);
            }
        }
    }

    private async Task CompareAsync(WikiEditor editor, WikiChangedMeanwhile changed, LineMerge merge, string who)
    {
        var form = new WikiCompareForm(editor.Title, merge, who);
        var outcome = await AskAsync(ActionRequest.ForForm(
            "Compare both", $"Where only one of you changed something, that is kept. Where you both did, choose. Nothing is sent: you see the text before you save it.", form, "Put them together") with
        {
            IsQuestion = true,
            CancelText = "Keep writing",
            Name = "wiki-compare",
        });
        if (outcome == ActionOutcome.Sent && ReferenceEquals(editor, Editor))
        {
            PutTogether(editor, changed, form.Text);
        }
    }

    // The next save names the version this text was put together with, so a third one is noticed too.
    private static void PutTogether(WikiEditor editor, WikiChangedMeanwhile changed, string text)
    {
        editor.GoOnFrom(changed.Content, changed.Version, text);
        editor.Note = new WikiEditorNote("The two are put together", "Look the text over, then save it.");
    }

    private static string TitleOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    public void Dispose() => Close();

    private sealed record Ready(WikiDraft Draft, WikiEditorNote? Note);

    private sealed record Refused(string Why);

    private union Opened(Ready, Refused);
}
