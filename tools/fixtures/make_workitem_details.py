"""Writes the work item pane's fixtures in fixtures/default (invented data only).

- workitems/details.json: the answer to the pane's details read (POST _apis/wit/workitemsbatch with $expand all,
  api-version 7.2-preview.1): every work item of workitems/batch.json with its fields, the large text fields below,
  multilineFieldsFormat where it is marked, its child links (from the items' System.Parent), and story 4131's pull
  request and commit links (make_workitem_environments.py).
- workitems/comments/{id}.json: each work item's discussion (Comments - Get Comments, newest first), and
  workitems/comments/none.json for those without comments; workitems/comment-added.json answers a new comment.
- workitems/batch.json: each item's project, and item 4190 of ANOTHER project of the organisation (OTHER_ITEM: a type and
  a state this project's process does not have, a sprint of the same name, the same environment field), which the app
  shows read-only. workitems/projects.json: the project of every item, the answer to the check before each change.
- The manifest lines for them, between the markers below. 4190 has no line for a write: one would be an unknown request.

Run it again after changing it; never edit its outputs by hand.
"""

import json
from pathlib import Path

from make_workitem_environments import LINKS

ROOT = Path(__file__).resolve().parents[2] / "fixtures" / "default"
WORKITEMS = ROOT / "workitems"
COMMENTS = WORKITEMS / "comments"
# Comments of the signed-in person that can be edited: each has an answer of its own.
OWN_COMMENTS = {4101: (205,)}
MANIFEST = ROOT / "manifest.json"
PROJECT = "Sample Project"
OTHER_PROJECT = "Billing Engine"
# Created by the New user story dialog (make_backlog.py): in projects.json, not in batch.json.
CREATED_STORY = 4301
ORG = "https://dev.azure.com/fabrikam-sample"
DETAILS_QUERY = "api-version=7.2-preview.1"
BEGIN = "    // Work item pane (written by tools/fixtures/make_workitem_details.py): details, comments and new comments."
END = "    // End of the work item pane."

PEOPLE = {
    "alex": ("Alex Example", "5a3c1e00-0000-4000-8000-000000000001", "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDAx"),
    "robin": ("Robin Sample", "5a3c1e00-0000-4000-8000-000000000002", "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDAy"),
    "noor": ("Noor Sample", "5a3c1e00-0000-4000-8000-000000000011", "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEx"),
    "ivo": ("Ivo Sample", "5a3c1e00-0000-4000-8000-000000000012", "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEy"),
}


OTHER_ITEM = {
    "id": 4190,
    "rev": 3,
    "fields": {
        "System.Id": 4190,
        "System.WorkItemType": "Requirement",
        "System.Title": "Send paid invoices to the archive",
        "System.TeamProject": OTHER_PROJECT,
        "System.State": "In analysis",
        "System.IterationPath": OTHER_PROJECT + "\\Sprint 23",
        "System.ChangedDate": "2026-12-12T10:05:00Z",
        "System.AssignedTo": {
            "displayName": PEOPLE["robin"][0],
            "id": PEOPLE["robin"][1],
            "descriptor": PEOPLE["robin"][2],
            "uniqueName": "robin@example.test",
        },
        "System.Description": "<p>The archive takes every paid invoice as a PDF, within a day of the payment.</p>",
        "Custom.OnTest": "v1.4.0",
    },
    "url": f"{ORG}/_apis/wit/workItems/4190",
}


def mention(person):
    return "@<" + PEOPLE[person][1].upper() + ">"


def html_mention(person):
    name, pid, _ = PEOPLE[person]
    return f'<a href="#" data-vss-mention="version:2.0,{pid}">@{name}</a>'


