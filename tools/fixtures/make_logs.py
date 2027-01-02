"""Writes the job logs of fixtures/default: the steps of runs 9117, 9120 and 9146, their logs and run YAML.

What it writes (all invented; nothing is copied from a real pipeline):

- The steps (timeline records of type Task) of every job of run 9117 (search-indexer CI, failed in Integration tests)
  and run 9120 (orders-api CI, running in Test), each with its log id and its start and finish times, in
  pipelines/timeline-9117.json and timeline-9120.json. The records the timelines already had keep their ids, names,
  states and issues; records this script added before are replaced.
- One log per log id in pipelines/joblogs/{build}-{log}.txt, in Azure DevOps's format: a UTC time with seven decimals,
  a space, then the line, with ##[section], ##[group] / ##[endgroup], ##[command], ##[warning] and ##[error] lines and
  ANSI colour codes in test output.
- Run 9117's "Indexer tests" job: its "Run tests" step writes a long log, 50,000 lines generated from a fixed seed, for
  --timing-probe (see docs/agents/run-logs-and-tests.md, "Job logs").
- Run 9117's "Search API tests" job has a "Publish test results" step that was skipped and has no log.
- Run 9146 (docs-site CI, a pipeline whose YAML has no stages, so its one stage is Azure DevOps' implicit __default):
  its "Build site" job succeeded and its "Check links" job failed at "Check links" (one broken link), in
  pipelines/timeline-9146.json, whose stage, phase and job records are written by hand.
- The run's YAML after templates (log 1) of runs 9117, 9120, 9124, 9125, 9130, 9200 and 9210, and for 9121 one that does not
  fit its stages (see "Which stage waits for which" in pipelines.md).
- Run 9200 (orders-api Release, seven stages, served by id only): pipelines/runs-9200.json and timeline-9200.json.
- Run 9210 (orders-api Deploy of v2.8.0, the same seven stages, failed in its smoke tests, served by id only), likewise.
- The manifest lines that answer Builds - Get Build Log for each of them (between the markers below).

The output is the same on every run. Run from the repository root:

    python tools/fixtures/make_logs.py
"""

import json
import random
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
FIXTURES = ROOT / "fixtures" / "default"
PIPELINES = FIXTURES / "pipelines"
LOGS = PIPELINES / "joblogs"
MANIFEST = FIXTURES / "manifest.json"
PROJECT = "Sample Project"

BEGIN = "    // Job logs (written by tools/fixtures/make_logs.py): Builds - Get Build Log for each step's log id."
END = "    // End of the job logs."

ADDED = "5a3c1e00-0000-4000-8000-0000000f"  # ids of the records this script adds
LONG_LINES = 50_000

ESC = "\x1b"
GREEN = ESC + "[32m"
RED = ESC + "[31m"
YELLOW = ESC + "[33m"
BOLD = ESC + "[1m"
RESET = ESC + "[0m"


def iso(t):
    return t.strftime("%Y-%m-%dT%H:%M:%S.") + f"{t.microsecond:06d}0Z"


def stamp(t):
    return t.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


class Log:
    """Lines of one log, each with a time that moves on a little per line."""

    def __init__(self, start, step_seconds=0.05):
        self.t = start
        self.step = step_seconds
        self.lines = []

    def add(self, text="", seconds=None):
        self.t += timedelta(seconds=self.step if seconds is None else seconds)
        self.lines.append(f"{iso(self.t)} {text}")

    def text(self):
        return "\n".join(self.lines) + "\n"


def job_header(log, job, agent="Hosted Agent"):
    log.add("##[section]Starting: Initialize job")
    log.add(f"Agent name: '{agent} 3'")
    log.add("Agent machine name: 'sample-agent-03'")
    log.add("Current agent version: '4.250.1'")
    log.add("##[group]Operating System")
    log.add("Ubuntu")
    log.add("24.04.1")
    log.add("LTS")
    log.add("##[endgroup]")
    log.add("##[group]Runner Image")
    log.add("Image: ubuntu-24.04")
    log.add("Version: 20261208.1.0")
    log.add("##[endgroup]")
    log.add(f"Job preparation parameters: '{job}'")
    log.add("Downloading task: DotNetCoreCLI (2.250.0)")
    log.add("Downloading task: PublishTestResults (2.250.0)")
    log.add("##[section]Finishing: Initialize job")


