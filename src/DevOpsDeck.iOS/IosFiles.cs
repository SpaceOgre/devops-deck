using System.Runtime.InteropServices;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Writing;
using Foundation;
using PhotosUI;
using UIKit;
using UniformTypeIdentifiers;

namespace DevOpsDeck.PhoneUi;

/// <summary>A file the person chooses in one of iOS's own lists: the app gets that one, and asks for no permission.</summary>
internal static class IosFiles
{
    // The list's answer: iOS does not keep it alive.
    private static NSObject? _answer;

    /// <summary>The list of photos, for a comment; false when it could not be shown.</summary>
    internal static bool ChooseImage(CommentScreen screen)
    {
        using var settings = new PHPickerConfiguration
        {
            SelectionLimit = 1,
            Filter = PHPickerFilter.ImagesFilter,
            PreferredAssetRepresentationMode = PHPickerConfigurationAssetRepresentationMode.Compatible,
        };
        var answer = new PhotoAnswer();
        _answer = answer;
        var picker = new PHPickerViewController(settings) { Delegate = answer };
        if (IosWindow.Top is not { } top)
        {
            return false;
        }

        Host.App.BeginImage(screen);
        top.PresentViewController(picker, true, null);
        return true;
    }

    /// <summary>The list of files, for a team profile; false when it could not be shown.</summary>
    internal static bool ChooseProfile(Guid project)
    {
        if (IosWindow.Top is not { } top)
        {
            return false;
        }

        Host.App.Profiles.ChoosingFor = project;
        var answer = new ProfileAnswer();
        _answer = answer;

        // A copy of the one file. A profile is JSON, and not every place that keeps files says so.
        top.PresentViewController(new UIDocumentPickerViewController([UTTypes.Json, UTTypes.Data], true) { Delegate = answer }, true, null);
        return true;
    }

    // On another thread, until it is ended. The photo as it is where a text can hold its kind, else as iOS can give it.
    private static ChosenFile Read(NSItemProvider provider, CancellationToken ends)
    {
        var (kind, extension) = new[] { (UTTypes.Jpeg, ".jpg"), (UTTypes.Png, ".png"), (UTTypes.Gif, ".gif") }
            .Select(k => (Kind: k.Item1.Identifier, Extension: k.Item2))
            .FirstOrDefault(k => provider.HasItemConformingTo(k.Kind), (UTTypes.Image.Identifier, string.Empty));
        var loaded = new TaskCompletionSource<NSData?>();
        provider.LoadDataRepresentation(kind, (data, _) => loaded.TrySetResult(data));
        loaded.Task.Wait(ends);
        var name = provider.SuggestedName is { } suggested ? suggested + extension : null;
        if (loaded.Task.Result is not { } photo)
        {
            return new(name, null);
        }

        var content = new byte[(int)Math.Min((long)photo.Length, Phone.PhoneApp.MaxImageFile + 1)];
        Marshal.Copy(photo.Bytes, content, 0, content.Length);
        return new(name, content.AsMemory());
    }

    private sealed class PhotoAnswer : PHPickerViewControllerDelegate
    {
        public override void DidFinishPicking(PHPickerViewController picker, PHPickerResult[] results)
        {
            picker.DismissViewController(true, null);
            if (results.Length > 0)
            {
                var provider = results[0].ItemProvider;
                Host.App.ChooseImage(ends => Read(provider, ends));
            }
        }
    }

    private sealed class ProfileAnswer : UIDocumentPickerDelegate
    {
        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
        {
            if (urls is not [{ Path: { } path }, ..])
            {
                return;
            }

            try
            {
                using var file = File.OpenRead(path);
                var content = new byte[(int)Math.Min(file.Length, TeamProfile.MaxBytes + 1)];
                file.ReadExactly(content);
                Host.App.Profiles.Choose(Path.GetFileName(path), content);

                // The copy iOS made for the app.
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Host.App.Profiles.Choose(null, null);
            }
        }
    }
}
