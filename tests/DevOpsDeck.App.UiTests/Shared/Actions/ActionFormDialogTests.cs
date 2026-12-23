using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Actions;

/// <summary>
/// The confirm dialog of a two-phase action (<see cref="ActionForm"/>) in a real (headless) visual tree: the keyboard starts
/// on the form's first choice, and on production (<see cref="ActionForm.ConfirmsOnEnter"/> false) Enter on the focused
/// confirm button does nothing while Space still confirms; elsewhere Enter confirms as in every dialog.
/// </summary>
public class ActionFormDialogTests
{
    [Test]
    public async Task On_production_enter_on_the_confirm_button_does_nothing_and_space_confirms()
    {
        var form = new ReadyForm { OnProduction = true };
        var (firstFocused, afterEnter, afterSpace) = await RunAsync(form, PartsOf.Danger);

        await Assert.That(firstFocused).IsTrue();
        await Assert.That(afterEnter).IsEqualTo(0);
        await Assert.That(afterSpace).IsEqualTo(1);
    }

    [Test]
    public async Task Elsewhere_enter_on_the_confirm_button_confirms()
    {
        var form = new ReadyForm();
        var (firstFocused, afterEnter, _) = await RunAsync(form, PartsOf.Primary);

        await Assert.That(firstFocused).IsTrue();
        await Assert.That(afterEnter).IsEqualTo(1);
    }

    [Test]
    public async Task A_request_that_asks_for_a_name_starts_in_its_box_and_enter_never_sends()
    {
        var sends = 0;
        var (inBox, afterEnter, afterSpace) = await HeadlessApp.RunAsync(async () =>
        {
            var pipeline = new ActionPipeline();
            var window = new Window { Width = 1000, Height = 800, Content = new ActionOverlay { DataContext = pipeline } };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var request = ActionRequest.ForWrite(
                "Rerun the failed jobs?", "It deploys v2.7.1.", new WriteRequest("PATCH", new Uri("https://dev.azure.com/sample-org/x"), "{}"), "orders-api", "Rerun",
                _ =>
                {
                    sends++;
                    return Task.CompletedTask;
                }) with
            { IsDestructive = true, ConfirmsOnEnter = false, RequiredName = "Prod" };
            var running = pipeline.RunAsync(request);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            void Press(Key key, PhysicalKey physical, string? symbol)
            {
                window.KeyPress(key, RawInputModifiers.None, physical, symbol);
                window.KeyRelease(key, RawInputModifiers.None, physical, symbol);
                Dispatcher.UIThread.RunJobs();
            }

            var focused = window.FocusManager?.GetFocusedElement() is TextBox { Name: "PART_TypedName" };
            Press(Key.Enter, PhysicalKey.Enter, null);
            window.KeyTextInput("Prod");
            Dispatcher.UIThread.RunJobs();
            Press(Key.Enter, PhysicalKey.Enter, null);
            var confirm = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == ConfirmDialog.DangerPart);
            confirm.Focus(NavigationMethod.Tab);
            Press(Key.Enter, PhysicalKey.Enter, null);
            var entered = sends;
            Press(Key.Space, PhysicalKey.Space, " ");
            var spaced = sends;
            if (pipeline.Pending is not null)
            {
                pipeline.Cancel();
            }

            await running;
            window.Close();
            return (focused, entered, spaced);
        });

        await Assert.That(inBox).IsTrue();
        await Assert.That(afterEnter).IsEqualTo(0);
        await Assert.That(afterSpace).IsEqualTo(1);
    }

    private enum PartsOf
    {
        Primary,
        Danger,
    }

    private static Task<(bool FirstFocused, int AfterEnter, int AfterSpace)> RunAsync(ReadyForm form, PartsOf button) =>
        HeadlessApp.RunAsync(async () =>
        {
            var pipeline = new ActionPipeline();
            var overlay = new ActionOverlay { DataContext = pipeline };
            overlay.DataTemplates.Add(new FuncDataTemplate<ReadyForm>((_, _) => new StackPanel { Children = { new CheckBox { Content = "First choice" } } }));
            var window = new Window { Width = 1000, Height = 800, Content = overlay };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // As in the app, the overlay is there before the dialog opens.
            var running = pipeline.RunAsync(ActionRequest.ForForm("Roll back?", "It runs again.", form, "Roll back"));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single();
            var focused = window.FocusManager?.GetFocusedElement();
            var firstFocused = focused is CheckBox { Content: "First choice" };

            var confirm = dialog.GetVisualDescendants().OfType<Button>()
                .Single(b => b.Name == (button == PartsOf.Danger ? ConfirmDialog.DangerPart : ConfirmDialog.PrimaryPart));
            confirm.Focus(NavigationMethod.Tab);
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Dispatcher.UIThread.RunJobs();
            var afterEnter = form.Sends;

            var afterSpace = afterEnter;
            if (pipeline.Pending is not null)
            {
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                Dispatcher.UIThread.RunJobs();
                afterSpace = form.Sends;
            }

            if (pipeline.Pending is not null)
            {
                pipeline.Cancel();
            }

            await running;
            window.Close();
            return (firstFocused, afterEnter, afterSpace);
        });

    private sealed class ReadyForm : ActionForm
    {
        public bool OnProduction { get; init; }

        public int Sends { get; private set; }

        public override IReadOnlyList<WriteRequest> Requests =>
            [new WriteRequest("PATCH", new Uri("https://dev.azure.com/sample-org/x"), "{}")];

        public override string Subject => "orders-api · Prod";

        public override bool IsDestructive => OnProduction;

        public override bool ConfirmsOnEnter => !OnProduction;

        public override string? NoDryRunNote => "No dry run.";

        protected override Task SendCoreAsync(CancellationToken cancellationToken)
        {
            Sends++;
            return Task.CompletedTask;
        }
    }
}
