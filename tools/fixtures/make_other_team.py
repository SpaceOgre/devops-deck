"""Writes fixtures/other-team: a second project of the invented organisation, whose team works in another way.

The app is for any project. This set proves it: the same organisation and people as fixtures/default, some names equal on
purpose (orders-api, orders-api CI, main, Sprint 22 to 24, work item 4190), and everything a team can choose is different:

- its own process: Requirement, Compliance check and Defect on the requirement level, Chore below it, Theme and Initiative
  above; its own state names; Effort instead of story points; no acceptance criteria;
- one sprint at a time, of two weeks;
- no profile: no environments, deploy targets, release rhythm or merge queue; no tags;
- a pipeline that waits for approval at the environment Live, after Staging.

The files are the same on every run. Run from the repository root:

    python tools/fixtures/make_other_team.py
"""

import hashlib
import json
import shutil
from pathlib import Path
from urllib.parse import quote

import make_library
from make_wiki import Writer

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "fixtures" / "other-team"
DEFAULT = ROOT / "fixtures" / "default"

ORG = "https://dev.azure.com/fabrikam-sample"
PROJECT = "Billing Engine"
PROJECT_ID = "5a3c1e00-0000-4000-8000-000000000112"
TEAM = "Ledger"
TEAM_ID = "5a3c1e00-0000-4000-8000-000000000211"
NOW = "2026-12-14T09:30:00Z"
WEB = f"{ORG}/{quote(PROJECT)}"


def guid(tail: int) -> str:
    return f"5a3c1e00-0000-4000-8000-{tail:012x}"


def person(tail: int, name: str, descriptor: str) -> dict:
    mail = name.lower().replace(" ", ".") + "@example.test"
    return {"id": guid(tail), "descriptor": f"aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMD{descriptor}", "displayName": name, "uniqueName": mail}


ALEX = person(0x01, "Alex Example", "Ax")
ROBIN = person(0x02, "Robin Sample", "Ay")
NOOR = person(0x11, "Noor Sample", "Ex")
IVO = person(0x12, "Ivo Sample", "Ey")
FACES = {"Alex Example": "alex-example.json", "Robin Sample": "robin-sample-generated.json", "Noor Sample": "noor-sample.json", "Ivo Sample": "ivo-sample.json"}
PEOPLE = [ALEX, ROBIN, NOOR, IVO]

responses = []


def commit(what: str) -> str:
    return hashlib.sha1(f"other-team {what}".encode()).hexdigest()


def write(name: str, data) -> str:
    path = OUT / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    return name


def text(name: str, content: str) -> str:
    path = OUT / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(content.encode("utf-8"))
    return name


def answer(path: str, file: str, **more) -> None:
    responses.append({**({"method": more.pop("method")} if "method" in more else {}), "path": path, "file": file, **more})


def listed(values: list) -> dict:
    return {"count": len(values), "value": values}


# ---------------------------------------------------------------------------------------------------------------------
# The connection, the project, its team and its sprints
# ---------------------------------------------------------------------------------------------------------------------

def connection() -> None:
    shutil.copy(DEFAULT / "connectionData.json", OUT / "connectionData.json")
    answer("_apis/connectionData", "connectionData.json")
    answer(f"_apis/projects/{PROJECT_ID}", write("project.json", {"id": PROJECT_ID, "name": PROJECT, "state": "wellFormed"}))
    answer("_apis/projects", write("projects.json", listed([
        {"id": PROJECT_ID, "name": PROJECT, "description": "Invoices, payments and the ledger.", "state": "wellFormed", "visibility": "private"},
        {"id": guid(0x101), "name": "Sample Project", "state": "wellFormed", "visibility": "private"},
    ])))
    answer(f"_apis/projects/{PROJECT_ID}/teams", write("teams.json", listed([
        {"id": TEAM_ID, "name": TEAM, "description": "Keeps the books right.", "projectName": PROJECT, "projectId": PROJECT_ID},
    ])))
    answer(f"_apis/projects/{PROJECT_ID}/teams/{TEAM_ID}/members", write("team-members.json", listed([{"identity": p} for p in PEOPLE])))
    for p in PEOPLE:
        file = f"avatars/{FACES[p['displayName']]}"
        (OUT / "avatars").mkdir(parents=True, exist_ok=True)
        shutil.copy(DEFAULT / file, OUT / file)
        answer(f"_apis/graph/Subjects/{p['descriptor']}/avatars", file, host="vssps.dev.azure.com")
    none = write("search/none.json", {"count": 0, "results": [], "infoCode": 0})
    for kind in ("workitem", "code", "wiki"):
        answer(f"{PROJECT}/_apis/search/{kind}searchresults", none, method="POST", host="almsearch.dev.azure.com")

    # As in the default set, "invoice" finds something, so a search over both projects has results of each.
    project = {"name": PROJECT, "id": PROJECT_ID}
    found = [{"project": project, "fields": {"system.id": str(row[0]), "system.workitemtype": row[1], "system.title": row[2], "system.state": row[3]},
              "hits": [], "url": f"{ORG}/_apis/wit/workItems/{row[0]}"} for row in ITEMS if "invoice" in row[9]]
    code = [{"fileName": path.rsplit("/", 1)[1], "path": path, "project": project, "repository": {"name": "ledger-service", "type": "git"},
             "versions": [{"branchName": "main", "changeId": "1" * 40}]} for path in ("/src/Ledger/PaymentMatcher.cs", "/src/Ledger/InvoiceBook.cs")]
    for kind, results in (("workitem", found), ("code", code)):
        answer(f"{PROJECT}/_apis/search/{kind}searchresults", write(f"search/{kind}.json", {"count": len(results), "results": results}),
               method="POST", host="almsearch.dev.azure.com", body=['"searchText":"invoice"'])


