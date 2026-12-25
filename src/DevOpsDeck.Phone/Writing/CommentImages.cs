using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>An image of a comment that is being written, as it stands now.</summary>
/// <param name="Kept">What is kept of it.</param>
/// <param name="Stored">Its content, for the small picture, the preview and the upload.</param>
/// <param name="IsInText">The text shows it. One that it does not show is not uploaded.</param>
/// <param name="IsUploading">It is on its way.</param>
public sealed record CommentImage(KeptImage Kept, StoredImage Stored, bool IsInText = false, bool IsUploading = false)
{
    public string Name => Kept.Name;

    /// <summary>Its content, or null while there is none.</summary>
    public ReadOnlyMemory<byte>? Content => Stored is ImageContent content ? content.Bytes : null;

    /// <summary>What the line under its name says is something that went wrong.</summary>
    public bool HasFailed => !IsUploading && Kept.Upload switch
    {
        ImageUploaded => false,
        UploadRefused or UploadUnclear or UploadUnusable => true,
        NotUploaded => IsGone,
    };

    /// <summary>Under its name: its size, and what becomes of it.</summary>
    public string Line => IsUploading ? $"{Size}, uploading" : Kept.Upload switch
    {
        ImageUploaded => $"{Size}, in Azure DevOps already",
        UploadUnusable => "Uploaded, but it cannot be shown in the text",
        UploadRefused => IsGone ? Gone : "Not uploaded",
        UploadUnclear => IsGone ? Gone : "No clear answer, so it may not be uploaded",
        NotUploaded => IsGone ? Gone : $"{Size}, {(IsInText ? "uploaded when you send" : "not in the text, so not uploaded")}",
    };

    /// <summary>What the button beside it does, for a screen reader.</summary>
    public string RemoveName => $"Remove {Name}";

    private string Size => TextImage.SizeText(Kept.Bytes) + (Kept.IsSmaller ? ", made smaller" : string.Empty);

    private const string Gone = "Not on the phone any more";

    private bool IsGone => Stored switch
    {
        ImageGone => true,
        ImageContent or ImageNotReadable => false,
    };

    /// <summary>It is to be sent before the text is.</summary>
    internal bool IsWaiting => IsInText && Kept.Upload switch
    {
        ImageUploaded => false,
        NotUploaded or UploadRefused or UploadUnclear or UploadUnusable => true,
    };

    /// <summary>Why the text cannot be sent with it, or null.</summary>
    internal string? Problem => !IsWaiting ? null : Kept.Upload switch
    {
        ImageUploaded => null,
        UploadUnusable => $"Remove {Name} first.",
        NotUploaded or UploadRefused or UploadUnclear => Stored switch
        {
            ImageContent => null,
            ImageGone => $"{Name} is not on the phone any more. Remove it, and add it again.",
            ImageNotReadable => $"The phone cannot read {Name} just now. Close this and open it again.",
        },
    };
}

/// <summary>
/// The images added to one comment, in the order they were added. What stands in the text is <see cref="ImagePlaces"/>' to say, the
/// parser of the preview; <see cref="CommentPage"/> changes the text, keeps both and sends them.
/// </summary>
public sealed class CommentImages
{
    private List<CommentImage> _all = [];
    private IReadOnlyList<string> _missing = [];

    // What a comment that is changed names already: nobody added these here.
    private readonly HashSet<string> _there = new(StringComparer.Ordinal);
    private readonly HashSet<Uri> _shownThere = [];

    public IReadOnlyList<CommentImage> All => _all;

    /// <summary>Where the text names them, to be tinted.</summary>
    public IReadOnlyList<(int Start, int Length)> Ranges { get; private set; } = [];

    /// <summary>One was chosen and is being made ready: the text is not complete yet.</summary>
    public bool IsAdding { get; internal set; }

    /// <summary>Why the last one was not added, until the next is chosen or the text is changed.</summary>
    public string? Refusal { get; internal set; }

    /// <summary>It has as many as it can have.</summary>
    internal bool IsFull => _all.Count >= PrepareImage.MaxImages;

    /// <summary>None can be added now.</summary>
    public bool TakesNoMore => IsAdding || IsFull;

    /// <summary>Why none can be added, or null.</summary>
    public string? Full => IsFull ? $"It can have {PrepareImage.MaxImages} images. Remove one to add another." : null;

    /// <summary>
    /// That the text names an image nobody added to it (a line that was pasted), a whole sentence; null when it names none. Said, and
    /// not refused.
    /// </summary>
    public string? Missing => _missing.Count == 0 ? null
        : $"{WordText.Join(_missing)} {(_missing.Count == 1 ? "is" : "are")} in the text but not among its images, so no picture shows there.";

    /// <summary>Why the text cannot be sent as it is, or null.</summary>
    public string? Problem => IsAdding ? "Making the image ready" : _all.Select(i => i.Problem).FirstOrDefault(p => p is not null);

    /// <summary>What is kept of them.</summary>
    internal IReadOnlyList<KeptImage> Kept => [.. _all.Select(i => i.Kept)];

