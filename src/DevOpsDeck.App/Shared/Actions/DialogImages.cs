using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// The images of the message <see cref="ActionPipeline"/>'s dialog shows (<see cref="ActionComment.Images"/>): uploaded once
/// it is confirmed, then the text is sent with their addresses. When an upload fails, or the text is refused after them, the
/// same dialog opens again with everything in it. A text that may have arrived never comes back this way. When a dialog that
/// came back is closed, or the connection changes during the uploads, the text is kept as a draft where it can be one.
/// </summary>
public sealed partial class DialogImages : ObservableObject
{
    private readonly ActionPipeline _pipeline;
    private bool _asksAgain;

    // The dialog open now came back after a failure: nothing else holds its text.
    private bool _cameBack;
    private DraftText? _closedWith;

    internal DialogImages(ActionPipeline pipeline)
    {
        _pipeline = pipeline;
        _pipeline.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActionPipeline.Comment))
            {
                Images?.TextChanged();
            }
            else if (e.PropertyName == nameof(ActionPipeline.Pending) && _cameBack && _pipeline.Pending is null)
            {
                _closedWith = _pipeline.Drafting.Typed(); // its people are forgotten next
            }
        };
    }

    /// <summary>The open message's images, or null when it takes none.</summary>
    [ObservableProperty]
    public partial TextImages? Images { get; private set; }

    /// <summary>Asks for an image file and gives its path, or null when none was chosen; the shell sets it.</summary>
    public Func<Task<string?>>? Pick { get; set; }

    /// <summary>The read of an image being added, or null.</summary>
    internal Task? Adding => Images is { IsAdding: true } images ? images.WhenAddedAsync : null;

    /// <summary>The confirm button's text after a failure: <c>Try again</c>; else null.</summary>
    internal string? ConfirmText => Images?.Failure is null ? null : "Try again";

    /// <summary>What confirming does first, after <paramref name="consequence"/>.</summary>
    internal string? Consequence(string? consequence) => Images?.Consequence is { } uploads ? $"{consequence} {uploads}" : consequence;

    /// <summary>The technical block: the uploads in order, then the request with the text as it will read.</summary>
    internal string? Details(ActionRequest? pending, string text)
    {
        if (Images is not { Rows.Count: > 0 } images)
        {
            return pending?.DetailsFor(text);
        }

        var own = pending?.DetailsFor(images.AsShown(text));
        return images.Requests is { Count: > 0 } uploads ? $"{ActionRequest.Show(uploads)}\n\n{own}" : own;
    }

    /// <summary>Runs <paramref name="action"/>'s dialog with <paramref name="ask"/>, and again for as long as it comes back.</summary>
    internal async Task<ActionOutcome> AskedAsync(ActionRequest action, Func<Task<ActionOutcome>> ask)
    {
        if (action.Comment?.Images is not { } target)
        {
            return await ask();
        }

        var images = new TextImages(target, action.Comment.Edit is null ? ImageWords.Comment : ImageWords.Edit, () => _pipeline.Comment, text => _pipeline.Comment = text) { Pick = Pick };
        images.Changed += OnChanged;
        Images = images;
        (_asksAgain, _cameBack, _closedWith) = (false, false, null);
        try
        {
            var outcome = await ask();
            while (_asksAgain)
            {
                _cameBack = true;
                outcome = await ask();
            }

            if (_cameBack && outcome == ActionOutcome.Cancelled && !_pipeline.Drafting.WasSaved && _closedWith is { } typed
                && Keep(action, typed, "It was not sent.") is { } kept)
            {
                _pipeline.ReportSuccess($"It was not sent. {kept}");
            }

            _pipeline.Editing.Ended(outcome, images);
            return outcome;
        }
        finally
        {
            images.Changed -= OnChanged;
            images.Close();
            Images = null;
            _cameBack = false;
        }
    }

    /// <summary>The same dialog opens again with everything in it: what was confirmed did not go through.</summary>
    internal void ComeBack() => _asksAgain = true;

    /// <summary>What the dialog that opens starts with: the text it had when it comes back, else null.</summary>
    internal DraftText? TakeAgain()
    {
        var again = _asksAgain ? _pipeline.Drafting.LastConfirmed : null;
        _asksAgain = false;
        return again;
    }

    /// <summary>Uploads what <paramref name="text"/> shows, then sends the action with the addresses in it.</summary>
    internal async Task SendAsync(ActionRequest action, string text, CancellationToken cancellationToken)
    {
        // Of an earlier try: whether this one comes back is decided below.
        action.Comment?.Draft?.ComesBack = null;
        if (Images is not { } images || (images.Rows.Count == 0 && !_cameBack))
        {
            await action.SendAsync(text, cancellationToken);
            return;
        }

        var era = _pipeline.Era;
        bool GoesOn() => era == _pipeline.Era && RemovedProject.Of(action) is null;
        string sent;
        try
        {
            sent = await images.UploadAsync(text, GoesOn, alreadyThere: 0, cancellationToken);
        }
        catch (ActionFailedException) when (GoesOn())
        {
            _asksAgain = true;
            throw;
        }
        catch (ActionFailedException ex) when (_pipeline.Drafting.LastConfirmed is not null)
        {
            // The dialog cannot come back on another connection.
            throw Keep(action, _pipeline.Drafting.LastConfirmed, ex.Message) is { } kept
                ? new ActionFailedException($"{ex.Message} {kept}", ex) { IsBeforeWrite = true }
                : ex;
        }

        // Refused for certain, so the same dialog can send it again: a draft is not kept beside it.
        bool ComesBack(Exception ex) => ex is AdoApiException { WriteMayHaveArrived: false } && GoesOn();
        if (action.Comment?.Draft is { Typed: { } typed } draft)
        {
            draft.Typed = WithAddresses(typed);
            draft.ComesBack = ComesBack;
        }

        try
        {
            await action.SendAsync(sent, cancellationToken);
        }
        catch (AdoApiException ex) when (ComesBack(ex))
        {
            images.TextRefused(text, $"Azure DevOps did not take the text. {ex.Message}");
            _asksAgain = true;
            throw;
        }
    }

    // Keeps a text that was not sent as a draft, with the images that are in Azure DevOps, and gives the words for it; null
    // when the message can be no draft.
    private string? Keep(ActionRequest action, DraftText typed, string why)
    {
        if (action.Comment?.Draft?.Keep is not { } keep || Images is not { } images || string.IsNullOrWhiteSpace(typed.Text))
        {
            return null;
        }

        var (text, leftOut) = images.WithoutTheRest(typed);
        var without = leftOut.Count == 0 ? string.Empty
            : $"{WordText.Join(leftOut)} {(leftOut.Count == 1 ? "is" : "are")} not in it, as a draft cannot hold images yet: add {(leftOut.Count == 1 ? "it" : "them")} again.";
        if (string.IsNullOrWhiteSpace(text.Text))
        {
            return "Nothing is kept: a draft cannot hold images yet.";
        }

        var draft = WithAddresses(text);
        return $"{keep(draft, draft.Text, new ActionNotSentException($"{why} {without}".TrimEnd()))} {without}".TrimEnd();
    }

    /// <summary><paramref name="typed"/> with the addresses of the images uploaded so far, its people where they then stand.</summary>
    internal DraftText WithAddresses(DraftText typed)
    {
        if (Images?.Addresses() is not { Count: > 0 } addresses)
        {
            return typed;
        }

        var places = ImagePlaces.Find(typed.Text, [.. addresses.Keys]);
        return new(
            ImagePlaces.Replace(typed.Text, addresses),
            [.. typed.Mentions.Select(m => m with { Start = m.Start + places.Where(p => p.AddressStart < m.Start).Sum(p => addresses[p.Name].Length - p.Name.Length) })]);
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        _pipeline.Drafting.Say(null);
        _pipeline.WarningChanged();
        _pipeline.Editing.Changed();
    }
}