SPRINTS = [
    (0x322, "Sprint 22", "past", "2026-11-23", "2026-12-04"),
    (0x323, "Sprint 23", "current", "2026-12-07", "2026-12-18"),
    (0x324, "Sprint 24", "future", "2026-12-21", "2027-01-01"),
]


def sprints() -> None:
    work = f"{PROJECT}/{TEAM}/_apis/work"
    answer(f"{work}/teamsettings/iterations", write("iterations.json", listed([
        {"id": guid(tail), "name": name, "path": f"{PROJECT}\\{name}",
         "attributes": {"timeFrame": frame, "startDate": f"{start}T00:00:00Z", "finishDate": f"{finish}T00:00:00Z"}}
        for tail, name, frame, start, finish in SPRINTS])))
    answer(f"{work}/teamsettings/teamfieldvalues", write("teamfieldvalues.json", {
        "field": {"referenceName": "System.AreaPath"},
        "defaultValue": f"{PROJECT}\\Ledger",
        "values": [{"value": f"{PROJECT}\\Ledger", "includeChildren": True}]}))
    answer(f"{work}/teamsettings", write("teamsettings.json", {
        "backlogIteration": {"id": guid(0x320), "name": PROJECT, "path": ""},
        "bugsBehavior": "asRequirements",
        "workingDays": ["monday", "tuesday", "wednesday", "thursday", "friday"],
        "backlogVisibilities": {"Custom.InitiativeCategory": True, "Custom.ThemeCategory": True, "Microsoft.RequirementCategory": True},
        "defaultIterationMacro": "@currentIteration"}))
    answer(f"{work}/backlogconfiguration", write("backlogconfiguration.json", backlog_configuration()))


# ---------------------------------------------------------------------------------------------------------------------
# The process: its types, their states and their levels
# ---------------------------------------------------------------------------------------------------------------------

# name: (colour, icon, [(state, colour, category)])
TYPES = {
    "Requirement": ("0098C7", "icon_book", [("Idea", "b2b2b2", "Proposed"), ("In analysis", "5688e0", "InProgress"), ("Building", "007acc", "InProgress"),
                                            ("Trying out", "ff9d00", "Resolved"), ("Shipped", "339933", "Completed"), ("Dropped", "ffffff", "Removed")]),
    "Compliance check": ("8E44AD", "icon_ribbon", [("Planned", "b2b2b2", "Proposed"), ("Under audit", "007acc", "InProgress"), ("Certified", "339933", "Completed")]),
    "Defect": ("CC293D", "icon_insect", [("Reported", "b2b2b2", "Proposed"), ("Fixing", "007acc", "InProgress"), ("Fixed", "339933", "Completed")]),
    "Chore": ("A4880A", "icon_clipboard", [("Waiting", "b2b2b2", "Proposed"), ("Doing", "007acc", "InProgress"), ("Finished", "339933", "Completed")]),
    "Theme": ("773B93", "icon_trophy", [("Idea", "b2b2b2", "Proposed"), ("Funded", "007acc", "InProgress"), ("Reached", "339933", "Completed")]),
    "Initiative": ("E06C00", "icon_crown", [("Idea", "b2b2b2", "Proposed"), ("Funded", "007acc", "InProgress"), ("Reached", "339933", "Completed")]),
}


def backlog_configuration() -> dict:
    def level(category: str, name: str, rank: int, kind: str, types: list) -> dict:
        columns = [("Title", "System.Title"), ("Effort", "Microsoft.VSTS.Scheduling.Effort")]
        refs = [{"name": t, "url": f"{ORG}/_apis/wit/workItemTypes/{quote(t)}"} for t in types]
        return {"id": category, "name": name, "rank": rank, "workItemCountLimit": 1000, "workItemTypes": refs, "defaultWorkItemType": refs[0],
                "color": "009ccc", "isHidden": False, "type": kind,
                "columnFields": [{"columnFieldReference": {"name": n, "referenceName": f}, "width": 100} for n, f in columns]}
    return {
        "taskBacklog": level("Microsoft.TaskCategory", "Chores", 0, "task", ["Chore"]),
        "requirementBacklog": level("Microsoft.RequirementCategory", "Requirements", 1, "requirement", ["Requirement", "Compliance check", "Defect"]),
        "portfolioBacklogs": [level("Custom.InitiativeCategory", "Initiatives", 3, "portfolio", ["Initiative"]),
                              level("Custom.ThemeCategory", "Themes", 2, "portfolio", ["Theme"])],
        "hiddenBacklogs": [],
        "bugsBehavior": "asRequirements",
        "backlogFields": {"typeFields": {"Order": "Microsoft.VSTS.Common.BacklogPriority", "Effort": "Microsoft.VSTS.Scheduling.Effort",
                                         "RemainingWork": "Microsoft.VSTS.Scheduling.RemainingWork", "Activity": "Microsoft.VSTS.Common.Activity"}},
        "workItemTypeMappedStates": [{"workItemTypeName": name, "states": {s: category for s, _, category in states}} for name, (_, _, states) in TYPES.items()],
    }


