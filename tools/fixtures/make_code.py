"""Writes the Code page's repositories for fixtures/default (no randomness, so it is the same every run).

What it writes (all invented), under fixtures/default/code/:

- {repository}/{branch}/list-{n}.json: Items - List of each folder, one level: folders ten deep, names with spaces, "#",
  "%" and "å", a submodule.
- {repository}/{branch}/file-{n}.blob: each file's content on that branch: a README with links to files and folders, one
  file of 3 MB (more than the app reads), a binary one, an empty one and one that is a single long line.
- {repository}/refs.json: Refs - List; orders-api has 200 branches.
- found.json: a code search's answer with where the hits are (found-{repository}.json: the same narrowed to one
  repository); refused-404.json: something that is not on the branch.

docs-site has no README, scratch has nothing at all. It also writes the manifest lines that answer with them, between the
two "make_code.py" comments of fixtures/default/manifest.json.

Run from the repository root: python tools/fixtures/make_code.py
"""

import hashlib
import json
import re
import shutil
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DEFAULT = ROOT / "fixtures" / "default"
OUT = DEFAULT / "code"
API = "Sample Project/_apis/git/repositories/"
IDS = {name: f"5a3c1e00-0000-4000-8000-00000000050{n}" for n, name in enumerate(
    ["orders-api", "billing-web", "search-indexer", "docs-site", "scratch"], 1)}

VALIDATOR = """using Orders.Api.Contracts;

namespace Orders.Api.Validation;

/// <summary>Checks an order before it is stored.</summary>
public sealed class OrderValidator(IOrderRules rules, TimeProvider time)
{
    public bool IsValid(string code) => code.Length is > 3 and <= 12 && code.All(char.IsAsciiLetterOrDigit);

    /// <summary>Every problem with the order, in the order its fields are in. An order without problems gives an empty list, which is what the endpoint checks.</summary>
    public IReadOnlyList<string> Problems(OrderRequest order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var problems = new List<string>();
        if (!IsValid(order.Code))
        {
            problems.Add("The code has 4 to 12 letters or digits.");
        }

        if (order.Lines.Count == 0)
        {
            problems.Add("An order has at least one line.");
        }

        foreach (var line in order.Lines)
        {
            if (line.Quantity <= 0)
            {
                problems.Add($"Line {line.Number} has no quantity.");
            }

            if (!rules.IsSold(line.Article, time.GetUtcNow()))
            {
                problems.Add($"{line.Article} is not sold any more.");
            }
        }

        return problems;
    }

    /// <summary>Whether it can be stored as it is.</summary>
    public bool IsValid(OrderRequest order) => Problems(order).Count == 0;
}
"""

EXPORTER = """using System.Globalization;

namespace Orders.Api.Export;

/// <summary>Writes an invoice as one line of the ledger's file.</summary>
public sealed class InvoiceExporter
{
    public string Line(Invoice invoice) =>
        string.Create(CultureInfo.InvariantCulture, $"{invoice.Number};{invoice.Total:0.00};{invoice.Due:yyyy-MM-dd}");
}
"""

README = """# orders-api

Takes orders, checks them and hands them on to billing.

## Start here

- The service is in [src/Orders.Api](src/Orders.Api), its rules in [OrderValidator.cs](src/Orders.Api/Validation/OrderValidator.cs).
- How we work is in [the guide](<docs/Så här gör vi.md>), and what [100 % coverage](docs/C%23%20och%20100%20%25/T%C3%A4ckning.md) means to us.
- [Billing](https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/billing-web) is another repository.
- The [ledger's format](https://ledger.example.com/format) is not ours.

| Folder | What is in it |
|---|---|
| `src` | The service |
| `docs` | Guides |

![The flow of an order](docs/flow.png)

```csharp
var problems = validator.Problems(order);
```

<b>HTML</b> is shown as it is written: <script>alert(1)</script>
"""


DOCKERFILE = """# The service's image: built in one stage, run in a smaller one.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG CONFIGURATION=Release
WORKDIR /src
COPY . .
RUN dotnet publish src/Orders.Api -c $CONFIGURATION -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ENV ASPNETCORE_HTTP_PORTS=8080
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "Orders.Api.dll"]
"""


def big():
    line = '    {{ "id": {0}, "code": "ORDER{0}", "customer": "Sample customer {1}", "total": {2}.50, "currency": "SEK" }}'
    rows = []
    size = 0
    while size < 3 * 1024 * 1024:
        n = 100000 + len(rows)
        rows.append(line.format(n, n % 40, n % 900))
        size += len(rows[-1]) + 2
    return "{\n  \"orders\": [\n" + ",\n".join(rows) + "\n  ]\n}\n"


