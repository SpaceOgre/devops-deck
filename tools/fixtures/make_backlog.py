"""Writes the fixtures of the Sprints page's Backlog view and of Move to sprint in fixtures/default (invented data only).

- teamsettings.json: Teamsettings - Get. The backlog iteration is the project's root ("Sample Project"), bugs sit at task
  level ("asTasks"), the default iteration is Sprint 24.
- backlogconfiguration.json: Backlog Configuration - Get. Stories (User Story) at requirement level, Task and Bug at task
  level, Features and Epics above, and on top a level of the team's own, Ideas (type Idea, with its own states; the app
  knows neither name); the order field is Microsoft.VSTS.Common.StackRank (Agile); each type's states by
  category. A Task's "Blocked" state is left out of the mapping on purpose, so the app meets a state of unknown category.
- workitems/batch.json: the new items below are upserted (ids 4160 to 4179), and each story of the backlog gets its value
  of the order field (Microsoft.VSTS.Common.StackRank), ascending in backlog order; the closed stories have none, so the
  lists put them last. Nothing else is touched.
- workitems/wiql-backlog.json: the stories WIQL ($top=401), in backlog order (StackRank), not in id order: the open stories
  of Sprint 23, 24 and 25 and the backlog's. Past sprints (21, 22) and completed or removed stories are not answered.
- workitems/wiql-backlog-children.json: the children WIQL ($top=1001): every child of those stories, closed ones too.
- workitems/wiql-finished.json and wiql-finished-children.json: the Plan view's finished source, the unfinished stories of
  Sprint 22 (matched by "[System.IterationPath] =") and their children, read only when that sprint is chosen.
- workitems/wiql-children-{id}.json: Move to sprint's own children read ($top=201, matched by "[System.Parent] = {id}"),
  used when the Backlog view's list is not held (the Sprints view, a tab beside).
- The manifest lines for them, between the markers below, and a PATCH answer for every item a move may send.
- New user story: workitems/type-story-fields.json (the type's fields, with acceptance criteria),
  workitems/wiql-parents.json (the open Features, $top=201), workitems/created.json (the create and its validateOnly
  check: the new item 4301), workitems/create-refused.json (the check of a title containing "Refused": a process rule,
  400) and workitems/reordered.json (the placing).
- The levels above stories: workitems/wiql-level-{level}.json (its open items: those with an order value, in that order,
  then those without, by id, though a real WIQL may give them first) and wiql-level-{level}-finished.json (completed and
  removed, asked for by the tick), type-idea.json, type-epic.json, states-idea.json, fields-level.json (no acceptance
  criteria), created-{level}.json and the parents a new Feature or Epic may have. Idea 4321 has a parent on a LOWER level
  (the Feature 4090), as a real team has it; 4325, 4326 and 4312 have no place yet.
- Rearranging: the same answer for Reorder Backlog Work Items and for Reorder Iteration Work Items of each sprint of
  iterations.json (the app reads the status, not the body).

The backlog, in its order:
- 4160 "Remind customers of unpaid invoices by e-mail" (mine): open Task 4161, closed Task 4162, open Bug 4163 (bugs are
  tasks here) and Task 4164 in "Blocked" (unknown category: it moves, and the dialog says why). Moving it asks first.
- 4166 a long title (Noor), one open Task 4167.
- 4165 "Show a customer's credit limit on the order page" (nobody): no children, so it moves at once with Undo. Its parent
  is the Feature 4090 "Billing revamp" (in batch.json, not on the backlog): the Backlog view reads it in one batch.
- 4169 and 4168: no children. 4169 sits in another team's sprint under the backlog iteration (Mobile team\\Sprint 7).
Sprint 25 (coming, closed by default): 4170 (Tove) with Task 4171 and Bug 4172, and 4173 (mine) without children.

Run it, then make_workitem_details.py (which gives every item of batch.json its pane), after changing it; never edit its
outputs by hand.
"""

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "fixtures" / "default"
WORKITEMS = ROOT / "workitems"
MANIFEST = ROOT / "manifest.json"
PROJECT = "Sample Project"
TEAM = "Sample Project Team"
ORG = "https://dev.azure.com/fabrikam-sample"
BEGIN = "    // The Backlog view and Move to sprint (written by tools/fixtures/make_backlog.py): settings, WIQL answers, moves."
END = "    // End of the Backlog view."
ANCHOR = '    { "method": "POST", "path": "Sample Project/_apis/wit/wiql", "query": "$top=501", "file": "workitems/wiql-team.json" },\n'