def process() -> None:
    for name, (colour, icon, states) in TYPES.items():
        slug = name.lower().replace(" ", "-")
        path = f"{PROJECT}/_apis/wit/workitemtypes/{name}"
        answer(f"{path}/states", write(f"workitems/states-{slug}.json", listed([{"name": s, "color": c, "category": k} for s, c, k in states])))
        answer(f"{path}/fields", write(f"workitems/fields-{slug}.json", listed([
            {"referenceName": "System.Title", "name": "Title"}, {"referenceName": "System.Description", "name": "Description"},
            {"referenceName": "System.AreaPath", "name": "Area Path"}, {"referenceName": "Microsoft.VSTS.Scheduling.Effort", "name": "Effort"}])))
        answer(path, write(f"workitems/type-{slug}.json", {
            "name": name, "referenceName": f"BillingProcess.{name.replace(' ', '')}", "color": colour,
            "icon": {"id": icon, "url": f"{ORG}/_apis/wit/workItemIcons/{icon}?color={colour}&v=2"}, "isDisabled": False}))
    answer(f"{PROJECT}/_apis/wit/fields", write("workitems/fields.json", listed([
        {"name": "Title", "referenceName": "System.Title", "type": "string", "readOnly": False},
        {"name": "State", "referenceName": "System.State", "type": "string", "readOnly": False},
        {"name": "Effort", "referenceName": "Microsoft.VSTS.Scheduling.Effort", "type": "double", "readOnly": False}])))
    answer(f"{PROJECT}/_apis/wit/tags", write("workitems/tags.json", listed([])))


# ---------------------------------------------------------------------------------------------------------------------
# Work items
# ---------------------------------------------------------------------------------------------------------------------

BACKLOG = None
# id, type, title, state, sprint (None: no sprint), assignee, parent, order, effort, description
ITEMS = [
    (6001, "Initiative", "Close the books in two days", "Funded", BACKLOG, ROBIN, None, None, None, "The month is closed two days after its end, not ten."),
    (6002, "Theme", "Payments match themselves", "Funded", BACKLOG, ROBIN, 6001, None, None, "Most payments find their invoice without anyone looking."),
    (6003, "Theme", "Auditors find their papers themselves", "Idea", BACKLOG, NOOR, 6005, 2000, None, "An auditor opens a folder instead of asking three people."),
    (6004, "Theme", "One ledger for all countries", "Reached", BACKLOG, IVO, None, None, None, "Done since the summer."),
    (6005, "Initiative", "Fewer questions from the auditors", "Idea", BACKLOG, None, 6020, 1000, None, "The yearly audit takes a week, not a month."),
    (4190, "Requirement", "Send paid invoices to the archive", "In analysis", "Sprint 23", ROBIN, 6002, 1000, 5, "The archive takes every paid invoice as a PDF, within a day of the payment."),
    (6010, "Requirement", "Match payments by reference number", "Building", "Sprint 23", ALEX, 6002, 2000, 8, "A payment that carries an invoice's reference number is booked on that invoice at once."),
    (6011, "Chore", "Read the reference from the bank file", "Doing", "Sprint 23", ALEX, 6010, None, None, "The bank file has the reference in its own column since November."),
    (6012, "Chore", "Move the matching rules to the ledger service", "Finished", "Sprint 23", NOOR, 6010, None, None, "The rules were copied in two places."),
    (6013, "Chore", "Write the form for the archive agreement", "Waiting", "Sprint 23", ALEX, 4190, None, None, "The archive wants a signed form before the first file."),
    (6020, "Compliance check", "Yearly check of the payment journal", "Under audit", "Sprint 23", ALEX, None, 3000, 3, "The auditor picks forty payments and follows each to its invoice."),
    (6021, "Defect", "Rounding is off by one cent on split payments", "Fixing", "Sprint 23", ALEX, 6002, 4000, 2, "Three equal parts of 100.00 book 99.99."),
    (6030, "Requirement", "Warn before a payment run is late", "Idea", "Sprint 24", NOOR, 6002, 5000, 3, "The person on duty hears about a late run an hour before the bank closes."),
    (6040, "Requirement", "Book currency differences by themselves", "Idea", BACKLOG, None, 6002, 6000, 13, "Small differences are booked on their own account."),
    (6041, "Compliance check", "Access review of the ledger", "Planned", BACKLOG, IVO, None, 7000, None, "Who may post, who may approve, and who left."),
    (6050, "Requirement", "Show the bank's own error text", "Trying out", "Sprint 22", ALEX, 6002, 500, 2, "The bank's text says more than ours."),
    (6051, "Defect", "Journal export stops at 10,000 rows", "Fixed", "Sprint 22", NOOR, None, 600, 1, "The export now goes on."),
]


def path_of(sprint) -> str:
    return PROJECT if sprint is None else f"{PROJECT}\\{sprint}"