def checkout(log, repo):
    log.add("##[section]Starting: Checkout " + repo + "@main to s")
    log.add("##[group]Run git fetch")
    log.add("##[command]git init \"/home/vsts/work/1/s\"")
    log.add("Initialized empty Git repository in /home/vsts/work/1/s/.git/")
    log.add(f"##[command]git remote add origin https://dev.azure.com/sample-org/{PROJECT.replace(' ', '%20')}/_git/{repo}")
    log.add("##[command]git -c http.extraheader=\"AUTHORIZATION: bearer ***\" fetch --force --tags --prune --no-recurse-submodules --depth=1 origin")
    log.add("remote: Azure Repos")
    log.add("remote: Found 412 objects to send. (12 ms)")
    log.add("Receiving objects: 100% (412/412), 1.21 MiB | 9.80 MiB/s, done.")
    log.add("##[endgroup]")
    log.add("##[command]git checkout --progress --force refs/remotes/origin/main")
    log.add("HEAD is now at 3f9a2c1 Keep the synonym table in memory")
    log.add("##[section]Finishing: Checkout " + repo + "@main to s")


def restore(log, projects):
    log.add("##[section]Starting: Restore")
    log.add("##[command]/usr/bin/dotnet restore --configfile nuget.config")
    for p in projects:
        log.add(f"  Determining projects to restore...")
        log.add(f"  Restored /home/vsts/work/1/s/src/{p}/{p}.csproj (in 1.42 sec).", seconds=1.4)
    log.add(f"##[warning]NU1603: Sample.Text.Stemming 2.1.0 depends on Sample.Text (>= 1.4.0) but Sample.Text 1.4.0 was not found. Sample.Text 1.4.1 was resolved instead.")
    log.add("##[section]Finishing: Restore")


def build(log, projects):
    log.add("##[section]Starting: Build")
    log.add("##[command]/usr/bin/dotnet build --configuration Release --no-restore")
    log.add("MSBuild version 18.0.0+invented for .NET")
    for p in projects:
        log.add(f"  {p} -> /home/vsts/work/1/s/src/{p}/bin/Release/net11.0/{p}.dll", seconds=3)
    log.add("")
    log.add("Build succeeded.")
    log.add("    0 Warning(s)")
    log.add("    0 Error(s)")
    log.add("")
    log.add("Time Elapsed 00:00:41.07")
    log.add("##[section]Finishing: Build")


def finalize(log):
    log.add("##[section]Starting: Finalize Job")
    log.add("Cleaning up task key")
    log.add("Start cleaning up orphan processes.")
    log.add("##[section]Finishing: Finalize Job")


def test_run(log, project, tests, failures=(), cut_short=False):
    """A test step's output: dotnet test with passed (green) and failed (red) tests in ANSI colours."""
    log.add("##[section]Starting: Run tests")
    log.add("==============================================================================")
    log.add("Task         : .NET Core")
    log.add("Description  : Build, test, package, or publish a dotnet application")
    log.add("==============================================================================")
    log.add(f"##[command]/usr/bin/dotnet test tests/{project}/{project}.csproj --configuration Release --no-build --logger trx")
    log.add(f"{BOLD}Test run for /home/vsts/work/1/s/tests/{project}/bin/Release/net11.0/{project}.dll (.NETCoreApp,Version=v11.0){RESET}")
    log.add("A total of 1 test files matched the specified pattern.")
    failed = 0
    for cls, names in tests:
        log.add(f"##[group]{cls}")
        for name in names:
            if (cls, name) in failures:
                failed += 1
                message = failures[(cls, name)]
                log.add(f"  {RED}Failed{RESET} {cls}.{name} [212 ms]", seconds=0.2)
                log.add("  Error Message:")
                log.add(f"   {message}")
                log.add("  Stack Trace:")
                log.add(f"     at Sample.Search.Tests.{cls}.{name}() in /home/vsts/work/1/s/tests/{project}/{cls}.cs:line 48")
                log.add(f"##[error]{cls}.{name}: {message}")
            else:
                log.add(f"  {GREEN}Passed{RESET} {cls}.{name} [8 ms]", seconds=0.01)
        if cut_short and cls == tests[-1][0]:
            # Still running: the last group is not closed yet, and a test is under way.
            log.add(f"  Running {cls}.Refunds_partly_shipped_order ...")
            return failed
        log.add("##[endgroup]")
    total = sum(len(n) for _, n in tests)
    if failed:
        log.add(f"{RED}Failed!{RESET} - Failed: {failed:>5}, Passed: {total - failed:>5}, Skipped: 0, Total: {total:>5}")
        log.add("##[error]Process 'dotnet' exited with code 1.")
        log.add("##[section]Finishing: Run tests")
    else:
        log.add(f"{GREEN}Passed!{RESET} - Failed:     0, Passed: {total:>5}, Skipped: 0, Total: {total:>5}")
        log.add("##[section]Finishing: Run tests")
    return failed