# The people of workitems/batch.json, as it has them.
PEOPLE = {
    "alex": ("Alex Example", "5a3c1e00-0000-4000-8000-000000000001", "alex.example@example.test", "MDAx"),
    "robin": ("Robin Sample", "5a3c1e00-0000-4000-8000-000000000002", "robin@example.test", "MDAy"),
    "noor": ("Noor Sample", "5a3c1e00-0000-4000-8000-000000000011", "noor@example.test", "MDEx"),
    "ivo": ("Ivo Sample", "5a3c1e00-0000-4000-8000-000000000012", "ivo@example.test", "MDEy"),
    "tove": ("Tove Sample", "5a3c1e00-0000-4000-8000-000000000014", "tove@example.test", "MDE0"),
}

BACKLOG = PROJECT
# Under the backlog iteration but none of the team's iterations (another team's sprint): it counts as backlog, and its
# row says where it is so it is not mistaken for unplanned.
OTHER_TEAM_SPRINT = PROJECT + "\\Mobile team\\Sprint 7"
S25 = PROJECT + "\\Sprint 25"

# id, type, title, state, iteration, parent, assignee, changed, rev
ITEMS = [
    (4160, "User Story", "Remind customers of unpaid invoices by e-mail", "New", BACKLOG, None, "alex", "2026-12-10T10:00:00Z", 6),
    (4161, "Task", "Reminder schedule settings per customer", "New", BACKLOG, 4160, None, "2026-12-10T10:05:00Z", 1),
    (4162, "Task", "Spike: which mail service sends the reminders", "Closed", BACKLOG, 4160, "ivo", "2026-12-09T15:00:00Z", 4),
    (4163, "Bug", "Reminder preview shows the wrong currency", "Active", BACKLOG, 4160, "alex", "2026-12-12T09:20:00Z", 3),
    (4164, "Task", "Wait for the legal text of the reminder", "Blocked", BACKLOG, 4160, "noor", "2026-12-11T13:40:00Z", 2),
    (4165, "User Story", "Show a customer's credit limit on the order page", "New", BACKLOG, 4090, None, "2026-12-08T08:30:00Z", 2),
    (4166, "User Story",
     "Let accountants split one invoice into several payments, each with its own due date, reference and reminder schedule",
     "New", BACKLOG, None, "noor", "2026-12-13T16:45:00Z", 5),
    (4167, "Task", "Payment plan table and its migration", "New", BACKLOG, 4166, None, "2026-12-13T16:50:00Z", 1),
    (4168, "User Story", "Archive orders older than seven years", "New", BACKLOG, None, "ivo", "2026-12-01T11:00:00Z", 1),
    (4169, "User Story", "Dark mode for the customer portal", "New", OTHER_TEAM_SPRINT, None, "robin", "2026-12-04T14:10:00Z", 3),
    (4170, "User Story", "Offer instalment plans at checkout", "New", S25, None, "tove", "2026-12-12T10:00:00Z", 4),
    (4171, "Task", "Instalment plan picker in checkout", "New", S25, 4170, "tove", "2026-12-12T10:10:00Z", 1),
    (4172, "Bug", "Checkout total ignores the instalment fee", "New", S25, 4170, None, "2026-12-12T10:20:00Z", 1),
    (4173, "User Story", "Customer statements as PDF", "New", S25, None, "alex", "2026-12-11T09:00:00Z", 2),
]

