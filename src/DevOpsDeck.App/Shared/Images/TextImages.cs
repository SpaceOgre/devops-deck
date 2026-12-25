using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>The box a text is typed in, for what the list of images changes in it.</summary>
public interface ITextImageBox
{
    /// <summary>The text, and where the caret stands (after what is selected).</summary>
    (string Text, int Caret) Now { get; }

    /// <summary>How many more characters it takes; null for any number.</summary>
    int? Room { get; }

    /// <summary>Puts <paramref name="text"/> in place of a part of the text, as typing would: Undo takes it back.</summary>
    void Replace(int start, int length, string text);
}

/// <summary>What the text belongs to, for the words around its images.</summary>
/// <param name="WhenUploaded">Under an image: <c>uploaded when you send</c>.</param>
/// <param name="NotDone">Heads a failure: <c>Not sent</c>.</param>
/// <param name="AlsoNot">What did not happen because of it: <c>the comment was not sent either</c>.</param>
public sealed record ImageWords(string WhenUploaded, string NotDone, string AlsoNot)
{
    public static ImageWords Comment { get; } = new("uploaded when you send", "Not sent", "the comment was not sent either");

    public static ImageWords Edit { get; } = new("uploaded when you save", "Not saved", "your changes were not saved either");

    public static ImageWords WikiPage { get; } = new("uploaded when you save", "Not saved", "the page was not saved either");
}

/// <summary>Why something with images did not go through, in a box beside the text that stays.</summary>
public sealed record ImageFailure(string Title, string Detail);

/// <summary>
/// The images added to one text (a comment, a description) and not yet in Azure DevOps. The text names each by its file name;
/// <see cref="UploadAsync"/>, called by nothing but the confirmed send, uploads those the text shows, once each, and gives
/// the text with their addresses. Until then nothing leaves the computer. Holds no Avalonia type.
/// </summary>
public sealed partial class TextImages : ObservableObject
{
    private readonly ImageTarget _target;
    private readonly ImageWords _words;
    private readonly Func<string> _text;
    private readonly Action<string> _setText;

    // Taken away with ×: Undo in the box brings a line back, and its image with it. The newest last, as many as a text can have.
    private readonly List<TextImageRow> _removed = [];
    private IReadOnlyList<string> _missing = [];
    private int _adding;
    private int _elsewhere;
    private bool _isClosed;