SEARCH_TESTS = [
    ("SynonymSearchTests", ["Finds_sofa_for_sofa", "Finds_couch_for_sofa", "Ranks_exact_match_first", "Ignores_case"]),
    ("QueryParserTests", ["Parses_quoted_phrase", "Parses_prefix", "Rejects_empty_query", "Keeps_diacritics"]),
    ("PagingTests", ["First_page_has_20_hits", "Last_page_is_short", "Out_of_range_page_is_empty"]),
]
SEARCH_FAILURES = {("SynonymSearchTests", "Finds_couch_for_sofa"): "expected 3 results, got 0."}

CONTRACT_TESTS = [("ContractTests", ["Search_response_matches_schema", "Suggest_response_matches_schema", "Errors_carry_a_type_key"])]
BUILD_TESTS = [("TokenizerTests", ["Splits_on_whitespace", "Keeps_hyphenated_words", "Drops_punctuation"]),
               ("StemmerTests", ["Stems_plurals", "Keeps_short_words"])]
ORDERS_TESTS = [("OrderTotalsTests", ["Adds_line_totals", "Applies_discount", "Rounds_half_even"]),
                ("ReceiptTests", ["Prints_vat_lines", "Prints_currency_code"])]


def long_indexer_log(start):
    """The 50,000-line log of 9117's Indexer tests: many test classes, then the job's timeout."""
    rng = random.Random(9117)
    log = Log(start, step_seconds=0.012)
    log.add("##[section]Starting: Run tests")
    log.add("##[command]/usr/bin/dotnet test tests/Indexer.Tests/Indexer.Tests.csproj --configuration Release --no-build --logger \"console;verbosity=detailed\"")
    log.add(f"{BOLD}Test run for /home/vsts/work/1/s/tests/Indexer.Tests/bin/Release/net11.0/Indexer.Tests.dll (.NETCoreApp,Version=v11.0){RESET}")
    words = ["Shard", "Segment", "Merge", "Posting", "Term", "Field", "Analyzer", "Snapshot", "Commit", "Replica", "Cursor", "Batch"]
    verbs = ["Writes", "Reads", "Merges", "Skips", "Keeps", "Drops", "Flushes", "Rebuilds", "Counts", "Orders"]
    nouns = ["empty_segment", "deleted_documents", "two_shards", "a_long_term", "unicode_fields", "the_last_batch", "duplicate_ids", "a_cold_start"]
    warned = 0
    while len(log.lines) < LONG_LINES - 40:
        cls = f"{rng.choice(words)}{rng.choice(words)}Tests"
        log.add(f"##[group]{cls}")
        for _ in range(rng.randint(20, 60)):
            name = f"{rng.choice(verbs)}_{rng.choice(nouns)}_{rng.randint(1, 999)}"
            ms = rng.randint(1, 400)
            log.add(f"  {GREEN}Passed{RESET} {cls}.{name} [{ms} ms]")
            if rng.random() < 0.15:
                log.add(f"    Standard Output Messages:")
                log.add(f"     indexed {rng.randint(10, 50000)} documents into {rng.randint(1, 8)} segments in {ms} ms")
            if rng.random() < 0.004 and warned < 40:
                warned += 1
                log.add(f"##[warning]{cls}.{name} took {ms * 20} ms, over the 5000 ms budget.")
        log.add("##[endgroup]")
        if rng.random() < 0.02:
            # A long line (a dumped document), to check horizontal scrolling and the per-line cap.
            log.add("    document: " + " ".join(f"term{rng.randint(0, 99999)}" for _ in range(rng.randint(200, 900))))
    log.add("##[group]ShardRecoveryTests")
    log.add(f"  {GREEN}Passed{RESET} ShardRecoveryTests.Recovers_after_restart [118 ms]")
    log.add("  Running ShardRecoveryTests.Recovers_from_a_torn_write ...")
    for i in range(30):
        log.add(f"    waiting for replica 2 to catch up ({i + 1}/30)", seconds=20)
    log.add("##[endgroup]")
    log.add("##[error]The job running on agent Hosted Agent 3 ran longer than the maximum time of 20 minutes.")
    log.add("##[error]The operation was canceled.")
    log.add("##[section]Finishing: Run tests")
    return log


def task_record(build, rid, parent, name, order, state, result, start, finish, log_id, errors=0, warnings=0, issues=None):
    rec = {
        "id": rid,
        "parentId": parent,
        "type": "Task",
        "name": name,
        "identifier": None,
        "order": order,
        "state": state,
        "result": result,
        "startTime": stamp(start) if start else None,
        "finishTime": stamp(finish) if finish else None,
        "attempt": 1,
        "errorCount": errors,
        "warningCount": warnings,
        "issues": issues or [],
    }
    if log_id is not None:
        rec["log"] = {"id": log_id, "type": "Container", "url": f"https://dev.azure.com/sample-org/5a3c1e00-0000-4000-8000-000000000101/_apis/build/builds/{build}/logs/{log_id}"}
    return rec