# The levels above stories: (level, type, its items with an order value in order, its open ones without, its finished ones).
LEVELS = [
    ("ideas", "Idea", [4320, 4321, 4322, 4323, 4324], [4325, 4326], [4328, 4327]),
    ("epics", "Epic", [4310, 4311], [4312], [4313]),
    ("features", "Feature", [4314, 4090, 4315], [], []),
]
ITEMS += [
    (4310, "Epic", "Billing without paper", "Active", BACKLOG, 4320, "robin", "2026-12-11T09:00:00Z", 7),
    (4311, "Epic", "A portal customers like to open", "New", BACKLOG, None, "tove", "2026-12-07T09:00:00Z", 3),
    (4312, "Epic", "Fewer manual steps at month end", "New", BACKLOG, None, None, "2026-12-12T09:00:00Z", 1),
    (4313, "Epic", "Move billing to the new ledger", "Closed", BACKLOG, None, "ivo", "2026-10-02T09:00:00Z", 12),
    (4314, "Feature", "Statements customers can read", "Active", BACKLOG, 4310, "noor", "2026-12-10T09:00:00Z", 4),
    (4315, "Feature", "Checkout without surprises", "New", BACKLOG, 4311, None, "2026-12-03T09:00:00Z", 2),
    (4320, "Idea", "Let customers pay in instalments without calling us", "Under review", BACKLOG, None, "tove", "2026-12-13T12:00:00Z", 5),
    (4321, "Idea", "Show the delivery days on the invoice", "Under review", BACKLOG, 4090, "alex", "2026-12-14T07:30:00Z", 4),
    (4322, "Idea", "One page with everything a customer owes", "New", BACKLOG, None, None, "2026-12-09T12:00:00Z", 2),
    (4323, "Idea", "Send the quarterly price letter by e-mail", "New", BACKLOG, None, "noor", "2026-12-08T12:00:00Z", 2),
    (4324, "Idea", "Let resellers see their own customers", "New", BACKLOG, None, None, "2026-11-30T12:00:00Z", 1),
    (4325, "Idea", "A quiet mode for reminders during holidays", "New", BACKLOG, None, "alex", "2026-12-13T15:00:00Z", 1),
    (4326, "Idea", "Suggest a due date from how a customer usually pays", "New", BACKLOG, None, None, "2026-12-14T06:10:00Z", 1),
    (4327, "Idea", "Receipts in the customer's own language", "Approved", BACKLOG, None, "robin", "2026-11-20T12:00:00Z", 6),
    (4328, "Idea", "Print invoices on coloured paper", "Rejected", BACKLOG, None, "ivo", "2026-12-01T12:00:00Z", 3),
]

# The stories the stories WIQL answers, in backlog order: the open stories of the current and coming sprints (already in
# batch.json: 4110 and 4135 in Sprint 23, 4120 and 4140 in Sprint 24) and the new ones.
STORY_ORDER = [4110, 4120, 4135, 4140, 4170, 4173, 4160, 4166, 4165, 4169, 4168]

# The unfinished stories of the latest finished sprint (Sprint 22) and their children, all from batch.json.
FINISHED_ORDER = [4101, 4131]
FINISHED_CHILDREN = {4101: [4102, 4103, 4130], 4131: [4132, 4133]}

# Each listed story's children (existing ones from batch.json, closed and removed ones included, as a real read).
CHILDREN = {
    4110: [4111, 4112, 4113, 4134, 4150],
    4120: [4121, 4122, 4123, 4145],
    4135: [4136, 4137, 4138],
    4140: [4141, 4142, 4143],
    4160: [4161, 4162, 4163, 4164],
    4166: [4167],
    4170: [4171, 4172],
}

# As the backlog configuration maps them. User Story's Removed and Idea's Rejected are left out on purpose, as Microsoft's
# own sample leaves Removed out: the types' own states say what those are.
STATES = {
    "User Story": {"New": "Proposed", "Active": "InProgress", "In review": "InProgress", "Resolved": "Resolved",
                   "Ready to verify": "Resolved", "Closed": "Completed"},
    "Task": {"New": "Proposed", "Active": "InProgress", "In review": "InProgress", "Closed": "Completed",
             "Removed": "Removed"},
    "Bug": {"New": "Proposed", "Active": "InProgress", "In review": "InProgress", "Resolved": "Resolved",
            "Ready to verify": "Resolved", "Closed": "Completed"},
    "Feature": {"New": "Proposed", "Active": "InProgress", "Resolved": "Resolved", "Closed": "Completed",
                "Removed": "Removed"},
    "Idea": {"New": "Proposed", "Under review": "InProgress", "Approved": "Completed"},
    "Epic": {"New": "Proposed", "Active": "InProgress", "Resolved": "Resolved", "Closed": "Completed",
             "Removed": "Removed"},
}


def person(key):
    name, pid, unique, tail = PEOPLE[key]
    return {"displayName": name, "id": pid, "descriptor": "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAw" + tail, "uniqueName": unique}


