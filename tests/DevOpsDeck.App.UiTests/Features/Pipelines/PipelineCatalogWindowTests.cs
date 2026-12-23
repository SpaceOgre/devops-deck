using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

public class PipelineCatalogWindowTests
{
    [Test]
    public async Task The_catalog_virtualizes_folder_rows_and_navigation_preserves_selection()
    {
        const int perFolder = 50;
        var folders = new[] { "Apps", "Build", "Deploy", "Tools" };
        var definitions = new JsonArray();
        foreach (var number in Enumerable.Range(1, folders.Length * perFolder))
        {
            definitions.Add(new JsonObject
            {
                ["id"] = 8000 + number,
                ["name"] = $"CI {number:D3}",
                ["path"] = $"\\{folders[(number - 1) / perFolder]}",
            });
        }

        var response = new JsonObject { ["count"] = definitions.Count, ["value"] = definitions }.ToJsonString();
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo(PipelinesFeature.PageKey);
            shell.StartAction("view:pipelines");
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            var catalog = ((PipelinesViewModel)shell.CurrentPage!).PipelineList;
            var view = window.GetVisualDescendants().OfType<PipelinesView>().Single();
            var list = view.FindControl<VirtualizedListBox>("CatalogList")!;
            var last = catalog.VisibleRows[^1];
            var realised = list.GetVisualDescendants().OfType<PipelineRow>().Count();
            if (catalog.Groups.Count != folders.Length || catalog.VisibleRows.Count != folders.Length * perFolder
                || realised is < 1 or > 45 || list.ContainerFromItem(last) is not null)
            {
                found.Add($"Expected {folders.Length} folders and {folders.Length * perFolder} pipelines with a screenful of controls. Found {catalog.Groups.Count} folders, {catalog.VisibleRows.Count} pipelines and {realised} controls.");
            }

            var boundary = catalog.Groups[0].Rows[^1];
            var nextFolder = catalog.Groups[1];
            var next = nextFolder.Rows[0];
            catalog.Detail.Selection.SelectRow(boundary);
            ListKeyboard.FocusRow(window, boundary);
            await Layouts.SettleAsync(window);
            if (list.ContainerFromItem(boundary) is not ListBoxItem { IsFocused: true, IsSelected: true })
            {
                found.Add("Focusing an off-screen pipeline did not scroll it into view.");
            }

            await Press(Key.J, PhysicalKey.J, "j");
            if (catalog.Detail.Selected != next || list.ContainerFromItem(next) is not ListBoxItem { IsFocused: true, IsSelected: true }
                || list.ContainerFromItem(nextFolder) is not ContentPresenter)
            {
                found.Add("The down key did not skip the folder header and focus its first pipeline.");
            }

            shell.Panes.Focus(Pane.Detail);
            await Layouts.SettleAsync(window);
            var scroll = (ScrollViewer)list.Scroll!;
            scroll.ScrollToEnd();
            await Layouts.SettleAsync(window);

            // Use a row that has not had focus. Avalonia can retain the previous focused container for tab navigation.
            var returnTo = nextFolder.Rows[1];
            var autoScroll = list.AutoScrollToSelectedItem;
            list.AutoScrollToSelectedItem = false;
            catalog.Detail.Selection.SelectRow(returnTo);
            await Layouts.SettleAsync(window);
            var stillRealised = list.ContainerFromItem(returnTo) is not null;
            if (shell.Panes.Focused != Pane.Detail || stillRealised)
            {
                found.Add($"The pane return check started in {shell.Panes.Focused} at offset {scroll.Offset.Y:0}, with the selected pipeline realised: {stillRealised}.");
            }

            await Press(Key.F6, PhysicalKey.F6);
            if (shell.Panes.Focused != Pane.List || catalog.Detail.Selected != returnTo
                || list.ContainerFromItem(returnTo) is not ListBoxItem { IsFocused: true, IsSelected: true })
            {
                found.Add("Returning to the list did not scroll the selected pipeline into view and focus it.");
            }

            list.AutoScrollToSelectedItem = autoScroll;
            var filter = view.FindControl<TextBox>("PipelineSearchBox")!;
            filter.Focus();
            filter.Text = nextFolder.Title;
            await Layouts.SettleAsync(window);
            if (catalog.Groups.Count != 1 || catalog.VisibleRows.Count != perFolder || catalog.Detail.Selected != returnTo)
            {
                found.Add($"Filtering by {nextFolder.Title} showed {catalog.Groups.Count} folders and {catalog.VisibleRows.Count} pipelines, with {catalog.Detail.Selected?.Id} selected instead of {returnTo.Id}.");
            }

            await Press(Key.Escape, PhysicalKey.Escape);
            if (list.ContainerFromItem(returnTo) is not ListBoxItem { IsFocused: true, IsSelected: true })
            {
                found.Add("Escape from the filter did not focus the selected pipeline.");
            }

            filter.Text = "Missing pipeline";
            await Layouts.SettleAsync(window);
            if (list.Items.Count != 1 || list.Items[0] is not PipelineListNotice notice
                || list.ContainerFromItem(notice) is not ContentPresenter || list.SelectedItem is not null)
            {
                found.Add("An empty filter result did not show a non-selectable notice.");
            }

            async Task Press(Key key, PhysicalKey physical, string? symbol = null)
            {
                window.KeyPress(key, RawInputModifiers.None, physical, symbol);
                window.KeyRelease(key, RawInputModifiers.None, physical, symbol);
                await Layouts.SettleAsync(window);
            }
        },
        before: fixtures =>
        {
            fixtures.Capture.MapBody = (uri, body) => uri.Contains("includeLatestBuilds=true", StringComparison.Ordinal) ? response : body;
            fixtures.Capture.EmptyList = uri => uri.Contains("/_apis/build/builds?", StringComparison.Ordinal) && uri.Contains("$top=12", StringComparison.Ordinal);
        });

        await Assert.That(problems).IsEmpty();
    }
}
