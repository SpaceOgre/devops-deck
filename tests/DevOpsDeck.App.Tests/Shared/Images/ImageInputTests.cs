using Avalonia.Input;
using DevOpsDeck.App.Shared.Images;

namespace DevOpsDeck.App.Tests.Shared.Images;

/// <summary>What a paste asks the clipboard; the paste itself is in <c>ImageInputWindowTests</c>.</summary>
public class ImageInputTests
{
    [Test]
    public async Task A_clipboard_that_never_answers_does_not_keep_the_text_from_being_sent()
    {
        var never = new TaskCompletionSource<IAsyncDataTransfer?>();
        await Assert.That(() => ImageInput.OnClipboardAsync(() => never.Task, TimeSpan.FromMilliseconds(1))).Throws<TimeoutException>();
    }

    [Test]
    public async Task Text_on_it_is_no_image()
    {
        var item = new DataTransferItem();
        item.SetText("cell");
        var data = new DataTransfer();
        data.Add(item);
        await Assert.That(await ImageInput.OnClipboardAsync(() => Task.FromResult<IAsyncDataTransfer?>(data), TimeSpan.FromHours(1))).IsEmpty();
        await Assert.That(await ImageInput.OnClipboardAsync(() => Task.FromResult<IAsyncDataTransfer?>(null), TimeSpan.FromHours(1))).IsEmpty();
    }
}