def item(row):
    wid, kind, title, state, path, parent, who, changed, rev = row
    fields = {
        "System.Id": wid,
        "System.WorkItemType": kind,
        "System.Title": title,
        "System.State": state,
        "System.IterationPath": path,
        "System.ChangedDate": changed,
    }
    if who:
        fields["System.AssignedTo"] = person(who)
    if parent:
        fields["System.Parent"] = parent
    return {"id": wid, "rev": rev, "fields": fields, "url": f"{ORG}/_apis/wit/workItems/{wid}"}


def wiql(ids):
    return {
        "queryType": "flat",
        "queryResultType": "workItem",
        "asOf": "2026-12-14T09:30:00Z",
        "workItems": [{"id": i, "url": f"{ORG}/_apis/wit/workItems/{i}"} for i in ids],
    }


def column(name, field):
    return {"columnFieldReference": {"name": name, "referenceName": field, "url": f"{ORG}/_apis/wit/fields/{field}"}, "width": 100}


def level(lid, name, rank, kind, types, default, columns=()):
    return {
        "id": lid,
        "name": name,
        "rank": rank,
        "workItemCountLimit": 1000,
        "addPanelFields": [],
        "columnFields": [column("Title", "System.Title"), *columns],
        "workItemTypes": [{"name": t, "url": f"{ORG}/_apis/wit/workItemTypes/{t.replace(' ', '%20')}"} for t in types],
        "defaultWorkItemType": {"name": default, "url": f"{ORG}/_apis/wit/workItemTypes/{default.replace(' ', '%20')}"},
        "color": "009ccc",
        "isHidden": False,
        "type": kind,
    }


def backlog_configuration():
    return {
        "taskBacklog": level("Microsoft.TaskCategory", "Tasks", 0, "task", ["Task", "Bug"], "Task",
                             [column("Remaining Work", "Microsoft.VSTS.Scheduling.RemainingWork")]),
        "requirementBacklog": level("Microsoft.RequirementCategory", "Stories", 1, "requirement", ["User Story"], "User Story",
                                    [column("Story Points", "Microsoft.VSTS.Scheduling.StoryPoints")]),
        "portfolioBacklogs": [
            level("Custom.IdeaCategory", "Ideas", 4, "portfolio", ["Idea"], "Idea"),
            level("Microsoft.EpicCategory", "Epics", 3, "portfolio", ["Epic"], "Epic"),
            level("Microsoft.FeatureCategory", "Features", 2, "portfolio", ["Feature"], "Feature"),
        ],
        "hiddenBacklogs": [],
        "bugsBehavior": "asTasks",
        "backlogFields": {
            "typeFields": {
                "Order": "Microsoft.VSTS.Common.StackRank",
                "Effort": "Microsoft.VSTS.Scheduling.StoryPoints",
                "RemainingWork": "Microsoft.VSTS.Scheduling.RemainingWork",
                "Activity": "Microsoft.VSTS.Common.Activity",
            },
        },
        "workItemTypeMappedStates": [{"workItemTypeName": t, "states": s} for t, s in STATES.items()],
        "url": f"{ORG}/{PROJECT.replace(' ', '%20')}/{TEAM.replace(' ', '%20')}/_apis/work/backlogconfiguration",
    }


def team_settings():
    return {
        "backlogIteration": {"id": "5a3c1e00-0000-4000-8000-000000000300", "name": PROJECT, "path": ""},
        "bugsBehavior": "asTasks",
        "workingDays": ["monday", "tuesday", "wednesday", "thursday", "friday"],
        "backlogVisibilities": {
            "Custom.IdeaCategory": True,
            "Microsoft.EpicCategory": True,
            "Microsoft.FeatureCategory": True,
            "Microsoft.RequirementCategory": True,
        },
        "defaultIteration": {"id": "5a3c1e00-0000-4000-8000-000000000304", "name": "Sprint 24", "path": "Sprint 24"},
        "defaultIterationMacro": "@currentIteration",
        "url": f"{ORG}/{PROJECT.replace(' ', '%20')}/{TEAM.replace(' ', '%20')}/_apis/work/teamsettings",
    }


def write_json(path, data):
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


ORDER_FIELD = "Microsoft.VSTS.Common.StackRank"