# Story 4101: a Markdown description with every element the view renders, and Markdown acceptance criteria.
MARKDOWN_4101 = "\n".join([
    "As an accountant I can export a month of invoices as **CSV**, so I can import them into the ledger.",
    "",
    "## What the file holds",
    "",
    "- One row per invoice *line*, not per invoice",
    "- Dates in ISO 8601, in the customer's time zone",
    "  - `2026-12-01T00:00:00+02:00` for a customer in UTC+2",
    "  - ~~UTC for everyone~~ (dropped after review)",
    "- [x] Columns agreed with finance",
    "- [ ] Sample file signed off",
    "",
    "> The ledger import rejects a file with a byte order mark.",
    "",
    "| Column | Example | Notes |",
    "| --- | --- | --- |",
    "| invoice | `INV-20261201-0042` | the invoice number |",
    "| amount | 1 249.50 | two decimals, a dot |",
    "",
    "```csharp",
    "var rows = invoices.SelectMany(i => i.Lines).Select(CsvRow.From);",
    "```",
    "",
    "See the [CSV format notes](https://docs.example.test/csv-format) and the task #4102. "
    + mention("noor") + " owns the ledger side.",
    "",
    "---",
    "",
    "![Sample export](https://images.example.test/invoice-export.png =480x)",
])

ACCEPTANCE_4101 = "\n".join([
    "1. A month with **no invoices** gives a file with the header row only.",
    "2. An invoice line with a comma in its text is quoted.",
    "3. The file downloads as `invoices-2026-11.csv`.",
])

# Story 4110: an HTML description with every allowed tag, and refused ones that must show nothing active.
HTML_4110 = "".join([
    "<h2>Find an order by its reference</h2>",
    "<p>Support staff can find an order by the reference the <b>customer</b> quotes, "
    "<i>not only</i> by the order id. <s>Search by e-mail</s> is out of scope. "
    "<u>Underlined</u> text shows as plain text.<br>A line break, then <code>ORD-2026-0042</code> and <kbd>Ctrl+K</kbd>.</p>",
    "<div>Asked for by " + html_mention("noor") + " after the review on "
    '<a href="https://wiki.example.test/support/order-search">the support wiki</a>; '
    'see <a href="https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4112">#4112</a>.</div>',
    "<ol><li>Search by the reference<ul><li>exact match first</li><li>then a prefix match</li></ul></li>"
    "<li>Show the order's status</li></ol>",
    "<blockquote>Customers read the reference from their confirmation e-mail.</blockquote>",
    "<pre>GET /orders?reference=AB-1024\n  200 OK\n  [ { \"id\": 4711 } ]</pre>",
    "<table><thead><tr><th>Reference</th><th>Finds</th></tr></thead>"
    "<tbody><tr><td>AB-1024</td><td>order 4711</td></tr><tr><td>ab-1024</td><td><i>the same</i></td></tr></tbody></table>",
    "<hr>",
    '<p><img src="https://images.example.test/order-search.png" alt="The search box" width="400" style="border:1px"></p>',
    # Refused: none of these may run, load or link.
    "<script>alert('never runs')</script>",
    "<style>p { color: red }</style>",
    '<iframe src="https://evil.example.test/frame"></iframe>',
    '<p onclick="steal()">A paragraph with an event handler, shown as text.</p>',
    '<p><a href="javascript:alert(1)">A script link</a>, '
    '<a href="file:///C:/secrets.txt">a file link</a> and '
    '<img src="data:image/png;base64,iVBORw0KGgo=" alt="a data image"> stay text.</p>',
    '<p><img src="https://vssps.dev.azure.com/fabrikam-sample/_apis/graph/Subjects/x/avatars" alt="An image on the identity service"></p>',
    "<form action=\"https://evil.example.test/\"><input value=\"secret\"><button>Send</button></form>",
    "<!-- a comment that is never shown -->",
    "<custom-tag>Unknown tags keep their text.</custom-tag>",
    "<p>Text that looks like Markdown stays as written: **not bold**, # not a heading, [not](a link).</p>",
    "<div><b>Unclosed bold <i>and italic</div>",
])

ACCEPTANCE_4110 = ("<ul><li>A reference finds its order in <b>under a second</b>.</li><li>No match says so.</li></ul>"
                   '<div>Measured as in <a href="https://wiki.example.test/support/search-timing">the timing notes</a>.</div>')

# Bug 4103: HTML repro steps and system info, unmarked (the format is read from the text).
REPRO_4103 = "<p>Steps:</p><ol><li>Export November as a customer in UTC+2</li><li>Open the file</li></ol><p>The first of December is in the file.</p>"
SYSTEM_4103 = "<div>Export service 2.7.1, Firefox 133 on Windows 11.</div>"

# Story 4120: an HTML description that Azure DevOps did not mark (read as HTML by its tags).
HTML_4120 = "<div>Customers who saved a card can pay an invoice in <b>one step</b>.</div><ul><li>Saved cards only</li><li>3-D Secure still applies</li></ul>"

