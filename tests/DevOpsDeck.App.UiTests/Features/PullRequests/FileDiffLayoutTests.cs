using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// The file diff in a real (headless) visual tree, swept from 1440 px down to 400 (a detail pane shown beside, the
/// narrowest place it appears) in both modes: the header's buttons wrap and never leave the pane or lie over each
/// other, the diff's columns never overlap and fit the pane, side by side falls back to unified below its width, only
/// the rows in view are laid out, and a copy holds the lines without numbers or marks.
/// </summary>
public class FileDiffLayoutTests
{
    private const int Narrowest = 400;

    private static LoadedFileDiff Sample(int lines = 60)
    {
        var old = new StringBuilder();
        var @new = new StringBuilder();
        for (var i = 1; i <= lines; i++)
        {
            old.Append("    var value").Append(i).Append(" = Compute(\"tenant\", ").Append(i).Append(");\n");
            @new.Append("    var value").Append(i).Append(i % 10 == 0 ? " = ComputeForTenant(\"tenant\", " : " = Compute(\"tenant\", ").Append(i).Append(");\n");
        }

        var file = new ChangedFile("/src/Export/Generated/Contracts/V2/TenantScopedExportRetryBudgetSnapshot.cs", FileChangeKind.Renamed, "/src/Export/OldName.cs");
        return LoadFileDiff.Compare(file, Encoding.UTF8.GetBytes(old.ToString()), Encoding.UTF8.GetBytes(@new.ToString()), 2, CancellationToken.None);
    }

    private sealed class Host(LoadedFileDiff loaded) : IFileDiffHost
    {
        public Task<LoadedFileDiff> LoadAsync(ChangedFile file, CancellationToken cancellationToken) => Task.FromResult(loaded);

        public bool MoveFile(int delta) => false;

        public void CloseDiff()
        {
        }

        public Task CopyPathAsync(ChangedFile file) => Task.CompletedTask;

        public Task OpenInBrowserAsync(ChangedFile file) => Task.CompletedTask;

        public void SaveMode(DiffMode mode)
        {
        }

        public void SelectThread(ThreadRow thread)
        {
        }

        public void CommentOnLine()
        {
        }

        public void Shown()
        {
        }
    }

    [Test]
    [Arguments(DiffMode.Unified, false)]
    [Arguments(DiffMode.SideBySide, false)]
    [Arguments(DiffMode.Unified, true)]
    [Arguments(DiffMode.SideBySide, true)]
    public async Task Nothing_leaves_the_pane_or_overlaps_down_to_its_narrowest(DiffMode mode, bool findOpen)
    {
        var problems = await HeadlessApp.RunAsync(() => Task.FromResult(Sweep(mode, findOpen)));

        await Assert.That(problems).IsEmpty();
    }