def sprint_ids():
    text = (ROOT / "iterations.json").read_bytes().decode("utf-8")
    return [sprint["id"] for sprint in json.loads(text)["value"]]


def upsert_items():
    path = WORKITEMS / "batch.json"
    batch = json.loads(path.read_bytes().decode("utf-8"))
    new = {row[0]: item(row) for row in ITEMS}
    batch["value"] = [i for i in batch["value"] if i["id"] not in new] + list(new.values())
    batch["count"] = len(batch["value"])
    for entry in batch["value"]:
        if entry["id"] in STORY_ORDER:
            entry["fields"][ORDER_FIELD] = float(1000 * (STORY_ORDER.index(entry["id"]) + 1))
        for _, _, placed, _, _ in LEVELS:
            if entry["id"] in placed:
                entry["fields"][ORDER_FIELD] = float(1000 * (placed.index(entry["id"]) + 1))
    write_json(path, batch)
    return {i["id"] for i in batch["value"]}


NEW_ID = 4301
PARENTS = [4090]
# The story whose Edit is refused with "Refused" in its title.
EDITED = 4101


def write_new_story():
    fields = [("System.Title", "Title"), ("System.Description", "Description"), ("System.AreaPath", "Area Path"),
              ("Microsoft.VSTS.Common.AcceptanceCriteria", "Acceptance Criteria")]
    write_json(WORKITEMS / "type-story-fields.json",
               {"count": len(fields), "value": [{"referenceName": r, "name": n} for r, n in fields]})
    write_json(WORKITEMS / "wiql-parents.json", wiql(PARENTS))
    write_json(WORKITEMS / "created.json",
               item((NEW_ID, "User Story", "Let a customer pay an invoice by card", "New", BACKLOG, None, None,
                     "2026-12-14T09:30:00Z", 1)))
    write_json(WORKITEMS / "create-refused.json",
               {"$id": "1", "message": "TF401320: Rule Error for field Value Area. Error code: Required, InvalidEmpty.",
                "typeKey": "RuleValidationException"})
    write_json(WORKITEMS / "reordered.json", {"count": 1, "value": [{"id": NEW_ID, "order": 1.0}]})


def write_edit():
    """The fields of the types that Edit on a work item reads and New does not: no acceptance criteria."""
    for name, extra in (("task", []), ("bug", [("Microsoft.VSTS.TCM.ReproSteps", "Repro Steps")])):
        fields = [("System.Title", "Title"), ("System.Description", "Description"), ("System.AreaPath", "Area Path"), *extra]
        write_json(WORKITEMS / f"type-{name}-fields.json",
                   {"count": len(fields), "value": [{"referenceName": r, "name": n} for r, n in fields]})


    # The check of a title with "Refused" in it: a rule's own words, which name the field.
    write_json(WORKITEMS / "edit-refused.json",
               {"$id": "1", "message": "TF401320: Rule Error for field Title. Error code: HasValues, LimitedToValues, InvalidNotOldValue.",
                "typeKey": "RuleValidationException"})


def write_levels():
    for number, (name, kind, placed, unplaced, finished) in enumerate(LEVELS):
        write_json(WORKITEMS / f"wiql-level-{name}.json", wiql(placed + unplaced))
        write_json(WORKITEMS / f"wiql-level-{name}-finished.json", wiql(finished))
        write_json(WORKITEMS / f"created-{name}.json",
                   item((NEW_ID + 1 + number, kind, f"A new {kind.lower()}", "New", BACKLOG, None, None, "2026-12-14T09:30:00Z", 1)))
    write_json(WORKITEMS / "fields-level.json", {"count": 3, "value": [
        {"referenceName": "System.Title", "name": "Title"}, {"referenceName": "System.Description", "name": "Description"},
        {"referenceName": "System.AreaPath", "name": "Area Path"}]})
    own = {**STATES["Idea"], "Rejected": "Removed"}
    colours = {"New": "b2b2b2", "Under review": "007acc", "Approved": "339933", "Rejected": "ffffff"}
    write_json(WORKITEMS / "states-idea.json", {"count": len(own), "value": [
        {"name": s, "color": colours[s], "category": c} for s, c in own.items()]})
    for name, colour, icon in (("Idea", "FBBC3D", "icon_chat_bubble"), ("Epic", "E06C00", "icon_crown")):
        write_json(WORKITEMS / f"type-{name.lower()}.json", {
            "name": name, "referenceName": f"Sample.{name}", "description": "Invented for fixture mode.", "color": colour,
            "icon": {"id": icon, "url": f"{ORG}/_apis/wit/workItemIcons/{icon}?color={colour}&v=2"}, "isDisabled": False})


