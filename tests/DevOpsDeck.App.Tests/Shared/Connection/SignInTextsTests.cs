using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>
/// No text sends a person who signed in with the Azure CLI after a token or a scope, which they do not have. Every string of
/// the app that names one is either chosen by the way to sign in, or on the list here with why it is not theirs to see.
/// </summary>
public partial class SignInTextsTests
{
    // How many lines of each file name a token or a scope whichever way the person signed in, and why that is right.
    private static readonly Dictionary<string, (int Lines, string Why)> _known = new()
    {
        ["ConnectAccess.cs"] = (2, "Connect with a token only: the look at its scopes"),
        ["ConnectView.axaml"] = (3, "the choice of the token, and what shows once it is chosen"),
        ["TagForm.cs"] = (2, "the note is null without scopes"),
        ["HelpTopics.cs"] = (4, "the names of help topics"),
        ["PullRequestsView.axaml"] = (1, "the list's scope, not a token's"),
        ["AboutSettingsViewModel.cs"] = (1, "what the log never holds, true for both"),
        ["ConnectionSettingsView.axaml"] = (3, "the card that is there with a token only, and the help topic's name"),
        ["ConnectionSettingsViewModel.cs"] = (2, "the row of a token"),
        ["Disconnect.cs"] = (1, "chosen by whether a token is stored"),
        ["ProfileDraft.cs"] = (1, "a profile with a token in it, the Azure CLI's too"),
        ["ProfileTabView.axaml"] = (1, "what an export never holds, true for both"),
        ["SettingsFeature.cs"] = (3, "a command that is there with a token only, and words to search by"),
        ["TokenTabView.axaml"] = (2, "the token's own table"),
        ["TokenTabViewModel.cs"] = (6, "the token's own table"),
        ["AzureCliCredential.cs"] = (1, "the log"),
        ["AzureCliProblem.cs"] = (7, "the token as the other way to sign in"),
        ["AzureCliWayView.axaml"] = (2, "the token as the other way to sign in"),
        ["ClaudeText.cs"] = (1, "a pattern"),
        ["ConnectionService.cs"] = (4, "a stored token, and the log"),
        ["KeptProfile.cs"] = (1, "a profile with a token in it, the Azure CLI's too"),
        ["OpenTokensPage.cs"] = (1, "opened from where a token is asked for"),
        ["StoredTokens.cs"] = (1, "the log"),
        ["ReplaceToken.cs"] = (7, "the dialog about the token"),
        ["ReplaceTokenOverlay.axaml"] = (1, "its box, there for a token only"),
        ["TokenAccess.cs"] = (2, "the look at scopes, never without them"),
        ["MacKeychainStore.cs"] = (1, "the store of the token"),
        ["SecretStores.cs"] = (1, "the store of the token"),
        ["WindowsCredentialStore.cs"] = (1, "the store of the token"),
        ["PaletteSearch.cs"] = (1, "the arms before it are for the Azure CLI"),
        ["WikiPictures.cs"] = (1, "WhyRefused chooses; the phone's too"),
        ["AboutApp.cs"] = (3, "where a token goes, true for both"),
        ["ConnectionErrors.cs"] = (1, "the arms before it are for the Azure CLI"),
        ["TokenScopes.cs"] = (2, "the scopes themselves"),
        ["AdoApiException.cs"] = (1, "CliSignInNotAccepted is the other one"),
        ["AdoHttp.cs"] = (2, "chosen in the line above"),
    };

    [Test]
    public async Task Every_text_that_names_a_token_is_for_people_who_have_one()
    {
        Dictionary<string, List<string>> found = [];
        string[] folders = ["src/DevOpsDeck.App", "src/DevOpsDeck.Core", "src/DevOpsDeck.AzureDevOps"];
        foreach (var (path, text) in folders.SelectMany(f => AppSources.Files(f, ".cs", ".axaml")))
        {
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].TrimStart();
                if (line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("<!--", StringComparison.Ordinal) || IsChosen(lines, i))
                {
                    continue;
                }

                if (Text().Matches(line).Any(m => m.Value.Contains(' ') && !m.Value.StartsWith("\"{Binding", StringComparison.Ordinal) && Named().IsMatch(m.Value)))
                {
                    var name = Path.GetFileName(path);
                    (found.TryGetValue(name, out var its) ? its : found[name] = []).Add($"{i + 1}: {line}");
                }
            }
        }

        string[] wrong =
        [
            .. found.Where(f => !_known.TryGetValue(f.Key, out var known) || known.Lines != f.Value.Count)
                .Select(f => $"{f.Key} ({f.Value.Count}):\n  {string.Join("\n  ", f.Value)}"),
            .. _known.Keys.Where(k => !found.ContainsKey(k)).Select(k => $"{k}: names none any more"),
        ];
        await Assert.That(string.Join("\n", wrong)).IsEmpty()
            .Because("a text for people who may have signed in with the Azure CLI asks SignInWords first");
    }

    [Test]
    public async Task With_the_azure_cli_every_refusal_speaks_of_the_person()
    {
        string[] texts =
        [
            .. from kind in Enum.GetValues<AdoErrorKind>()
               from code in (System.Net.HttpStatusCode[])[System.Net.HttpStatusCode.Unauthorized, System.Net.HttpStatusCode.Forbidden, System.Net.HttpStatusCode.NotFound]
               let error = new AdoApiException(kind, "Azure DevOps refused it.", code) { SignIn = AdoSignIn.AzureCli }
               from text in (string[])
               [
                   ConnectionErrors.Describe(error),
                   RunPipelineRules.RefusalText(error, "orders-api CI", "refs/heads/main", null),
                   CommentReactions.Refusal(error, give: true),
                   RequeueCheck.Failure("orders-api CI", error),
               ]
               select text,
            EditVariableGroup.NeedsText(AdoSignIn.AzureCli),
            CheckTests.Refused(default, AdoSignIn.AzureCli).Summary!,
            AdoSignIn.AzureCli.Lacks(TokenScopes.WikiEditing.Label, "you may not change this wiki"),
            ClearCache.Description(hasToken: false),
            Disconnect.Description(secretStore: null),
        ];

        foreach (var text in texts)
        {
            await Assert.That(Named().IsMatch(text)).IsFalse().Because(text);
        }
    }

    // The line, the one before it or the two after it ask how the person signed in.
    private static bool IsChosen(string[] lines, int at) =>
        lines[Math.Max(0, at - 1)..Math.Min(lines.Length, at + 3)].Any(l => Asks().IsMatch(l));

    [GeneratedRegex("""HasScopes|HasToken\b|hasToken|hadToken|AdoSignIn\.|IsCli\b|UsesAzureCli|secretStore is null""")]
    private static partial Regex Asks();

    // A string, or a text of a view between its tags.
    [GeneratedRegex("""
        "(?:[^"\\]|\\.)*"
        """)]
    private static partial Regex Text();

    [GeneratedRegex(@"\b(?:[Tt]oken('s)?|[Ss]copes?)\b(?! *[:}])")]
    private static partial Regex Named();
}
