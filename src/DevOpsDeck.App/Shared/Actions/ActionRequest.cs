using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>A line of a dialog's table: <c>May run after it</c>, <c>Deploy to Prod</c>.</summary>
public sealed record ActionFact(string Label, string Text);

/// <summary>
/// One write (or other action) as the user sees it before it runs: what it is, what it is about, what it changes and
/// the exact request that will be sent (shown only while Show technical details is on). A slice's action file (<c>VotePullRequest.cs</c>) builds it; <see cref="ActionPipeline"/>
/// shows it, sends it on confirm and reports the result.
/// </summary>
/// <param name="Title">The dialog's title, a question: <c>Approve !4821?</c>.</param>
/// <param name="Consequence">One sentence on what happens in Azure DevOps and who notices.</param>
/// <param name="Details">
/// The technical block: the exact request (method, address, body) as sent, without what it is about; for an action that
/// sends nothing to Azure DevOps, what is deleted by name (empty: no block).
/// </param>
/// <param name="ConfirmText">The primary button's text: <c>Approve</c>.</param>
/// <param name="Send">Sends it. Throws <c>AdoApiException</c> on failure.</param>
public sealed record ActionRequest(
    string Title,
    string Consequence,
    string Details,
    string ConfirmText,
    Func<CancellationToken, Task> Send)
{
    /// <summary>
    /// The action's name (<c>approve</c>, <c>reply</c>), as its <c>ActionDescriptor</c> has it; <see cref="BoundActions{TSubject}"/>
    /// sets it. The log names an action by it (by its title when null), never by its details or body.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// The project it writes to: that of the item it was started on, whichever is first by the time it is sent. The pipeline
    /// sends nothing to one the app has stopped working with. <see cref="BoundActions{TSubject}"/> sets it, and
    /// <see cref="On"/> for a write started without them. Null: of no project (a setting, a profile).
    /// </summary>
    public ActiveConnection? Connection { get; init; }

    /// <summary>
    /// Whether it sends a request to Azure DevOps, so its project must be known: every builder but
    /// <see cref="ForLocalChoice"/>, <see cref="ForQuestion"/> and the local ones sets it.
    /// </summary>
    public bool IsWrite { get; private init; }

    /// <summary>This request, for an item of <paramref name="connection"/>'s project.</summary>
    public ActionRequest On(ActiveConnection connection) => this with { Connection = connection };

    /// <summary>This request; of <paramref name="connection"/>'s project when it names none itself.</summary>
    internal ActionRequest OrOn(ActiveConnection? connection) => Connection is null ? this with { Connection = connection } : this;

    /// <summary>
    /// The write's entry in <c>WriteScopes</c> when <see cref="Name"/> does not tell it: one name used on a pull request and
    /// on a work item, which need different token scopes. Null: the name.
    /// </summary>
    public string? ScopeKey { get; init; }

    /// <summary>What happens, line by line: a small table under the consequence, for an action that says it better so.</summary>
    public IReadOnlyList<ActionFact> Facts { get; init; } = [];

    /// <summary>What it is about, in plain words under the title, whatever the settings: <c>orders-api · Add retries</c>.</summary>
    public string? Subject { get; init; }

    /// <summary>The project it is on, as its dialog says it while the app works with several; else null.</summary>
    public string? ShownProject => Connection is { Session.Projects.Count: > 1 } connection ? $"Project: {connection.Project}" : null;

    /// <summary>Code it is about, shown in monospace above <see cref="Subject"/> (the line a line comment is on), or null.</summary>
    public string? SubjectCode { get; init; }

    /// <summary>The subject as the dialog shows it now: a form's follows its choices.</summary>
    public string? ShownSubject => Form is { } form ? form.ShownSubject : Subject;

    /// <summary>Shows the primary button as a danger button (reject, abandon).</summary>
    public bool IsDestructive { get; init; }

    /// <summary>
    /// A warning shown prominently above the consequence (a newer run is also waiting), or null. It never blocks the
    /// action: it says what the user should know before confirming.
    /// </summary>
    public string? Warning { get; init; }

    /// <summary>
    /// Something the user may want to do before confirming (export what is about to be deleted): a button under the
    /// consequence. It neither confirms nor cancels, and what it did is said in a notice. Null: none.
    /// </summary>
    public ActionOffer? Offer { get; init; }

    /// <summary>
    /// Whether Enter on the focused confirm button confirms (Space and a click always do): false for one that deploys to
    /// production. A form says it itself (<see cref="ActionForm.ConfirmsOnEnter"/>).
    /// </summary>
    public bool ConfirmsOnEnter { get; init; } = true;

    /// <summary>
    /// Whether the dialog opens with the keyboard on its cancel button, so an Enter pressed too soon does nothing: for what
    /// removes something that does not come back (the token, a team profile).
    /// </summary>
    public bool StartsOnCancel { get; init; }

    /// <summary>
    /// A name to type exactly before Confirm enables (the environment, for an older version onto production), or null. A
    /// form says it itself (<see cref="ActionForm.RequiredName"/>).
    /// </summary>
    public string? RequiredName { get; init; }

    /// <summary>What <see cref="RequiredName"/> names, for the line that asks for it: <c>environment</c>, <c>stage</c>, <c>pipeline</c>.</summary>
    public string RequiredNameOf { get; init; } = "environment";

    /// <summary>
    /// Whether to ask first: follows <see cref="Kind"/> alone. Only a confirmed request shows the dialog; one that sends
    /// nothing to Azure DevOps (<see cref="ActionKind.Local"/>: Copy, Open in browser) and a direct write
    /// (<see cref="ActionKind.Direct"/>, <see cref="ForDirectWrite"/>) run at once.
    /// </summary>
    public bool RequiresConfirmation => Kind == ActionKind.Confirmed;

    /// <summary>
    /// Asked first (the default), sent at once with an <see cref="Undo"/> (<see cref="ForDirectWrite"/>), or local
    /// (<see cref="Copy"/>, <see cref="OpenInBrowser"/>). Set only by those builders: no <c>with</c> can change it.
    /// </summary>
    public ActionKind Kind { get; private init; }

    /// <summary>
    /// A direct write's undo: builds the opposite action (Remove like for Like), sent through the pipeline from the
    /// toast's Undo or the palette's "Undo: …". Required for a direct write; null for every confirmed one.
    /// </summary>
    public Func<ActionRequest>? Undo { get; init; }

    /// <summary>
    /// Why <see cref="Undo"/> may no longer be sent, asked when Undo is pressed (the toast's or the palette's): a reason
    /// refuses it with that notice and sends nothing; null lets it run. The undo's own request keeps it, so an Undo of the
    /// Undo is asked the same. A pull request's direct writes set it to the pull request as last read then
    /// (<c>PullRequestLists.Latest</c>): completed or abandoned refuses.
    /// </summary>
    public Func<string?>? UndoBlocked { get; init; }

    /// <summary>
    /// Whether it only asks: Confirm is an answer the caller goes on from, and nothing is sent. The pipeline then shows no
    /// notice, records no write and logs "answered"; its outcome is <see cref="ActionOutcome.Sent"/> for Confirm.
    /// </summary>
    public bool IsQuestion { get; init; }

    /// <summary>What the dialog calls its cancel button, or null for "Cancel" (<c>Keep the plan</c>).</summary>
    public string? CancelText { get; init; }

    /// <summary>What to say while it is sent; null says "Sending to Azure DevOps…".</summary>
    public string? SendingMessage { get; init; }

    /// <summary>What to say once it was sent: <c>Approved !4821.</c></summary>
    public string? SuccessMessage { get; init; }

    /// <summary>The page <see cref="OpenInBrowser"/> opens, so the notice can offer what follows from it (<see cref="PageOffers"/>); else null.</summary>
    public Uri? Page { get; private init; }

    /// <summary>Runs after a successful send: refreshes the sync source whose data the action changed.</summary>
    public Action? Refresh { get; init; }

    /// <summary>
    /// An optional comment typed in the dialog (an approval's comment): its label and placeholder, the details as sent
    /// with a given comment, and the send that takes it. Null for an action without one. Build it with
    /// <see cref="ForWriteWithComment"/>.
    /// </summary>
    public ActionComment? Comment { get; init; }

    /// <summary>
    /// The form of a two-phase action (Deploy, Redeploy, Roll back): choices drawn in the dialog, an optional dry run that
    /// must accept the request before Confirm enables, then the send. Null for every other action. Build it with
    /// <see cref="ForForm"/>; the details, the warning, the danger style, Enter and the name to type then follow the form.
    /// </summary>
    public ActionForm? Form { get; init; }

    /// <summary>The details as they will be sent with <paramref name="comment"/>: the body follows what is typed (or the form's choices).</summary>
    public string DetailsFor(string? comment) =>
        Form is { } form ? form.Details : Comment is { } field ? field.Details(comment ?? string.Empty) : Details;

    /// <summary>Sends it, with <paramref name="comment"/> when it takes one, or the form's current choices.</summary>
    public Task SendAsync(string? comment, CancellationToken cancellationToken) =>
        Kind != ActionKind.Local && RemovedProject.Of(this) is { } why ? throw new ActionNotSentException(why + " Nothing was sent.")
        : Form is { } form ? form.SendAsync(cancellationToken)
        : Comment is { } field ? field.Send(comment ?? string.Empty, cancellationToken) : Send(cancellationToken);

    /// <summary>
    /// A two-phase action: the dialog draws <paramref name="form"/>'s choices (its view, registered by the slice), shows the
    /// request the choices send, runs its dry run when it has one, and enables Confirm only when the form is ready
    /// (<see cref="ActionForm.IsReady"/>) and any name it asks for is typed. Confirm sends the form's current choices.
    /// </summary>
    /// <param name="title">The dialog's title, a question.</param>
    /// <param name="consequence">What happens.</param>
    /// <param name="form">The choices, the dry run and the send.</param>
    /// <param name="confirmText">The primary button's text.</param>
    public static ActionRequest ForForm(string title, string consequence, ActionForm form, string confirmText)
    {
        ArgumentNullException.ThrowIfNull(form);
        form.ButtonLabel = confirmText;
        return new ActionRequest(title, consequence, form.Details, confirmText, form.SendAsync) { Form = form, Subject = form.Subject, IsWrite = true };
    }

    /// <summary>
    /// A write whose body carries a comment typed in the dialog. The details are the request as it will be sent with
    /// what is typed so far (<see cref="DetailsFor"/>), so the dialog still shows exactly what is sent.
    /// </summary>
    /// <param name="title">The dialog's title, a question.</param>
    /// <param name="consequence">What happens.</param>
    /// <param name="request">The request as sent with a comment (empty when none is typed).</param>
    /// <param name="subject">What it is about.</param>
    /// <param name="confirmText">The primary button's text.</param>
    /// <param name="label">The comment field's label: <c>Comment (optional)</c>.</param>
    /// <param name="placeholder">The comment field's placeholder.</param>
    /// <param name="send">Sends it with the comment typed.</param>
    public static ActionRequest ForWriteWithComment(
        string title,
        string consequence,
        Func<string, WriteRequest> request,
        string subject,
        string confirmText,
        string label,
        string placeholder,
        Func<string, CancellationToken, Task> send)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(send);
        return new ActionRequest(title, consequence, Show([request(string.Empty)]), confirmText, ct => send(string.Empty, ct))
        {
            Subject = subject,
            IsWrite = true,
            Comment = new ActionComment(label, placeholder, comment => Show([request(comment)]), send),
        };
    }

    /// <summary>This request with <paramref name="mentions"/> for its message preview (<see cref="ActionComment.PreviewMentions"/>).</summary>
    public ActionRequest WithPreviewMentions(IMarkdownMentions? mentions) =>
        Comment is { } comment && mentions is not null ? this with { Comment = comment with { PreviewMentions = mentions } } : this;

    /// <summary>This request with people, work items and pull requests suggested while its message is typed (<see cref="ActionComment.Mentions"/>).</summary>
    public ActionRequest WithMentions(MentionLookup? mentions) =>
        Comment is { } comment && mentions is not null ? this with { Comment = comment with { Mentions = mentions } } : this;

    /// <summary>This request with images taken in its message (<see cref="ActionComment.Images"/>).</summary>
    public ActionRequest WithImages(ImageTarget images) =>
        Comment is { } comment ? this with { Comment = comment with { Images = images } } : this;

    /// <summary>
    /// This request with "Save as draft" in its dialog. A send that fails keeps the text with <see cref="MessageDraft.Keep"/>
    /// before the failure is said, so what was typed is never lost.
    /// </summary>
    public ActionRequest WithDraft(MessageDraft? draft)
    {
        if (Comment is not { } comment || draft is null)
        {
            return this;
        }

        async Task SendOrKeepAsync(string text, CancellationToken cancellationToken)
        {
            try
            {
                await comment.Send(text, cancellationToken);
                draft.Sent?.Invoke(text);
            }
            catch (AdoApiException ex) when (ex.WriteWasAccepted)
            {
                draft.Sent?.Invoke(text);
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && draft.Keep is not null && draft.ComesBack?.Invoke(ex) != true)
            {
                var failure = ex as AdoApiException;
                var kept = draft.Keep(draft.Typed ?? new DraftText(text, []), text, ex);
                if (ex is ActionNotSentException)
                {
                    throw new ActionNotSentException($"{ex.Message} {kept}");
                }

                throw new ActionFailedException($"{failure?.Message ?? $"It failed unexpectedly ({ex.GetType().Name})."} {kept}", ex)
                {
                    ReadAgain = failure?.WriteMayHaveArrived ?? true,
                };
            }
        }

        return this with { Comment = comment with { Draft = draft, Send = SendOrKeepAsync } };
    }

    /// <summary>
    /// A write whose body is a message typed in the dialog (a reply, a new comment): as
    /// <see cref="ForWriteWithComment"/>, but the text is required (Confirm stays off while it is empty) and the box takes
    /// several paragraphs (Enter starts a new line, Ctrl+Enter confirms).
    /// </summary>
    public static ActionRequest ForWriteWithMessage(
        string title,
        string consequence,
        Func<string, WriteRequest> request,
        string subject,
        string confirmText,
        string label,
        string placeholder,
        Func<string, CancellationToken, Task> send)
    {
        var action = ForWriteWithComment(title, consequence, request, subject, confirmText, label, placeholder, send);
        return action with { Comment = action.Comment! with { IsRequired = true, IsMultiline = true } };
    }

    /// <summary>
    /// A direct write (<see cref="ActionKind.Direct"/>): sent at once, without the dialog, and reported in the toast with
    /// Undo, which sends <paramref name="undo"/>'s request through the pipeline. The details are still the request as sent
    /// (<see cref="ForWrite"/>'s form), for the log's tests and the reviewer, though no dialog shows them.
    /// </summary>
    /// <param name="name">The action's name, one of <see cref="DirectActions.Names"/>: the log names it by this alone.</param>
    /// <param name="what">What it does, for the title and the toast: <c>Liked Ivo Sample's comment (!4821)</c>.</param>
    /// <param name="request">The method, the full address and the body as sent.</param>
    /// <param name="subject">What it is about.</param>
    /// <param name="send">Sends it.</param>
    /// <param name="undo">Builds the opposite action, itself a direct write.</param>
    public static ActionRequest ForDirectWrite(
        string name,
        string what,
        WriteRequest request,
        string subject,
        Func<CancellationToken, Task> send,
        Func<ActionRequest> undo)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(undo);
        if (!DirectActions.IsDirect(name))
        {
            throw new ArgumentException($"'{name}' is not in DirectActions.Names: a direct action is a decision made in review.", nameof(name));
        }

        return new ActionRequest(what, what, Show([request]), what, send)
        {
            Subject = subject,
            Name = name,
            Kind = ActionKind.Direct,
            IsWrite = true,
            Undo = undo,
            SuccessMessage = what,
        };
    }

    /// <summary>
    /// A write to Azure DevOps. Its details are the request as sent: <c>{METHOD} {uri}</c>, the content type when it
    /// is not plain JSON and the body.
    /// </summary>
    /// <param name="title">The dialog's title, a question.</param>
    /// <param name="consequence">One sentence on what happens.</param>
    /// <param name="request">The method, the full address and the body as sent.</param>
    /// <param name="subject">What it is about: <c>orders-api · Add retries</c>.</param>
    /// <param name="confirmText">The primary button's text.</param>
    /// <param name="send">Sends it.</param>
    public static ActionRequest ForWrite(
        string title,
        string consequence,
        WriteRequest request,
        string subject,
        string confirmText,
        Func<CancellationToken, Task> send)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ForWrites(title, consequence, [request], subject, confirmText, send);
    }

    /// <summary>
    /// Several writes sent one after the other (one per stage of a run): the details show every request as
    /// <see cref="ForWrite"/> shows one, in the order they are sent, a blank line between them.
    /// </summary>
    public static ActionRequest ForWrites(
        string title,
        string consequence,
        IReadOnlyList<WriteRequest> requests,
        string subject,
        string confirmText,
        Func<CancellationToken, Task> send)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentOutOfRangeException.ThrowIfZero(requests.Count);
        return new ActionRequest(title, consequence, Show(requests), confirmText, send) { Subject = subject, IsWrite = true };
    }

    /// <summary>Requests as the dialog shows them: each <c>{METHOD} {uri}</c>, its content type when not JSON and its body.</summary>
    internal static string Show(IReadOnlyList<WriteRequest> requests)
    {
        var shown = requests.Select(request =>
        {
            var contentType = request.ContentType is { } type ? $"Content-Type: {type}\n" : string.Empty;
            // A request documented without a body (Re-queue) says so, rather than ending at its address.
            var body = request.Body.Length == 0 ? "(no body)" : request.Body;
            var version = request.IfMatch is { } match ? $"If-Match: {match}\n" : string.Empty;
            return $"{request.Method} {request.Uri.AbsoluteUri}\n{contentType}{version}{body}";
        });
        return string.Join("\n\n", shown);
    }

    /// <summary>
    /// Something done on this computer alone after the dialog (clear the cache, discard a plan): nothing goes to Azure
    /// DevOps, so what is said while it runs and after it is always the action's own.
    /// </summary>
    /// <param name="title">The dialog's title, a question.</param>
    /// <param name="consequence">What happens, and that nothing is sent.</param>
    /// <param name="subject">What it is about, or null.</param>
    /// <param name="confirmText">The primary button's text.</param>
    /// <param name="run">Does it.</param>
    /// <param name="running">Said while it runs: <c>Discarding…</c></param>
    /// <param name="done">Said once it is done.</param>
    /// <param name="details">The technical block (what is deleted, by name), or none.</param>
    public static ActionRequest ForLocalChoice(
        string title,
        string consequence,
        string? subject,
        string confirmText,
        Func<CancellationToken, Task> run,
        string running,
        string done,
        string details = "") =>
        new(title, consequence, details, confirmText, run) { Subject = subject, SendingMessage = running, SuccessMessage = done };

    /// <summary>A question alone (<see cref="IsQuestion"/>): Confirm is an answer the caller goes on from.</summary>
    public static ActionRequest ForQuestion(string title, string consequence, string subject, string confirmText) =>
        new(title, consequence, string.Empty, confirmText, _ => Task.CompletedTask) { Subject = subject, IsQuestion = true };

    /// <summary>
    /// Puts <paramref name="text"/> on the clipboard (copy id, copy link): sends nothing to Azure DevOps, so it skips the
    /// confirmation, and the toast says what was copied. Fails when the clipboard did not take it.
    /// </summary>
    /// <param name="what">What is copied, for the title: <c>the id of !4821</c>.</param>
    /// <param name="text">The text copied: <c>4821</c>, or the web address.</param>
    /// <param name="successMessage">The toast: <c>Copied 4821</c>.</param>
    /// <param name="copy">Copies it (<c>ITextClipboard.SetTextAsync</c>); returns whether the clipboard took it.</param>
    public static ActionRequest Copy(string what, string text, string successMessage, Func<string, Task<bool>> copy)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(copy);
        return new ActionRequest(
            $"Copy {what}",
            "Puts it on the clipboard; nothing is sent to Azure DevOps.",
            text,
            "Copy",
            async _ =>
            {
                if (!await copy(text))
                {
                    throw new ActionFailedException(CopiedId.Failed);
                }
            })
        {
            Kind = ActionKind.Local,
            SendingMessage = "Copying…",
            SuccessMessage = successMessage,
        };
    }

    /// <summary>
    /// Opens a page in the browser: sends nothing to Azure DevOps, so it skips the confirmation and says so. Fails with
    /// the address when the browser did not open.
    /// </summary>
    /// <param name="what">What opens, for the title and the toast: <c>!4821</c>, <c>Task 4211</c>.</param>
    /// <param name="page">Whose page, for the consequence: <c>the pull request's</c>.</param>
    /// <param name="url">The address.</param>
    /// <param name="open">Opens it (<c>IUrlLauncher.OpenAsync</c>); returns whether the OS accepted it.</param>
    public static ActionRequest OpenInBrowser(string what, string page, Uri url, Func<Uri, Task<bool>> open)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(open);
        return new ActionRequest(
            $"Open {what} in the browser",
            $"Opens {page} page; nothing is sent to Azure DevOps.",
            url.AbsoluteUri,
            "Open",
            async _ =>
            {
                if (!await open(url))
                {
                    throw new ActionFailedException($"The browser did not open. The address is {url.AbsoluteUri}");
                }
            })
        {
            Kind = ActionKind.Local,
            SuccessMessage = $"Opened {what} in the browser.",
            Page = url,
        };
    }
}