# Bug 4124: a Markdown description that Azure DevOps did not mark (read as Markdown: no HTML tags).
MARKDOWN_4124 = "Paying with a saved card fails when the card **expired** this month.\n\n- Seen in Sprint 24\n- Workaround: add the card again"

TEXTS = {
    4101: {"System.Description": (MARKDOWN_4101, "markdown"), "Microsoft.VSTS.Common.AcceptanceCriteria": (ACCEPTANCE_4101, "markdown")},
    4110: {"System.Description": (HTML_4110, "html"), "Microsoft.VSTS.Common.AcceptanceCriteria": (ACCEPTANCE_4110, "html")},
    4103: {"Microsoft.VSTS.TCM.ReproSteps": (REPRO_4103, None), "Microsoft.VSTS.TCM.SystemInfo": (SYSTEM_4103, None), "System.Description": ("", None)},
    4120: {"System.Description": (HTML_4120, None)},
    4124: {"System.Description": (MARKDOWN_4124, None)},
}

LONG_COMMENT = "\n\n".join([
    "Notes from the call with finance:",
    "1. The ledger wants **one file per month**, not per customer.",
    "2. Credit notes go in the same file with a negative amount.",
    "3. The file name keeps the month: `invoices-2026-11.csv`.",
    "> They import on the second working day of the month, so the export must be ready by then.",
    "Open questions: rounding of currencies without decimals (JPY), and whether cancelled invoices are listed. "
    "I will ask " + mention("noor") + " on Monday and update the acceptance criteria.",
])


def comment(cid, author, when, text, fmt, version=1):
    name, pid, descriptor = PEOPLE[author]
    entry = {
        "workItemId": 0,
        "commentId": cid,
        "version": version,
        "text": text,
        "createdBy": {"displayName": name, "id": pid, "descriptor": descriptor, "uniqueName": name.lower().replace(" ", ".") + "@example.test"},
        "createdDate": when,
        "modifiedDate": when,
        "isDeleted": False,
    }
    if fmt is not None:
        entry["format"] = fmt
    return entry


def comments_for():
    result = {
        4101: [
            comment(205, "alex", "2026-12-14T08:55:00Z", LONG_COMMENT, "markdown"),
            comment(204, "noor", "2026-12-13T16:10:00Z", "Ledger side is ready. " + mention("alex") + " can you check the dates against #4103?", "markdown"),
            comment(203, "robin", "2026-12-12T11:00:00Z", "A deleted comment.", "markdown"),
            comment(202, "ivo", "2026-12-11T09:40:00Z", "<div>Moved the <b>PDF</b> part to #4131.</div><div>" + html_mention("alex") + " fyi.</div>", "html"),
            comment(201, "robin", "2026-12-10T14:05:00Z", "<div>Created from the finance request.</div>", None),
        ],
        4110: [
            # Written by automation, as an HTML comment with a link to a work item's page (opens beside).
            comment(213, "robin", "2026-12-14T07:00:00Z",
                    '<div>Deployed to Test by run 20261214.4, triggered by '
                    '<a href="https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150">Task 4150</a>.</div>', None),
            comment(212, "noor", "2026-12-13T10:20:00Z", "Prefix matching is enough for now; exact match first.", "markdown"),
            comment(211, "robin", "2026-12-12T15:00:00Z", "<p>Split into <b>search</b> and <b>display</b> tasks.</p>", "html"),
        ],
        4150: [comment(221, "robin", "2026-12-13T09:00:00Z", "<div>Draft steps are in the runbook.</div>", "html")],
    }
    result[4101][2]["isDeleted"] = True
    # 4112: more comments than the pane reads (50 of 58).
    result[4112] = [
        comment(300 + n, ["alex", "noor", "robin"][n % 3], f"2026-12-{13 - n // 12:02d}T{(n * 7) % 24:02d}:{(n * 13) % 60:02d}:00Z",
                f"Status update {58 - n}: the customer reference column is {'in review' if n % 2 else 'in progress'}.", "markdown")
        for n in range(50)
    ]
    for item, items in result.items():
        for c in items:
            c["workItemId"] = item
    return result