def item(row: tuple, details: bool) -> dict:
    id_, kind, title, state, sprint, assignee, parent, order, effort, description = row
    fields = {"System.Id": id_, "System.WorkItemType": kind, "System.Title": title, "System.TeamProject": PROJECT, "System.State": state,
              "System.AreaPath": f"{PROJECT}\\Ledger", "System.IterationPath": path_of(sprint), "System.ChangedDate": "2026-12-12T10:05:00Z",
              "System.Description": f"<p>{description}</p>"}
    if assignee:
        fields["System.AssignedTo"] = assignee
    if parent:
        fields["System.Parent"] = parent
    if order:
        fields["Microsoft.VSTS.Common.BacklogPriority"] = float(order)
    if effort:
        fields["Microsoft.VSTS.Scheduling.Effort"] = float(effort)
    result = {"id": id_, "rev": 3, "fields": fields, "url": f"{ORG}/_apis/wit/workItems/{id_}"}
    if details:
        fields |= {"System.CreatedDate": "2026-11-14T08:15:00Z", "System.CreatedBy": IVO, "System.ChangedBy": NOOR}
        def link(rel: str, other: int, name: str) -> dict:
            return {"rel": rel, "url": f"{ORG}/_apis/wit/workItems/{other}", "attributes": {"isLocked": False, "name": name}}
        relations = [link("System.LinkTypes.Hierarchy-Reverse", parent, "Parent")] if parent else []
        relations += [link("System.LinkTypes.Hierarchy-Forward", r[0], "Child") for r in ITEMS if r[6] == id_]
        if id_ == 6010:
            relations.append({"rel": "ArtifactLink", "url": f"vstfs:///Git/PullRequestId/{PROJECT_ID}%2F{ORDERS}%2F6101", "attributes": {"name": "Pull Request"}})
        result |= {"multilineFieldsFormat": {"System.Description": "html"}, "relations": relations}
    return result


def query(name: str, rows: list) -> str:
    return write(f"workitems/wiql-{name}.json", {
        "queryType": "flat", "queryResultType": "workItem", "asOf": NOW,
        "workItems": [{"id": r[0], "url": f"{ORG}/_apis/wit/workItems/{r[0]}"} for r in rows]})


def work_items() -> None:
    wiql = f"{PROJECT}/_apis/wit/wiql"
    levels = ("Requirement", "Compliance check", "Defect")
    closed = {s for _, _, states in TYPES.values() for s, _, category in states if category in ("Completed", "Removed")}
    def by_order(rows):
        return sorted(rows, key=lambda r: (r[7] or 1e9, r[0]))
    now = [r for r in ITEMS if r[4] in ("Sprint 22", "Sprint 23", "Sprint 24")]
    stories = [r for r in ITEMS if r[1] in levels and r[3] not in closed]
    answer(wiql, query("mine", sorted(r for r in now if r[5] is ALEX)), method="POST")
    answer(wiql, query("team", sorted((r for r in now), key=lambda r: r[0])), method="POST", query="$top=501")
    answer(wiql, query("backlog", by_order(r for r in stories if r[4] != "Sprint 22")), method="POST", query="$top=401")
    answer(wiql, query("finished", by_order(r for r in stories if r[4] == "Sprint 22")), method="POST", query="$top=401", body=["[System.IterationPath] = "])
    answer(wiql, query("children", [r for r in ITEMS if r[1] == "Chore"]), method="POST", query="$top=1001")
    # The levels above: the open items, and the finished ones when the tick asks for them. An Initiative's parent is a
    # Compliance check, on a lower level. A request's body is JSON, in which the app writes a ' as \u0027.
    for kind in ("Initiative", "Theme"):
        of = [r for r in ITEMS if r[1] == kind]
        answer(wiql, query(f"level-{kind.lower()}", by_order(r for r in of if r[3] not in closed)), method="POST", query="$top=401", body=[f"IN (\\u0027{kind}\\u0027)"])
        answer(wiql, query(f"level-{kind.lower()}-finished", [r for r in of if r[3] in closed]), method="POST", query="$top=201",
               body=[f"IN (\\u0027{kind}\\u0027)", "[System.State] IN (", "ORDER BY [System.ChangedDate] DESC"])
    answer(wiql, query("parents", [r for r in ITEMS if r[1] == "Theme" and r[3] not in closed]), method="POST", query="$top=201", body=["ORDER BY [System.ChangedDate] DESC"])
    for r in stories:
        answer(wiql, query(f"children-{r[0]}", [c for c in ITEMS if c[6] == r[0]]), method="POST", query="$top=201", body=[f"[System.Parent] = {r[0]}"])
    # One file answers every batch: the app keeps only the ids it asked for.
    answer("_apis/wit/workitemsbatch", write("workitems/batch.json", listed([item(r, False) for r in ITEMS])), method="POST")
    answer("_apis/wit/workitemsbatch", write("workitems/projects.json", listed([{"id": r[0], "fields": {"System.TeamProject": PROJECT}} for r in ITEMS])),
           method="POST", body=['"fields":["System.TeamProject"]'])
    answer("_apis/wit/workitemsbatch", write("workitems/details.json", listed([item(r, True) for r in ITEMS])), method="POST", query="api-version=7.2-preview.1")
    none = write("workitems/comments-none.json", {"totalCount": 0, "count": 0, "comments": []})
    for r in ITEMS:
        answer(f"{PROJECT}/_apis/wit/workItems/{r[0]}/comments", none)
    answer(f"{PROJECT}/_apis/wit/workItems/6010/comments", write("workitems/comments-6010.json", {"totalCount": 1, "count": 1, "comments": [
        {"workItemId": 6010, "commentId": 301, "version": 1, "text": "The bank confirmed the column for all its files.", "createdBy": NOOR,
         "createdDate": "2026-12-11T13:20:00Z", "modifiedDate": "2026-12-11T13:20:00Z", "isDeleted": False, "format": "markdown"}]}), query="order=desc")