def load(path):
    raw = path.read_bytes().decode("utf-8")
    return json.loads(raw), ("\r\n" in raw)


def save(path, data, crlf):
    text = json.dumps(data, indent=2, ensure_ascii=False) + "\n"
    if crlf:
        text = text.replace("\n", "\r\n")
    path.write_bytes(text.encode("utf-8"))


class Timeline:
    def __init__(self, build):
        self.build = build
        self.path = PIPELINES / f"timeline-{build}.json"
        self.data, self.crlf = load(self.path)
        # The steps this script added before (run 9141's stages and jobs also have ids with ADDED's prefix: keep them).
        self.data["records"] = [r for r in self.data["records"] if not (r["id"].startswith(ADDED) and r["type"] == "Task")]
        self.by_id = {r["id"][-4:]: r for r in self.data["records"]}
        self.logs = {}
        self.next = 1

    def new_id(self):
        rid = f"{ADDED}{self.build % 100:02d}{self.next:02d}"
        self.next += 1
        return rid

    def job(self, key, start, finish, log_id):
        rec = self.by_id[key]
        rec["startTime"] = stamp(start)
        rec["finishTime"] = stamp(finish) if finish else None
        rec["log"] = {"id": log_id, "type": "Container", "url": f"https://dev.azure.com/sample-org/5a3c1e00-0000-4000-8000-000000000101/_apis/build/builds/{self.build}/logs/{log_id}"}
        return rec

    def step(self, job_key, name, order, state, result, log, log_id, existing=None):
        """A step: the existing record (key) given times and a log, or a new one. `log` is a Log (or None: no log)."""
        start = datetime.fromisoformat(log.lines[0][:26] + "+00:00") if log else None
        finish = log.t if log and state == "completed" else None
        if existing:
            rec = self.by_id[existing]
            rec["order"] = order
            rec["startTime"] = stamp(start) if start else None
            rec["finishTime"] = stamp(finish) if finish else None
            if log_id is not None:
                rec["log"] = {"id": log_id, "type": "Container", "url": f"https://dev.azure.com/sample-org/5a3c1e00-0000-4000-8000-000000000101/_apis/build/builds/{self.build}/logs/{log_id}"}
        else:
            rec = task_record(self.build, self.new_id(), self.by_id[job_key]["id"], name, order, state, result, start, finish, log_id)
            self.data["records"].append(rec)
        if log is not None and log_id is not None:
            self.logs[log_id] = log.text()
        return rec

    def save(self):
        save(self.path, self.data, self.crlf)


def steps(timeline, job_key, start, plan):
    """plan: list of (name, state, result, writer or None, log id or None, existing key or None). Returns the end time."""
    t = start
    for order, (name, state, result, writer, log_id, existing) in enumerate(plan, start=1):
        log = writer(t) if writer is not None else None
        timeline.step(job_key, name, order, state, result, log, log_id, existing)
        if log is not None:
            t = log.t + timedelta(seconds=1)
    return t


def simple(fn, *args):
    def write(start):
        log = Log(start)
        fn(log, *args)
        return log
    return write


def tests_writer(project, tests, failures=None, cut_short=False):
    def write(start):
        log = Log(start, step_seconds=0.2)
        test_run(log, project, tests, failures or {}, cut_short)
        return log
    return write


