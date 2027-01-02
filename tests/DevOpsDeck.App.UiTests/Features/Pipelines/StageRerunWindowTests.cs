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
/// keyboard in it, without anything moving; the same menu on a line, a box and with the menu key, in boxes and in lanes.
/// </summary>
public class StageRerunWindowTests
{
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
