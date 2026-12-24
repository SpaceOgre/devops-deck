using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// The images of the message <see cref="ActionPipeline"/>'s dialog shows (<see cref="ActionComment.Images"/>): uploaded once
/// it is confirmed, then the text is sent with their addresses. When an upload fails, or the text is refused after them, the
/// same dialog opens again with everything in it. A text that may have arrived never comes back this way.
/// </summary>
public sealed partial class DialogImages : ObservableObject
{
    private readonly ActionPipeline _pipeline;
    private bool _asksAgain;

    internal DialogImages(ActionPipeline pipeline)
    {
        _pipeline = pipeline;
        _pipeline.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActionPipeline.Comment))
            {
                Images?.TextChanged();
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

        var images = new TextImages(target, ImageWords.Comment, () => _pipeline.Comment, text => _pipeline.Comment = text) { Pick = Pick };
        images.Changed += OnChanged;
        Images = images;
        try
        {
            ActionOutcome outcome;
            do
            {
                outcome = await ask();
            }
            while (_asksAgain);

            return outcome;
        }
        finally
        {
            images.Changed -= OnChanged;
            images.Close();
            Images = null;
        }
    }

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
        if (Images is not { Rows.Count: > 0 } images)
        {
            await action.SendAsync(text, cancellationToken);
            return;
        }

        var era = _pipeline.Era;
        bool GoesOn() => era == _pipeline.Era && RemovedProject.Of(action) is null;
        string sent;
        try
        {
            sent = await images.UploadAsync(text, GoesOn, cancellationToken);
        }
        catch (ActionFailedException) when (GoesOn())
        {
            _asksAgain = true;
            throw;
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
    }
}