/// <summary>The comment field of an action that takes one (<see cref="ActionRequest.ForWriteWithComment"/>).</summary>
/// <param name="Label">The field's label: <c>Comment (optional)</c>.</param>
/// <param name="Placeholder">The placeholder shown while it is empty.</param>
/// <param name="Details">The details as sent with a given comment.</param>
/// <param name="Send">Sends it with the comment typed.</param>
public sealed record ActionComment(
    string Label,
    string Placeholder,
    Func<string, string> Details,
    Func<string, CancellationToken, Task> Send)
{
    /// <summary>Confirm stays off until something other than white space is typed (a reply).</summary>
    public bool IsRequired { get; init; }

    /// <summary>The box takes several paragraphs: it grows with the text, Enter starts a new line and Ctrl+Enter confirms.</summary>
    public bool IsMultiline { get; init; }

    /// <summary>
    /// What the preview's mentions name: only what the page already knows (the people of the pull request), never read
    /// while typing. Null: every mention shows as typed (a person as <c>@unknown user</c>).
    /// </summary>
    public IMarkdownMentions? PreviewMentions { get; init; }

    /// <summary>
    /// What is suggested while <c>@</c>, <c>#</c> or <c>!</c> is typed, for a message whose mentions are sent as
    /// <c>@&lt;GUID&gt;</c> (a comment). Null: there is no list.
    /// </summary>
    public MentionLookup? Mentions { get; init; }

    /// <summary>Where images added to the message are uploaded, once it is confirmed and before it is sent; null: it takes none.</summary>
    public ImageTarget? Images { get; init; }

    /// <summary>Lets the dialog keep the message on this computer ("Save as draft"); null: it can only be sent.</summary>
    public MessageDraft? Draft { get; init; }

    /// <summary>The text in Azure DevOps the message changes, which the dialog begins with (<see cref="MessageEdit.Request"/>); null: a new one.</summary>
    public MessageEdit? Edit { get; init; }

    /// <summary>Whether <paramref name="text"/> can be sent: anything, unless <see cref="IsRequired"/>.</summary>
    public bool Accepts(string? text) => !IsRequired || !string.IsNullOrWhiteSpace(text);
}