def make_9117():
    tl = Timeline(9117)
    projects = ["Search.Core", "Search.Api", "Search.Indexer"]
    # Build stage, Build job (succeeded).
    t = datetime(2026, 12, 14, 8, 6, 20, tzinfo=timezone.utc)
    end = steps(tl, "0013", t, [
        ("Initialize job", "completed", "succeeded", simple(job_header, "Build"), 2, None),
        ("Checkout search-indexer@main to s", "completed", "succeeded", simple(checkout, "search-indexer"), 3, None),
        ("Restore", "completed", "succeeded", simple(restore, projects), 4, None),
        ("Build", "completed", "succeeded", simple(build, projects), 5, None),
        ("Run tests", "completed", "succeeded", tests_writer("Search.Core.Tests", BUILD_TESTS), 6, "0014"),
        ("Finalize Job", "completed", "succeeded", simple(finalize), 7, None),
    ])
    tl.job("0013", t, end, 9)
    tl.logs[9] = job_log(t, end, "Build")

    # Integration tests: Search API tests (failed at Run tests; Publish test results skipped, no log).
    t = datetime(2026, 12, 14, 8, 10, 5, tzinfo=timezone.utc)
    end = steps(tl, "0017", t, [
        ("Initialize job", "completed", "succeeded", simple(job_header, "Search API tests"), 11, None),
        ("Checkout search-indexer@main to s", "completed", "succeeded", simple(checkout, "search-indexer"), 12, None),
        ("Start the test services", "completed", "succeeded", simple(services), 13, None),
        ("Run tests", "completed", "failed", tests_writer("Search.Api.Tests", SEARCH_TESTS, SEARCH_FAILURES), 14, "0018"),
        ("Publish test results", "completed", "skipped", None, None, None),
        ("Finalize Job", "completed", "succeeded", simple(finalize), 15, None),
    ])
    tl.job("0017", t, end, 10)
    tl.logs[10] = job_log(t, end, "Search API tests")

    # Integration tests: Indexer tests (timed out in Run tests, the 50,000-line log).
    t = datetime(2026, 12, 14, 8, 10, 7, tzinfo=timezone.utc)
    end = steps(tl, "0019", t, [
        ("Initialize job", "completed", "succeeded", simple(job_header, "Indexer tests"), 21, None),
        ("Checkout search-indexer@main to s", "completed", "succeeded", simple(checkout, "search-indexer"), 22, None),
        ("Run tests", "completed", "failed", long_indexer_log, 23, "001a"),
        ("Finalize Job", "completed", "succeeded", simple(finalize), 24, None),
    ])
    tl.job("0019", t, end, 20)
    tl.logs[20] = job_log(t, end, "Indexer tests")

    # Integration tests: Contract tests (succeeded).
    t = datetime(2026, 12, 14, 8, 10, 9, tzinfo=timezone.utc)
    end = steps(tl, "001b", t, [
        ("Initialize job", "completed", "succeeded", simple(job_header, "Contract tests"), 31, None),
        ("Run tests", "completed", "succeeded", tests_writer("Search.Contract.Tests", CONTRACT_TESTS), 32, "001c"),
        ("Finalize Job", "completed", "succeeded", simple(finalize), 33, None),
    ])
    tl.job("001b", t, end, 30)
    tl.logs[30] = job_log(t, end, "Contract tests")
    tl.save()
    return tl


def make_9120():
    tl = Timeline(9120)
    projects = ["Orders.Core", "Orders.Api"]
    t = datetime(2026, 12, 14, 9, 13, 15, tzinfo=timezone.utc)
    end = steps(tl, "0003", t, [
        ("Initialize job", "completed", "succeeded", simple(job_header, "Build"), 2, None),
        ("Checkout orders-api@main to s", "completed", "succeeded", simple(checkout, "orders-api"), 3, None),
        ("Restore", "completed", "succeeded", simple(restore, projects), 4, None),
        ("Build", "completed", "succeeded", simple(build, projects), 5, None),
        ("Run tests", "completed", "succeeded", tests_writer("Orders.Core.Tests", ORDERS_TESTS), 6, "0004"),
        ("Finalize Job", "completed", "succeeded", simple(finalize), 7, None),
    ])
    tl.job("0003", t, end, 9)
    tl.logs[9] = job_log(t, end, "Build")

    # Test stage, Unit tests job: running in Run tests (its log so far), Publish test results not started (no log).
    t = datetime(2026, 12, 14, 9, 22, 40, tzinfo=timezone.utc)
    steps(tl, "0007", t, [
        ("Initialize job", "completed", "succeeded", simple(job_header, "Unit tests"), 11, None),
        ("Checkout orders-api@main to s", "completed", "succeeded", simple(checkout, "orders-api"), 12, None),
        ("Run tests", "inProgress", None, tests_writer("Orders.Api.Tests", ORDERS_TESTS + [("RefundTests", ["Refunds_whole_order", "Refunds_one_line"])], None, True), 13, "0008"),
        ("Publish test results", "pending", None, None, None, None),
        ("Finalize Job", "pending", None, None, None, None),
    ])
    tl.job("0007", t, None, 10)
    tl.logs[10] = job_log(t, None, "Unit tests")
    tl.save()
    return tl


def make_9141():
    """Run 9141 (orders-api PR, running): Build and test is running in Build and test, a step that has written no log yet.

    Azure DevOps documents that a step's whole output is uploaded as its log at the end of the step, so a running step's
    timeline record has no log reference: the case the job log's line for a running step is for. The job's own log is
    also only uploaded when it finishes, so the job record has none either.
    """
    tl = Timeline(9141)
    t = datetime(2026, 12, 14, 9, 21, 12, tzinfo=timezone.utc)
    end = steps(tl, "4112", t, [
        ("Initialize job", "completed", "succeeded", simple(job_header, "Build and test"), 2, None),
        ("Checkout orders-api@refs/pull/4822/merge to s", "completed", "succeeded", simple(checkout, "orders-api"), 3, None),
    ])
    running = task_record(tl.build, tl.new_id(), tl.by_id["4112"]["id"], "Build and test", 3, "inProgress", None, end, None, None)
    tl.data["records"].append(running)
    for order, name in enumerate(["Publish test results", "Finalize Job"], start=4):
        tl.data["records"].append(task_record(tl.build, tl.new_id(), tl.by_id["4112"]["id"], name, order, "pending", None, None, None, None))
    job = tl.by_id["4112"]
    job["startTime"] = stamp(t)
    job["finishTime"] = None
    job.pop("log", None)
    tl.save()
    return tl


