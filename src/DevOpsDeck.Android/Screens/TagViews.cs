using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>
/// The question before the next version is tagged: the name, the repository and the commit, what the tag starts, and that there is no way
/// back. Nothing is chosen on it.
/// </summary>
internal sealed class TagView : QuestionView
{
    private readonly Shell _shell;
    private readonly TagScreen _screen;
    private readonly VersionTags _tags;
    private readonly TagPage? _page;

    internal TagView(Shell shell, PhoneSession session, TagScreen screen)
    {
        (_shell, _screen, _tags, _page) = (shell, screen, session.Tags, session.Team?.Tag(screen));
        _page?.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is TagScreen other && other == _screen;

    internal override void Opened() => _ = _page?.OpenAsync();

    internal override void Closed() => _page?.Changed -= Draw;

    private void Draw()
    {
        var question = _page?.Question;
        var title = _page?.Title ?? TagPage.NoTitle;
        Header.Child = Part("header", [title], () => DeployTop.Build(_shell, title, null));
        if (_page is not { } page)
        {
            Fill(Body, [Part("none", [], () => Line("This project's team profile does not say how versions are tagged."))]);
            return;
        }

        List<Control> parts = [];
        if (page.Read is { Trouble: { } trouble, IsReading: false })
        {
            parts.Add(Part("trouble", [trouble], () => TroubleBanner(trouble)));
        }

        if (page.Missing is { } missing)
        {
            parts.Add(Part("missing", [missing], () => Ui.Padded(Ui.Banner(missing, "Waiting"), Sizes.Gap)));
        }

        if (question is null)
        {
            if (page.Problem is { } why)
            {
                parts.Add(Part("why", [why], () => Ui.Padded(Ui.Banner(why, "Waiting"), Sizes.Gap)));
            }
            else if (page.Read.Trouble is null)
            {
                parts.Add(Part("reading", [], () => Line("Reading the commit, its build and what the tag would start")));
            }
        }
        else
        {
            parts.AddRange(Asked(question));
        }

        Fill(Body, parts);
        DrawFoot(page, question);
        Dispatcher.UIThread.Post(Fit, DispatcherPriority.Background);
    }

    private IEnumerable<Control> Asked(TagQuestion question)
    {
        yield return Part("name", [question], () => Fact("Tag", question.Name));
        yield return Part("repository", [question], () => Fact("Repository", question.Repository));
        yield return Part("branch", [question], () => Fact("Branch", question.Branch));
        yield return Part("commit", [question], () =>
        {
            var commit = question.Commit;
            var by = string.Join(", ", new[] { commit.Author, question.At }.Where(t => !string.IsNullOrEmpty(t)));
            var words = Ui.Column(Sizes.SmallGap, Ui.Text(commit.Title, bold: true), Ui.Small(by.Length == 0 ? commit.ShortId : $"{commit.ShortId}, {by}", "Text.Secondary"), Ui.Small(question.BuildText, "Text.Secondary"));
            return Ui.Padded(Ui.Column(Sizes.SmallGap, Ui.Text("Commit", colour: "Text.Secondary"), words), Sizes.Gap);
        });
        yield return Part("starts", [question], () =>
        {
            var words = Ui.Column(Sizes.SmallGap, Ui.Text(question.Starts));
            words.Children.AddRange(question.Deploys.Select(d => Ui.Text(d, bold: true)));
            return Ui.Padded(words, Sizes.Gap);
        });

        // One box, whatever there is to look at: there is always that a tag is not taken back.
        yield return Part("warnings", [question], () => DeployTop.Warnings(
            [TagQuestion.NoWayBack, .. question.Production is { } production ? [production] : Array.Empty<string>(), .. question.Warnings]));
        foreach (var name in question.Names)
        {
            yield return Part($"type {name.Name}", [question], () => Box(name, Draw));
        }
    }

    private static Control Fact(string label, string text) => Ui.Padded(Ui.Pair(label, Ui.Text(text, bold: true), Sizes.DeployFactName), Sizes.Gap);

    private void DrawFoot(TagPage page, TagQuestion? question)
    {
        var (isSending, isOut) = question is null ? (false, false) : (_tags.IsSending(question), _tags.IsOut(question));
        Footer.Child = Part("foot", [question, page.CanConfirm, page.Problem, page.WhyNot, page.CanReadAgain, page.IsOver, isSending, isOut], () =>
        {
            var foot = Ui.Column(Sizes.Gap);
            if (question is null)
            {
                // Releases reads again what it offers when it is shown.
                var close = Ui.Secondary(page.IsOver ? "Back to Releases" : "Close", _shell.Back);
                foot.Children.Add(page.CanReadAgain ? new ButtonPair { Children = { close, Ui.Secondary("Read again", () => _ = page.RefreshAsync()) } } : close);
                return DeployTop.Foot(foot);
            }

            if ((isOut ? "It is being created. Closing this does not stop it."
                : isSending ? "Looking once more at the branch and the tags, then it is sent"
                : page.Problem ?? page.WhyNot) is { } words)
            {
                var said = Ui.Small(words, isSending ? "Text.Secondary" : "Status.Failed.Foreground");
                AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
                foot.Children.Add(said);
            }

            if (page.CanReadAgain)
            {
                foot.Children.Add(Ui.Secondary("Read again", () => _ = page.RefreshAsync()));
            }

            // Until it has gone out, closing the screen stops it, by whatever way.
            foot.Children.Add(new ButtonPair
            {
                Children =
                {
                    Ui.Secondary(isOut ? "Close" : "Cancel", _shell.Back),
                    Ui.Primary(isSending ? "Creating" : "Create with fingerprint", () => _ = page.ConfirmAsync(AskAsync), page.CanConfirm, isDanger: true),
                },
            });
            return DeployTop.Foot(foot);
        });
    }

    private static Task<bool> AskAsync(TagQuestion question) =>
        MainActivity.Current is { } activity && Fingerprint.IsPossible(activity) ? Fingerprint.AskAsync(activity, question.PromptTitle, question.PromptText) : Task.FromResult(false);
}