def level_lines():
    post = f'"method": "POST", "path": "{PROJECT}/_apis/wit/wiql"'
    types = f"{PROJECT}/_apis/wit/workitemtypes"
    lines = []
    # A request's body is JSON, in which the app writes a ' as \u0027.
    for index, (name, kind, _, _, _) in enumerate(LEVELS):
        create = f'"method": "POST", "path": "{PROJECT}/_apis/wit/workitems/${kind}"'
        lines += [
            f'    {{ {post}, "query": "$top=401", "body": ["IN (\\\\u0027{kind}\\\\u0027)"], "file": "workitems/wiql-level-{name}.json" }},',
            f'    {{ {post}, "query": "$top=201", "body": ["IN (\\\\u0027{kind}\\\\u0027)", "[System.State] IN (", "ORDER BY [System.ChangedDate] DESC"], "file": "workitems/wiql-level-{name}-finished.json" }},',
            f'    {{ "path": "{types}/{kind}/fields", "file": "workitems/fields-level.json" }},',
            f'    {{ {create}, "file": "workitems/created-{name}.json" }},',
            f'    {{ {create}, "query": "validateOnly=true", "file": "workitems/created-{name}.json" }},',
        ]
        if index < len(LEVELS) - 1:
            # The parents a new item of the level below may have: this level's open items.
            lines.append(f'    {{ {post}, "query": "$top=201", "body": ["IN (\\\\u0027{kind}\\\\u0027)", "ORDER BY [System.ChangedDate] DESC"], "file": "workitems/wiql-level-{name}.json" }},')
    lines += [
        f'    {{ "path": "{types}/Task/fields", "file": "workitems/type-task-fields.json" }},',
        f'    {{ "path": "{types}/Bug/fields", "file": "workitems/type-bug-fields.json" }},',
        f'    {{ "path": "{types}/Idea", "file": "workitems/type-idea.json" }},',
        f'    {{ "path": "{types}/Idea/states", "file": "workitems/states-idea.json" }},',
        f'    {{ "path": "{types}/Epic", "file": "workitems/type-epic.json" }},',
        f'    {{ "path": "{types}/Epic/states", "file": "workitems/states-story.json" }},',
    ]
    return lines


