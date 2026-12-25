using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Images;

/// <summary>
/// Images in the real window's boxes: what Ctrl+V and a drop do in a comment and in the Edit form, that pasted text stays the
/// box's own, and what shows under the box in Write and in Preview.
/// </summary>
public class ImageInputWindowTests
{
    private static readonly string[] _open = ["view:sprints", "scope:everyone", "select-work-item:4101", "focus:list"];

    [Test]
    public async Task A_comment_takes_a_pasted_picture_and_dropped_files_and_leaves_pasted_text_alone()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await StartAsync(window, shell, [.. _open, "new-comment"]);
            var actions = shell.Services.Actions;
            if (actions.Imaging.Images is not { } images)
            {
                found.Add("The comment's dialog takes no images");
                return;
            }

            var box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == ConfirmDialog.CommentPart);
            box.Focus();
            var clipboard = window.Clipboard!;

            await clipboard.SetTextAsync("see ");
            await PasteAsync();
            Expect("pasted text", "see ", 0);

            // A picture alone, at the caret.
            await clipboard.SetBitmapAsync(new Bitmap(new MemoryStream(SampleImages.Png(6, 4))));
            await PasteAsync();
            Expect("a pasted picture", "see \n\n![image-1](image-1.png)", 1);

            // Text and a picture of it, as an office program copies a cell: the text alone.
            var both = new DataTransfer();
            var item = new DataTransferItem();
            item.SetText("cell");
            item.SetBitmap(new Bitmap(new MemoryStream(SampleImages.Png(6, 4))));
            both.Add(item);
            await clipboard.SetDataAsync(both);
            await PasteAsync();
            Expect("text with a picture of it", "see \n\n![image-1](image-1.png)cell", 1);

            // Undo takes the paste back, as it does typing; the image stays listed.
            Keys.Press(window, Key.Z, RawInputModifiers.Control);
            await SettleAsync(window, shell);
            Expect("undo", "see \n\n![image-1](image-1.png)", 1);
            if (images.Ranges.Count != 1 || window.GetVisualDescendants().OfType<TextHighlights>().Single(h => h.Name == "PART_ImageHighlights").Ranges?.Count != 1)
            {
                found.Add("The image's place is not tinted");
            }

            using var folder = new TempFolder();
            var path = Path.Combine(folder.Path, "dropped.png");
            await File.WriteAllBytesAsync(path, SampleImages.Png(3, 3));
            var dropped = new DataTransfer();
            dropped.Add(DataTransferItem.CreateFile((await window.StorageProvider.TryGetFileFromPathAsync(new Uri(path)))!));
            var at = Boxes.Of(box, window).Center;
            window.DragDrop(at, Avalonia.Input.Raw.RawDragEventType.DragEnter, dropped, DragDropEffects.Copy, RawInputModifiers.None);
            window.DragDrop(at, Avalonia.Input.Raw.RawDragEventType.DragOver, dropped, DragDropEffects.Copy, RawInputModifiers.None);
            window.DragDrop(at, Avalonia.Input.Raw.RawDragEventType.Drop, dropped, DragDropEffects.Copy, RawInputModifiers.None);
            await images.WhenAddedAsync;
            await SettleAsync(window, shell);
            Expect("a dropped file", "see \n\n![image-1](image-1.png)\n\n![dropped](dropped.png)", 2);

            // × and then Undo: the line is back, and the image with it.
            var before = actions.Comment;
            images.RemoveCommand.Execute(images.Rows[1]);
            await SettleAsync(window, shell);
            Expect("×", "see \n\n![image-1](image-1.png)\n\n", 1);
            box.Focus();
            Keys.Press(window, Key.Z, RawInputModifiers.Control);
            await SettleAsync(window, shell);
            Expect("undo of ×", before.Replace("\r\n", "\n", StringComparison.Ordinal), 2);

            // The list is there while writing, and gone while the preview shows the pictures themselves.
            var view = window.GetVisualDescendants().OfType<TextImagesView>().Single(v => v.IsEffectivelyVisible);
            if (view.GetVisualDescendants().OfType<ImageThumbnail>().Count() != 2)
            {
                found.Add("Not every image is listed with its picture");
            }

            actions.TogglePreview();
            await SettleAsync(window, shell);
            if (view.IsEffectivelyVisible)
            {
                found.Add("The list shows in the preview");
            }

            if (actions.PendingConsequence?.Contains("2 images are uploaded", StringComparison.Ordinal) != true)
            {
                found.Add($"What is uploaded is not said: {actions.PendingConsequence}");
            }

            actions.CancelCommand.Execute(null);

            async Task PasteAsync()
            {
                box.Focus();
                Keys.Press(window, Key.V, RawInputModifiers.Control);
                await SettleAsync(window, shell);
                await images.WhenAddedAsync;
                await SettleAsync(window, shell);
            }

            void Expect(string after, string text, int count)
            {
                if (actions.Comment.Replace("\r\n", "\n", StringComparison.Ordinal) != text || images.Rows.Count != count)
                {
                    found.Add($"After {after}: {images.Rows.Count} images, \"{actions.Comment.ReplaceLineEndings("\\n")}\" {images.Refusal}");
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Undo_takes_back_a_chosen_person_a_chosen_work_item_and_an_image_one_by_one()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await StartAsync(window, shell, [.. _open, "new-comment"]);
            var actions = shell.Services.Actions;
            var box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == ConfirmDialog.CommentPart);
            box.Focus();
            var steps = new List<(string Shown, string Sent)>();

            await TypeAsync("Look @robin");
            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await KeepAsync();

            // An image that is still being read when the next choice is made.
            var read = new TaskCompletionSource();
            var adding = actions.Imaging.Images!.AddAsync([new ImageFile("plan.png", async () =>
            {
                await read.Task;
                return SampleImages.Png(3, 3);
            })]);
            await TypeAsync("and #41");
            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await SettleBoxAsync();
            read.SetResult();
            await adding;
            await KeepAsync();
            if (!steps[1].Shown.StartsWith("Look @Robin Sample and #41", StringComparison.Ordinal) || !steps[1].Shown.Contains("![plan](plan.png)", StringComparison.Ordinal)
                || !steps[1].Sent.StartsWith("Look @<5A3C1E00-0000-4000-8000-000000000002> and #41", StringComparison.Ordinal))
            {
                found.Add($"Both: {steps[1]}");
            }

            // Back to the text before the person, and forward again: at every step nobody else is told.
            for (var i = 0; i < 12 && box.Text!.Length > 0; i++)
            {
                Keys.Press(window, Key.Z, RawInputModifiers.Control);
                await SettleBoxAsync();
                Check("undo");
            }

            for (var i = 0; i < 12; i++)
            {
                Keys.Press(window, Key.Y, RawInputModifiers.Control);
                await SettleBoxAsync();
                Check("redo");
            }

            if (actions.Comment != steps[1].Shown)
            {
                found.Add($"Redone: {actions.Comment}");
            }

            actions.CancelCommand.Execute(null);

            async Task TypeAsync(string text)
            {
                foreach (var c in text)
                {
                    window.KeyTextInput(c.ToString());
                }

                await SettleBoxAsync();
            }

            async Task KeepAsync()
            {
                await SettleBoxAsync();
                steps.Add((actions.Comment, actions.SentComment));
            }

            // Told only while the whole name stands there.
            void Check(string after)
            {
                var told = actions.SentComment.Contains("@<", StringComparison.Ordinal);
                if (told && (!actions.Comment.Contains("@Robin Sample", StringComparison.Ordinal) || !actions.SentComment.Contains("Look @<5A3C1E00-0000-4000-8000-000000000002>", StringComparison.Ordinal)))
                {
                    found.Add($"After {after}: \"{actions.Comment}\" is sent as \"{actions.SentComment}\"");
                }
            }

            // The image is still being read, which the shell would wait for.
            async Task SettleBoxAsync()
            {
                await actions.Mentions!.Suggestions.WhenLoadedAsync();
                await Layouts.SettleAsync(window);
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Each_text_of_the_Edit_form_takes_its_own()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await StartAsync(window, shell, _open);
            Keys.Press(window, Key.E, RawInputModifiers.Shift);
            await SettleAsync(window, shell);
            var form = (EditWorkItemForm)shell.Services.Actions.PendingForm!;
            var boxes = window.GetVisualDescendants().OfType<TextBox>().Where(t => t.Name == "EntryBox" && t.IsEffectivelyVisible).ToList();
            await window.Clipboard!.SetBitmapAsync(new Bitmap(new MemoryStream(SampleImages.Png(6, 4))));
            boxes[1].Focus();
            boxes[1].CaretIndex = 0;
            Keys.Press(window, Key.V, RawInputModifiers.Control);
            await SettleAsync(window, shell);
            await form.Texts[1].Images.WhenAddedAsync;
            await SettleAsync(window, shell);

            if (form.Texts[0].Images.Rows.Count != 0 || form.Texts[1].Images.Rows.Count != 1 || !form.Texts[1].Text.StartsWith("![image-1](image-1.png)", StringComparison.Ordinal))
            {
                found.Add($"Pasted in the second text: {form.Texts[0].Images.Rows.Count} and {form.Texts[1].Images.Rows.Count} images");
            }

            if (form.Changes.Count != 1)
            {
                found.Add($"{form.Changes.Count} fields changed");
            }

            // A box nobody clicked into has no caret to go by: the image goes last.
            await form.Texts[0].Images.AddAsync([new ImageFile("last.png", () => Task.FromResult<byte[]?>(SampleImages.Png(2, 2)))]);
            await SettleAsync(window, shell);
            if (!form.Texts[0].Text.EndsWith("![last](last.png)", StringComparison.Ordinal))
            {
                found.Add("An image added to a text nobody clicked into is not at its end");
            }

            // An upload that fails while its text shows the preview is said all the same, above the texts.
            var actions = shell.Services.Actions;
            await form.Texts[0].Images.AddAsync([new ImageFile("not-allowed.png", () => Task.FromResult<byte[]?>(SampleImages.Png(2, 2)))]);
            form.Texts[0].IsPreviewing = true;
            actions.ConfirmCommand.Execute(null);
            await form.WhenCheckedAsync();
            actions.ConfirmCommand.Execute(null);
            await Layouts.UntilAsync(window, () => form.Images.Failure is not null && actions.PendingForm is not null, "the form comes back");
            await SettleAsync(window, shell);
            var said = window.GetVisualDescendants().OfType<AttentionBox>().Where(b => b.IsEffectivelyVisible && b.Title == "Not saved").ToList();
            if (said.Count != 1 || !form.Texts[0].IsPreviewing)
            {
                found.Add($"The failed upload is said {said.Count} times beside the preview");
            }

            actions.CancelCommand.Execute(null);
        });

        await Assert.That(problems).IsEmpty();
    }

    private static async Task StartAsync(MainWindow window, MainWindowViewModel shell, IEnumerable<string> actions)
    {
        shell.NavigateTo("sprints");
        await SettleAsync(window, shell);
        foreach (var action in actions)
        {
            shell.StartAction(action);
            await SettleAsync(window, shell);
        }
    }

    private static async Task SettleAsync(MainWindow window, MainWindowViewModel shell)
    {
        await shell.WhenIdleAsync();
        await Layouts.SettleAsync(window);
    }
}