# ---------------------------------------------------------------------------------------------------------------------
# Pull requests
# ---------------------------------------------------------------------------------------------------------------------

ORDERS = guid(0x611)
LEDGER = guid(0x612)
REPOSITORIES = {ORDERS: "orders-api", LEDGER: "ledger-service"}


def repository(id_: str) -> dict:
    return {"id": id_, "name": REPOSITORIES[id_], "webUrl": f"{WEB}/_git/{REPOSITORIES[id_]}", "project": {"id": PROJECT_ID, "name": PROJECT}, "defaultBranch": "refs/heads/main"}


OLD_FILE = "namespace Ledger;\n\npublic sealed class PaymentMatcher\n{\n    public Invoice? Match(Payment payment) =>\n        FindByAmount(payment.Amount);\n}\n"
NEW_FILE = ("namespace Ledger;\n\npublic sealed class PaymentMatcher\n{\n    public Invoice? Match(Payment payment) =>\n"
            "        FindByReference(payment.Reference) ?? FindByAmount(payment.Amount);\n}\n")


def pull_requests() -> None:
    def pr(id_: int, title: str, author: dict, repo: str, branch: str, reviewers: list, description: str) -> dict:
        return {"pullRequestId": id_, "title": title, "status": "active", "isDraft": False, "createdBy": author, "creationDate": "2026-12-11T08:15:00Z",
                "sourceRefName": f"refs/heads/{branch}", "targetRefName": "refs/heads/main", "mergeStatus": "succeeded", "repository": repository(repo),
                "reviewers": reviewers, "url": f"{ORG}/_apis/git/repositories/{repo}/pullRequests/{id_}", "description": description, "labels": []}

    mine = pr(6101, "Match payments by reference number", ALEX, ORDERS, "payments/reference", [NOOR | {"vote": 10}, IVO | {"vote": 0}],
              "A payment with a reference number goes to that invoice. Without one, the amount decides as before.")
    review = pr(6102, "Round split payments to the last cent", NOOR, LEDGER, "split-rounding", [ALEX | {"vote": 0, "isRequired": True}],
                "The last part takes what is left, so the parts always add up.")
    other = pr(6103, "Update the bank file reader", IVO, LEDGER, "bank-file", [ROBIN | {"vote": 0}], "Reads the new column.")
    answer(f"{PROJECT}/_apis/git/repositories", write("repositories.json", listed([repository(r) for r in REPOSITORIES])))
    search = f"{PROJECT}/_apis/git/pullrequests"
    none = write("pullrequests/none.json", listed([]))
    answer(search, write("pullrequests/active.json", listed([mine, review, other])), query="searchCriteria.status=active")
    answer(search, write("pullrequests/mine.json", listed([mine])), query=f"searchCriteria.status=active&searchCriteria.creatorId={ALEX['id']}")
    answer(search, write("pullrequests/reviewing.json", listed([review])), query=f"searchCriteria.status=active&searchCriteria.reviewerId={ALEX['id']}")
    answer(search, none, query="searchCriteria.status=abandoned")

    def evaluation(id_: int, n: int, status: str, kind: str, kind_id: str, settings: dict) -> dict:
        return {"evaluationId": guid(id_ * 16 + n), "status": status, "artifactId": f"vstfs:///CodeReview/CodeReviewId/{PROJECT_ID}/{id_}",
                "configuration": {"id": n, "isBlocking": True, "isEnabled": True, "type": {"id": kind_id, "displayName": kind}, "settings": settings}}

    changes = write("pullrequests/changes.json", {"changeEntries": [
        {"changeTrackingId": 1, "changeId": 1, "changeType": "edit",
         "item": {"objectId": f"{0x6101:040x}", "originalObjectId": f"{0x6100:040x}", "path": "/src/Ledger/PaymentMatcher.cs"}}], "nextSkip": 0, "nextTop": 0})
    commits = write("pullrequests/commits.json", listed([
        {"commitId": commit("6101"), "author": {"name": "Alex Example", "email": "alex.example@example.test", "date": "2026-12-11T08:00:00Z"},
         "committer": {"name": "Alex Example", "email": "alex.example@example.test", "date": "2026-12-11T08:00:00Z"}, "comment": "Match by reference first", "commentTruncated": False}]))
    iterations = write("pullrequests/iterations.json", listed([{"id": 1, "description": "First version"}]))
    for request in (mine, review, other):
        id_, repo = request["pullRequestId"], request["repository"]["id"]
        base = f"{PROJECT}/_apis/git/repositories/{repo}/pullRequests/{id_}"
        answer(f"{search}/{id_}", write(f"pullrequests/pr-{id_}.json", request))
        answer(f"{base}/threads", none if id_ != 6101 else write("pullrequests/threads-6101.json", listed([
            {"id": 1, "isDeleted": False, "publishedDate": "2026-12-11T10:00:00Z", "lastUpdatedDate": "2026-12-11T10:00:00Z", "status": "active", "comments": [
                {"id": 1, "parentCommentId": 0, "commentType": "text", "author": NOOR, "content": "What happens when two invoices share a reference?",
                 "publishedDate": "2026-12-11T10:00:00Z", "isDeleted": False}]}])))
        answer(f"{base}/statuses", none)
        answer(f"{base}/labels", none)
        answer(f"{base}/commits", commits)
        answer(f"{base}/iterations", iterations)
        answer(f"{base}/iterations/1/changes", changes)
        answer(f"{base}/workitems", none if id_ != 6101 else write("pullrequests/workitems-6101.json", listed([{"id": "6010", "url": f"{ORG}/_apis/wit/workItems/6010"}])))
        answer(f"{PROJECT}/_apis/policy/evaluations", write(f"pullrequests/evaluations-{id_}.json", listed([
            evaluation(id_, 1, "approved" if id_ == 6101 else "queued", "Minimum number of reviewers", "fa4e907d-c16b-4a4c-9dfa-4906e5d171dd", {"minimumApproverCount": 1})])),
            query=f"artifactId=vstfs:///CodeReview/CodeReviewId/{PROJECT_ID}/{id_}")
        for object_id, name, content in ((0x6100, "old", OLD_FILE), (0x6101, "new", NEW_FILE)):
            if id_ == 6101 or repo == LEDGER and id_ == 6102:
                answer(f"{PROJECT}/_apis/git/repositories/{repo}/blobs/{object_id:040x}", text(f"pullrequests/blobs/{name}.blob", content))