SERVICE = {
    "README.md": "# Orders.Api\n\nThe service itself. Back to [the repository](/), up to [src](..), or to [its validation](Validation).\n",
    "Program.cs": "var builder = WebApplication.CreateBuilder(args);\nbuilder.Services.AddOrders();\nvar app = builder.Build();\napp.MapOrders();\napp.Run();\n",
    "Orders.Api.csproj": "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n",
    "appsettings.json": "{\n  \"Orders\": { \"MaxLines\": 200 }\n}\n",
    "Validation/OrderValidator.cs": VALIDATOR,
    "Export/InvoiceExporter.cs": EXPORTER,
    "Contracts/V2/Internal/Serialization/Converters/Json/Numbers/DecimalConverter.cs": "namespace Orders.Api.Contracts.V2;\n\npublic sealed class DecimalConverter;\n",
}

# repository: branch: path: text or bytes (None: a submodule)
REPOSITORIES = {
    "orders-api": {
        "main": {
            "README.md": README,
            "CONTRIBUTING.md": "# How to send a change\n\nOne branch, one pull request.\n",
            ".editorconfig": "root = true\n\n[*]\nindent_size = 4\n",
            "orders-api.slnx": "<Solution>\n  <Project Path=\"src/Orders.Api/Orders.Api.csproj\" />\n</Solution>\n",
            **{f"src/Orders.Api/{path}": text for path, text in SERVICE.items()},
            "docs/Så här gör vi.md": "# Så här gör vi\n\nVi läser varandras ändringar samma dag.\n",
            "docs/C# och 100 %/Täckning.md": "# Täckning\n\nHundra procent är inget mål i sig.\n",
            "docs/flow.png": bytes([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13]),
            "data/orders-2026.json": big(),
            "data/empty.txt": "",
            "data/site.min.js": "".join(f"function f{n}(a){{return a+{n}}}" for n in range(400)) + "\n",
            "external/shared-rules": None,
            "Dockerfile": DOCKERFILE,
        },
        "release/2.8": {
            "README.md": "# orders-api\n\nWhat runs now. See [the service](src/Orders.Api) and [the data](data).\n",
            **{f"src/Orders.Api/{path}": SERVICE[path] for path in ["Program.cs", "Orders.Api.csproj", "Export/InvoiceExporter.cs", "Validation/OrderValidator.cs"]},
        },
    },
    "billing-web": {
        "main": {
            "README.md": "# billing-web\n\nThe pages for invoices.\n",
            "package.json": "{\n  \"name\": \"billing-web\",\n  \"private\": true\n}\n",
            "src/app/invoices/invoice-table.ts": "export interface InvoiceRow {\n  number: string;\n  total: number;\n}\n\n"
                                                 "export const invoiceTotal = (rows: InvoiceRow[]) => rows.reduce((sum, row) => sum + row.total, 0);\n",
        },
    },
    "search-indexer": {
        "develop": {
            "README.md": "# search-indexer\n\nKeeps the search index up to date.\n",
            "src/Jobs/InvoiceIndexJob.cs": "namespace Search.Indexer.Jobs;\n\npublic sealed class InvoiceIndexJob;\n",
        },
    },
    "docs-site": {"main": {"index.html": "<!doctype html>\n<title>Docs</title>\n", "pages/start.html": "<h1>Start</h1>\n"}},
    "scratch": {},
}

AREAS = ["orders", "export", "validation", "search", "billing", "ledger", "stock", "reports"]
BRANCHES = {
    "orders-api": ["main", "release/2.7", "release/2.8"] + [f"feature/{AREAS[n % len(AREAS)]}-{4100 + n}" for n in range(196)] + ["feature/å är 100 % klart"],
    "billing-web": ["main", "feature/invoice-table"],
    "search-indexer": ["develop", "main"],
    "docs-site": ["main"],
    "scratch": [],
}


def sha(kind, data):
    return hashlib.sha1(f"{kind} {len(data)}\0".encode() + data).hexdigest()