def site_build(log):
    log.add("##[section]Starting: Build site")
    log.add("##[command]npx docs-builder build --out site")
    for page in ["index", "setup/install", "setup/configure", "reference/api", "reference/errors"]:
        log.add(f"Rendered docs/{page}.md", seconds=0.4)
    log.add(f"{GREEN}Built 5 pages in 2.1 s{RESET}")
    log.add("##[section]Finishing: Build site")


def link_check(log):
    log.add("##[section]Starting: Check links")
    log.add("##[command]npx docs-links check docs --relative-only")
    for page in ["index", "setup/configure", "reference/api", "reference/errors"]:
        log.add(f"{GREEN}ok{RESET}   docs/{page}.md", seconds=0.3)
    log.add(f"{RED}fail{RESET} docs/setup/install.md")
    log.add("##[error]docs/setup/install.md(42): broken link to ../reference/cli-options.md (the file does not exist).")
    log.add("1 broken link in 5 pages.")
    log.add("##[error]Bash exited with code '1'.")
    log.add("##[section]Finishing: Check links")


def make_9146():
    tl = Timeline(9146)
    t = datetime(2026, 12, 12, 16, 0, 45, tzinfo=timezone.utc)
    end = steps(tl, "4602", t, [
        ("Initialize job", "completed", "succeeded", simple(job_header, "Build site"), 2, None),
        ("Checkout docs-site@main to s", "completed", "succeeded", simple(checkout, "docs-site"), 3, None),
        ("Build site", "completed", "succeeded", simple(site_build), 4, None),
        ("Finalize Job", "completed", "succeeded", simple(finalize), 5, None),
    ])
    tl.job("4602", t, end, 9)
    tl.logs[9] = job_log(t, end, "Build site")

    t = datetime(2026, 12, 12, 16, 0, 46, tzinfo=timezone.utc)
    end = steps(tl, "4604", t, [
        ("Initialize job", "completed", "succeeded", simple(job_header, "Check links"), 11, None),
        ("Checkout docs-site@main to s", "completed", "succeeded", simple(checkout, "docs-site"), 12, None),
        ("Check links", "completed", "failed", simple(link_check), 13, None),
        ("Finalize Job", "completed", "skipped", None, None, None),
    ])
    tl.job("4604", t, end, 10)
    tl.logs[10] = job_log(t, end, "Check links")
    tl.save()
    return tl


SEVEN = [
    ("tag_run", "Tag run", "completed", "succeeded", "09:00:00", "09:00:09", 2),
    ("build_api", "Build API", "completed", "succeeded", "09:00:12", "09:03:36", 2),
    ("build_web", "Build web", "completed", "succeeded", "09:00:12", "09:03:03", 2),
    ("deploy_test", "Deploy to Test", "completed", "succeeded", "09:03:40", "09:06:23", 2),
    ("smoke_tests", "Smoke tests", "inProgress", None, "09:06:30", None, 1),
    ("deploy_demo", "Deploy to Demo", "completed", "succeeded", "09:06:30", "09:09:48", 2),
    ("deploy_prod", "Deploy to Prod", "pending", None, None, None, 0),
]


# Run 9210: the same stages, finished. One of the two smoke test jobs failed, so Prod never started.
FAILED_JOB = ("smoke_tests", 1)
SEVEN_FAILED = [
    *[stage for stage in SEVEN if stage[0] not in ("smoke_tests", "deploy_prod")],
    ("smoke_tests", "Smoke tests", "completed", "failed", "09:06:30", "09:10:42", 2),
    ("deploy_prod", "Deploy to Prod", "completed", "skipped", None, None, 0),
]