# ---------------------------------------------------------------------------------------------------------------------
# Pipelines and approvals
# ---------------------------------------------------------------------------------------------------------------------

DEFINITIONS = {61: "orders-api CI", 62: "ledger-service ship"}
CHECK, APPROVAL = guid(0xC620), guid(0xA620)


def run(id_: int, definition: int, number: str, status: str, result, who: dict, branch: str, queued: str, finished=None) -> dict:
    return {"id": id_, "buildNumber": number, "status": status, **({"result": result} if result else {}), "queueTime": queued, "startTime": queued,
            **({"finishTime": finished} if finished else {}), "sourceBranch": f"refs/heads/{branch}", "sourceVersion": commit(f"run {id_}"), "reason": "individualCI",
            "requestedFor": who, "requestedBy": who, "definition": {"id": definition, "name": DEFINITIONS[definition], "path": "\\"},
            "repository": {"id": ORDERS if definition == 61 else LEDGER, "type": "TfsGit"}, "triggerInfo": {"ci.message": "Match by reference first"},
            "_links": {"web": {"href": f"{ORG}/{PROJECT_ID}/_build/results?buildId={id_}"}}}


RUNS = [
    run(6204, 61, "812", "inProgress", None, ALEX, "payments/reference", "2026-12-14T09:21:00Z"),
    run(6203, 62, "2026.50.1", "inProgress", None, NOOR, "main", "2026-12-14T07:00:00Z"),
    run(6202, 61, "811", "completed", "failed", ALEX, "main", "2026-12-14T06:40:00Z", "2026-12-14T06:52:00Z"),
    run(6201, 62, "2026.49.4", "completed", "succeeded", NOOR, "main", "2026-12-11T12:00:00Z", "2026-12-11T12:31:00Z"),
]


def timeline(id_: int, stages: list) -> dict:
    # stages: (name, state, result, message of an error); one job each, whose log is the stage's number.
    records, n = [], id_ * 0x100
    for order, (name, state, result, message) in enumerate(stages, start=1):
        slug = name.lower().replace(" ", "_")
        stage, phase, job, task = (guid(n + order * 16 + k) for k in range(4))
        issues = [{"type": "error", "category": "General", "message": message}] if message else []
        common = {"order": order, "state": state, "result": result, "attempt": 1, "errorCount": len(issues)}
        times = {} if state == "pending" else {"startTime": "2026-12-14T06:41:00Z", "finishTime": "2026-12-14T06:51:00Z" if state == "completed" else None}
        records.append({"id": stage, "parentId": None, "type": "Stage", "name": name, "identifier": slug, **common, "issues": [], **times})
        if id_ == 6203 and name == "Live":
            records.append({"id": CHECK, "parentId": stage, "type": "Checkpoint", "name": "Checkpoint", "identifier": None, **common, "state": "inProgress", "issues": [], "startTime": "2026-12-14T07:20:00Z"})
            records.append({"id": APPROVAL, "parentId": CHECK, "type": "Checkpoint.Approval", "name": "Checkpoint.Approval", "identifier": None, **common, "state": "inProgress", "issues": [], "startTime": "2026-12-14T07:20:00Z"})
            continue
        records.append({"id": phase, "parentId": stage, "type": "Phase", "name": name, "identifier": f"{slug}.__default", **common, "issues": [], **times})
        log = {} if state == "pending" else {"log": {"id": order, "type": "Container", "url": f"{ORG}/{PROJECT_ID}/_apis/build/builds/{id_}/logs/{order}"}}
        records.append({"id": job, "parentId": phase, "type": "Job", "name": name, "identifier": f"{slug}.job", **common, "issues": issues, **times, **log})
        records.append({"id": task, "parentId": job, "type": "Task", "name": f"{name} step", "identifier": None, **common, "issues": issues, **times, **log})
        if log:
            line = f"##[error]{message}" if message else "Everything went well."
            answer(f"{PROJECT}/_apis/build/builds/{id_}/logs/{order}",
                   text(f"pipelines/joblogs/{id_}-{order}.txt", f"2026-12-14T06:41:01.0000000Z ##[section]Starting: {name} step\n2026-12-14T06:41:09.0000000Z {line}\n"))
    return {"id": guid(n), "changeId": 4, "records": records}


