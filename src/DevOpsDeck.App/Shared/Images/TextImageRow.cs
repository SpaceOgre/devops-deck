using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>Nothing of it was sent.</summary>
public sealed record NotUploaded;

/// <summary>It is in Azure DevOps, at the address its text names it by: a web address, or its path in a wiki's repository.</summary>
public sealed record UploadedImage(string Address);

/// <summary>Azure DevOps did not take it.</summary>
public sealed record UploadRefused;

/// <summary>No clear answer: it may be there. Uploading it again leaves at most a copy no text names.</summary>
public sealed record UploadUnclear;

/// <summary>It was taken, and the answer held no address a text may name: uploading it again would answer the same.</summary>
public sealed record UploadUnusable;

/// <summary>How far one image's upload came.</summary>
public union UploadState(NotUploaded, UploadedImage, UploadRefused, UploadUnclear, UploadUnusable);

/// <summary>One image in the list under a text.</summary>
public sealed partial class TextImageRow : ObservableObject
{
    private static readonly string _tooLargeToShow =
        $". Over {DescriptionImages.MaxBytes / (1024 * 1024)} MB, so this app shows only its name; the browser shows it.";

    private readonly string _whenUploaded;

    internal TextImageRow(TextImage image, string fileName, string whenUploaded)
    {
        Image = image;
        FileName = fileName;
        _whenUploaded = whenUploaded;
    }

    public TextImage Image { get; }

    public string Name => Image.Name;

    /// <summary>What it is called in Azure DevOps.</summary>
    internal string FileName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line), nameof(HasFailed))]
    public partial UploadState State { get; internal set; } = new NotUploaded();

    /// <summary>Whether the text shows it: one it does not show is not uploaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line), nameof(HasFailed))]
    public partial bool IsInText { get; internal set; }

    public string? Address => State is UploadedImage uploaded ? uploaded.Address : null;

    public bool HasFailed => State is UploadRefused or UploadUnclear or UploadUnusable;

    /// <summary>Under its name: its size and what becomes of it.</summary>
    public string Line => State switch
    {
        UploadedImage => $"{Image.Size}, in Azure DevOps already",
        UploadRefused => "Not uploaded",
        UploadUnclear => "No clear answer, so it may not be uploaded",
        UploadUnusable => "Uploaded, but it cannot be shown in the text",
        NotUploaded => IsInText ? $"{Image.Size}, {_whenUploaded}{(Image.Content.Length > DescriptionImages.MaxBytes ? _tooLargeToShow : string.Empty)}" : $"{Image.Size}, not in the text, so not uploaded",
    };

    public string RemoveName => $"Remove {Name}";
}