def write_timeline(run, stages):
    records = []
    at = lambda clock: None if clock is None else f"2026-12-14T{clock}Z"
    names = [stage[0] for stage in SEVEN]
    for ref, name, state, result, start, finish, jobs in sorted(stages, key=lambda s: names.index(s[0])):
        order = names.index(ref) + 1
        stage = f"5a3c1e00-0000-4000-8000-0000{run}{order:04d}"
        phase = f"5a3c1e00-0000-4000-8000-0000{run}{order:02d}50"
        common = {"attempt": 1, "errorCount": 0, "issues": []}
        records.append({"id": stage, "parentId": None, "type": "Stage", "name": name, "identifier": ref, "order": order,
                        "state": state, "result": result, "startTime": at(start), "finishTime": at(finish), **common})
        for number in range(1, jobs + 1):
            job_phase = f"{phase[:-1]}{number}"
            job_name = f"{name} job {number}"
            job_result = "succeeded" if result == "failed" and (ref, number) != FAILED_JOB else result
            records.append({"id": job_phase, "parentId": stage, "type": "Phase", "name": job_name, "identifier": f"{ref}.j{number}",
                            "order": number, "state": state, "result": job_result, **common})
            records.append({"id": f"{phase[:-2]}6{number}", "parentId": job_phase, "type": "Job", "name": job_name,
                            "identifier": f"{ref}.j{number}.__default", "order": number, "state": state, "result": job_result,
                            "startTime": at(start), "finishTime": at(finish), **common})
    (PIPELINES / f"timeline-{run}.json").write_text(json.dumps({"records": records}, indent=2) + "\n", encoding="utf-8", newline="\n")


def make_9210():
    """Run 9210 (orders-api Deploy of v2.8.0, failed in its smoke tests): what rerunning one stage is shown with."""
    write_timeline(9210, SEVEN_FAILED)
    build = json.loads((PIPELINES / "runs-9200.json").read_text(encoding="utf-8"))["value"][0]
    build.update({
        "id": 9210, "status": "completed", "result": "failed", "finishTime": "2026-12-14T09:10:45Z",
        "lastChangedDate": "2026-12-14T09:10:45Z", "reason": "manual", "sourceBranch": "refs/tags/v2.8.0",
        "definition": {"id": 51, "name": "orders-api Deploy", "path": "\\Deploy"}, "tags": ["Test", "Demo", "Prod"],
        "templateParameters": {"environment": "Release", "deployApi": "true", "deployWeb": "true", "includeDocs": "false"},
    })
    build.pop("triggerInfo")
    build["_links"]["web"]["href"] = build["_links"]["web"]["href"].replace("9200", "9210")
    (PIPELINES / "run-9210.json").write_text(json.dumps(build, indent=2) + "\n", encoding="utf-8", newline="\n")
    (PIPELINES / "runs-9210.json").write_text(json.dumps({"count": 1, "value": [build]}, indent=2) + "\n", encoding="utf-8", newline="\n")


def make_9200():
    """Run 9200 (orders-api Release, running): seven stages with a fan in, a fan out and another fan in."""
    write_timeline(9200, SEVEN)
    build = json.loads((PIPELINES / "runs-9120.json").read_text(encoding="utf-8-sig"))["value"][0]
    build.update({
        "id": 9200, "buildNumber": "release-20261214.3", "status": "inProgress",
        "queueTime": "2026-12-14T08:59:50Z", "startTime": "2026-12-14T09:00:00Z", "sourceBranch": "refs/heads/main",
        "definition": {"id": 47, "name": "orders-api Release", "path": "\\Services"},
        "triggerInfo": {"ci.message": "Release the order client"},
    })
    build["_links"]["web"]["href"] = build["_links"]["web"]["href"].replace("9120", "9200")
    (PIPELINES / "runs-9200.json").write_text(json.dumps({"count": 1, "value": [build]}, indent=2) + "\n", encoding="utf-8", newline="\n")


def services(log):
    log.add("##[section]Starting: Start the test services")
    log.add("##[command]docker compose -f tests/services.yml up -d --wait")
    log.add(f" {GREEN}✔{RESET} Container search-store  Healthy", seconds=6)
    log.add(f" {GREEN}✔{RESET} Container search-queue  Healthy", seconds=2)
    log.add("##[warning]The image sample/search-store:9.1 is older than 30 days; pull a newer one.")
    log.add("##[section]Finishing: Start the test services")


def job_log(start, end, job):
    log = Log(start)
    log.add(f"##[section]Starting: {job}")
    log.add("Pool: Azure Pipelines")
    log.add("Image: ubuntu-24.04")
    if end:
        log.add(f"##[section]Finishing: {job}", seconds=(end - log.t).total_seconds())
    return log.text()