def write(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    if isinstance(value, bytes):
        path.write_bytes(value)
    else:
        path.write_bytes((json.dumps(value, indent=2, ensure_ascii=False) + "\n").encode())


def query(**named):
    # The manifest's queries are unescaped when they are read.
    return "&".join(f"{name}={value.replace('%', '%25').replace('&', '%26')}" for name, value in named.items())


def listing(files, folder):
    """The folder itself, then what is directly in it, as Items - List has them."""
    children = {}
    for path, content in files.items():
        full = "/" + path
        if full.startswith(folder.rstrip("/") + "/"):
            rest = full[len(folder.rstrip("/")) + 1:]
            name = rest.split("/")[0]
            children[name] = (False, content) if "/" not in rest else (True, None)
    items = [{"objectId": sha("tree", folder.encode()), "gitObjectType": "tree", "path": folder, "isFolder": True}]
    for name, (is_folder, content) in sorted(children.items()):
        path = folder.rstrip("/") + "/" + name
        kind = "tree" if is_folder else "commit" if content is None else "blob"
        item = {"objectId": sha("tree", path.encode()) if content is None else sha("blob", content), "gitObjectType": kind, "path": path}
        items.append(item | ({"isFolder": True} if is_folder else {}))
    return {"count": len(items), "value": items}


def main():
    shutil.rmtree(OUT, ignore_errors=True)
    lines = []

    def answer(path, file, **more):
        lines.append("    " + json.dumps({**{k: v for k, v in more.items() if k in ("method", "host")}, "path": path,
                                          **{k: v for k, v in more.items() if k in ("query", "body")}, "file": file,
                                          **{k: v for k, v in more.items() if k == "status"}}, ensure_ascii=False)
                     .replace("{", "{ ", 1)[:-1] + " },")

    write(OUT / "refused-404.json", {"message": "It is not on this branch.", "typeKey": "GitItemNotFoundException"})
    for repository, branches in REPOSITORIES.items():
        items = f"{API}{IDS[repository]}/items"
        answer(items, "code/refused-404.json", status=404)
        for branch, written in branches.items():
            files = {path: text.encode() if isinstance(text, str) else text for path, text in written.items()}
            place = f"code/{repository}/{branch.replace('/', '-')}"
            folders = {"/"} | {"/" + "/".join(path.split("/")[:n]) for path in files for n in range(1, path.count("/") + 1)}
            version = {"versionDescriptor.version": branch, "versionDescriptor.versionType": "branch"}
            for n, folder in enumerate(sorted(folders), 1):
                write(DEFAULT / place / f"list-{n:02}.json", listing(files, folder))
                answer(items, f"{place}/list-{n:02}.json", query=query(scopePath=folder, **version))
            for n, (path, data) in enumerate(files.items(), 1):
                if data is None:
                    continue
                file = f"{place}/file-{n:02}.blob"
                write(DEFAULT / file, data)
                answer(items, file, query=query(path="/" + path, **version))
                if path.endswith("README.md"):
                    answer(f"{API}{IDS[repository]}/blobs/{sha('blob', data)}", file)
                if path.endswith(("OrderValidator.cs", "Så här gör vi.md", "Täckning.md")):
                    # A link may lead to a file: its path as a folder gives that file alone.
                    alone = f"{place}/alone-{n:02}.json"
                    write(DEFAULT / alone, {"count": 1, "value": [{"objectId": sha("blob", data), "gitObjectType": "blob", "path": "/" + path}]})
                    answer(items, alone, query=query(scopePath="/" + path, **version))
        refs = [{"name": f"refs/heads/{branch}", "objectId": sha("commit", branch.encode())} for branch in sorted(BRANCHES[repository])]
        write(OUT / repository / "refs.json", {"count": len(refs), "value": refs})
        answer(f"{API}{IDS[repository]}/refs", f"code/{repository}/refs.json", query="filter=heads/")

    def hit(repository, branch, path, word, count, with_line):
        text = REPOSITORIES[repository][branch][path]
        places = [m.start() for m in re.finditer(word, text)][:count]
        matches = [{"charOffset": at, "length": len(word), "type": ""}
                   | ({"line": text.count("\n", 0, at) + 1, "codeSnippet": text.split("\n")[text.count("\n", 0, at)] + "\n"} if with_line else {})
                   for at in places]
        return {"fileName": path.split("/")[-1], "path": "/" + path, "matches": {"content": matches, "fileName": []},
                "repository": {"name": repository, "id": IDS[repository], "type": "git"},
                "versions": [{"branchName": branch, "changeId": "1" * 40}]}

    # The first as an answer with the line in it, the second on another branch and with only what is documented, the third without a place at all.
    validator = "src/Orders.Api/Validation/OrderValidator.cs"
    second = hit("orders-api", "release/2.8", validator, "IsValid", 3, False)
    second["matches"]["content"] = second["matches"]["content"][2:]
    third = hit("billing-web", "main", "src/app/invoices/invoice-table.ts", "IsValid", 0, False)
    write(OUT / "found.json", {"count": 3, "infoCode": 0, "results": [hit("orders-api", "main", validator, "IsValid", 3, True), second, third]})
    answer("Sample Project/_apis/search/codesearchresults", "code/found.json", method="POST", host="almsearch.dev.azure.com",
           body=["\"searchText\":\"IsValid\""])

    # The search in one repository has its name as a filter, and answers that repository's hits alone.
    for repository, hits in [("orders-api", [hit("orders-api", "main", validator, "IsValid", 3, True), second]), ("billing-web", [third])]:
        write(OUT / f"found-{repository}.json", {"count": len(hits), "infoCode": 0, "results": hits})
        answer("Sample Project/_apis/search/codesearchresults", f"code/found-{repository}.json", method="POST", host="almsearch.dev.azure.com",
               body=["\"searchText\":\"IsValid\"", f"\"Repository\":[\"{repository}\"]"])

    manifest = DEFAULT / "manifest.json"
    text = manifest.read_bytes().decode()
    newline = "\r\n" if "\r\n" in text else "\n"
    begin, end = "    // make_code.py writes from here", "    // make_code.py writes to here."
    before, rest = text.split(begin, 1)
    after = rest.split(end, 1)[1]
    note = " (the phone's Code page: folders, files, branches and a code search; more in its docstring)."
    manifest.write_bytes((before + begin + note + newline + newline.join(lines) + newline + end + after).encode())


if __name__ == "__main__":
    main()