    private static List<string> Sweep(DiffMode mode, bool findOpen)
    {
        var problems = new List<string>();
        var loaded = Sample();
        using var diff = new FileDiffViewModel(new Host(loaded), mode);
        diff.Show(loaded.File, 3, 9);
        var view = new FileDiffView { DataContext = diff };
        var window = new Window { Width = 1440, Height = 900, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        if (findOpen)
        {
            // The find box with a count and a highlighted word: the header's second line and the marks beside the bar.
            diff.Find.PickWord("Compute");
            diff.Find.OpenFind();
            diff.Find.FindText = "tenant";
        }

        foreach (var width in LayoutWidths.Sweep(1440, Narrowest))
        {
            window.Width = width;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var at = $"{mode}{(findOpen ? " with find" : string.Empty)} at {width}";
            var bounds = new Rect(view.Bounds.Size);

            var expected = mode == DiffMode.SideBySide && view.Bounds.Width >= FileDiffViewModel.SideBySideMinWidth ? DiffMode.SideBySide : DiffMode.Unified;
            if (diff.Layout?.Mode != expected)
            {
                problems.Add($"{at}: drawn {diff.Layout?.Mode}, expected {expected}");
            }

            if (mode == DiffMode.SideBySide && expected == DiffMode.Unified && diff.ModeNote is null)
            {
                problems.Add($"{at}: no note says side by side fell back");
            }

            var buttons = view.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
            var boxes = buttons.Select(b => (Button: b, Box: b.TranslatePoint(default, view) is { } p ? new Rect(p, b.Bounds.Size) : default)).ToList();
            foreach (var (button, box) in boxes)
            {
                if (box.Right > bounds.Right + 0.5 || box.X < -0.5)
                {
                    problems.Add($"{at}: {ToolTip.GetTip(button) ?? button.Content} leaves the pane ({box.X:F0}..{box.Right:F0} of {bounds.Width:F0})");
                }
            }

            for (var i = 0; i < boxes.Count; i++)
            {
                for (var j = i + 1; j < boxes.Count; j++)
                {
                    if (boxes[i].Box.Intersects(boxes[j].Box) && boxes[i].Box.Intersect(boxes[j].Box) is { Width: > 0.5, Height: > 0.5 })
                    {
                        problems.Add($"{at}: {ToolTip.GetTip(boxes[i].Button)} lies over {ToolTip.GetTip(boxes[j].Button)}");
                    }
                }
            }

            foreach (var part in view.GetVisualDescendants().OfType<Control>().Where(c => c is FindBox or DiffMarkStrip && c.IsEffectivelyVisible))
            {
                var box = part.TranslatePoint(default, view) is { } p ? new Rect(p, part.Bounds.Size) : default;
                if (box.Right > bounds.Right + 0.5 || box.X < -0.5 || box.Width < 1)
                {
                    problems.Add($"{at}: the {part.GetType().Name} is at {box.X:F0}..{box.Right:F0} of {bounds.Width:F0}");
                }
            }

            var control = view.GetVisualDescendants().OfType<DiffView>().Single();
            if (control.Bounds.Width > bounds.Width + 0.5)
            {
                problems.Add($"{at}: the diff is {control.Bounds.Width:F0} wide in a {bounds.Width:F0} pane");
            }

            var columns = control.ColumnsAt(control.Bounds.Width);
            var parts = diff.Layout?.Mode == DiffMode.SideBySide
                ? new[] { columns.OldNumber, columns.LeftMark, columns.LeftText, columns.RightNumber, columns.RightMark, columns.RightText }
                : [columns.OldNumber, columns.NewNumber, columns.UnifiedMark, columns.UnifiedText];
            for (var i = 0; i < parts.Length; i++)
            {
                if (parts[i].Width < 0 || parts[i].Right > control.Bounds.Width + 0.5)
                {
                    problems.Add($"{at}: column {i} at {parts[i].X:F0}+{parts[i].Width:F0} leaves the diff");
                }

                if (i > 0 && parts[i].X < parts[i - 1].Right - 0.5)
                {
                    problems.Add($"{at}: column {i} overlaps column {i - 1}");
                }
            }

            var textColumn = diff.Layout?.Mode == DiffMode.SideBySide ? columns.LeftText : columns.UnifiedText;
            if (textColumn.Width < 80)
            {
                problems.Add($"{at}: only {textColumn.Width:F0} px left for the code");
            }
        }

        window.Close();
        return problems;
    }

    [Test]
    public async Task Only_the_rows_in_view_are_laid_out_and_a_copy_has_no_numbers_or_marks()
    {
        var (visible, rows, copied, firstLine) = await HeadlessApp.RunAsync(() =>
        {
            var loaded = Sample(lines: 5000);
            using var diff = new FileDiffViewModel(new Host(loaded), DiffMode.Unified);
            diff.Show(loaded.File, 0, 1);
            diff.ExpandAll();
            var view = new FileDiffView { DataContext = diff };
            var window = new Window { Width = 1200, Height = 900, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var control = view.GetVisualDescendants().OfType<DiffView>().Single();
            var (first, last) = control.VisibleRows();
            control.SelectAll();
            var text = control.SelectedText ?? string.Empty;
            window.Close();
            return Task.FromResult((last - first + 1, diff.Layout!.Rows.Count, text, text.Split(Environment.NewLine)[0]));
        });

        await Assert.That(rows).IsGreaterThan(5000);
        await Assert.That(visible).IsLessThan(60);
        await Assert.That(firstLine).IsEqualTo("    var value1 = Compute(\"tenant\", 1);");
        await Assert.That(copied).DoesNotContain("+    var");
        await Assert.That(copied).DoesNotContain("1    var");
        await Assert.That(copied.Split(Environment.NewLine).Length).IsEqualTo(rows);
    }
}
