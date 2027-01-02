using System.Collections.Frozen;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>What a write says about the token's scope.</summary>
/// <param name="Scope">The scope Microsoft Learn lists for the request.</param>
/// <param name="What">The kind of action in general words, as it is kept and shown: <c>you voted</c>.</param>
/// <param name="ProvesOnSuccess">
/// Whether a success shows that the token has the scope. False where another scope allows the same request (a comment:
/// Code (threads) also does; an approval: Build (execute) also does), so only a refusal is kept.
/// </param>
/// <param name="KeepsSuccess">
/// Whether such a success is kept all the same, as uncertain about the scope: it still shows that the token can do this
/// (answering an approval).
/// </param>
/// <param name="Reads401AsRefused">
/// Whether a 401 counts as refused too: only for a write that is sent right after reads with the same token worked, so that it
/// cannot be the token itself.
/// </param>
public sealed record WriteScope(TokenScope Scope, string What, bool ProvesOnSuccess = true, bool KeepsSuccess = false, bool Reads401AsRefused = false);

/// <summary>
/// The one compiled table of which scope each write needs, by the action's name (<c>ActionRequest.Name</c>). A new write
/// adds its line: <c>WriteScopesTests</c> and <c>ConfirmDialogPlainWordsTests</c> fail without it. Actions that send
/// nothing to Azure DevOps (Disconnect, Clear stored lists) are not in it.
/// </summary>
public static class WriteScopes
{
    private static readonly FrozenDictionary<string, WriteScope> _byName = Build().ToFrozenDictionary(p => p.Name, p => p.Write, StringComparer.OrdinalIgnoreCase);

    /// <summary>The names in the table.</summary>
    public static IEnumerable<string> Names => _byName.Keys;

    /// <summary>What the write named <paramref name="name"/> says, or null for an action that writes nothing.</summary>
    public static WriteScope? For(string? name) => name is not null && _byName.TryGetValue(name, out var write) ? write : null;

    private static IEnumerable<(string Name, WriteScope Write)> Build()
    {
        var code = TokenScopes.Code;
        foreach (var vote in new[] { "approve", "approve-suggestions", "wait", "reject", "reset" })
        {
            yield return (vote, new(code, "you voted"));
        }

        yield return ("autocomplete", new(code, "you set auto-complete"));
        yield return ("cancel-autocomplete", new(code, "you cancelled auto-complete"));
        yield return ("publish", new(code, "you published a pull request"));
        yield return ("mark-draft", new(code, "you marked a pull request as draft"));
        yield return ("reactivate", new(code, "you reactivated a pull request"));
        yield return ("flag", new(code, "you flagged a pull request"));
        yield return ("remove-flag", new(code, "you removed your flag"));
        foreach (var tag in new[] { "add-tag", "remove-tag", "create-tag" })
        {
            yield return (tag, new(code, "you changed a pull request's tags"));
        }

        yield return ("create-git-tag", new(code, "you created a tag"));
        yield return ("create-git-tag-message", new(TokenScopes.TagMessages, "you created a tag with a message", Reads401AsRefused: true));
        yield return ("Re-queue a check", new(code, "you re-queued a check"));
        yield return ("Make a check optional", new(code, "you made a check optional"));
        yield return ("edit-description", new(code, "you edited a pull request's description"));
        yield return ("make-priority", new(code, "you changed a merge queue priority"));
        yield return ("remove-priority", new(code, "you changed a merge queue priority"));

        // Comments, their likes and a thread's status: "Pull request threads (read & write)" allows these too.
        foreach (var comment in new[] { "new-comment", "comment-on-line", "reply", "edit-comment", "publish-drafts", "like-comment", "remove-like", "resolve-thread", "reactivate-thread" })
        {
            yield return (comment, new(code, "you commented", ProvesOnSuccess: false));
        }

        var build = TokenScopes.Build;
        yield return ("rerun-failed", new(build, "you reran a run"));
        yield return ("rerun-stage-failed", new(build, "you reran a stage"));
        yield return ("rerun-stage", new(build, "you reran a stage"));
        yield return ("cancel-run", new(build, "you cancelled a run"));
        yield return ("run-new", new(build, "you started a run"));
        yield return ("pipeline-run-new", new(build, "you started a run"));
        yield return ("deploy", new(build, "you deployed"));
        yield return ("redeploy", new(build, "you redeployed"));
        yield return ("roll-back", new(build, "you rolled back"));

        yield return ("edit-variable-group", new(TokenScopes.VariableGroupsManage, "you saved a variable group", Reads401AsRefused: true));

        // Approvals - Update lists Build (execute) and Pipeline Resources (use): a success proves neither one,
        // only that approvals can be answered.
        var resources = TokenScopes.PipelineResources;
        yield return ("approve-deployment", new(resources, "you answered an approval", ProvesOnSuccess: false, KeepsSuccess: true));
        yield return ("reject-deployment", new(resources, "you answered an approval", ProvesOnSuccess: false, KeepsSuccess: true));

        var work = TokenScopes.WorkItems;
        foreach (var change in new[] { "next-state", "move-to-state" })
        {
            yield return (change, new(work, "you changed a state"));
        }

        yield return ("assign-to-me", new(work, "you assigned a work item"));
        yield return ("restore-assignee", new(work, "you assigned a work item"));
        yield return ("add-reaction", new(work, "you reacted to a comment on a work item"));
        yield return ("remove-reaction", new(work, "you reacted to a comment on a work item"));
        yield return ("work-item-comment", new(work, "you commented on a work item"));
        yield return ("edit-work-item-comment", new(work, "you edited a comment on a work item"));
        yield return ("create-story", new(work, "you created a work item"));
        yield return ("edit-work-item", new(work, "you edited a work item"));
        yield return ("move-to-sprint", new(work, "you moved a work item"));
        yield return ("work-item-tag", new(work, "you changed a work item's tags"));
        yield return ("send-plan", new(work, "you sent a sprint plan"));
        foreach (var order in new[] { "move-up", "move-down", "move-top", "move-bottom", "restore-order" })
        {
            yield return (order, new(work, "you reordered the backlog"));
        }

        // Two lines, because a refusal by a repository's branch says nothing about the project's own wiki.
        yield return ("save-wiki-page", new(TokenScopes.WikiEditing, "you edited the wiki", Reads401AsRefused: true));
        yield return ("save-code-wiki-page", new(TokenScopes.WikiEditing, "you edited a repository's wiki", Reads401AsRefused: true));
    }
}
