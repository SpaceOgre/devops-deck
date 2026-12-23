using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace DevOpsDeck.App.Shell;

/// <summary><see cref="IFileDialogs"/> through the window's Avalonia storage provider.</summary>
internal sealed class StorageFileDialogs(Func<TopLevel?> topLevel) : IFileDialogs
{
    public async Task<string?> PickFileAsync(string title, string filterName, IReadOnlyList<string> patterns)
    {
        if (topLevel() is not { } top)
        {
            return null;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(filterName) { Patterns = patterns }],
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        if (topLevel() is not { } top)
        {
            return null;
        }

        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    public async Task<string?> SaveFileAsync(string title, string suggestedName, string filterName, IReadOnlyList<string> patterns)
    {
        if (topLevel() is not { } top)
        {
            return null;
        }

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(filterName) { Patterns = patterns }],
        });
        return file?.TryGetLocalPath();
    }
}
