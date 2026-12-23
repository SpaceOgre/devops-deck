using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Actions;

/// <summary>
/// A person card and the confirm dialog (its form variant) in one headless window, as the app has them: a dialog that
/// opens closes the card, no card opens while it is shown, the dialog keeps the keyboard (its first choice, Esc
/// cancels), and cards open again once it has closed.
/// </summary>
public class PersonCardDialogTests
{
    private const string NoorId = "7b1d2e00-0000-4000-8000-000000000002";
    private static readonly PersonKey _noor = new(NoorId, "Noor Sample", Descriptor: "aad.bm9vcg");

    [Test]
    public async Task A_dialog_closes_the_card_holds_cards_back_keeps_its_keys_and_lets_them_open_after()
    {
        var result = await HeadlessApp.RunAsync(async () =>
        {
            var pipeline = new ActionPipeline();
            var overlay = new ActionOverlay { DataContext = pipeline };
            overlay.DataTemplates.Add(new FuncDataTemplate<FormStub>((_, _) => new StackPanel { Children = { new CheckBox { Content = "First choice" } } }));
            var mention = new PersonMention { Person = new MarkdownPerson(Guid.Parse(NoorId), _noor), Id = Guid.Parse(NoorId) };
            var window = new Window { Width = 1000, Height = 800, Content = new Grid { Children = { new StackPanel { Children = { mention } }, overlay } } };
            window.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Escape), Command = pipeline.CancelCommand });
            Avatar.SetSource(window, new CardPeople(new Dictionary<string, PersonFacts>()));
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            mention.Focus(NavigationMethod.Tab);
            var cardBefore = PersonCard.Open(mention, _noor) is not null && PersonCard.Current is not null;
            Dispatcher.UIThread.RunJobs();

            var running = pipeline.RunAsync(ActionRequest.ForForm("Deploy?", "It runs.", new FormStub(), "Deploy"));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var closedByDialog = PersonCard.Current is null;
            var heldOpen = PersonCard.Open(mention, _noor);
            Dispatcher.UIThread.RunJobs();
            var focusInForm = window.FocusManager?.GetFocusedElement() is CheckBox { Content: "First choice" };

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            var outcome = await running;
            Dispatcher.UIThread.RunJobs();

            var focusBack = ReferenceEquals(window.FocusManager?.GetFocusedElement(), mention);
            var opensAfter = PersonCard.Open(mention, _noor) is not null;
            PersonCard.Close();
            window.Close();
            return (cardBefore, closedByDialog, heldOpen is null, focusInForm, outcome, focusBack, opensAfter);
        });

        await Assert.That(result.cardBefore).IsTrue();
        await Assert.That(result.closedByDialog).IsTrue();
        await Assert.That(result.Item3).IsTrue();
        await Assert.That(result.focusInForm).IsTrue();
        await Assert.That(result.outcome).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(result.focusBack).IsTrue();
        await Assert.That(result.opensAfter).IsTrue();
    }

    private sealed class FormStub : ActionForm
    {
        public override IReadOnlyList<WriteRequest> Requests =>
            [new WriteRequest("POST", new Uri("https://dev.azure.com/sample-org/x"), "{}")];

        public override string Subject => "orders-api · Test";

        public override bool IsDestructive => false;

        public override bool ConfirmsOnEnter => true;

        public override string? NoDryRunNote => "No dry run.";

        protected override Task SendCoreAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
