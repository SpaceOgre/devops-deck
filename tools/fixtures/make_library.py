"""Writes the Library's answers for fixtures/default (no randomness, so it is the same every run).

What it writes (all invented), under fixtures/default/library/:

- groups.json: the project's five variable groups, newest first: one linked to a Key Vault, one shared with another
  project, a value that is empty, a long one, and secrets, whose values are null as Azure DevOps sends them.
- first.json: the newest group alone, for the reads that only ask whether the groups may be seen.

It also writes the manifest lines that answer with them, between the two "make_library.py" comments of
fixtures/default/manifest.json. make_other_team.py uses the same functions for that team's groups.

Run from the repository root: python tools/fixtures/make_library.py
"""

import json
import shutil
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DEFAULT = ROOT / "fixtures" / "default"
OUT = DEFAULT / "library"
PROJECT = {"id": "5a3c1e00-0000-4000-8000-000000000101", "name": "Sample Project"}
WEB_SHOP = {"id": "5a3c1e00-0000-4000-8000-000000000301", "name": "Web Shop"}
ALEX = {"id": "5a3c1e00-0000-4000-8000-000000000001", "displayName": "Alex Example", "uniqueName": "alex.example@example.test"}
ROBIN = {"id": "5a3c1e00-0000-4000-8000-000000000002", "displayName": "Robin Sample", "uniqueName": "robin.sample@example.test"}
SECRET = object()


def variables(values, vault=False):
    # As Azure DevOps sends them: a secret has no value, and what is not secret does not say so.
    return {name: {"enabled": True, "isSecret": True, "value": None} if vault
            else {"isSecret": True, "value": None} if value is SECRET else {"value": value} for name, value in values.items()}


def group(id_, name, description, who, changed, values, project, others=(), vault=False):
    return {
        "id": id_,
        "type": "AzureKeyVault" if vault else "Vsts",
        "name": name,
        "description": description,
        "isShared": bool(others),
        "createdBy": who, "createdOn": "2026-03-02T09:00:00Z",
        "modifiedBy": who, "modifiedOn": changed,
        "variables": variables(values, vault),
        "variableGroupProjectReferences": [{"projectReference": p, "name": name} for p in (project, *others)],
    }


def listed(groups):
    return {"count": len(groups), "value": groups}


GROUPS = [
    group(18, "orders-api Test", "Settings for the orders API in the test environment", ALEX, "2026-12-14T07:12:00Z", {
        "Api.BaseUrl": "https://orders.test.example.com",
        "Api.TimeoutSeconds": "30",
        "Database.Name": "orders-test",
        "Database.Password": SECRET,
        "Feature.NewCheckout": "true",
        "Log.Level": "Information",
    }, PROJECT),
    group(17, "orders-api Production", "Settings for the orders API in production", ROBIN, "2026-12-11T09:05:00Z", {
        "Api.BaseUrl": "https://orders.example.com",
        "Api.TimeoutSeconds": "10",
        "Api.AllowedOrigins": "https://shop.example.com;https://admin.example.com;https://partners.example.com;https://status.example.com;https://preview.example.com",
        "Database.Name": "orders",
        "Database.Password": SECRET,
        "Database.ReadOnlyPassword": SECRET,
        "Feature.NewCheckout": "false",
        "Feature.Synonyms": "",
        "Log.Level": "Warning",
        "Log.Retention": "30",
        "Search.Index": "orders-v3",
    }, PROJECT),
    group(12, "billing-secrets", "", ROBIN, "2026-10-02T12:00:00Z", dict.fromkeys(
        ["billing-api-key", "billing-db-password", "invoice-signing-key", "ledger-password", "mail-password", "payment-webhook-secret"], SECRET), PROJECT, vault=True),
    group(9, "web Test", "The web shop in the test environment", ALEX, "2026-11-23T08:40:00Z", {
        "Api.BaseUrl": "https://orders.test.example.com",
        "Cdn.Host": "cdn.test.example.com",
        "Feature.NewCheckout": "true",
        "Log.Level": "Debug",
        "Session.Key": SECRET,
        "Site.Name": "Web shop (test)",
        "Theme": "light",
    }, PROJECT),
    group(4, "shared", "Used by every pipeline of the organisation", ROBIN, "2026-09-15T06:30:00Z", {
        "Artifacts.Retention": "30",
        "Company.Name": "Contoso Test",
        "Notify.Channel": "releases",
        "Region": "north",
    }, PROJECT, others=(WEB_SHOP,)),
]


def write(name, value):
    path = OUT / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    return f"library/{name}"


def main():
    shutil.rmtree(OUT, ignore_errors=True)
    path = f"{PROJECT['name']}/_apis/distributedtask/variablegroups"
    answers = [
        {"path": path, "query": "$top=1", "file": write("first.json", listed(GROUPS[:1]))},
        {"path": path, "file": write("groups.json", listed(GROUPS))},
        {"path": "fabrikam-other/Web Shop/_apis/distributedtask/variablegroups", "file": "token/builds.json"},
    ]
    lines = [f"    {{ {json.dumps(a, ensure_ascii=False)[1:-1]} }}," for a in answers]
    manifest = DEFAULT / "manifest.json"
    text = manifest.read_bytes().decode()
    newline = "\r\n" if "\r\n" in text else "\n"
    begin, end = "    // make_library.py writes from here", "    // make_library.py writes to here."
    if begin not in text:
        after_wiki = "    // make_wiki.py writes to here."
        text = text.replace(after_wiki, f"{after_wiki}{newline}{begin}{newline}{end}", 1)
    before, rest = text.split(begin, 1)
    after = rest.split(end, 1)[1]
    note = " (the Library's variable groups; more in its docstring)."
    manifest.write_bytes((before + begin + note + newline + newline.join(lines) + newline + end + after).encode())


if __name__ == "__main__":
    main()