/// <summary>The request a write sends, as <see cref="ActionRequest.ForWrite"/> shows it.</summary>
/// <param name="Method">The HTTP method: <c>PUT</c>, <c>PATCH</c>.</param>
/// <param name="Uri">The full address, query included.</param>
/// <param name="Body">The body as sent (serialized JSON); empty for a request sent without one (shown as "(no body)").</param>
/// <param name="ContentType">The content type when it is not <c>application/json</c>, else null.</param>
public sealed record WriteRequest(string Method, Uri Uri, string Body, string? ContentType = null)
{
    /// <summary>The version it replaces (the <c>If-Match</c> header), or null.</summary>
    public string? IfMatch { get; init; }

    /// <summary>
    /// A request with a JSON body, from what the client method that sends it is given: the same path, body and version, so
    /// what the dialog shows is what is sent.
    /// </summary>
    /// <param name="http">The connection's transport, which builds the address.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The client's path for it (<c>GitClient.PullRequestPath</c>).</param>
    /// <param name="body">The client's body for it.</param>
    /// <param name="type">The body's type in <c>AdoJsonContext</c>.</param>
    /// <param name="query">The query the client adds, or null.</param>
    /// <param name="apiVersion">The version the client asks for when it is not the usual one, else null.</param>
    /// <param name="contentType">The content type when it is not <c>application/json</c>, else null.</param>
    public static WriteRequest Json<TBody>(
        AdoHttp http,
        string method,
        string path,
        TBody body,
        JsonTypeInfo<TBody> type,
        AdoQuery? query = null,
        string? apiVersion = null,
        string? contentType = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        return new(method, http.BuildUri(path, query, apiVersion), JsonSerializer.Serialize(body, type), contentType);
    }

