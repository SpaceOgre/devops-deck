using DevOpsDeck.Phone;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>What the dots over a file or a log open: share, the browser, and the tools that had no room.</summary>
internal sealed class FileMenuSheetView : SheetView
{
    internal FileMenuSheetView(Shell shell, FileMenu menu)
        : base(shell, menu.Title)
    {
        Fill(Rows, [.. menu.Items.Select(item => Ui.ListRow(Ui.Icon(item.Icon), Ui.Text(item.Words), null, item.Words, () =>
        {
            Close();
            item.Run();
        }))]);
    }

    internal override bool IsOf(Screen screen) => screen is FileMenuSheet;
}