# The run's YAML after templates, which Azure DevOps keeps as log 1: per run, each stage's ref name, what it names in
# dependsOn (None: no dependsOn, so it waits for the one before it) and its display name.
STAGE_YAML = {
    9117: [("build", None, "Build"), ("integration_tests", None, "Integration tests"), ("package", None, "Package")],
    9120: [("build", None, "Build"), ("test", None, "Test"), ("deploy_test", None, "Deploy to Test")],
    9124: [("build", None, "Build"), ("deploy_test", None, "Deploy to Test"), ("deploy_prod", None, "Deploy to Prod")],
    9125: [("build", None, "Build"), ("deploy_test", None, "Deploy to Test"), ("deploy_prod", "deploy_test", "Deploy to Prod"),
           ("deploy_demo", "deploy_test", "Deploy to Demo")],
    9130: [("build", None, "Build"), ("deploy_test", None, "Deploy to Test"), ("deploy_prod", None, "Deploy to Prod")],
    # A YAML that does not fit the run's stages (Build, Publish): the pane shows no picture.
    9121: [("build", None, "Build"), ("test", None, "Test")],
    9200: [("tag_run", [], "Tag run"), ("build_api", [], "Build API"), ("build_web", [], "Build web"),
           ("deploy_test", ["build_api", "build_web"], "Deploy to Test"), ("smoke_tests", "deploy_test", "Smoke tests"),
           ("deploy_demo", "deploy_test", "Deploy to Demo"), ("deploy_prod", ["smoke_tests", "deploy_demo"], "Deploy to Prod")],
}


STAGE_YAML[9210] = STAGE_YAML[9200]


def stage_yaml(stages):
    lines = ["trigger: none", "pool:", "  vmImage: ubuntu-24.04", "stages:"]
    for name, after, shown in stages:
        lines += [f"- stage: {name}", f"  displayName: {shown}"]
        if after is not None:
            lines.append("  dependsOn: []" if after == [] else f"  dependsOn: {after}" if isinstance(after, str)
                         else f"  dependsOn: [{', '.join(after)}]")
        lines += ["  jobs:", f"  - job: {name}_job", "    steps:", "    - script: |", "        echo \"- stage: not_a_stage\""]
    return "\n".join(lines) + "\n"


def write_yaml():
    for build, stages in STAGE_YAML.items():
        (LOGS / f"{build}-1.txt").write_bytes(stage_yaml(stages).encode("utf-8"))


def write_logs(tl):
    for log_id, text in sorted(tl.logs.items()):
        path = LOGS / f"{tl.build}-{log_id}.txt"
        path.write_bytes(text.encode("utf-8"))


def write_manifest(timelines):
    lines = [BEGIN]
    for build in STAGE_YAML:
        lines.append(f'    {{ "path": "{PROJECT}/_apis/build/builds/{build}/logs/1", "file": "pipelines/joblogs/{build}-1.txt" }},')
    for tl in timelines:
        for log_id in sorted(tl.logs):
            lines.append(f'    {{ "path": "{PROJECT}/_apis/build/builds/{tl.build}/logs/{log_id}", "file": "pipelines/joblogs/{tl.build}-{log_id}.txt" }},')
    lines += [
        f'    {{ "path": "{PROJECT}/_apis/build/builds", "query": "buildIds=9200", "file": "pipelines/runs-9200.json" }},',
        f'    {{ "path": "{PROJECT}/_apis/build/builds/9200/timeline", "file": "pipelines/timeline-9200.json" }},',
        f'    {{ "path": "{PROJECT}/_apis/build/builds", "query": "buildIds=9210", "file": "pipelines/runs-9210.json" }},',
        f'    {{ "path": "{PROJECT}/_apis/build/builds/9210", "file": "pipelines/run-9210.json" }},',
        f'    {{ "path": "{PROJECT}/_apis/build/builds/9210/timeline", "file": "pipelines/timeline-9210.json" }},',
    ]
    lines.append(END)
    raw = MANIFEST.read_bytes().decode("utf-8")
    crlf = "\r\n" in raw
    text = raw.replace("\r\n", "\n")
    if BEGIN in text:
        before, rest = text.split(BEGIN, 1)
        _, after = rest.split(END + "\n", 1)
    else:
        anchor = '    { "path": "Sample Project/_apis/build/builds/9113/timeline", "file": "pipelines/timeline-9113.json" },\n'
        index = text.index(anchor) + len(anchor)
        before, after = text[:index], text[index:]
    text = before + "\n".join(lines) + "\n" + after
    if crlf:
        text = text.replace("\n", "\r\n")
    MANIFEST.write_bytes(text.encode("utf-8"))


def main():
    LOGS.mkdir(parents=True, exist_ok=True)
    for old in LOGS.glob("*.txt"):
        old.unlink()
    timelines = [make_9117(), make_9120(), make_9146(), make_9141()]
    for tl in timelines:
        write_logs(tl)
    write_yaml()
    make_9200()
    make_9210()
    write_manifest(timelines)
    long = (LOGS / "9117-23.txt").read_text(encoding="utf-8").count("\n")
    print(f"Wrote {sum(len(t.logs) for t in timelines)} logs; 9117-23.txt has {long} lines.")


if __name__ == "__main__":
    main()