    /// <summary>A request sent without a body, as <see cref="Json{TBody}"/> builds one with it.</summary>
    public static WriteRequest WithoutBody(AdoHttp http, string method, string path, string? apiVersion = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        return new(method, http.BuildUri(path, apiVersion: apiVersion), string.Empty);
    }
}

/// <summary>How <see cref="ActionPipeline.RunAsync"/> ended.</summary>
public enum ActionOutcome
{
    /// <summary>Sent and accepted.</summary>
    Sent,

    /// <summary>The user cancelled; nothing was sent.</summary>
    Cancelled,

    /// <summary>Sent, and it failed; <see cref="ActionPipeline.LastResult"/> says why.</summary>
    Failed,

    /// <summary>Another action was waiting for confirmation or sending; nothing was sent.</summary>
    Busy,

    /// <summary>
    /// The action found, just before sending, that what the dialog showed is no longer the request to send (it threw
    /// <see cref="ActionNotSentException"/>): nothing was sent; <see cref="ActionPipeline.LastResult"/> says why.
    /// </summary>
    NotSent,
}

/// <summary>The result of the last action, shown until the next one or until dismissed.</summary>
/// <param name="Succeeded">Whether it worked.</param>
/// <param name="Message">What happened, safe to show.</param>
public sealed record ActionResult(bool Succeeded, string Message)
{
    /// <summary>A button on the toast (open the run just started beside), or null.</summary>
    public ActionFollowUp? FollowUp { get; init; }