# The tagged work items (System.Tags: "; " between tags). One has a name with a space, one with å ä ö.
TAGS = {4101: "Billing; Export", 4102: "Backend; Needs design", 4112: "Frontend; Överföring"}


# What the pane's facts show, from the details read only: the first seven days of November, one person after the other. Some
# items lack one, as in a real project: 4103 has no priority, 4110 no estimate, and an item outside an area is at its root.
SIZES = {"User Story": ("Microsoft.VSTS.Scheduling.StoryPoints", [5, 3, 8, 2]), "Task": ("Microsoft.VSTS.Scheduling.RemainingWork", [4, 6.5, 0, 2])}


def add_facts(fields):
    number = fields["System.Id"]
    creator, changer = list(PEOPLE.values())[number % 4], list(PEOPLE.values())[(number + 2) % 4]
    fields.setdefault("System.AreaPath", PROJECT if number == 4102 else PROJECT + "\\Web team")
    fields["System.CreatedDate"] = f"2026-11-{number % 7 + 10:02}T08:15:00Z"
    for field, (name, pid, descriptor) in (("System.CreatedBy", creator), ("System.ChangedBy", changer)):
        fields[field] = {"displayName": name, "id": pid, "descriptor": descriptor, "uniqueName": name.split()[0].lower() + "@example.test"}
    if number != 4103:
        fields["Microsoft.VSTS.Common.Priority"] = number % 3 + 1
    if number != 4110 and fields["System.WorkItemType"] in SIZES:
        field, sizes = SIZES[fields["System.WorkItemType"]]
        fields.setdefault(field, sizes[number % 4])


def project_of(item):
    return item["fields"]["System.TeamProject"]


def with_projects(batch):
    """batch with every item's project (one already named is kept) and the other project's item, last."""
    items = [w for w in batch["value"] if w["id"] != OTHER_ITEM["id"]]
    for w in items:
        w["fields"].setdefault("System.TeamProject", PROJECT)
    items.append(OTHER_ITEM)
    return {"count": len(items), "value": items}


def write_projects(batch):
    projects = {w["id"]: PROJECT if project_of(w).lower() == PROJECT.lower() else project_of(w) for w in batch["value"]}
    projects[CREATED_STORY] = PROJECT
    lines = [f'    {{ "id": {i}, "rev": 1, "fields": {{ "System.TeamProject": "{projects[i]}" }} }}' for i in sorted(projects)]
    text = f'{{\n  "count": {len(lines)},\n  "value": [\n' + ",\n".join(lines) + "\n  ]\n}\n"
    (WORKITEMS / "projects.json").write_text(text, encoding="utf-8", newline="\n")


def details(batch):
    children = {}
    for w in batch["value"]:
        parent = w["fields"].get("System.Parent")
        if parent is not None:
            children.setdefault(parent, []).append(w["id"])
    value = []
    for w in batch["value"]:
        fields = dict(w["fields"])
        formats = {}
        for field, (text, fmt) in TEXTS.get(w["id"], {}).items():
            if text:
                fields[field] = text
            else:
                fields.pop(field, None)
            if fmt is not None:
                formats[field] = fmt
        if w["id"] != OTHER_ITEM["id"]:
            add_facts(fields)
        if w["id"] in TAGS:
            fields["System.Tags"] = TAGS[w["id"]]
        if w["id"] not in TEXTS and fields.get("System.Description"):
            formats["System.Description"] = "html"
        item = {"id": w["id"], "rev": w["rev"], "fields": fields}
        if formats:
            item["multilineFieldsFormat"] = formats
        relations = []
        if fields.get("System.Parent") is not None:
            relations.append({"rel": "System.LinkTypes.Hierarchy-Reverse", "url": f"{ORG}/_apis/wit/workItems/{fields['System.Parent']}", "attributes": {"isLocked": False, "name": "Parent"}})
        for child in children.get(w["id"], []):
            relations.append({"rel": "System.LinkTypes.Hierarchy-Forward", "url": f"{ORG}/_apis/wit/workItems/{child}", "attributes": {"isLocked": False, "name": "Child"}})
        relations.extend(LINKS.get(w["id"], []))  # pull requests and commits (make_workitem_environments.py)
        item["relations"] = relations
        item["url"] = w["url"]
        value.append(item)
    return {"count": len(value), "value": value}


def comment_id(own):
    return own.get("id") or own["commentId"]