def pipelines() -> None:
    builds = f"{PROJECT}/_apis/build/builds"
    def runs(name: str, wanted) -> str:
        return write(f"pipelines/runs-{name}.json", listed([r for r in RUNS if wanted(r)]))
    def mine(r): return r["requestedFor"] is ALEX
    # The project's runs answer a list without a person; my runs name me.
    answer(builds, runs("project", lambda r: True), query="queryOrder=queueTimeDescending")
    answer(builds, runs("mine-active", mine), query=f"requestedFor={ALEX['id']}&queryOrder=queueTimeDescending")
    answer(builds, runs("mine-completed", lambda r: mine(r) and r["status"] == "completed"), query=f"requestedFor={ALEX['id']}&statusFilter=completed")
    for id_ in DEFINITIONS:
        answer(builds, runs(f"of-{id_}", lambda r: r["definition"]["id"] == id_), query=f"definitions={id_}&queryOrder=queueTimeDescending")
    for r in RUNS:
        answer(builds, runs(str(r["id"]), lambda other: other is r), query=f"buildIds={r['id']}")
    refs = [{"id": id_, "name": name, "path": "\\", "queueStatus": "enabled", "type": "build"} for id_, name in DEFINITIONS.items()]
    definitions = f"{PROJECT}/_apis/build/definitions"
    answer(definitions, write("pipelines/definitions.json", listed(sorted(refs, key=lambda d: d["name"]))), query="queryOrder=definitionNameAscending")
    for d in refs:
        repo = "orders-api" if d["id"] == 61 else "ledger-service"
        answer(f"{definitions}/{d['id']}", write(f"pipelines/definition-{d['id']}.json", d | {
            "revision": 2, "repository": {"name": repo, "type": "TfsGit", "defaultBranch": "refs/heads/main"}, "variables": {}}))
    latest = []
    for d in sorted(refs, key=lambda d: d["name"]):
        own = [r for r in RUNS if r["definition"]["id"] == d["id"]]
        latest.append(d | {"latestBuild": own[0], "latestCompletedBuild": next(r for r in own if r["status"] == "completed")})
    answer(definitions, write("pipelines/definitions-latest.json", listed(latest)), query="queryOrder=definitionNameAscending&includeLatestBuilds=true")

    # What a new tag reads: a repository without a tag, and one whose tag started a run; no profile says what is deployed.
    for id_, name in REPOSITORIES.items():
        git, own = f"{PROJECT}/_apis/git/repositories/{name}", [r for r in RUNS if r["repository"]["id"] == id_]
        author = {"name": NOOR["displayName"], "email": NOOR["uniqueName"], "date": "2026-12-14T06:39:00Z"}
        built = [r for r in own if r["sourceBranch"] == "refs/heads/main"]
        commits = [{"commitId": r["sourceVersion"], "comment": "Match by reference first", "author": author, "committer": author} for r in built]
        tip = commits[0]["commitId"]
        answer(f"{git}/refs", write(f"tags/{name}-branches.json", listed([
            {"name": "refs/heads/main", "objectId": tip}, {"name": "refs/heads/payments/reference", "objectId": commit("run 6204")}])), query="filter=heads/")
        answer(f"{git}/commits", write(f"tags/{name}-commits.json", listed(commits)), query=f"searchCriteria.itemVersion.version={tip}")
        answer(f"{git}/refs", write(f"tags/{name}-tags.json", listed(
            [{"name": "refs/tags/ship/2026.49", "objectId": commits[-1]["commitId"]}] if id_ == LEDGER else [])), query="filter=tags/&peelTags=true")
        answer(builds, runs(f"main-of-{name}", lambda r: r in built), query=f"repositoryId={id_}&repositoryType=TfsGit&branchName=refs/heads/main")
        answer(builds, write(f"tags/{name}-runs.json", listed([RUNS[3] | {"sourceBranch": "refs/tags/ship/2026.49"}] if id_ == LEDGER else [])),
               query=f"repositoryId={id_}&repositoryType=TfsGit&branchName=refs/tags/ship/2026.49")

    stages = {
        6204: [("Compile", "inProgress", None, None), ("Verify", "pending", None, None)],
        6203: [("Compile", "completed", "succeeded", None), ("Staging", "completed", "succeeded", None), ("Live", "pending", None, None)],
        6202: [("Compile", "completed", "succeeded", None), ("Verify", "completed", "failed", "PaymentMatcherTests: expected invoice 1042, found none.")],
        6201: [("Compile", "completed", "succeeded", None), ("Staging", "completed", "succeeded", None), ("Live", "completed", "succeeded", None)],
    }
    tests = f"{PROJECT}/_apis/test"
    for id_, of in stages.items():
        answer(f"{builds}/{id_}/timeline", write(f"pipelines/timeline-{id_}.json", timeline(id_, of)))
    none = write("pipelines/none.json", listed([]))
    answer(f"{tests}/runs", none)
    answer(f"{tests}/codecoverage", write("pipelines/no-coverage.json", {"coverageData": [], "status": "noCoverageData"}))
    answer(f"{tests}/codecoverage", none, query="flags=1")
    answer(f"{tests}/runs", write("pipelines/tests-6202.json", listed([
        {"id": 36202, "name": "Ledger checks", "build": {"id": "6202"}, "isAutomated": True, "state": "Completed", "totalTests": 210, "incompleteTests": 0, "notApplicableTests": 0,
         "passedTests": 209, "unanalyzedTests": 1, "runStatistics": [{"state": "Completed", "outcome": "Passed", "count": 209}, {"state": "Completed", "outcome": "Failed", "count": 1}],
         "startedDate": "2026-12-14T06:45:00Z", "completedDate": "2026-12-14T06:51:00Z", "webAccessUrl": f"{WEB}/_TestManagement/Runs?runId=36202"}])),
        query="buildUri=vstfs:///Build/Build/6202")
    answer(f"{tests}/Runs/36202/results", write("pipelines/results-36202.json", listed([
        {"id": 100001, "testCaseTitle": "Finds_the_invoice_by_reference", "automatedTestName": "Ledger.Tests.PaymentMatcherTests.Finds_the_invoice_by_reference",
         "automatedTestStorage": "Ledger.Tests.dll", "outcome": "Failed", "durationInMs": 12.5, "errorMessage": "Expected invoice 1042, found none.",
         "stackTrace": "   at Ledger.Tests.PaymentMatcherTests.Finds_the_invoice_by_reference()", "testRun": {"id": "36202", "name": "Ledger checks"}}])))

    approval = {
        "id": APPROVAL, "status": "pending", "createdOn": "2026-12-14T07:20:00Z", "lastModifiedOn": "2026-12-14T07:20:00Z", "executionOrder": "anyOrder", "minRequiredApprovers": 1,
        "instructions": "Look at the journal on Staging first.", "blockedApprovers": [], "permissions": "view, update",
        "steps": [{"assignedApprover": ALEX, "status": "pending", "comment": None, "initiatedOn": "2026-12-14T07:20:00Z", "order": 1, "permissions": "view, update"}],
        "pipeline": {"owner": {"id": 6203, "name": "2026.50.1"}, "id": "62", "name": DEFINITIONS[62]}}
    approvals = f"{PROJECT}/_apis/pipelines/approvals"
    answer(approvals, write("pipelines/approvals.json", listed([approval])), query="state=pending")
    answer(f"{approvals}/{APPROVAL}", write("pipelines/approval.json", approval))
    kind = {"id": "8c6f20a7-a545-4486-9777-f762fafe0d4d", "name": "Approval"}
    live = {"type": "environment", "id": "12", "name": "Live"}
    checks = f"{PROJECT}/_apis/pipelines/checks"
    answer(f"{checks}/runs/{CHECK}", write("pipelines/check.json", {"id": CHECK, "status": "running", "message": "", "checkRuns": [
        {"id": APPROVAL, "createdDate": "2026-12-14T07:20:00Z", "checkConfigurationRef": {"id": 27, "type": kind, "resource": live}, "status": "running", "resultMessage": None}]}))
    answer(f"{checks}/configurations/27", write("pipelines/check-configuration.json", {"id": 27, "version": 1, "type": kind, "timeout": 4320, "resource": live}))