    /// <summary>The names a new one may not have: also of images that the text names and does not have.</summary>
    internal IReadOnlyCollection<string> Taken(string text) => [.. _all.Select(i => i.Name), .. ImagePlaces.Others(text, [])];

    /// <summary>The next one to upload, or null when all that the text shows are in Azure DevOps.</summary>
    internal CommentImage? NextToUpload => _all.Find(i => i.IsWaiting);

    /// <summary>What to say after a text that was not saved: which of its images are in Azure DevOps all the same. Null when none is.</summary>
    internal string? Uploaded => _all.Count(i => i is { IsInText: true, Kept.Upload: ImageUploaded }) switch
    {
        0 => null,
        1 => "Its image is in Azure DevOps already, and is used when you save again.",
        _ => "Its images are in Azure DevOps already, and are used when you save again.",
    };

    /// <summary><paramref name="text"/> with the address of each that is in Azure DevOps.</summary>
    internal string WithAddresses(string text) => ImagePlaces.Replace(
        text, _all.Where(i => i.Kept.Upload is ImageUploaded).ToDictionary(i => i.Name, i => ((ImageUploaded)i.Kept.Upload).Address.AbsoluteUri, StringComparer.Ordinal));

    /// <summary>The same with as many characters as each address will have in place of one not known yet: how long the text gets.</summary>
    internal string WithRoom(string text, Func<string, int> lengthOf) => ImagePlaces.Replace(
        WithAddresses(text), _all.Where(i => i.Kept.Upload is not ImageUploaded).ToDictionary(i => i.Name, i => new string('x', lengthOf(i.Name)), StringComparer.Ordinal));

    /// <summary>These were kept, without their contents: <see cref="ReadAsync"/> gets them.</summary>
    internal void Take(IEnumerable<KeptImage> kept) =>
        _all = [.. kept.Select(k => new CommentImage(k, _all.Find(i => i.Kept.Id == k.Id)?.Stored ?? new ImageNotReadable()))];

    /// <summary>Reads the contents that are not there yet; whether it found any.</summary>
    internal async Task<bool> ReadAsync(KeptTexts texts)
    {
        var hasRead = false;
        foreach (var id in _all.Where(i => i.Stored is ImageNotReadable).Select(i => i.Kept.Id).ToList())
        {
            var stored = await Task.Run(() => texts.ReadImage(id));
            hasRead |= Change(id, i => i with { Stored = stored });
        }

        return hasRead;
    }

    internal void Add(KeptImage image, ReadOnlyMemory<byte> content) => _all.Add(new CommentImage(image, new ImageContent(content)));

    internal void Remove(Guid id) => _all.RemoveAll(i => i.Kept.Id == id);

    /// <summary>How far its upload is.</summary>
    internal void Set(Guid id, ImageUpload upload, bool isUploading = false) => Change(id, i => i with { Kept = i.Kept with { Upload = upload }, IsUploading = isUploading });

    /// <summary>
    /// The comment said this in Azure DevOps: a name in it is not said to be <see cref="Missing"/>, and the preview shows its pictures.
    /// </summary>
    internal void WasThere(string text)
    {
        _there.UnionWith(ImagePlaces.Others(text, []));
        _shownThere.UnionWith(ImagePlaces.Addresses(text).Select(a => Uri.TryCreate(a, UriKind.Absolute, out var uri) ? uri : null).OfType<Uri>());
    }

    /// <summary>The comment had this picture when it was read.</summary>
    internal bool StoodThere(Uri picture) => _shownThere.Contains(picture);

    /// <summary>The text is this now. One that it does not name any more stays: it goes by its own cross, or with the comment.</summary>
    internal void Follow(string text)
    {
        IReadOnlyList<string> names = [.. _all.Select(i => i.Name)];
        var places = ImagePlaces.Find(text, names);
        Ranges = [.. places.Select(p => (p.Start, p.Length))];
        _missing = [.. ImagePlaces.Others(text, names).Where(n => !_there.Contains(n))];
        var shown = places.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        _all = [.. _all.Select(i => i with { IsInText = shown.Contains(i.Name) })];
    }

    /// <summary>What goes into <paramref name="text"/> at the caret for an image: a line of its own, with an empty one between it and other text.</summary>
    internal static string LineAt(string text, int caret, string image)
    {
        var before = text.AsSpan(0, caret);
        var after = text.AsSpan(caret);
        var above = before[before.TrimEnd().Length..];
        var below = after[..^after.TrimStart().Length];
        return Breaks(above, before.Length) + image + Breaks(below, after.Length);

        // The line breaks that are missing to two; none where no text stands on that side.
        static string Breaks(ReadOnlySpan<char> gap, int side) => gap.Length == side ? string.Empty : new('\n', Math.Max(0, 2 - gap.Count('\n')));
    }

    private bool Change(Guid id, Func<CommentImage, CommentImage> change)
    {
        if (_all.FindIndex(i => i.Kept.Id == id) is >= 0 and var at)
        {
            // Another list: what was given to a screen stays as it was.
            _all = [.. _all];
            _all[at] = change(_all[at]);
            return true;
        }

        return false;
    }
}