    /// <summary>
    /// The other Undos of a batch (several tags added from one list), each a button of its own beside
    /// <see cref="FollowUp"/>.
    /// </summary>
    public IReadOnlyList<ActionFollowUp> MoreUndos { get; init; } = [];

    public bool HasMoreUndos => MoreUndos.Count > 0;

    /// <summary>The send failed on the connection itself (no answer, the sign-in): a batch sends no more.</summary>
    public bool ConnectionFailed { get; init; }

    /// <summary>It only offers the Undos that stay (<see cref="KeptUndos.Notice"/>): a notice that waited takes its place.</summary>
    internal bool IsOnlyKept { get; init; }

    /// <summary>
    /// <paramref name="last"/> with <paramref name="earlier"/>, when that is a failure, first in its message. One that only
    /// offers the Undos that stay gives way: the pipeline puts those under any notice.
    /// </summary>
    internal static ActionResult? WithFailure(ActionResult? earlier, ActionResult? last) =>
        earlier is not { Succeeded: false } || earlier.Message == ActionPipeline.FinishTheOpenActionFirst
            || last?.Message.StartsWith(earlier.Message, StringComparison.Ordinal) == true ? last
        : last is { IsOnlyKept: false } ? last with { Succeeded = false, Message = $"{earlier.Message}\n{last.Message}" }
        : earlier;

