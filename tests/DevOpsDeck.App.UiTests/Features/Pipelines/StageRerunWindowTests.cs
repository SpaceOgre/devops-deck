using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// The Rerun button and menu of a stage in the app's window: seen under the pointer, on the chosen stage and with the
/// keyboard in it, without anything moving or a refresh closing it; beside a long state; the same menu on a line, a box and with the menu key, in boxes and in lanes.
/// </summary>
public class StageRerunWindowTests
{
    private static readonly bool[] _withAndWithoutMenu = [true, false];

    [Test]
    public async Task The_button_shows_without_moving_anything_and_the_menu_opens_from_the_line_the_box_and_the_keyboard()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var tab = (PipelineRunItemTab)shell.OpenBeside(new ItemRef("pipelinerun", "9210"))!;
                await shell.WhenIdleAsync();
                await tab.Detail.Picture.Loaded;
                await Layouts.SettleAsync(window);
                await CheckAsync("lanes", StagePictureMode.Lanes);

                shell.StartAction("open-in-main");
                await Layouts.SettleAsync(window);
                await CheckAsync("boxes", StagePictureMode.Boxes);

                // A box: the same menu, and none on the skipped stage's.
                var smoke = Box("Smoke tests");
                RightClick(smoke);
                await Layouts.SettleAsync(window);
                Expect("a right click on the box", ["Rerun failed jobs", "Rerun the whole stage"]);
                await CloseAsync();
                RightClick(Box("Deploy to Prod"));
                await Layouts.SettleAsync(window);
                Expect("a right click on a skipped stage's box", []);

                smoke.Focus();
                Keys.Press(window, Key.Apps, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                Expect("the menu key on the box", ["Rerun failed jobs", "Rerun the whole stage"]);
                await CloseAsync();

                // Chosen: its line is marked and has its button, and the dialog comes from an entry.
                tab.Detail.Picture.Choose("smoke_tests");
                await Layouts.SettleAsync(window);
                if (Button("Smoke tests").Opacity < 1 || Button("Build API").Opacity > 0)
                {
                    found.Add("the chosen stage alone should show its button");
                }

                Button("Smoke tests").Open();
                await Layouts.SettleAsync(window);
                var opener = Button("Smoke tests");
                var opened = (Control)TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement()!;
                var menu = opened.FindAncestorOfType<MenuBase>(includeSelf: true)!;
                var (buttonRight, menuRight) = (opener.PointToScreen(new Point(opener.Bounds.Width, 0)).X, menu.PointToScreen(new Point(menu.Bounds.Width, 0)).X);
                if (Math.Abs(buttonRight - menuRight) > 2)
                {
                    found.Add($"the menu ends at {menuRight}, its button at {buttonRight}");
                }

                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await tab.Detail.WhenPreparedAsync();
                await test.Services.Actions.WhenConfirmingAsync();
                await Layouts.SettleAsync(window);
                var facts = window.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "PART_Facts" && c.IsEffectivelyVisible);
                if (facts.ItemCount != 3 || facts.Bounds.Height < 60)
                {
                    found.Add($"the dialog's table has {facts.ItemCount} rows in {facts.Bounds.Height:0} px");
                }

                test.Services.Actions.Cancel();

                // A refresh: of the same, with the menu open or the keyboard on the button, nothing moves; of a changed stage the
                // keyboard stays on that stage's button.
                var run = tab.Detail.Selected!;
                foreach (var hasMenu in _withAndWithoutMenu)
                {
                    Press(Button("Smoke tests")).Focus(NavigationMethod.Tab);
                    if (hasMenu)
                    {
                        Button("Smoke tests").Open();
                    }

                    await Layouts.SettleAsync(window);
                    var had = Focused();
                    run.ApplyStages(Copy(run.Snapshot!.Stages!), run.Snapshot.FinishedAt!.Value);
                    await Layouts.SettleAsync(window);
                    if (!ReferenceEquals(had, Focused()) || Open().Count != (hasMenu ? 2 : 0))
                    {
                        found.Add($"a refresh of the same left {Open().Count} lines open and the keyboard on {Focused()}, which was on {had}");
                    }

                    run.ApplyStages(
                        [.. Copy(run.Snapshot.Stages!).Select(s => s.RefName == "smoke_tests" ? s with { Unexplained = hasMenu ? new StageUnexplained(StageUnexplainedReason.NoCheckFound, null) : null } : s)],
                        run.Snapshot.FinishedAt!.Value);
                    await Layouts.SettleAsync(window);
                    if (!ReferenceEquals(Press(Button("Smoke tests")), Focused()) || Open().Count > 0)
                    {
                        found.Add($"after a changed stage (menu open: {hasMenu}) the keyboard is on {Focused()}, {Open().Count} lines open");
                    }
                }

