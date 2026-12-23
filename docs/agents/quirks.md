# Quirks: what is and is not verified

What the client and the slices rest on, by area: documented, assumed, or confirmed.
The root [AGENTS.md](../../AGENTS.md) rules apply: read it first.

## Quirks found

**Make optional on a pull request.** The [PR update contract](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pull-requests/update?view=azure-devops-rest-7.1)
documents updating `completionOptions` and applies `autoCompleteIgnoreConfigIds` only to nonblocking policies.
The [Azure DevOps CLI](https://github.com/Azure/azure-devops-cli-extension/blob/master/azure-devops/azext_devops/dev/repos/pull_request.py)
reads and resends the existing nested completion options when editing those preferences. The app follows that pattern.
Fixture coverage verifies the request and guards. The service's treatment of omitted lists, whether it immediately
re-evaluates auto-complete on an options-only PATCH, and permission to edit another user's auto-complete choices
remain unverified against Azure DevOps. The PR update contract documents no conditional revision for this update,
so a concurrent edit after the last read can race the PATCH.

What the client and slices rest on, by area, each once. A section elsewhere that depends on one points here.
"Documented" means Microsoft Learn (REST 7.1 unless said) says so; "assumed" means nothing documents it; "[ext]" marks
what a team's own pipelines or extensions may do, which Azure DevOps does not promise. The first group, and what is marked
**Seen** further down, is confirmed against Azure DevOps; nothing else is.

**Refused reads**: [Limited access](limited-access.md#what-is-documented-and-assumed).

**Confirmed**:

- Profile pictures load through the Graph avatar API with a token that has the Graph (Read)
  scope, on the `dev.azure.com/{org}` form (see [Avatars](people-notifications.md#avatars) for what is still unchecked about it).
- These writes are accepted as the app sends them: a run of a deploy pipeline for one environment, an approval approved
  or rejected, and on a pull request the votes Approve and Wait for author, auto-complete set, and a new comment. No other
  write is confirmed (Redeploy, Roll back, a deploy of several environments, an app's own deploy among them).
- A deploy pipeline that adds its run tag from its own first stage
  has no tag on a just-queued run, so Builds - List with `tagFilters` does not find it until that job has run.
- A tracked thread's `threadContext` is its place now, whatever iterations its `trackingCriteria` name (see
  **Diff and line threads** below).
- The web's own avatar address answers 401 to every personal access token, also one with full
  access; the Graph avatar API answers 400 for a service identity (`s2s.`); the Reviewers list comes without
  `descriptor` for people whose pictures load elsewhere (see [Avatars](people-notifications.md#avatars)).
- A mention of a person is stored as `@<GUID>`, the id in upper case.
- A pipeline whose YAML has no stages has in the run's timeline one `Stage` record named `__default`, which the app hides
  (see **Pipelines and approvals** below). Whether its record's `identifier` is `__default` too is not known.
- The merge strategy policy shows up in `policy/evaluations` and can evaluate as rejected on an open pull request.
  It stays out of check summaries. An explicitly nonblocking configuration can appear as an auto-complete action row
  under the same conditions as other policies. The CLI documents the nonblocking setting for merge strategy and
  reviewer policies. See [Make optional](pull-request-checks.md#make-optional).
- The Azure Pipelines Test Service's coverage comment is a block quote, then a `<details> <summary> Details
  </summary>` line and a table (the fixture has its shape; its content is invented). Whether its
  threads are created active or closed is not known.
- On Windows 11 the toast setting reads ERROR_NOT_FOUND (0x80070490) after registering until the first toast has
  shown (see [Windows toasts](people-notifications.md#windows-toasts)).

**Transport and paging** (behaviour the client is built around):

- An expired or missing token does not give 401: Azure DevOps answers **HTTP 203** with its HTML sign-in page,
  or 200 with HTML after a redirect. Never trust a 2xx alone; `AdoHttp` checks for HTML.
- **Enums come as names or numbers**: REST usually sends `"current"`, some payloads `1`. Unknown values must
  not throw (`TolerantEnumConverter` maps them to `Unknown`).
- **Dates** come with or without an offset (no offset means UTC, not local time), and rarely as `/Date(ms)/`;
  `AdoDateTimeOffsetConverter` reads all of them.
- `_apis/connectionData` exists only as a preview resource: it needs `api-version=7.1-preview.1`.
- Paging: projects page with the `x-ms-continuationtoken` header; teams with `$top`/`$skip` and no token. Where
  Definitions - List and Refs - List return the next page's token is not documented (they name a `continuationToken`
  parameter): assumed to be the same header. Builds - List documents the parameter and no header; the app never follows
  it there and stops at `$top`.
- The web addresses the app builds (a pull request's `{project}/_git/{repository}/pullrequest/{id}`, a commit's
  `…/commit/{sha}`, a file in a pull request `{pull request}?_a=files&path=<path>`, its commits `?_a=commits`, a run's
  `_build/results?buildId={id}` and a step's log `&view=logs&j=…&t=…`, a tag's `?version=GT{tag}`) are the web's own
  forms, not a documented API; built from names when known, else from GUIDs (assumed to resolve).

**Pull requests:**

- Undo of the direct thread and label writes, assumed: a thread's status may be set back to pending, won't fix, closed
  or by design by the same `PATCH` (documented as `CommentThreadStatus`, nothing says a status cannot be set back), and
  its answer carries the status set (the fixture's `thread.json` carries none, so it never contradicts one); the label
  add answers with the label's `id` (documented: `WebApiTagDefinition`) whether the label was new or already there, and
  a delete by that id removes it.

- The reviewer flag (`isFlagged`; checked on Microsoft Learn on 2026-12-18, 7.1 pages):
  - **Documented**: `IdentityRefWithVote` has `isFlagged` ("Indicates if this reviewer is flagged for attention on
    this pull request"), and a pull request's `reviewers` are `IdentityRefWithVote`. Pull Request Reviewers - Update
    Pull Request Reviewer is `PATCH …/pullRequests/{id}/reviewers/{reviewerId}`: "Edit a reviewer entry. These fields
    are patchable: isFlagged, hasDeclined"; it answers with the entry. Create Pull Request Reviewer is `PUT` on the same
    path ("Add a reviewer to a pull request or cast a vote"), and its body type lists `isFlagged`. The 2020 release
    notes say a flagged pull request shows at the top of the user's list in the web.
  - **Assumed**: that the list calls (`_apis/git/pullrequests`, which the rows come from) carry `isFlagged` on each
    reviewer (the type has it; the documented sample shows reviewers without it, so a missing one reads as not
    flagged); that the `PUT` honours `isFlagged` when it adds a reviewer (the app checks the answer and says so when
    the flag was not set); that a `PUT` with `vote: 0` on someone who is already a reviewer resets their vote (so the
    app reads the reviewers first and `PATCH`es instead); that the `PATCH` with only `isFlagged` leaves the vote,
    `isRequired` and `hasDeclined` alone (the documentation says only these two fields are patchable).
  - **Unverified**: whether Azure DevOps notifies anyone (the author, other reviewers) of a flag; the documentation
    does not say. What the `PATCH` does when the list says I review the pull request but Azure DevOps no longer has my
    entry (removed since): a 404 (the app then says "You are no longer a reviewer of !N" and reads the list again), or
    an entry created by the `PATCH` (which would make a direct action add a reviewer; the documentation calls it "Edit a
    reviewer entry", which suggests the 404). Whether an answer may leave `isFlagged` out (the app reads that as unknown,
    not as not set). Not seen in an answer.

- `_apis/policy/evaluations` is a preview resource: it needs `api-version=7.1-preview.1`, and its `artifactId`
  is `vstfs:///CodeReview/CodeReviewId/{projectId}/{pullRequestId}` (the project's GUID, not its name).
- The pull request list cuts each description at about 400 characters; read the single pull request for the
  whole text.
- A status context is posted again on every update: the same `genre/name` appears many times, and the highest
  id is the current one.
- A check's link (see [Checks as links](pull-request-checks.md#where-a-check-leads)):
  - Documented: a policy evaluation has a `context` (Microsoft Learn, Policy Evaluations - List: `PolicyEvaluationRecord`,
    "Internal context data of this policy evaluation", a `JObject`); the .NET client's remarks say its content is internal
    to the running policy and "may contain things such as a build ID". A status's `targetUrl` is documented ("the URL
    where it links", `GitPullRequestStatus`).
  - Assumed: a build policy's context names its run `buildId` (the pipeline run's build id), says `isExpired` when
    the build no longer counts and `buildIsNotCurrent` when the run built older source than the pull request has now;
    none of the names is documented. The context is kept as raw JSON and these three are picked from it without ever
    failing the read (`PolicyEvaluationContext.Read`): a build id as a number or a string of digits that fits an int and
    is above 0, the flags as booleans or "true"/"false"; any other shape (an object, a word, a number too large, a
    context that is not an object) leaves that field unknown, and the pull request keeps its checks and review state.
    Not yet confirmed.
  - Assumed: an expired build's run is not worth opening from the pull request (it ran on an older source), so an
    expired check shows no link and says to queue it again.
- **Likes on a comment** (see [Likes](pull-request-threads.md#likes)). **Not verified on a real
  organisation**: neither call has been sent to one.
  - Documented ([Pull Request Comment Likes](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pull-request-comment-likes?view=azure-devops-rest-7.1),
    read on 2026-12-18): `POST` (Create) and `DELETE` (Delete) on
    `.../pullRequests/{pullRequestId}/threads/{threadId}/comments/{commentId}/likes?api-version=7.1`, no request body,
    200 on success; scope `vso.code_write` (Code, read and write) or `vso.threads_full`. Threads List gives every
    comment `usersLiked` (`IdentityRef[]`).
  - Assumed: liking your own comment is allowed (the docs say nothing about it; the app offers it and leaves the answer to Azure DevOps); what
    Azure DevOps answers to a second like or to removing a like not given (the app reads 409 as "already done": it
    says so and offers no Undo; any other refusal is a failure in its own words); that `usersLiked` is left out, or null, for a comment nobody liked.
- **Abandoned pull requests** (the "Abandoned" tick, see [Abandoned](pull-requests.md#abandoned-pull-requests)).
  **Not verified against Azure DevOps**: the call has never been sent.
  - Documented ([Pull Requests - Get Pull Requests By Project](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pull-requests/get-pull-requests-by-project?view=azure-devops-rest-7.1),
    read on 2026-12-18): `searchCriteria.status` takes `abandoned` (default `active`); `searchCriteria.minTime` "filters
    pull requests that created/closed after this date based on the queryTimeRangeType specified", and
    `searchCriteria.queryTimeRangeType` takes `created` (the default when unset) or `closed`; `creatorId`,
    `reviewerId`, `$top` and `$skip` as for the active lists. `GitPullRequest.closedDate` is "the date when the pull
    request was closed (completed, abandoned, or merged externally)".
  - Assumed: the order of the answer (nothing documents one; the app sorts by `closedDate` itself, newest first, and
    reads one page of 100 per call, so if the server's order is not newest closed first, a full page may leave out newer
    ones than it shows); that `minTime` with `closed` filters by `closedDate` as its wording says (the app drops rows
    whose `closedDate` is older than 30 days as well, so a server that ignored it costs only a fuller page); that the
    time is read as UTC (it is sent as `yyyy-MM-ddTHH:mm:ssZ`); that `reviewerId` matches a reviewer by name only, as
    for the active lists.
- **Reactivating an abandoned pull request** (see [Abandoned](pull-requests.md#abandoned-pull-requests)).
  **Not verified against Azure DevOps**: the call has never been sent.
  - Documented ([Pull Requests - Update](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pull-requests/update?view=azure-devops-rest-7.1),
    read on 2026-12-21): `status` is one of the properties an update can change, the answer is 200 with the
    `GitPullRequest`, and the scope is `vso.code_write`.
    [Complete, abandon, or revert](https://learn.microsoft.com/en-us/azure/devops/repos/git/complete-pull-requests)
    describes reactivating with the web's Reactivate button and with `az repos pr update --status active`.
  - **Not documented**: what it answers when the source branch is gone, or when another active pull request exists for
    the same branches (the app shows whatever Azure DevOps says; the fixture's 409 and its words are invented); what
    happens to votes, policy evaluations and auto-complete set before it was abandoned; whether anyone is notified.
    The dialog says "may" for those it names, and warns about a kept auto-complete.
- **Test results and coverage** (see [Tests and coverage](run-logs-and-tests.md#tests) and the
  [client](platform.md#test-results-and-coverage-client)). What is
  marked **Seen** is confirmed; the rest is not.
  - Documented (REST 7.1, read on 2026-12-18): Runs - List by `buildUri` with `includeRunDetails` (its `runStatistics`
    by outcome), Results - List with `outcomes` and `$top` (at most 1000 without details), and Get Build Code Coverage
    with `flags=1` (modules and their line and block statistics).
  - **Assumed**: the coverage **summary** on the organisation's own host (`GET {project}/_apis/test/codecoverage?buildId=`
    without `flags`, `7.1-preview.1`, answering `coverageData[].coverageStats[]` with `label`, `position`, `covered`,
    `total`). Learn's REST reference has the summary only on `vstmr.dev.azure.com` (7.2-preview), which the app does not
    call; the own-host route is the one the .NET client (`TestHttpClientBase.GetCodeCoverageSummaryAsync`) and the JS
    client (`TestRestClient.getCodeCoverageSummary`) document. A 404 is read as "no coverage"; if Azure DevOps
    answers otherwise, record it here.
  - Assumed: which outcomes count as failed (Failed, Error, Timeout, Aborted) and as not run (NotExecuted, NotImpacted,
    Inconclusive, Blocked, Paused); that `unanalyzedTests` counts the failed tests when `runStatistics` is missing; that a
    test run's `state` other than Completed, NeedsInvestigation or Aborted means it is still going; that `webAccessUrl`
    is a page of the organisation (the app opens it only when it is on the own host).
  - Documented, not seen: a test run's `pipelineReference` (stage, phase and job with their attempts), which the app
    uses to count only the latest attempt of a rerun job. Assumed: that a rerun of failed jobs raises the job's (or
    phase's, or stage's) attempt there; test runs without it are told apart only by name.
  - Assumed: that results and coverage may be published a few minutes after a build is marked finished (an early empty
    answer is asked again within `CheckTests.PublishWindow`), and that Runs - List answers an empty list, not a 404, for
    a build without tests (a 404 is shown as an error).
  - Documented, not seen: Get Build Code Coverage's `configuration` (flavour and platform) per entry, used to label
    modules when a build has several.
  - **Seen**: a pipeline that publishes several result files under one title answers test runs named "<title>_1",
    "<title>_2" and so on; coverage published as a report (not computed by Azure DevOps) answers one module per **source
    file**, each named by the build agent's absolute path, with a Lines total only (no Blocks). Hence
    the coverage tree and the test run names.
  - Test run names: Results - List's `$top` without `outcomes` is documented (REST 7.1); `automatedTestStorage` is
    documented on `TestCaseResult` only as "Container to which test belongs". PublishTestResults@2's result formats
    mapping documents a "Test file" per format (NUnit's assembly suite name, xUnit's `assembly.name`, JUnit's testcase
    `classname`, CTest's `Path`). **Assumed**: that `automatedTestStorage` carries that value, and that for VSTest/trx
    it is the test assembly's file (with or without its folder); the docs' own example answer shows
    `"automatedTestStorage": "unittestproject1.dll"`. So the app names a test run only by a `.dll` or `.exe` file name,
    and a JUnit class name names nothing. `$skip` is documented ("Number of test results to skip from beginning"), so the
    last result is `$skip={total-1}&$top=1`. **Assumed**: that the results come in a stable order in which one
    assembly's results lie together (as a trx lists them), so a run whose first and last result name the same assembly
    holds only that one. Not proven: a run with an assembly only in between would be named by the ends' one, which is why
    the row keeps the run's own name beside it, and two assemblies seen (at the ends or among the failed results) say
    "and others".
  - Not built (served only from `vstmr.dev.azure.com`): per-file coverage, the test results summary by build, and the
    results by build. A read there needs a decision on the token rule.
- **Re-queue a check** (see [Re-queue](pull-request-checks.md#re-queue)). **Not verified on a real
  organisation**: no request of it has been sent to one.
  - Documented ([Evaluations - Requeue Policy Evaluation](https://learn.microsoft.com/en-us/rest/api/azure/devops/policy/evaluations/requeue-policy-evaluation?view=azure-devops-rest-7.1),
    read on 2026-12-18): `PATCH https://dev.azure.com/{organization}/{project}/_apis/policy/evaluations/{evaluationId}?api-version=7.1-preview.1`,
    with only URI parameters and no request body in its definition; it answers 200 with a `PolicyEvaluationRecord`;
    scope `vso.code_write`. "Only build policies perform any action": a build policy queues a new build and cancels
    one of it still running. The page's prose also says a requeue is done "by updating an existing policy evaluation
    and setting the PolicyEvaluationRecord.Status field to Queued", which reads like a body, but the definition has
    none.
  - What the app sends: the documented definition, a PATCH with **no body** (no content at all, `AdoHttp.PatchOnceWithoutBodyAsync`);
    the dialog shows "(no body)". If Azure DevOps refuses it (a 400 asking for content), the fix is a body of
    `{"status":"queued"}`, the prose's reading; record which one works here.
  - The answer is **not read** (`GitClient.RequeuePolicyEvaluationAsync` returns nothing): only the status decides, so
    an empty answer, a 204 or another shape is a success, not a "refused" that would invite a second re-queue (which
    cancels the first's build). A failure that does not say the request was refused (no answer, a timeout, 408, a
    5xx) is reported as "not known whether it was queued again"; 400, 401, 403, 404, 409, 429 (and other 4xx) say
    "was not re-queued" (`RequeueCheck.Failure`).
  - Assumed: the new run builds the pull request's current merge commit (what a build validation queued from the web does);
    the evaluation's answer does not name the new run, so the check shows "queued again" until the next refresh reads it.
- **The merge queue** (the Merge queue page, see [Merge queue](merge-queue.md#merge-queue)). Azure DevOps has none, so
  what a queue posts is in the team's profile. What the page assumes of every queue, none of it compared on screen:
  - Who is in the queue: an active pull request with auto-complete set that is not a draft, also before the queue has
    posted a status. A queue is one repository's target branch.
  - The status: genre and name from the profile's `mergeQueue.statusContext`; the latest is the highest id; its state
    may come as a name or a number; it is posted again only on a change, so `creationDate` is "since when".
    `targetUrl` is the queue run.
  - The order: placed by place; then priority first, then by when it joined, then by id.
  - When it joined: the published date of the last system thread with `CodeReviewThreadType` `AutoCompleteUpdate` and
    `CodeReviewAutoCompleteNowSet` 1 (the values under `$value`; the app reads a number or a string), else the creation
    date.
  - Priority: an active label equal to the profile's priority label, ignoring case. A pull request read by id carries
    no labels.
  - A status posted before the pull request last joined (auto-complete cancelled and set again since) is taken as from
    its earlier stay: "not yet picked up" until the queue posts again. A queue that does not post again when the text is
    the same leaves such a row "not yet picked up" until its text changes.
  - Remove priority deletes the label by its id (`labelIdOrName`, Microsoft Learn's Pull Request Labels - Delete) when
    the pull request's labels carry one, else by name; that the id works there, and that a name with "/" (`%2F` in the
    path) would be refused, are both assumed, not seen.
  - `iterationId` on a status is documented (Microsoft Learn, `GitPullRequestStatus`: the iteration the status is
    for); the app keeps it but does not compare it with the latest iteration (see
    [Merge queue](merge-queue.md#data-and-requests)).
  - Priority is a label (`mergeQueue.priorityLabel`); when the queue reads it, and whether removing it
    ends priority, is the queue's. The labels calls (`POST …/labels` with `{"name": …}`, which
    creates the tag in the project if it is new; `DELETE …/labels/{name}` by name, documented as "labelIdOrName") follow
    Microsoft Learn's Pull Request Labels - Create and Delete; neither has been sent to Azure DevOps.
- Threads include Azure DevOps's own notes (votes, pushes, auto-complete): leave them out of comment counts.
- A pull request's `repository` is documented as a `GitRepository` (with `defaultBranch`), but Get Pull Requests By
  Project's sample answer carries only `id`, `name`, `url` and `project`; so the app reads `defaultBranch` when it comes
  and otherwise reads Repositories - List once (see [Target branch](pull-requests.md#the-row)).
- All active uses Get Pull Requests By Project with only `searchCriteria.status=active` (documented; it returns the
  project's pull requests in every repository). Its order is not documented, so the app sorts by creation date, newest
  first; and it reads at most 3 pages of 100 (`$top`/`$skip`), so in a project with more than 300 active pull requests
  the 300 shown are whichever the endpoint returns first, not necessarily the newest.
- `searchCriteria.reviewerId` is documented as "reviewer is among the reviewers"; assumed: a pull request where I
  review only through a group is not returned.
- Drafts: `isDraft` in a pull request update ("Set to false to publish a draft pull request" in the
  `GitPullRequestUpdate` reference of the Azure DevOps connector, and `az repos pr update --draft`), although the REST
  Update page's list of what can be updated does not name it; voting being off on a draft and Mark as draft removing
  every vote are from Microsoft Learn's "Create pull requests" (draft pull requests). Whether auto-complete set on a
  pull request survives Mark as draft is not documented; the dialog says so.
- The merge strategy policy (what it evaluates as is under the first group): its settings names follow the documented
  `az repos policy merge-strategy` options (`--allow-squash`, `--allow-no-fast-forward`, `--allow-rebase`,
  `--allow-rebase-merge`, and the deprecated `--use-squash-merge`), and its display name is "Require a merge strategy".
  Microsoft Learn does not print the type id `fa4e907d-c16b-4a4c-9dfa-4916e5d171ab`.
- The minimum-reviewer policy's `creatorVoteCounts` is from the `az repos policy approver-count` option
  `--creator-vote-counts` ("Allow requestors to approve their own changes"). Without it, the author can still vote
  Approve but the vote does not count toward the minimum.
- Reviewer policies and blocking (the review state, see [Review state](pull-requests.md#review-state)):
  - Documented (Microsoft Learn, branch policies, "Automatically include reviewers"): the automatically included
    reviewers policy is **Optional** ("add reviewers automatically, but not require their approval to complete the
    pull request") or **Required**; its CLI form `az repos policy required-reviewer` sets that with `--blocking` ("Block
    if the policy isn't met"), with `--required-reviewer-ids` and `--message`. Both reviewer policies have their own
    "Allow requestors to approve their own changes", and each applies only to its own policy. The approver count's CLI
    option is `--minimum-approver-count`.
  - Assumed: the configuration's `isBlocking` is that Optional/Required choice (the CLI's `--blocking`), the
    automatically included reviewers policy is the type `fd2167ab-…` ("Required reviewers") whether optional or not, and
    the settings' JSON names are `minimumApproverCount`, `requiredReviewerIds` (read as text, an id that is not a GUID
    skipped), `filenamePatterns`, `message` and `creatorVoteCounts`
    (the CLI names in camel case; Learn prints no JSON). Also assumed: an optional policy's evaluation stays queued or
    running until its reviewers vote, which would
    leave a pull request waiting for people nobody requires. Not yet checked.
  - Assumed: which policy evaluation status an unmet minimum shows (queued, running or rejected) is not documented; the
    app treats every status but approved as "not passed".
- Status policy settings `statusGenre`, `statusName` and `defaultDisplayName`: Microsoft Learn describes the genre/name
  and the "Default display name" but does not print the JSON field names.
- Tags: `GitPullRequest.labels` (`WebApiTagDefinition`: `id`, `name`, `active`, `url`) is in the schema, but the Get
  Pull Requests By Project page documents no parameter to include them and its sample answer has none; a Sprint 254
  release note says the pull request query API gained an option to include labels. So the app reads `labels` from the
  list when they come and, when an answer has none at all, reads Pull Request Labels - List (`GET
  .../pullRequests/{id}/labels`, 7.1, not preview) for the selected row. An empty list is taken to mean no tags; whether
  the list sends `labels: []` or leaves them out when there are none is not known. Whether `active: false` labels
  appear at all is not documented (they are left out).
- Adding and removing tags (none of it tried against Azure DevOps):
  - The project's tags are Work Item Tracking's Tags - List (7.1, `GET {project}/_apis/wit/tags`, scope `vso.work`); no
    paging is documented. Listing needs "Enumerate tag definition". Whether pull request labels and work item tags are
    one list in every project is assumed (the labels' type is `WebApiTagDefinition`).
  - A tag has at most 400 characters and no comma or semicolon (documented). One page says "Tags are case sensitive";
    the app compares ignoring case, so another spelling is never created unseen.
  - Creating one needs "Create tag definition" (Contributors have it by default). The refusal's status and words
    (TF401289 in reports, not verified) are assumed to be a 400 or 403, and Azure DevOps' own words are shown.
  - An unused tag is deleted by the system after three days (documented), which the create dialog says.
  - **Seen (reading only):** a work item's `System.Tags` is one text with "; " between the tags,
    and it comes back in alphabetical order. So the order of tags is not the order they were added in.
  - Still assumed: that writing it with "; " is taken as read, and that removing the last tag is a JSON Patch `remove`
    of the field.
- Mentions: `#123` and `!123` are Azure DevOps's own conventions in pull request text (its web view links them); the
  exact rule it uses (which characters may come before, how many digits) is not documented. Ours is in [Markdown](markdown.md#markdown). A
  mentioned pull request is read with the project's Get Pull Request By Id, which finds one in any repository of the
  project; one in another project stays text.
- Threads, comments, commits and work item links (Pull Request Threads, Pull Request Thread Comments, Pull Request
  Commits, Pull Request Work Items):
  - The commits' order is not documented; the app sorts them by commit time. `$top` is documented; the endpoint pages
    with a continuation token, which the app does not follow (one page of 100, then "100 or more").
  - Work item links come as `ResourceRef`s whose `id` is the work item id as a string.
  - The create bodies (`parentCommentId`, `content`, `commentType`, a thread's `comments` and `status`) follow the
    documented examples, with the enums as numbers (`commentType` 1 text, `status` 1 active, 2 fixed); a reply's
    `parentCommentId` is 1, the thread's first comment, as the web's replies do.
  - A thread's file and line are `threadContext.filePath` and `rightFileStart.line` (else `leftFileStart.line` for a
    comment on a removed line); `isDeleted` on a comment and on a thread, and `publishedDate`, are documented.
  - Resolve sets `fixed`, which the web's Resolve button is taken to set (not documented as such).
- A file's viewed state: Microsoft Learn documents "Mark as reviewed" in the web's pull request Files view ("Review pull
  requests", track reviewed files; the Files tab's Reviewed / Unreviewed filter) but no REST API that reads or writes it
  (searched December 2026: the Pull Requests, Pull Request Iterations and Iteration Changes references have no such
  field or call). So the app keeps its own marks on this machine (see [File tree](diff-viewer.md#file-tree)); they are not shared with the web's,
  and a file marked in the browser is not marked here.
- Attachments: the address form `{org}/{projectId}/_apis/git/repositories/{repoId}/pullRequests/{id}/attachments/{name}`
  is from the REST reference; an organisation on `*.visualstudio.com` whose attachments use dev.azure.com addresses
  would load them without the token and fail (see [Markdown](markdown.md#markdown), **Images**).

**Diff and line threads:**

- Iterations and changes (Pull Request Iterations List, Pull Request Iteration Changes Get):
  - The latest iteration is taken to be the highest `id`; the changes are read with `$top` (documented default 100,
    most 2000) and one page only; `nextSkip` and `nextTop` (non-zero when more exist) are documented, their exact
    behaviour is not checked. Without `$compareTo` the changes, and the diff's two sides, are taken to be the latest
    iteration against the common commit, as the web's "All changes" shows them (assumed).
  - `changeType` is the `VersionControlChangeType` flags enum, documented with names; whether it comes as a number or as
    comma-separated names (`"edit, rename"`) is not said, so both are read (`ChangeTypeConverter`), unknown names
    ignored. A rename's old path is `originalPath` (documented), also `sourceServerItem` in some samples (not read).
  - Folder entries (`item.isFolder`) are assumed to appear in the list and are dropped.
- "Since my last review" (Iterations List, Iteration Changes Get with `$compareTo`, the threads):
  - Documented: an iteration's `createdDate` ("the creation date of the pull request iteration"), `sourceRefCommit`,
    `commonRefCommit` ("the first common Git commit of the source and target refs") and `reason` (`push`, `forcePush`,
    `create`, `rebase`, `retarget`, `resolveConflicts`, `unknown`; not read); `$compareTo` ("ID of the pull request
    iteration to compare against", default 0 = the common commit), with a sample "Changes since an earlier iteration"
    whose entries carry `objectId`, `originalObjectId` and `changeType`.
  - Seen only in the Threads List sample, not in the definitions: a vote is a system thread with the properties
    `CodeReviewThreadType` = `VoteUpdate`, `CodeReviewVotedByTfId` (the voter; the sample's comment author is a service
    account) and `CodeReviewVoteResult` (the vote), its `publishedDate` the time. Without `CodeReviewVotedByTfId` the
    comment's author is taken to be the voter. A vote without such a thread does not count.
  - Assumed: that `createdDate` and the threads' dates compare (same server clock); that the comparison's `changeType`,
    `originalPath` and `originalObjectId` are relative to the compared iteration; that a force push keeps iteration ids
    and the compared iteration readable; which files a merge of the target branch brings into the comparison. A force
    push that leaves the common commit unchanged shows no "merged" line. Not yet tried against Azure DevOps.
- A file's content:
  - Blobs - Get Blob (`{repo}/blobs/{sha1}?$format=octetstream`) returns the raw bytes; the ids are the change's
    `item.objectId` (new side) and `item.originalObjectId` (old side), both documented on `GitItem`. Assumed: an edited
    or renamed file carries both, an added file only `objectId`, and a deleted file may carry neither (the fixture's
    has none), so a side without an id is read with Items - Get (`path`, `versionDescriptor.version` = the commit,
    `versionType=commit`, `download=false`, which answers the content when the `Accept` is not JSON; assumed): the new
    side at the iteration's `sourceRefCommit`, the old side at its `commonRefCommit` (both documented on
    `GitPullRequestIteration`). A rename's old side is read at `originalPath`.
  - Whether an LFS pointer is answered as the pointer text (assumed; it then shows as a small text diff) is not checked.
  - The read stops at 1 MB (`AdoHttp.GetBytesAsync`: a declared `Content-Length` over the cap, or a body that streams
    past it, gives "too large" without reading the rest). A sign-in page (203 or HTML) is the usual SignInRequired.
- The phone app's folders and files on a branch: Items - List (`{repo}/items`, `scopePath`, `recursionLevel=oneLevel`,
  `versionDescriptor.version` = the branch, `versionType=branch`) answers `path`, `isFolder`, `gitObjectType` and `objectId`,
  and Items - Get with the same branch the content (documented). Assumed: that the folder itself is in the list (it is left
  out by its path), that a file's path as `scopePath` answers that file alone, that a submodule is `gitObjectType` `commit`,
  and that a path or branch that is not there is a 404. `isDisabled` is documented on `GitRepository`; that an
  empty repository has no `defaultBranch` is assumed.
- One commit's changes (Commits - Get, `{repo}/commits/{commitId}?changeCount=n`, read only when a commit is opened from
  a pull request's Commits tab):
  - Documented: `changeCount` ("The number of changes to include in the result"), and on `GitCommit` the `parents`
    (ids), `changes` (`GitChange`: `changeType`, `item`, `originalPath`), `changeCounts` and `commitTooManyChanges`. The
    documented sample's changes have `item.gitObjectType`, `path`, `url` and `isFolder` but no `objectId`, so each side
    is read by path with Items - Get, as a pull request's side without a blob id is (above).
  - Assumed: that the changes are against the **first parent**, also for a merge commit (not said; the app compares a
    merge commit's files with its first parent and says so in the pane); that `changeCount` caps the changes listed,
    folders included, so as many listed as asked (1000), or `commitTooManyChanges`, means the list may be cut (the pane
    then says so and counts the changes listed, not the files shown). Not detectable: a cap lower than asked that Azure
    DevOps applies without setting `commitTooManyChanges` (say 100 listed of 300) looks like a whole list, and the pane
    would show 100 files with no note. Not known: **whether a merge commit's changes are listed at all** (Git's own
    `log` lists none for a merge by default); with none listed the pane says "Azure DevOps listed no change for this
    merge commit, so nothing is compared here" rather than that it compared anything. Not known either: **whether a
    pull request from a fork** can have its commits read this way, by the target repository's id (the app reads every
    commit of the pull request through `repository.id`, the target's; a fork's source commits may live only in the
    fork, and then the read fails with the pane's error line). Also assumed: that a change's `changeType`
    comes in the same two forms as an iteration's (`ChangeTypeConverter`) and folders appear as entries (dropped). Commits
    - Get Changes (`{repo}/commits/{commitId}/changes?top&skip`) is documented too and pages; it is not used (one read
    gives the commit, its parents and its changes).
  - The file's page in the browser, `{repository}/commit/{id}?path=<path>`, is the web's own form (assumed).
  - None of it is confirmed.
- Threads on a file's lines (Pull Request Threads List and Create, and their types):
  - Documented: `threadContext` (`filePath`, `leftFileStart`/`End` for the original side, `rightFileStart`/`End` for the
    changed side, each a `CommentPosition` of `line` and `offset`), `pullRequestThreadContext` (`changeTrackingId`,
    `iterationContext` with `firstComparingIteration` and `secondComparingIteration`, "used to identify which diff was
    being viewed when the thread was created", and `trackingCriteria`, "If this property is filled out when the thread
    is returned, then the thread has been tracked from its original location", with `orig…` positions and its own
    iterations: "Threads were tracked if this is greater than 0"), and that List takes `$iteration` ("If specified,
    thread positions will be tracked using this iteration as the right side of the diff") and `$baseIteration` ("… as
    the left side of the diff"); `firstComparingIteration` equal to `secondComparingIteration` means the left side is
    the common commit. The Create sample sends the body the app sends (with `rightFileStart` offset 1). Not documented:
    what List answers without `$iteration`, and which `$baseIteration` (if any) means the common commit.
  - Contradictory: `CommentPosition.offset` is documented to "start at 0" while the sample's first character is offset
    1. The app reads and writes 1-based offsets (as the sample, and as threads made in the web are taken to be) and the
    end offset one past the last character. Unchecked.
  - **Seen**, read without `$iteration`: `threadContext` is the tracked position, and `trackingCriteria` holds where the
    thread was written, with iterations that need not be the latest (worked out from the line numbers shown; the JSON was
    not read). So the app places a tracked thread on `threadContext` whatever the criteria's iterations, uses `orig…` only
    for "Moved from line N", and reads with `$iteration` = the latest once the files are known, so that the positions are
    explicitly the diff's. A thread returned with no `trackingCriteria` and written on
    another iteration goes on its line number with a note. Not yet confirmed against Azure DevOps.
  - Assumed, not yet checked: that List with `$iteration` = the latest fills `trackingCriteria` (second iteration the
    latest) and puts the tracked lines in `threadContext`, as the documentation's wording suggests; that a thread it
    cannot track keeps its written context (then the note shows); that leaving `$baseIteration` out tracks the left side
    against the common commit; that `iterationContext` 1 and the latest is what the web sends for "All changes"; and
    that a left anchor written against another iteration than the base is not on the base's lines. If threads still land
    wrongly, sending `$baseIteration` (1, or equal to `$iteration`) is the next thing to try.

**Work items and sprints:**

- WIQL, `workitemsbatch`, the work item type states and the work item PATCH are from documentation and a
  working client, not checked by this app: `errorPolicy: "omit"` returning null entries for missing ids,
  `System.TeamProject` being the project's current name ([guard](work-items-sprints.md#a-work-item-of-another-project)), the
  states' `category` names (`Proposed`, `InProgress`, `Resolved`, `Completed`, `Removed`), the states' `color`
  (documented as `WorkItemStateColor.color`, "Color value"; the format, hex without `#`, is from
  screenshots and Azure DevOps's pages, and an 8-digit value is read as `AARRGGBB`), a failed `test
  /rev` answering an error (no partial update), `System.AssignedTo` accepting the unique name, and
  `System.AssignedTo.id` being the same id as `connectionData`'s `authenticatedUser.id`.
- Undo of the direct work item writes (see [Direct actions](actions.md#direct-actions)), assumed: the PATCH's answer
  carries the new `rev` (documented: the update returns the work item), which Undo tests; `System.AssignedTo.uniqueName`
  is sent in the batch read and is accepted back as the field's value; `remove` on `/fields/System.AssignedTo` leaves the
  item unassigned (the patch documents `remove` as an operation, but no page shows it on an identity field); a move back
  to the earlier state is accepted whenever the process allows that transition (an inherited process allows any, a
  Hosted XML one may refuse it: the toast then says so).
- The work item type's `color` (`GET {project}/_apis/wit/workitemtypes/{type}`, "The color") is documented; its format
  is taken to be the states' (hex without `#`).
- `teamsettings/iterations?$timeframe=current` returns only one iteration even when two sprints overlap; read
  all of them and work the phase out from the dates.
- The Sprints page's team query: Team Field Values - Get (`teamsettings/teamfieldvalues`: `field.referenceName`,
  `values[].value` and `includeChildren`), WIQL's `$top` query parameter (documented: "The max number of results to
  return") and `UNDER` on the area path. A team whose team field is not the area path is handled as written (its field
  in brackets), unchecked.
- The Backlog view and Move to sprint (see [Move to sprint](work-items-sprints.md#move-to-sprint)):
  - Documented: Teamsettings - Get (`backlogIteration`, `bugsBehavior` `off`/`asRequirements`/`asTasks`; the sample's
    `backlogIteration.path` is `""` for the project's root), Backlog Configuration - Get (`requirementBacklog`,
    `taskBacklog`, `portfolioBacklogs` with their `workItemTypes`, `backlogFields.typeFields`,
    `workItemTypeMappedStates`), the backlog iteration rule ("Only work items assigned to an iteration equal to or under
    this backlog iteration appear in the team's backlogs and boards"), Work Items - Update with `test /rev` and an
    `IterationPath` move, `workitemsbatch` at most 200 ids, and `$batch` not being atomic ("Failed requests do not affect
    subsequent requests"; reference pages for 4.1 and 6.1 only).
  - Assumed: the `Order` key of `typeFields` names the backlog's order field (Microsoft documents StackRank for Agile,
    Basic and CMMI and BacklogPriority for Scrum, lower first, and the type field roles, not that key's spelling in
    the answer); the backlog configuration reflects `bugsBehavior` in its levels' types (bugs listed on the requirement
    level when `asRequirements`); "in no sprint" as "at or under the backlog iteration and none of the team's
    iterations" (documented is only the "equal to or under" half); the backlog iteration's path is read relative,
    absolute or in the `\Project\Iteration\…` form, since which Azure DevOps sends is not documented; a state
    category name the app does not know reads as unknown.
  - Documented on the Taskboard page (learn.microsoft.com/azure/devops/boards/sprints/task-board): moving an incomplete
    item to the backlog or a later sprint updates the iteration path of all its unfinished child tasks, and when a
    parent story moves, its active child tasks (State not Done or Closed) move with it. The backlog pages
    (assign-work-sprint, adjust-work) say "child tasks" more loosely. So open children follow and closed ones stay, in
    one pure function (`MoveWorkItemToSprint.Split`; the dialog's words come from
    its result). Not known: whether Azure DevOps decides "unfinished" by the state's name or its
    category. The app goes by category (Completed and Removed stay), and a state of unknown category counts as open and
    moves.
  - A story under the backlog iteration but in none of the team's iterations (another team's sprint, a sprint the team
    no longer selects) counts as backlog by the rule above; its row says where it is (`In Mobile team\Sprint 7`,
    `BacklogRules.IterationNote`), so it is not taken for unplanned. "Move to the backlog" sets the backlog iteration's
    own path. Get Backlog Level Work Items documents only `{target: {id}}`, so the order is read with WIQL instead.
  - Assumed: a type the backlog configuration maps no state of (or a state it does not map) takes its category from the
    type's own states (Work Item Type States - List, through the states cache), for the stories WIQL's closed states and
    for which children follow; a state neither knows counts as open.
  - Not yet tried against Azure DevOps.
- Rearranging the backlog (see [Rearranging the backlog](work-items-sprints.md#rearranging-the-backlog)):
  - Documented (REST 7.1): Reorder Backlog Work Items, `PATCH {project}/{team}/_apis/work/workitemsorder`, and Reorder
    Iteration Work Items, `PATCH {project}/{team}/_apis/work/iterations/{iterationId}/workitemsorder`, both with `ids`,
    `parentId` ("Parent ID for all of the work items involved in this operation. Can use 0 to indicate the items don't
    have a parent."), `previousId` (0 = beginning), `nextId` (0 = end) and `iterationPath` ("only used when we reorder
    from the Iteration Backlog"); the answer lists `id` and `order`.
  - Assumed: `parentId` is the moved story's own parent (0 without one) also when its neighbours have other parents, as
    New user story sends it; the documentation reads as if all the items share it. The iteration endpoint places stories
    (its sample reorders a task). The same placement sent twice leaves the same order (so a 503 retry is harmless). The
    order field's new values are Azure DevOps's; the app reads them and never sets them.
  - Not yet tried against Azure DevOps.
- New user story (see [New user story](work-items-sprints.md#new-user-story)):
  - Documented (REST 7.1): Work Items - Create, `POST {project}/_apis/wit/workitems/${type}` with
    `application/json-patch+json` and `validateOnly` ("only want to validate the changes without saving the work item");
    Work Item Types Field - List; Backlog Configuration's `defaultWorkItemType` and level `rank`; Workitemsorder -
    Reorder Backlog Work Items, `PATCH {project}/{team}/_apis/work/workitemsorder` with `ids`, `parentId` ("0 = no
    parent"), `previousId` (0 = beginning) and `nextId` (0 = end).
  - Markdown, thinly documented: the 7.2-preview.3 reference pages list `multilineFieldsFormat` on a work item (the
    Update page has a sample of the patch operation, the Create page none), and Microsoft's Azure DevOps blog ("Markdown
    support arrives for work items", July 2025) says a create is HTML by default and takes
    `add /multilineFieldsFormat/{field}` = `Markdown`, with no api-version. So the create uses 7.2-preview.3 and names the
    format of every large text it sends; a field once Markdown cannot go back to HTML.
  - Assumed: `validateOnly` accepts the format operation; the server honours it (if it did not, Markdown would show as
    literal or run-together text, the app never sending HTML); the reorder's `parentId` is the new story's own parent
    (0 without one) and its neighbours are the first and last story of the team's backlog; a title holds 255 characters.
  - Not yet tried against Azure DevOps.
- The work item pane's calls:
  - `multilineFieldsFormat` ("Dictionary describing the Format for multiline fields selected by the last edit user") is
    on the WorkItem of Work Items - Get Work Items Batch only from **7.2-preview.1**, so that one call uses it; its values
    are assumed to be `markdown` and `html` (the page does not list them; the release notes say the format is per field,
    the last editor's choice). That `$expand: all` in the batch returns every field and the relations together is
    documented for `$expand`; that it also brings `multilineFieldsFormat` is assumed. A field it does not name is read by
    the stated rule (see [Work items](work-items-sprints.md#work-items)).
  - Comments - Get Comments and Add Work Item Comment exist only as **7.2-preview.4**. The Comment schema names its id
    `id` while the samples send `commentId`; both are read. `order` (`asc`/`desc`), `$top` and `totalCount` are
    documented; the continuation token is not followed. Add Work Item Comment's `format` (`markdown` or `html`) is
    documented as required on the query; deleted comments are left out of the list unless `includeDeleted` (they are
    dropped anyway).
  - Azure DevOps's HTML mention of a person (`<a href="#" data-vss-mention="version:2.0,{GUID}">@Name</a>`) is the form
    seen in work item HTML, not documented; a work item link is taken to be an `<a>` whose text is `#123`.
  - `System.LinkTypes.Hierarchy-Forward` is documented as the child link; its `url` is taken to end in the child's id.
- Which environment a work item is on (the badges and the section show with a real profile, see the first group; the
  rest is not checked):
  - The `workItemField`s hold what a deploy step writes ([ext]): any text means the
    item reached that environment, empty means not; whether the step ever clears one (after a rollback) is not known, and
    the app does not rely on it (the pane's live answer is what disagrees).
  - Links to pull requests and commits: a work item's are `ArtifactLink` relations whose `url` is a `vstfs:///Git/
    PullRequestId/{project}%2F{repository}%2F{id}` or `vstfs:///Git/Commit/…` URI (Learn's link type reference). The
    commit form with `%2F` is Artifact Uri Query's sample; the pull request form with `%2F` is [ext], while Learn's
    `GitPullRequest.artifactId` writes it with `/`, so both are read and `%2F` is sent. Branch links (`vstfs:///Git/Ref/…`)
    are not counted. The relation's `name` attribute values (`Pull Request`, `Fixed in Commit`) come from the link type
    reference, not the batch page; the attribute's key `name` is assumed. Work Items - Get Work Items
    Batch with `$expand: relations` documents `$expand` and `WorkItemRelation` (`rel`, `url`, `attributes`); that
    `fields` and `$expand` cannot be sent together is assumed, so they are not.
  - A completed pull request's `lastMergeCommit` is the commit its merge made on the target (documented as "The commit of
    the most recent pull request merge"); a squash merge's commit is assumed to be it, and whether squash merge commits
    are linked to work items at all is not known. `closedDate` is documented. That a completed pull
    request may come without `lastMergeCommit` is assumed possible ("no merge commit: not checked").
  - That the deployed run's `sourceVersion` is the commit to check against (a tag run's peeled commit); and "does A
    contain B" (see **Deployments and releases** below).
  - The rule for which environment an item is on: not checked against Azure DevOps. In particular: **whether Azure
    DevOps adds a commit link to the work item for a completed pull
    request** (its merge commit) is not known; the section never counts commit links, and names one that is a listed
    pull request's merge commit, so either way nothing counts twice. Assumed, not seen: that a pull request's
    `closedDate` is within a minute of its merge commit's creation (a deployment whose run was queued more than a minute
    before it is taken not to hold it, without a request; a tag dated up to a minute before it may still); that a run
    holds no commit made after its queue time (a redeploy's source run is older still); that release branches are named
    by `versioning.releaseBranch` in any case; that a fix on a release branch goes out with that line's next patch (its
    `x.y.0` while the line has no tag) and a change on main with the next sprint's minor version after its merge day; that
    the merge day is best read in the user's time zone (the freeze dates are calendar days) and that the freeze day itself
    is frozen; that a redeploy took its commit when its source run was queued; that a pull request whose read failed may
    be open, so it keeps every branch from being on.

**Pipelines and approvals:**

- Builds - List: `requestedFor` is documented as a string without saying whether it takes an id or a unique name; the
  app sends the signed-in user's id (GUID). `statusFilter` takes one status, so active and completed runs are two calls;
  `minTime` is taken to filter on the time `queryOrder` sorts by (the finish time for my completed runs, the queue time
  with `queryOrder=queueTimeDescending`: the Pipelines page and the approvals' newer runs). The Pipelines page's call
  assumes running runs come back in it; a run queued before the window that still runs is not shown. `buildIds` and
  `definitions` are documented comma-delimited lists; that the answer then holds only those pipelines' runs, and that a
  long `definitions` list is accepted up to the URL's length, are assumed (hidden runs are dropped in memory anyway). No
  length limit is documented for the parameter or the address; 1800 escaped characters is the app's own choice (see
  "Pipelines page").
- Definitions - List (`GET {project}/_apis/build/definitions`) is documented with `queryOrder`
  (`definitionNameAscending`), `$top`, `name`, `path` and `continuationToken`, and answers `BuildDefinitionReference`s
  (`id`, `name`, `path`, …); whether a deleted or disabled pipeline is listed is not stated. The Pipelines view adds
  `includeLatestBuilds=true` (documented as "Indicates whether to return the latest and latest completed builds for
  this definition"), and reads `queueStatus`, `latestBuild` and `latestCompletedBuild` from each entry: that these
  fields come back on the list (not only on Definitions - Get), that the latest build is the newest queued of any
  branch and status, and that a pipeline without runs simply omits them, are assumed. The answer holds no count of
  running or queued runs, so the row counts those the app already holds (see
  [Pipelines view](pipelines.md#pipelines-view)). Not confirmed.
- Run new: Definitions - Get (`GET {project}/_apis/build/definitions/{id}`, 7.1) is documented with `queueStatus`
  (`enabled`, `paused`, `disabled`), `repository.defaultBranch` and `variables` (`BuildDefinitionVariable`:
  `allowOverride` "the value can be set at queue time", `isSecret`, `value`); Runs - Run Pipeline documents `variables`
  as an object keyed by name (`{"value", "isSecret"}`). That only variables defined in the pipeline's settings, not in
  its YAML, can be set at queue time is documented for the web; that Runs - Run Pipeline refuses another is assumed.
  The words of a refusal are not read for a cause: `RunPipelineRules.RefusalText` names one only from the status (403,
  404, 429) or the `queueStatus` the app read, and otherwise shows Azure DevOps's own message after a neutral line. That
  a 4xx answer to Runs - Run Pipeline means nothing was queued is assumed; anything else (no answer, a 5xx, a 2xx that
  cannot be read or names no run) is treated as "may have started". A variable whose `allowOverride` or `isSecret` the
  answer leaves out is not offered (the documented default is not relied on). No
  documented read gives a YAML pipeline's runtime (template) parameters, so Run new sends none and says so.
- Seen with fixtures only: a failed run leaving My work by itself and Hide
  ([Hiding a run](pipelines.md#hiding-a-run-on-my-work)), a run sent from the app shown and followed before a list has it
  ([Deployments](deployments-releases.md#shown-before-a-read-says-it)), and an answered approval shown at once
  ([Deploy approvals](deploy-approvals.md)).
- Cancelling by PATCHing `{"status":"cancelling"}` is not documented (the Update Build body is a whole Build); it is the
  common way to cancel a run, but unchecked here.
- Stages - Update (`PATCH .../builds/{id}/stages/{stageRefName}`, `UpdateStageParameters`: `state` cancel or retry,
  `forceRetryAllJobs`) is documented as 7.1, not preview, with no response body; the stage ref name is taken from the
  timeline record's `identifier` ("consistent across attempts"); the record's `refName` is not documented. Roll back
  also sends `retryDependencies: false`, from the SDK's `UpdateStageParameters` ([ext]), not on the 7.1 page: whether it
  is accepted or ignored is not known, and so is whether the stages after the retried one run again: the dialog says that
  they may (to try for real, on a run with a later stage: roll back an earlier environment and see what the later ones do). Whether a stage of a run whose artifacts retention deleted can still be retried,
  and what Azure DevOps answers then (the fixture's 400 is invented), is not known.
- The implicit stage: documented (YAML schema, "stages") is that a pipeline without `stages` has one stage, made by
  Azure DevOps; its name `__default` in the timeline and in the Stages - Update path is not documented, only seen (the
  name, above). The app takes a stage as the implicit one when its reference name (`identifier`, else `name`) is exactly
  `__default` (`PipelineRunRules.IsImplicitStage`, ordinal), and hides the stage level only when it is a run's only
  stage (`PipelineRunSnapshot.HasOnlyImplicitStage`); a run with real stages never has one, which is assumed. Assumed
  too: that a rerun or retry is sent to `stages/__default` as to any stage (the fixture answers it; not tried on a real
  organisation), and that the jobs of such a stage hang under it as under a real one (`Phase` records with
  `__default.<job>` identifiers in the fixture; not seen).
- `_links.web.href`, `triggerInfo` keys (`pr.number`, `ci.message`) are not documented; each has a fallback (a URL
  built from the id, the pull request id parsed from `refs/pull/{id}/merge`, no commit message).
- Job logs (Builds - Get Build Log and Get Build Logs, Timeline Get):
  - Get Build Log (`GET {project}/_apis/build/builds/{buildId}/logs/{logId}`) is documented to answer `string` with the
    media types `text/plain`, `application/zip` and `application/json`, and to take `startLine` and `endLine` (int64);
    the app sends `Accept: text/plain` and reads lines. Whether a log is answered with each line's time first (the form
    the web shows when times are on, `2026-12-14T08:10:17.9000000Z `) is assumed from what logs look like; a line
    without one shows without a time. Whether `startLine` and `endLine` count from 1 and include both ends is not
    documented (assumed: yes).
  - Get Build Logs (`GET .../builds/{buildId}/logs`) answers `BuildLog`s with `id` and `lineCount` (documented); read
    only for a log over 32 MB.
  - A timeline record's `log` (`BuildLogReference`: `id`, `type`, `url`) is in the Timeline schema; the app takes the
    `id` and builds the address itself, never the record's `url`. That steps are records of type `Task` whose `parentId`
    is their job is assumed from public examples, not documented.
  - The `##[error]`, `##[warning]`, `##[section]`, `##[command]`, `##[group]`, `##[endgroup]` and `##[debug]` prefixes
    are documented as logging commands' formatting (Microsoft Learn: "Logging commands", Formatting commands); whether
    the stored log keeps them exactly so is assumed. ANSI codes are taken out, not drawn.
- Deploy approvals and checks (Approvals List / Get / Update 7.1, Check Evaluations Get and Check Configurations Get
  7.1-preview.1, and the published SDK's enums):
  - Not documented, and relied on with a fallback: an approval's `pipeline.owner.id` is the run's build id (without it
    the row shows "(run not known)" and has no stages); the timeline's `Checkpoint.Approval` record has the approval's
    id (the way public scripts that approve through the REST API find the approval id; not in Microsoft's documentation)
    and its nearest `Checkpoint` ancestor is the stage's check suite (without them stage, resource and timeout stay
    unknown); the check run of an approval has the approval's id (else the suite's first approval check is used).
  - The timeline's shape around checks is not documented (Microsoft Learn's Timeline Get lists record fields, not how
    checks hang). Assumed first, as in public examples: `Stage` → `Checkpoint` → `Checkpoint.Approval` by `parentId`.
    Also accepted (`TimelineIndex`, tested): a `Checkpoint.*` directly under the stage, and a `Checkpoint` outside every
    stage that names it by identifier or name. A check outside every stage that names none is not given to any stage; the
    stage then says "no check was found". Not assumed: that a rejected approval's check record is completed or that its
    result is failed (any result but succeeded, skipped or cancelled counts, and the approval decides). Unknown: whether
    a stage stopped before its jobs has `Job` records at all, only `Phase` records, or none. All three are read
    (`TimelineIndex.JobsOf`, tested with each shape and with records linked by identifier only); with none the stage
    says no job was recorded. When a real timeline does not fit, the stage's unexplained line says which part was
    missing.
  - Enum numbers (`ApprovalStatus` 1 to 255 as flags, `ApprovalExecutionOrder`, `ApprovalPermissions` flags) are the
    SDK's; permissions may arrive as a number or as comma-separated names (`"view, update"`), both read, unknown names
    ignored. `$expand=steps,permissions` takes both values in one parameter.
  - The list is read for the whole project, without `userIds`: whether `userIds` matches approvals assigned to a group
    I belong to is not documented, so "mine" is decided from the steps and my `permissions` (update means I may answer).
  - Answering an approval someone else was asked for: Microsoft Learn lists the permissions `none`, `view`, `update`,
    `reassign`, `resourceAdmin` and `queueBuild` (Approvals Query and Update, 7.1) without saying what any of them
    allows. Assumed: `update` in my `permissions` (on the approval or a pending step) means my `PATCH` is accepted
    although no step is assigned to me; `resourceAdmin` and `reassign` alone do not. The update body documents
    `assignedApprover` and `reassignTo`; the app sends neither. Documented (Define approvals and checks): the approvers
    are fixed when the checks start, one member of a group is enough, and "Bypass check" (not used) needs administrator
    permission on the resource. Not tried: who Azure DevOps records as having answered, and whether such an answer counts
    towards the required number.
  - `minRequiredApprovers` 0 is read as "all of them"; one rejection rejects the approval whatever the others answered.
  - Approvals Update is documented with a list body (`[{approvalId, status, comment}]`) and answers the updated
    approvals (`id`, `status`, `steps`, `minRequiredApprovers`; the sample has no `permissions` and no `pipeline`); the
    comment is left out when empty. The app takes the status and the approved steps from it, and reads a still pending
    answer to an approval as waiting for `minRequiredApprovers` (or all steps) minus the approved ones (assumed: an
    approver's step comes back `approved` in that answer).

**Deployments and releases** (the Deployments and Releases client calls: every page says 7.1, not preview, also for
Annotated Tags, Diffs and Artifact Uri Query; of the writes, only a Deploy to
one environment is confirmed: Redeploy and Roll back have only been answered by fixtures):

- Builds - List for deploy targets: `tagFilters` is documented ("filters to builds that have the specified tags");
  that a tag a deploy stage adds while it runs is found by it is assumed. A run tag is added by a job inside the stage
  ([ext]), so a run waiting for an approval at a stage, or stopped before it, does not carry that
  stage's tag: the tag only finds runs and is no condition of counting (`DeploymentRules.Counts`), a run found by any
  target's tag counts for each target whose pipelines and `when` it meets, and the runs that wait for an approval are
  read by id from the project's pending approvals (Approvals - Query, `pipeline.id` and `pipeline.owner.id` as the
  Pipelines slice reads them), so a hotfix run carrying only its mode's tag is found while it waits at production.
  Assumed: that the pending approvals list holds every approval waiting on a deploy run (the first 100, `ApprovalRules.ListTop`;
  more are not read). `tags`,
  `lastChangedDate`, `parameters` (a string) and `templateParameters` (documented as an `object`, read as raw JSON
  values) are documented fields. Assumed: that `lastChangedDate` moves when a stage is rerun and a rerun stage's
  `finishTime` is the rerun's (so a rollback is read again and counts as current); that `templateParameters` carries the
  values a run was queued with (a boolean as `true` or `"true"`; both read) and leaves out those taking their default;
  and that `buildIds` answers a redeploy's source run however old it is (retention may have deleted it: the redeploy is
  then "redeploy of {id}"). Assumed too: that a `buildIds` list leaves out the deleted ones and answers the others, which
  the run a target runs now, kept by its id, relies on.
- Builds - List without a tag (the unfinished runs): `statusFilter` is documented as one `BuildStatus` value, whose
  values include `notStarted` and `inProgress`; a comma-separated list of the two is not documented on the page (the SDK's
  `BuildStatus` is a flags enum) and is assumed. If Azure DevOps refuses it, the read is left out and the tagged lists
  stand. A build's `templateParameters` is documented ("parameters to template expression evaluation"); that a
  just-queued run already carries the values it was queued with is assumed. Builds - Get (`builds/{id}`) answers the same
  shape and 404 for a run that is gone.
- The timeline of a deploy run: assumed to keep one `Stage` record per identifier, the latest attempt's (`attempt` 2 and
  up after a rerun), and a stage not reached yet in a running run to be a pending record (queued: an incoming
  deployment).
- Runs - Run Pipeline (Deploy, Redeploy, the dry run): `previewRun` ("don't actually create a new run. Instead, return
  the final YAML"), `resources.repositories` (a map of name to `refName`/`version`), `templateParameters` (an `object`;
  the app sends text values) and the scope `vso.build_execute` are documented; the name `self` for the pipeline's own
  repository is not stated on the page (assumed, as YAML calls it). No sample answer: the app takes any 2xx to a dry run
  as accepted (whatever its `id` and `state`) and any error as refused; that a parameter the template refuses comes back
  as HTTP 400 with Azure DevOps's JSON error (shown redacted and cut; `DeploymentsClientTests` and the fixture's
  `PipelineValidationException` use an invented one) is assumed. Whether a dry run checks everything a real run would
  (an environment's checks are not: they run when the stage starts) is not known; the dialog calls it a dry run, not a
  guarantee. That the run's answer carries `pipeline.name` (read for the toast) is documented (`Run.pipeline`), not
  seen.
- A chosen branch's commit and repository: [What is assumed](ways-to-deploy.md#what-is-assumed).
- Annotated Tags - Get: documented; its sample answer is marked 302 with a JSON body (the table says 200). The tag's
  `name` may come with or without `refs/tags/` (the sample has it).
- A tag's date is the annotated tag's `taggedBy.date`, else its commit's committer date ([ext]); a tag re-pointed keeps
  its name but is assumed to get a new ref object id, so its date is read again.
- Get Commits Batch: by `ids` ("may not be combined with other parameters") and `$top` ("cannot exceed 50,000") are
  documented; how many ids one call takes is not (the app sends 100). For a range, the page says `itemVersion`
  "identifies the commit or branch to search" and `compareVersion` "start walking history starting at this commit"; that
  the answer is exactly what `compareVersion` has and `itemVersion` lacks ([ext]), also with a branch as one end, is
  why the app sends the older end as `itemVersion` and the newer as `compareVersion`. Its order (newest first) is
  assumed and not relied on. One request asks for the cap + 1 to know whether the range was cut.
- Diffs - Get ("does A contain B"): documented as finding "the closest common commit (the merge base)"; the app sends two
  commit ids, `$top=1` (the changes' cap, "Defaults to 100") and reads `commonCommit` only. That `commonCommit` equal to
  B means A holds B is inferred; that it comes in the same case as sent is not assumed (compared lower case).
- Artifact Uri Query: the body and the answer's dictionary are documented (the URI forms are under **Work items and
  sprints** above); how many URIs one call takes is not (the app sends 500).
- That a hotfix released in a patch and then ported to main links its work item to both commits (the port's commit is
  another one), which is what makes "released earlier" leave it out of the `x.y.0`.
- The freeze rule ("the next sprint starts inside this one") and the windows (`freezeWindowDays`, an `x.y.0`'s window
  for earlier patches) are conventions of a release rhythm, not Azure DevOps behaviour.

**Settings › Team profile pick lists** (reads only; see [Settings › Team profile](home-connect-settings.md#settings--team-profile)):

- Fields - List (`GET {project}/_apis/wit/fields`): documented, with the project optional and a `{count, value}`
  envelope of `WorkItemField2` (`referenceName`, `name`, `type`, `readOnly`, …); scope `vso.work`. No paging is
  documented, so the app reads the one answer (an organisation has hundreds, not thousands). That `readOnly` fields are
  never a deploy step's target is assumed (they are left out of the list, never refused when typed).
- Repositories - List and Definitions - List: as the Releases page and the Pipelines page read them (above).
- **Stages**: no documented read gives a YAML pipeline's stages without running anything. Definitions - Get and
  Pipelines - Get give the YAML file's path only; Runs - Run Pipeline with `previewRun` expands the YAML without queueing
  a run, but it is a POST that the confirm-then-send rule covers and it needs the template parameters, so it is not
  used. The list offers instead the stage identifiers seen in the deploy targets' runs the Deployments core already
  stored (their timelines' `Stage` records, `identifier`), with no request: a stage no stored run had is typed. That
  a pipeline's stages stay as its last runs had them is assumed.

**People and identities** (pictures: see [Avatars](people-notifications.md#avatars), whose "Not yet checked" list holds the rest):

- Person mentions: Azure DevOps stores a mention of a person as `@<GUID>` and its web view shows the name; that form is
  seen (see the first group), not documented. A thread's `identities` is documented on Pull Request Threads as `<string,
  IdentityRef>`, "Set of identities related to this thread"; what its keys are and whether it holds the people mentioned
  in the thread is not documented (assumed: it does, which is why it is read).
- An identity read by id (Identities - Read Identities, `identityIds=`, and Graph's subject lookup) is documented only on
  the identity service `vssps.dev.azure.com`; whether `{organization}/_apis/identities` also answers on the
  organisation's own host is not documented, so the app does not try it there. It reads Identities - Read Identities on
  the identity service (the token's second exception). Not checked: the answer's shape (`{count, value}` of
  `Identity`), which name a person has (`customDisplayName` when set, else `providerDisplayName`; for a group the
  sample's provider name is `[project]\Group`), that `subjectDescriptor` is the descriptor Graph's avatar call takes,
  that a token with Identity (Read) is enough (and what a token without it answers: 401 or 403 expected, logged), how
  many ids one call takes (no limit documented; the app sends at most 50), whether ids written with dashes work as well
  (the app sends the sample's form), and whether an id that does not exist is left out or fails the call (left out is
  assumed; a failure leaves every id of the call unknown).

- Team members (Teams - Get Team Members With Extended Properties, REST 7.1, read on Microsoft Learn 2026-12-22):
  `GET https://dev.azure.com/{organization}/_apis/projects/{projectId}/teams/{teamId}/members?$top=&$skip=`, `value[]`
  of `{isTeamAdmin, identity: IdentityRef}`; scopes listed `vso.profile` or `vso.project` (the app already asks for
  Project and Team (Read)). Used for [mention suggestions](pull-request-threads.md#suggesting-people-while-typing). **Not yet
  tried against Azure DevOps.** Assumed: `identity.id` is the storage id a mention takes; a team takes at most 500
  members in one page (no default or maximum of `$top` is documented, and the app reads one page); a group in a team has
  `isContainer` (deprecated) or a `vssgp.` or `aadgp.` descriptor; a service account is told by an `svc.` or `s2s.`
  descriptor, a `Build\` unique name, or "Build Service" or "Test Service" in its name.

**Search** (the palette's "Search Azure DevOps", `SearchClient`, see [Palette search](shell-and-panes.md#palette-search)).
**Not yet tried against Azure DevOps**; the fixtures are invented.

- Documented (Microsoft Learn, REST 7.1, read 2026-12-22): `POST https://almsearch.dev.azure.com/{organization}/{project}/_apis/search/`
  `workitemsearchresults` ([Fetch Work Item Search Results](https://learn.microsoft.com/rest/api/azure/devops/search/work-item-search-results/fetch-work-item-search-results?view=azure-devops-rest-7.1),
  scope `vso.work`), `codesearchresults` ([Fetch Code Search Results](https://learn.microsoft.com/rest/api/azure/devops/search/code-search-results/fetch-code-search-results?view=azure-devops-rest-7.1),
  `vso.code`) or `wikisearchresults` ([Fetch Wiki Search Results](https://learn.microsoft.com/rest/api/azure/devops/search/wiki-search-results/fetch-wiki-search-results?view=azure-devops-rest-7.1),
  `vso.wiki`), `?api-version=7.1`; `{organization}` is the organisation's name and `{project}` optional. The body has
  `searchText`, `$skip`, `$top` and `filters`; the answer `count` (every match), `results` and `infoCode`. A work item
  result's `fields` are `system.id` (a string), `system.title`, `system.workitemtype`, `system.state`; a code result has
  `fileName`, `path`, `repository` (`name`, `type`) and `versions[].branchName`; a wiki result has `fileName`, the file's
  `path` and `wiki` (`name`, `mappedPath`, `version`). In a wiki's file name a hyphen is a space and `%2D`, `%3A`, `%3F`
  and the like are escaped characters ([file naming](https://learn.microsoft.com/azure/devops/project/wiki/wiki-file-structure#file-naming-conventions)).
  Stakeholders cannot search code; wiki search finds provisioned wikis only.
- Documented but disagreeing: [Get started with Search](https://learn.microsoft.com/azure/devops/project/search/get-started-search)
  says the Code Search extension is required for code; the [sprint 272 release notes](https://learn.microsoft.com/azure/devops/release-notes/2026/sprint-272-update)
  say Code Search works without installing it.
- Not documented: any limit on `$top` or the text's length (the app sends 10 and what was typed), and what an
  organisation without code search answers.
- Assumed: that answer is 404 (the app then says code search is not available); a token without the scope gets 401 or
  403; a `{org}.visualstudio.com` connection searches on `almsearch.dev.azure.com/{org}` too; the web addresses the app
  builds from a result's names (never a URL from the answer): `{project}/_git/{repository}?path=…&version=GB{branch}`,
  `{project}/_wiki/wikis/{wiki}?pagePath=…&wikiVersion=GB{branch}` (the page's path is the file's path below
  `mappedPath`, without `.md`, hyphens as spaces, escapes read back) and `{project}/_search?text=…&type=workitem|code|wiki`
  for all of them. A repository that is not Git has no file address: its row opens the search page.
- The phone app's code search also needs a hit's line and repository id. Documented: `repository.id`; `includeSnippet` in the
  body; `matches`, by field, with `charOffset` and `length`. Assumed: that a match also has `line` and `codeSnippet` when
  `includeSnippet` is true, and that `charOffset` counts characters from the start of the file. So all three are read
  leniently (`SearchCode`): without a line the offset gives it, and only when the word stands there. The desktop does not send
  `includeSnippet`.
- An `infoCode` that explains an empty answer (still indexing, a prefix wildcard, items not accessible) replaces the
  group's "No results".

**Item addresses** (the web pages an Azure DevOps link points to, read by `Shared/Items/ItemAddresses` for links in
work item texts and the palette's text mode, see [Palette text mode](shell-and-panes.md#palette-text-mode)): both forms,
`https://dev.azure.com/{organisation}/` and `https://{organisation}.visualstudio.com/` (documented: "Work with URLs in
extensions and integrations"; either can be an organisation's primary URL, and automation writes the primary one), the
second also with `DefaultCollection/` before the project (assumed, the older form). The project segment is the
project's name (any case) or its id. Query strings and fragments are tolerated; an address counts as the connection's
only when `AdoOrganization.Owns` says so. Each form, and whether Microsoft documents it:

| Form | Opens | Source |
|---|---|---|
| `{project}/_workitems/edit/{id}` (a trailing slash, `?src=…`, `#comment-3`) | the work item beside | documented ("Rename a project": any valid project name resolves a work item, ids are unique in the organisation) |
| `_workitems/edit/{id}` without a project | the work item beside | assumed (follows from the ids being unique in the organisation) |
| `{project}/_workitems?_a=edit&id={id}` | the work item beside | assumed (the older form) |
| any page of the project with `?workitem={id}` (`_boards/board/…`, `_backlogs/backlog/…`, `_sprints/taskboard/…`, `_queries/query/…`) | the work item beside | assumed (what the board's and backlog's work item dialog puts in the address) |
| `{project}/_git/{repository}/pullrequest/{id}`, also `?_a=overview`, `?_a=files`, `?_a=files&path=/src/x.cs` | the pull request beside; `_a=files` its Files tab, `path=` that file's diff once read | assumed (the address the web portal shows and the app's own Open in browser builds; no Microsoft Learn page states it); `_a` and `path` assumed |
| `_git/{repository}/pullrequest/{id}` without a project | the pull request beside when the repository's name is the connected project's | assumed (Azure DevOps' short form for a project's default repository) |
| `{project}/_build/results?buildId={id}`, also `&view=results`, `&view=logs&j=…&t=…` | the run beside (not its job: the job's id is a GUID and the run pane opens jobs by name; left for later) | documented (the run summary address, "DownloadPipelineArtifact" and "Migrate from Jenkins") |
| `{project}/_build/index?buildId={id}` | the run beside | assumed (the older form) |
| `{project}/_git/{repository}/commit/{sha}` | the browser (a commit opens in the app only from its pull request's Commits tab; a link names no pull request) | assumed (the address the web portal shows and the app's commit links build) |
| `{project}/_build?definitionId={id}` | the browser (a pipeline by id has no place in the app) | assumed |
| any other page of the organisation (wiki, releases, settings, the project's home) | the browser | |
| another organisation, another or a look-alike host (`dev.azure.com.evil.test`, `evil-dev.azure.com`), `http`, another port, user info (`user@dev.azure.com`, `dev.azure.com@evil.test`) | the browser; never read with the token | the token rule (`AdoOrganization.Owns`, unchanged) |
| the organisation's own host with an escaped slash or backslash (`%2F`, `%5C`) in the path | the browser (it would turn one segment into two) | |
| another project of the organisation (by name or id) | the browser, the result naming the project | the item loaders read within the connected project, so another project's item is not opened beside; a read by id is compared too ([A work item of another project](work-items-sprints.md#a-work-item-of-another-project)) |

Not checked against Azure DevOps: any of the assumed forms above, the `visualstudio.com` forms with an organisation
whose primary URL is the other one, and what a work item `workitemsbatch` answers for an id the token cannot read
(left out, as for one that does not exist: the palette says "Not found" for both).

**Windows and the tray**: see [Windows toasts](people-notifications.md#windows-toasts) and the "Not yet checked" list under [Tray and background](people-notifications.md#tray-and-background).

**Fork pull requests**: `forkSource` being present on a pull request from a fork (also from the list calls) is documented,
not confirmed.

**Local folders and editors**: [`vscode://file` and the rest](local-checkouts.md#--action-and-fixtures) have not been tried for real:
how VS Code decodes the escaped path (spaces, `#`, `%`, non-ASCII, a UNC path) and reads `:line:column`, starting another
program, and reading a real clone, worktree or slow network drive.

**Send to Claude**: [no route has been tried for real](send-to-claude.md#the-links); no link has been opened by the
app or by hand. `claude://code/new?q=&folder=`, `claude-cli://open?q=&cwd=` and
`vscode://anthropic.claude-code/open?prompt=` are built from Anthropic's documentation (not checked again here).
Assumed, not checked: how each app decodes the escapes (line breaks, å ä ö,
`#`, `%`), the longest link each takes through Windows (the app stops at 30,000 characters, and at 12,000 or 4,500 of
prompt), that `claude-cli://open` accepts the link without a slash before the query, what each does with a folder it
does not trust, and that a registered scheme means the program is still installed.

**Newer runs of a build check**: documented: Builds - List takes `branchName`, `queryOrder` and `$top`, and a run carries
`tags` and `definition.id`; `lastMergeSourceCommit` on a pull request. Seen, by reading only: a merge queue's runs are
on `refs/pull/{id}/merge`, with the reason pull request, the pull request's number in
`triggerInfo` (`pr.number`) and the queue's tag on the run; and the evaluation stayed on an old passed run while
the queue ran the pipeline again. Assumed: that a policy evaluation's `context` holds `buildDefinitionId` (else the
policy's `settings.buildDefinitionId`), and that a higher build id is a newer run. The line itself has not been tried there.
**Token scopes** (Settings › Connection; read 2026-12-22, nothing tried with a narrowed token):
- A personal access token cannot list its own scopes (the PAT lifecycle API takes only Microsoft Entra tokens), so the
  tab reports what requests did.
- Which scope an endpoint needs is its Learn page's "Security" section. That other scopes include a smaller one
  (`vso.code`, `vso.build`, `vso.work`, `vso.test` → `vso.profile`) is Learn's OAuth scope table; that it holds for the
  checkboxes of a PAT is assumed.
- Approvals - Update lists both `vso.build_execute` and `vso.pipelineresources_use`, so a success proves neither.
- Which of the scopes are optional in practice has not been tried either.
- `{organisation}/_usersSettings/tokens` as the address of the tokens page is assumed.
- Microsoft is retiring tokens made for all organisations; its pages give two different dates, so the app gives none.