def write_manifest(known_patches):
    lines = [
        BEGIN,
        f'    {{ "path": "{PROJECT}/{TEAM}/_apis/work/teamsettings", "file": "teamsettings.json" }},',
        f'    {{ "path": "{PROJECT}/{TEAM}/_apis/work/backlogconfiguration", "file": "backlogconfiguration.json" }},',
        f'    {{ "method": "POST", "path": "{PROJECT}/_apis/wit/wiql", "query": "$top=401", "file": "workitems/wiql-backlog.json" }},',
        f'    {{ "method": "POST", "path": "{PROJECT}/_apis/wit/wiql", "query": "$top=1001", "file": "workitems/wiql-backlog-children.json" }},',
    ]
    wiql_post = f'"method": "POST", "path": "{PROJECT}/_apis/wit/wiql"'
    lines += [
        f'    {{ {wiql_post}, "query": "$top=401", "body": ["[System.IterationPath] = "], "file": "workitems/wiql-finished.json" }},',
        f'    {{ {wiql_post}, "query": "$top=1001", "body": ["[System.Parent] IN ({FINISHED_ORDER[0]}"], "file": "workitems/wiql-finished-children.json" }},',
    ]
    create = f'"method": "POST", "path": "{PROJECT}/_apis/wit/workitems/$User Story"'
    lines += [
        f'    {{ "path": "{PROJECT}/_apis/wit/workitemtypes/User Story/fields", "file": "workitems/type-story-fields.json" }},',
        f'    {{ "method": "POST", "path": "{PROJECT}/_apis/wit/wiql", "query": "$top=201", "body": ["ORDER BY [System.ChangedDate] DESC"], "file": "workitems/wiql-parents.json" }},',
        f'    {{ {create}, "file": "workitems/created.json" }},',
        f'    {{ {create}, "query": "validateOnly=true", "file": "workitems/created.json" }},',
        f'    {{ {create}, "query": "validateOnly=true", "body": ["Refused"], "file": "workitems/create-refused.json", "status": 400 }},',
        f'    {{ "method": "PATCH", "path": "{PROJECT}/{TEAM}/_apis/work/workitemsorder", "file": "workitems/reordered.json" }},',
    ]
    lines += level_lines()
    lines.append(f'    {{ "method": "PATCH", "path": "_apis/wit/workitems/{EDITED}", "query": "validateOnly=true", "body": ["Refused"], '
                 f'"file": "workitems/edit-refused.json", "status": 400 }},')
    for sprint in sprint_ids():
        lines.append(f'    {{ "method": "PATCH", "path": "{PROJECT}/{TEAM}/_apis/work/iterations/{sprint}/workitemsorder", '
                     f'"file": "workitems/reordered.json" }},')
    for story in STORY_ORDER:
        lines.append(f'    {{ "method": "POST", "path": "{PROJECT}/_apis/wit/wiql", "query": "$top=201", '
                     f'"body": ["[System.Parent] = {story}"], "file": "workitems/wiql-children-{story}.json" }},')
    every = {**CHILDREN, **FINISHED_CHILDREN}
    # Moved in the backlog, or (the levels' items) saved from Edit.
    levels = {i for _, _, placed, unplaced, finished in LEVELS for i in placed + unplaced + finished}
    moved = sorted({*STORY_ORDER, *FINISHED_ORDER, *levels, *(c for cs in every.values() for c in cs)} - known_patches)
    for wid in moved:
        lines.append(f'    {{ "method": "PATCH", "path": "_apis/wit/workitems/{wid}", "file": "workitems/updated.json" }},')
    lines.append(END)
    raw = MANIFEST.read_bytes().decode("utf-8")
    crlf = "\r\n" in raw
    text = raw.replace("\r\n", "\n")
    if BEGIN in text:
        before, rest = text.split(BEGIN, 1)
        _, after = rest.split(END + "\n", 1)
    else:
        index = text.index(ANCHOR) + len(ANCHOR)
        before, after = text[:index], text[index:]
    text = before + "\n".join(lines) + "\n" + after
    if crlf:
        text = text.replace("\n", "\r\n")
    MANIFEST.write_bytes(text.encode("utf-8"))


def patched_elsewhere():
    """The items the manifest already answers a PATCH for, outside this script's lines."""
    text = MANIFEST.read_bytes().decode("utf-8").replace("\r\n", "\n")
    if BEGIN in text:
        before, rest = text.split(BEGIN, 1)
        _, after = rest.split(END + "\n", 1)
        text = before + after
    found = set()
    for line in text.split("\n"):
        marker = '"path": "_apis/wit/workitems/'
        if '"PATCH"' in line and marker in line:
            found.add(int(line.split(marker, 1)[1].split('"', 1)[0]))
    return found


def main():
    ids = upsert_items()
    missing = [i for i in STORY_ORDER + [c for cs in CHILDREN.values() for c in cs] if i not in ids]
    if missing:
        raise SystemExit(f"Not in batch.json: {missing}")
    write_json(ROOT / "teamsettings.json", team_settings())
    write_json(ROOT / "backlogconfiguration.json", backlog_configuration())
    write_json(WORKITEMS / "wiql-backlog.json", wiql(STORY_ORDER))
    write_json(WORKITEMS / "wiql-backlog-children.json", wiql([c for s in STORY_ORDER for c in CHILDREN.get(s, [])]))
    write_json(WORKITEMS / "wiql-finished.json", wiql(FINISHED_ORDER))
    write_json(WORKITEMS / "wiql-finished-children.json", wiql([c for s in FINISHED_ORDER for c in FINISHED_CHILDREN[s]]))
    for old in WORKITEMS.glob("wiql-children-*.json"):
        old.unlink()
    for story in STORY_ORDER:
        write_json(WORKITEMS / f"wiql-children-{story}.json", wiql(CHILDREN.get(story, [])))
    write_new_story()
    write_levels()
    write_edit()
    write_manifest(patched_elsewhere())


if __name__ == "__main__":
    main()