def write_json(path, data):
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def write_manifest(projects, with_comments):
    lines = [BEGIN,
             f'    {{ "method": "POST", "path": "_apis/wit/workitemsbatch", "query": "{DETAILS_QUERY}", "file": "workitems/details.json" }},']
    for item, project in sorted(projects.items()):
        file = f"workitems/comments/{item}.json" if item in with_comments else "workitems/comments/none.json"
        if project == OTHER_PROJECT:
            # Read in its own project; nothing answers a write.
            lines.append(f'    {{ "path": "{project}/_apis/wit/workItems/{item}/comments", "file": "{file}" }},')
            continue
        lines.append(f'    {{ "path": "{PROJECT}/_apis/wit/workItems/{item}/comments", "file": "{file}" }},')
        lines.append(f'    {{ "method": "POST", "path": "{PROJECT}/_apis/wit/workItems/{item}/comments", "file": "workitems/comment-added.json" }},')
        # An own comment, read alone and changed.
        for comment in OWN_COMMENTS.get(item, ()):
            path = f"{PROJECT}/_apis/wit/workItems/{item}/comments/{comment}"
            lines.append(f'    {{ "path": "{path}", "file": "workitems/comments/{item}-{comment}.json" }},')
            # The answer has no text: it cannot know the one that was sent.
            lines.append(f'    {{ "method": "PATCH", "path": "{path}", "file": "workitems/comments/edited.json" }},')
    # A tag change reads the item's tags and revision again, then patches.
    for item in sorted(TAGS):
        lines.append(f'    {{ "method": "POST", "path": "_apis/wit/workitemsbatch", "body": ["\\"ids\\":[{item}]", "System.Tags"], "file": "workitems/tags/{item}.json" }},')
        lines.append(f'    {{ "method": "PATCH", "path": "_apis/wit/workitems/{item}", "body": ["/fields/System.Tags"], "file": "workitems/updated.json" }},')
    lines.append(END)
    raw = MANIFEST.read_bytes().decode("utf-8")
    crlf = "\r\n" in raw
    text = raw.replace("\r\n", "\n")
    if BEGIN in text:
        before, rest = text.split(BEGIN, 1)
        _, after = rest.split(END + "\n", 1)
    else:
        anchor = '    { "method": "POST", "path": "_apis/wit/workitemsbatch", "file": "workitems/batch.json" },\n'
        index = text.index(anchor) + len(anchor)
        before, after = text[:index], text[index:]
    text = before + "\n".join(lines) + "\n" + after
    if crlf:
        text = text.replace("\n", "\r\n")
    MANIFEST.write_bytes(text.encode("utf-8"))


def main():
    batch = with_projects(json.loads((WORKITEMS / "batch.json").read_text(encoding="utf-8")))
    write_json(WORKITEMS / "batch.json", batch)
    write_projects(batch)
    COMMENTS.mkdir(parents=True, exist_ok=True)
    for old in COMMENTS.glob("*.json"):
        old.unlink()
    write_json(WORKITEMS / "details.json", details(batch))
    (WORKITEMS / "tags").mkdir(exist_ok=True)
    revs = {w["id"]: w["rev"] for w in batch["value"]}
    for item, tags in TAGS.items():
        write_json(WORKITEMS / "tags" / f"{item}.json", {"count": 1, "value": [{"id": item, "rev": revs[item], "fields": {"System.Tags": tags}}]})
    all_comments = comments_for()
    for item, items in all_comments.items():
        total = 58 if item == 4112 else len(items)
        write_json(COMMENTS / f"{item}.json", {"totalCount": total, "count": len(items), "comments": items})
        for own in items:
            if comment_id(own) in OWN_COMMENTS.get(item, ()):
                write_json(COMMENTS / f"{item}-{comment_id(own)}.json", own)
    write_json(COMMENTS / "none.json", {"totalCount": 0, "count": 0, "comments": []})
    write_json(COMMENTS / "edited.json", {"version": 2, "isDeleted": False, "format": "markdown"})
    added = comment(299, "alex", "2026-12-14T09:30:00Z", "Added.", "markdown")
    added["workItemId"] = 4101
    write_json(WORKITEMS / "comment-added.json", added)
    write_manifest({w["id"]: project_of(w) for w in batch["value"]}, set(all_comments))


if __name__ == "__main__":
    main()
