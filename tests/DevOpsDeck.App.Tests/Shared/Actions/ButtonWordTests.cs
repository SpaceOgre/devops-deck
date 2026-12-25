using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Actions;

/// <summary>
/// A dialog's button is named as it is written (Deploy, Roll back, Save): no text tells the person to press or wait for
/// "Confirm". The lines a form builds take the button's own label, which <see cref="ActionRequest.ForForm"/> gives it.
/// </summary>
public partial class ButtonWordTests
{
    [Test]
    public async Task No_text_names_a_button_Confirm()
    {
        List<string> wrong = [];
        var seen = 0;
        foreach (var folder in AppSources.Folders())
        {
            foreach (var (path, text) in AppSources.Files(Path.GetRelativePath(AppSources.Root(), folder), ".cs", ".axaml"))
            {
                var code = path.EndsWith(".axaml", StringComparison.Ordinal)
                    ? XmlComment().Replace(text, string.Empty)
                    : string.Join('\n', text.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
                var texts = Quoted().Matches(code).Select(m => m.Value).ToList();
                seen += texts.Count;

                // The dialog's own default, where no action gave a label, is the one "Confirm" alone.
                wrong.AddRange(texts.Where(t => t != "\"Confirm\"" && ConfirmAsAWord().IsMatch(t)).Select(t => $"{path}: {t}"));
            }
        }

        await Assert.That(seen).IsGreaterThan(1000);
        await Assert.That(string.Join('\n', wrong)).IsEmpty()
            .Because("name the dialog's button as it is written: an ActionForm's lines take it from ForForm");
    }

    [Test]
    public async Task A_forms_lines_name_its_own_button()
    {
        var pipeline = new ActionPipeline();
        var form = new ActionFormTests.SampleForm { Name = "Prod" };
        var running = pipeline.RunAsync(ActionRequest.ForForm("Delete it?", "Deletes it.", form, "Delete it"));

        await Assert.That(pipeline.PendingReadyText).IsEqualTo("Check (dry run) first: Delete it enables once Azure DevOps accepts exactly these choices.");
        form.CheckCommand.Execute(null);
        await form.WhenCheckedAsync();
        await Assert.That(form.CheckMessage).IsEqualTo("Azure DevOps accepted the dry run: it created no run. Delete it now sends it for real.");
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("Type the environment's name, Prod, exactly to enable Delete it.");

        pipeline.Cancel();
        await running;
    }

    [GeneratedRegex("\"(?:[^\"\\\\\n]|\\\\.)*\"")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\bConfirm\b")]
    private static partial Regex ConfirmAsAWord();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XmlComment();
}