    /// <summary>
    /// This one with the Undos <paramref name="others"/> after its own, which is then called <paramref name="label"/> (null:
    /// as it is). The first is always <see cref="FollowUp"/>, when there is no other button.
    /// </summary>
    internal ActionResult WithUndos(IReadOnlyList<ActionFollowUp> others, string? label)
    {
        List<ActionFollowUp> undos = [.. MoreUndos, .. others];
        return FollowUp is { } own ? this with { FollowUp = own.IsUndo && label is not null ? own with { Label = label } : own, MoreUndos = undos }
            : undos.Count > 0 ? this with { FollowUp = undos[0], MoreUndos = [.. undos.Skip(1)] }
            : this;
    }

    internal static bool IsAboutTheConnection(AdoApiException? ex) =>
        ex?.Kind is AdoErrorKind.Network or AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired;
}

/// <summary>A button in a confirm dialog that does something beside the action (<see cref="ActionRequest.Offer"/>).</summary>
/// <param name="Text">The button's text.</param>
/// <param name="Run">Does it; it reports how it went itself.</param>
public sealed record ActionOffer(string Text, Func<Task> Run)
{
    /// <summary>What the user should know before confirming, in a box with the button; null: the button alone.</summary>
    public string? Heading { get; init; }

    /// <summary>The line under <see cref="Heading"/>.</summary>
    public string? Line { get; init; }
}