                // A check with a long name, in the side pane at its narrowest and wider: the state trims, the name does not.
                var plain = (PipelineRunItemTab)shell.OpenBeside(new ItemRef("pipelinerun", "9109"))!;
                await shell.WhenIdleAsync();
                await plain.Detail.Picture.Loaded;
                var read = plain.Detail.Selected!;
                var check = new StageCheckSnapshot(StageCheckOutcome.CheckFailed, "Business hours of every region that this environment serves", null, null, null, []);
                read.ApplyStages(
                    [.. read.Snapshot!.Stages!.Select(s => s.RefName == "deploy_prod" ? s with { Result = StageResult.Failed, StoppedBy = check } : s)], read.Snapshot.FinishedAt!.Value);
                foreach (var width in new[] { LayoutWidths.Token("Size.Window.MinWidth"), 1200, 1440 })
                {
                    window.Width = width;
                    await Layouts.SettleAsync(window);
                    var button = Button("Deploy to Prod");
                    var line = button.FindAncestorOfType<PriorityRowPanel>()!;
                    var texts = line.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).ToList();
                    var name = texts.Single(t => t.Text == "Deploy to Prod");
                    var state = texts.Single(t => t.Text!.StartsWith("check failed: Business", StringComparison.Ordinal));
                    if (name.TextLayout.TextLines[0].HasCollapsed || name.Bounds.Width < 60 || Boxes.Of(state, line).Right > line.Bounds.Width + 0.5
                        || Boxes.Of(button, line).Right > Boxes.Of(state, line).Left + 0.5 || (string?)ToolTip.GetTip(state) != state.Text)
                    {
                        found.Add($"{width} px: the name is {name.Bounds.Width:0} wide, the button at {Boxes.Of(button, line)}, the state at {Boxes.Of(state, line)} of {line.Bounds.Width:0}");
                    }
                }

                static Button Press(ActionMenuButton button) => button.GetVisualDescendants().OfType<Button>().First();

                object? Focused() => TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement();

                // As another read gives them: new objects all through.
                static IReadOnlyList<StageSnapshot> Copy(IReadOnlyList<StageSnapshot> stages) =>
                    [.. stages.Select(s => s with { FailedJobs = [.. s.FailedJobs], Jobs = s.Jobs is { } jobs ? [.. jobs.Select(j => j with { })] : null })];

                async Task CheckAsync(string form, StagePictureMode mode)
                {
                    if (tab.Detail.Picture.Mode != mode)
                    {
                        found.Add($"{form}: shows {tab.Detail.Picture.Mode}");
                    }

                    window.MouseMove(new Point(1, 1));
                    await Layouts.SettleAsync(window);
                    var button = Button("Build API");
                    var line = button.FindAncestorOfType<Border>()!;
                    while (!line.Classes.Contains("stage-head"))
                    {
                        line = line.FindAncestorOfType<Border>()!;
                    }

                    line.BringIntoView();
                    await Layouts.SettleAsync(window);
                    var before = Places(line);
                    if (button.Opacity > 0)
                    {
                        found.Add($"{form}: the button shows with the pointer elsewhere");
                    }

                    window.MouseMove(Boxes.Of(line, window).Center);
                    await Layouts.SettleAsync(window);
                    if (button.Opacity < 1 || Places(line) != before)
                    {
                        found.Add($"{form}: under the pointer the button is at {button.Opacity}, and {before} became {Places(line)}");
                    }

                    // Nothing leaves the line, and the button stands before the state.
                    if (Boxes.Of(button, line) is var at && (at.Right > line.Bounds.Width + 0.5 || at.Bottom > line.Bounds.Height + 0.5 || at.Top < -0.5))
                    {
                        found.Add($"{form}: the button at {at} leaves its line of {line.Bounds.Size}");
                    }

                    RightClick(line);
                    await Layouts.SettleAsync(window);
                    Expect($"{form}: a right click on the line", ["Rerun the whole stage"]);
                    await CloseAsync();

                    window.MouseMove(new Point(1, 1));
                    button.GetVisualDescendants().OfType<Button>().First().Focus(NavigationMethod.Tab);
                    await Layouts.SettleAsync(window);
                    if (button.Opacity < 1)
                    {
                        found.Add($"{form}: with the keyboard in it the button is not seen");
                    }

                    button.Open();
                    await Layouts.SettleAsync(window);
                    Expect($"{form}: the button", ["Rerun the whole stage"]);
                    await CloseAsync();
                    if (Buttons().Any(b => b.DataContext is StageRow { RefName: "deploy_prod" }))
                    {
                        found.Add($"{form}: a skipped stage has a button");
                    }
                }

                string Places(Control line) => string.Join(" ", line.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).Select(c => Boxes.Of(c, line).ToString()));

                IEnumerable<ActionMenuButton> Buttons() => window.GetVisualDescendants().OfType<ActionMenuButton>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("stage-rerun"));

                ActionMenuButton Button(string stage) => Buttons().Single(b => b.DataContext is StageRow row && row.Name == stage);

                Button Box(string stage) => window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.DataContext is StageBoxItem box && box.Name == stage);

                void RightClick(Control on)
                {
                    var at = Boxes.Of(on, window).Center;
                    window.MouseMove(at);
                    window.MouseDown(at, MouseButton.Right);
                    window.MouseUp(at, MouseButton.Right);
                }

                List<MenuItem> Open() => [.. window.GetVisualDescendants().OfType<MenuItem>().Where(i => i.IsEffectivelyVisible)];

                void Expect(string what, string[] entries)
                {
                    var open = Open().Select(i => i.GetVisualDescendants().OfType<TextBlock>().First(t => !string.IsNullOrEmpty(t.Text)).Text!).ToList();
                    if (!open.SequenceEqual(entries))
                    {
                        found.Add($"{what} opens \"{string.Join("; ", open)}\", not \"{string.Join("; ", entries)}\"");
                    }
                }

                async Task CloseAsync()
                {
                    Keys.Press(window, Key.Escape, RawInputModifiers.None);
                    await Layouts.SettleAsync(window);
                    if (Open().Count > 0)
                    {
                        found.Add("Esc left the menu open");
                    }
                }
            },
            startPage: PipelinesFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }
}