def wiki() -> None:
    writer = Writer(OUT / "wiki", "wiki", PROJECT)
    writer.wikis([{"id": guid(0x711), "name": "Billing-Engine.wiki", "branches": ["wikiMain"], "folder": "own", "pages": {"wikiMain": {
        "Ledger": ("How the ledger works.\n\n## Closing a month\n\nThe month is closed on its last working day. See [Rounding](/Ledger/Rounding).\n", {
            "Rounding": ("Half a cent goes to the even one.\n\n[[_TOSP_]]\n", None),
        }),
        "Payments": ("A payment is matched to its invoice by the reference.\n", None),
    }}}])
    responses.extend(writer.answers)


def library() -> None:
    project = {"id": PROJECT_ID, "name": PROJECT}
    groups = [
        make_library.group(31, "Close the month", "", NOOR, "2026-12-10T15:20:00Z", {"rounding": "half-even", "archive_url": "https://archive.example.com/billing"}, project),
        make_library.group(27, "ledger keys", "", IVO, "2026-08-19T11:00:00Z", dict.fromkeys(["ledger", "archive"], make_library.SECRET), project),
    ]
    path = f"{PROJECT}/_apis/distributedtask/variablegroups"
    answer(path, write("library/first.json", listed(groups[:1])), query="$top=1")
    answer(path, write("library/groups.json", listed(groups)))
    answer(path, write("library/manageable.json", listed([{"id": g["id"]} for g in groups])), query="actionFilter=manage")
    for g in groups:
        answer(f"{path}/{g['id']}", write(f"library/group-{g['id']}.json", g))
    answer("_apis/distributedtask/variablegroups/31", "library/group-31.json", method="PUT", echo=True)


def main() -> None:
    if OUT.exists():
        shutil.rmtree(OUT)
    OUT.mkdir(parents=True)
    connection()
    sprints()
    process()
    work_items()
    pull_requests()
    pipelines()
    wiki()
    library()
    write("manifest.json", {
        "now": NOW,
        "connection": {"organizationUrl": ORG, "project": PROJECT, "projectId": PROJECT_ID, "team": TEAM, "teamId": TEAM_ID, "signedInAs": ALEX["displayName"]},
        "responses": responses})
    print(f"Wrote {OUT.relative_to(ROOT).as_posix()}: {len(responses)} answers.")


if __name__ == "__main__":
    main()