    /// <param name="target">Where they go.</param>
    /// <param name="words">What the text is part of.</param>
    /// <param name="text">The text now.</param>
    /// <param name="setText">Sets it, while no box is shown (<see cref="Box"/>).</param>
    public TextImages(ImageTarget target, ImageWords words, Func<string> text, Action<string> setText)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _words = words ?? throw new ArgumentNullException(nameof(words));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _setText = setText ?? throw new ArgumentNullException(nameof(setText));
        Preview = new LocalImages(this);
    }

    public ObservableCollection<TextImageRow> Rows { get; } = [];

    /// <summary>Shows them in the text's preview, from this computer.</summary>
    public LocalImages Preview { get; }

    /// <summary>The box the text is typed in while one is shown; its view sets it.</summary>
    public ITextImageBox? Box { get; set; }

    /// <summary>Asks for a file and gives its path, or null; without it the button is not there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPick))]
    public partial Func<Task<string?>>? Pick { get; set; }

    public bool CanPick => Pick is not null;

    /// <summary>Why a file was not added, until the next one is.</summary>
    [ObservableProperty]
    public partial string? Refusal { get; private set; }

    /// <summary>Why the last send did not go through, until an image is removed or it is sent again.</summary>
    [ObservableProperty]
    public partial ImageFailure? Failure { get; private set; }

    /// <summary>Where the text names its images, to be tinted.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<(int Start, int Length)> Ranges { get; private set; } = [];

    /// <summary>A file is being read: the text is not complete yet.</summary>
    public bool IsAdding => _adding > 0;

    /// <summary>Completes when no file is being read.</summary>
    public Task WhenAddedAsync { get; private set; } = Task.CompletedTask;

    /// <summary>The images the text shows that are not in Azure DevOps.</summary>
    public IReadOnlyList<TextImageRow> ToUpload => [.. Rows.Where(r => r.IsInText && r.Address is null)];

    /// <summary>In the dialog's foot: <c>Uploads 1 image</c>; null when none is.</summary>
    public string? CountText => ToUpload is { Count: > 0 and var count } ? $"Uploads {WordText.Count(count, "image")}" : null;

    /// <summary>What confirming does with them, a whole sentence; null when nothing.</summary>
    public string? Consequence => UploadsInWords(ToUpload.Count, _target.Place) is { } uploads ? Missing is { } missing ? $"{uploads} {missing}" : uploads : Missing;

    /// <summary>
    /// That the text names an image file nobody added to it (a line copied from another text), a whole sentence; null when it
    /// names none. It is said and not refused: a text that was there before can have such a line.
    /// </summary>
    public string? Missing => _missing.Count == 0 ? null
        : $"{WordText.Join(_missing)} {(_missing.Count == 1 ? "is" : "are")} in the text but not among its images, so no picture shows there.";

    /// <summary>The names of those files.</summary>
    public IReadOnlyList<string> MissingNames => _missing;

    /// <summary>That <paramref name="count"/> images are uploaded first, and for what; null for none.</summary>
    public static string? UploadsInWords(int count, string place) =>
        count == 0 ? null : $"{WordText.Count(count, "image")} {(count == 1 ? "is" : "are")} uploaded to Azure DevOps first, for {place}.";

    /// <summary>Why the text cannot be sent as it is, or null.</summary>
    public string? Problem => IsAdding ? "Reading the image…"
        : Rows.FirstOrDefault(r => r is { IsInText: true, State: UploadUnusable }) is { } unusable ? $"Remove {unusable.Name} first."
        : null;

    /// <summary>The uploads a confirm sends before the text, as the dialog shows them.</summary>
    public IReadOnlyList<WriteRequest> Requests => [.. ToUpload.Select(r => _target.Request(r.FileName, r.Image.Size))];

    /// <summary>Raised when anything a dialog around the text says may have changed.</summary>
    public event EventHandler? Changed;

    // ---- Adding and removing ----

    [RelayCommand]
    private async Task ChooseAsync()
    {
        if (Pick is { } pick && await pick() is { } path)
        {
            await AddAsync([ImageFile.FromPath(path)]);
        }
    }

    /// <summary>
    /// Reads and checks <paramref name="files"/> and puts a line for each into the text at the caret. One after the other, also
    /// when more are added meanwhile, so no two get one name. Nothing is sent.
    /// </summary>
    public Task AddAsync(IReadOnlyList<ImageFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return AddAsync(() => Task.FromResult(files));
    }

    /// <summary>The same for files that are still to be found (on the clipboard): the text counts as not complete from now on.</summary>
    public Task AddAsync(Func<Task<IReadOnlyList<ImageFile>>> find)
    {
        ArgumentNullException.ThrowIfNull(find);
        _adding++;
        Tell();
        return WhenAddedAsync = AddAfterAsync(WhenAddedAsync, find);
    }

    private async Task AddAfterAsync(Task before, Func<Task<IReadOnlyList<ImageFile>>> find)
    {
        // Found at once: what is on the clipboard now is what was pasted.
        var finding = find();
        await before;
        try
        {
            var files = await finding;
            if (files.Count == 0)
            {
                return;
            }

            Refusal = null;
            List<string> refused = [];
            foreach (var file in files)
            {
                if (Rows.Count >= PrepareImage.MaxImages)
                {
                    refused.Add($"A text can have {PrepareImage.MaxImages} images: the rest were not added.");
                    break;
                }

                switch (await PrepareAsync(file))
                {
                    case TextImage when _isClosed:
                        return; // the text is gone
                    case TextImage image when LineFor(image.Markdown) is var (caret, line) && (Box?.Room is not { } room || line.Length <= room):
                        Rows.Add(new TextImageRow(image, _target.NewFileName(image.Name), _words.WhenUploaded));
                        Replace(caret, 0, line);
                        break;
                    case TextImage image:
                        // Cut off, its line would be text of no use.
                        refused.Add($"The text has no room left for {image.Name}, so it was not added.");
                        break;
                    case ImageRefusal refusal:
                        refused.Add(refusal.Reason);
                        break;
                    default:
                        throw new System.Diagnostics.UnreachableException();
                }
            }

            Refusal = refused.Count == 0 ? null : string.Join("\n", refused);
        }
        finally
        {
            _adding--;
            TextChanged();
        }
    }

    private async Task<PreparedImage> PrepareAsync(ImageFile file)
    {
        // Also the names the text uses for images it does not have: a line of an older text must not get this one's address.
        IReadOnlyList<string> taken = [.. Rows.Concat(_removed).Select(r => r.Name), .. ImagePlaces.Others(_text(), [])];
        try
        {
            return await file.ReadAsync() is { } content
                ? await Task.Run(() => PrepareImage.Run(file.Name, content, taken))
                : PrepareImage.TooLarge(file.Name);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Gone, locked, a folder, a drive that does not answer: it is the person's own file, so its name says enough.
            return new ImageRefusal($"{file.Name ?? "What was pasted"} could not be read.");
        }
    }

    // On a line of its own, with an empty one between it and text it follows or precedes.
    private (int Caret, string Line) LineFor(string image)
    {
        var (text, caret) = Box?.Now ?? (_text(), _text().Length);
        var before = text.AsSpan(0, caret);
        var after = text.AsSpan(caret);
        var gapBefore = before[before.TrimEnd().Length..];
        var gapAfter = after[..^after.TrimStart().Length];
        return (caret, $"{Breaks(before.Length == gapBefore.Length, gapBefore)}{image}{Breaks(after.Length == gapAfter.Length, gapAfter)}");

        // The line breaks missing to the two that make an empty line; none where no text stands on that side.
        static string Breaks(bool isAlone, ReadOnlySpan<char> gap) => isAlone ? string.Empty : new('\n', Math.Max(0, 2 - gap.Count('\n')));
    }

    private void Replace(int start, int length, string with)
    {
        if (Box is { } box)
        {
            box.Replace(start, length, with);
        }
        else
        {
            _setText(string.Concat(_text().AsSpan(0, start), with, _text().AsSpan(start + length)));
        }
    }

    /// <summary>Takes it out of the list, and its lines out of the text.</summary>
    [RelayCommand]
    public void Remove(TextImageRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!Rows.Contains(row))
        {
            return;
        }

        while (ImagePlaces.Find(_text(), [row.Name]) is [.., var last])
        {
            var (start, length) = ImagePlaces.ToRemove(_text(), last);
            var before = _text().Length;
            Replace(start, length, string.Empty);
            if (_text().Length >= before)
            {
                break; // a box that takes no change
            }
        }

        Rows.Remove(row);
        _removed.Add(row);
        if (_removed.Count > PrepareImage.MaxImages)
        {
            _removed.RemoveAt(0);
        }

        Failure = null;
        TextChanged();
    }

    /// <summary>The text changed: which images it shows now, those among them whose line Undo brought back.</summary>
    public void TextChanged()
    {
        BringBack();
        _missing = ImagePlaces.Others(_text(), [.. Rows.Select(r => r.Name)]);
        if (Rows.Count > 0 || Ranges.Count > 0)
        {
            var places = ImagePlaces.Find(_text(), [.. Rows.Select(r => r.Name)]);
            var shown = places.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var row in Rows)
            {
                row.IsInText = shown.Contains(row.Name);
            }

            Ranges = [.. places.Select(p => (p.Start, p.Length))];
        }

        Tell();
    }

    private void BringBack()
    {
        if (_removed.Count == 0)
        {
            return;
        }

        var back = ImagePlaces.Find(_text(), [.. _removed.Select(r => r.Name)]).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var row in _removed.Where(r => back.Contains(r.Name)).Take(PrepareImage.MaxImages - Rows.Count).ToList())
        {
            _removed.Remove(row);
            Rows.Add(row);
        }
    }

    private void Tell()
    {
        OnPropertyChanged(nameof(IsAdding));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(Consequence));
        OnPropertyChanged(nameof(Problem));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The text is another one now: its images go.</summary>
    public void Clear()
    {
        Rows.Clear();
        _removed.Clear();
        (Refusal, Failure) = (null, null);
        TextChanged();
    }

    /// <summary>The dialog closed for good: a file still being read is not added to what comes after it.</summary>
    public void Close()
    {
        _isClosed = true;
        Box = null;
    }

    /// <summary>Those of an earlier dialog of the same text, as far as their uploads came.</summary>
    public void Take(IEnumerable<TextImageRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        foreach (var row in rows)
        {
            Rows.Add(row);
        }

        TextChanged();
    }

    /// <summary>The images of a text kept on this computer, read again; one that no longer reads is left out, and its line is said (<see cref="Missing"/>).</summary>
    public async Task RestoreAsync(IReadOnlyList<(string Name, byte[] Content)> images)
    {
        ArgumentNullException.ThrowIfNull(images);
        var prepared = await Task.Run(() => images.Select(i => PrepareImage.Run(i.Name, i.Content, [])).ToList());
        foreach (var (image, (name, _)) in prepared.Zip(images))
        {
            if (image is TextImage own && own.Name == name)
            {
                Rows.Add(new TextImageRow(own, _target.NewFileName(name), _words.WhenUploaded));
            }
        }

        TextChanged();
    }

    // ---- Sending ----

    /// <summary><paramref name="text"/> with the address of each image that is in Azure DevOps; the others keep their names.</summary>
    public string WithAddresses(string text) => ImagePlaces.Replace(text, Addresses());

    /// <summary>The same with as many characters as each address will have in place of one not known yet: how long the text gets.</summary>
    public string WithRoom(string text) => ImagePlaces.Replace(
        text, Rows.ToDictionary(r => r.Name, r => r.Address ?? new string('x', _target.AddressLength(r.FileName)), StringComparer.Ordinal));

    /// <summary>
    /// <paramref name="text"/> without the lines of its images that are not in Azure DevOps, for a place that cannot hold
    /// them, and the names of those left out.
    /// </summary>
    public (DraftText Text, IReadOnlyList<string> LeftOut) WithoutTheRest(DraftText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<string> names = [.. Rows.Where(r => r.Address is null).Select(r => r.Name)];
        List<string> leftOut = [];
        while (ImagePlaces.Find(text.Text, names) is [.., var last])
        {
            var (start, length) = ImagePlaces.ToRemove(text.Text, last);
            text = new(
                text.Text.Remove(start, length),
                [.. text.Mentions.Where(m => m.Start < start || m.Start >= start + length).Select(m => m.Start < start ? m : m with { Start = m.Start - length })]);
            leftOut.Insert(0, last.Name);
        }

        return (text, [.. leftOut.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>The same as it is shown before the uploads: an address not known yet is said in words.</summary>
    public string AsShown(string text) => ImagePlaces.Replace(
        text, Rows.ToDictionary(r => r.Name, r => r.Address ?? $"(the address {r.Name} gets when it is uploaded)", StringComparer.Ordinal));

    /// <summary>The addresses known, by name.</summary>
    public IReadOnlyDictionary<string, string> Addresses() =>
        Rows.Where(r => r.Address is not null).ToDictionary(r => r.Name, r => r.Address!, StringComparer.Ordinal);

    /// <summary>
    /// Uploads the images <paramref name="text"/> shows, one after the other, each once: what is there already is not sent
    /// again. Gives the text with their addresses. One that does not go through ends it: <see cref="Failure"/> says so, and
    /// an <see cref="ActionFailedException"/> is thrown, so its text is never sent without it.
    /// </summary>
    /// <param name="text">The text as it is sent.</param>
    /// <param name="goOn">Whether the connection is still the one it was confirmed for; asked before each upload and at the end.</param>
    /// <param name="alreadyThere">How many images of other texts sent with this one are in Azure DevOps, for a failure's words.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public async Task<string> UploadAsync(string text, Func<bool> goOn, int alreadyThere, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(goOn);
        Failure = null;
        var shown = ImagePlaces.Find(text, [.. Rows.Select(r => r.Name)]).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        List<TextImageRow> rows = [.. Rows.Where(r => shown.Contains(r.Name))];
        _elsewhere = alreadyThere;
        foreach (var row in rows.Where(r => r.Address is null))
        {
            ThrowIfOver(goOn);
            if (row.State is UploadUnusable)
            {
                throw Fail(row, rows, Unusable(row), null);
            }

            string? address;
            try
            {
                address = await _target.UploadAsync(row.FileName, row.Image.Content, cancellationToken);
            }
            catch (AdoApiException ex) when (ex.WriteWasAccepted)
            {
                address = null; // taken, and the answer could not be read
            }
            catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
            {
                row.State = new UploadRefused();
                throw Fail(row, rows, $"{What(row, rows)} could not be uploaded, so {_words.AlsoNot}.{Still(rows)}", ex);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // It may be there, under the name it had: the next try is another file.
                row.State = new UploadUnclear();
                row.FileName = _target.NewFileName(row.Name);
                throw Fail(row, rows, $"There was no clear answer to the upload of {row.Name}, so {_words.AlsoNot}.{Still(rows)} Trying again can leave a copy in Azure DevOps that no text shows.", ex);
            }

            row.State = address is null ? new UploadUnusable() : new UploadedImage(address);
            if (address is null)
            {
                throw Fail(row, rows, Unusable(row), null);
            }
        }

        ThrowIfOver(goOn);
        return WithAddresses(text);
    }

    /// <summary>A new try starts: what the last one said is over.</summary>
    public void ClearFailure() => Failure = null;

    /// <summary>The text itself was refused after its images were uploaded: said, and they are used by the next try.</summary>
    public void TextRefused(string text, string reason)
    {
        var count = ImagePlaces.Find(text, [.. Addresses().Keys]).Select(p => p.Name).Distinct(StringComparer.Ordinal).Count();
        Failure = new(_words.NotDone, count == 0 ? reason : $"{reason} {AlreadyThere(count)}");
    }

    /// <summary>What to add to a failure's words when <paramref name="count"/> images of the text were uploaded before it.</summary>
    public static string AlreadyThere(int count) =>
        $"{WordText.Count(count, "image")} {(count == 1 ? "is" : "are")} in Azure DevOps already and {(count == 1 ? "is" : "are")} not uploaded again.";

    private static void ThrowIfOver(Func<bool> goOn)
    {
        if (!goOn())
        {
            throw new ActionFailedException("The connection changed, so nothing more was sent.") { IsBeforeWrite = true };
        }
    }

    private ActionFailedException Fail(TextImageRow row, List<TextImageRow> rows, string detail, Exception? inner)
    {
        var reason = inner is AdoApiException ? $" {inner.Message}" : string.Empty;
        var there = _elsewhere + rows.Count(r => r.Address is not null && !ReferenceEquals(r, row));
        Failure = new(_words.NotDone, $"{detail}{(there == 0 ? string.Empty : $" {AlreadyThere(there)}")}{reason}");
        TextChanged();
        var message = $"{_words.NotDone}: {Failure.Detail}";
        return inner is null ? new(message) { IsBeforeWrite = true } : new(message, inner) { IsBeforeWrite = true };
    }

    private string Unusable(TextImageRow row) =>
        $"Azure DevOps took {row.Name}, but the text cannot show it from there, so {_words.AlsoNot}. Remove it from the text to go on.";

    private static string What(TextImageRow row, List<TextImageRow> rows) => rows.Count == 1 ? "The image" : row.Name;

    private static string Still(List<TextImageRow> rows) => $" Your text and the image{(rows.Count == 1 ? string.Empty : "s")} are still here.";
}
