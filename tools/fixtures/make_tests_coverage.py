"""Writes the test results and code coverage of a few runs for fixtures/default (fixed seed: the same every run).

What it writes (all invented: test, class and module names, numbers and messages), under fixtures/default/pipelines/tests/:

- runs-{build}.json: Runs - List for the build (GET {project}/_apis/test/runs?buildUri=vstfs:///Build/Build/{build}&...),
  with each test run's totals and runStatistics.
- results-{testrun}.json: Results - List of one test run's failed results (outcomes=Failed,Error,Timeout,Aborted);
  results-30460-top3.json the first three, as the pull request check asks ($top=3).
- codecoverage-{build}.json: the coverage summary (GET {project}/_apis/test/codecoverage?buildId={build}, no flags).
- modules-{build}.json: the coverage by module (the same with flags=1).
- runs-none.json, codecoverage-none.json, modules-none.json: the answers of a build that published nothing, which every
  other build gets (the manifest's path-only entries).

The builds:

- 9117 (search-indexer CI, failed): four test runs (Unit, Search API, Indexer, Contract), six failed tests in two of them
  (one with an error message over several lines and a long stack), line and block coverage, eight modules. The Search API
  job ran twice (its failed jobs were rerun): the first attempt's test run (30450, nine failed) is listed too, and the app
  counts only the latest attempt, so it never reads that test run's results (the manifest has no entry for them).
- 9145 (orders-api CI, succeeded): one test run, all green, line coverage, three modules.
- 9120 (orders-api CI, running): one test run still in progress (its results may be partial), no coverage yet.
- 9151 (!4809's orders-api CI check, failed): one test run with five failed tests and 82.4 % line coverage, so the check
  row shows three names "and 2 more".
- 9111 (search-indexer CI, succeeded): one task published three result files under one title, so its test runs are
  "Unit tests_1" to "_3"; the first and the last result of each (results-{testrun}-top1.json, $top=1, and
  results-{testrun}-last.json, $skip=total-1&$top=1, as the run pane reads them to name the run) name its assembly: by
  the agent's path (both ends the same: named), by file name with another assembly at the end (named "… and others"),
  and once a class name (a JUnit answer), so that row keeps the run's name. Its coverage is a report: one "module" per source file named by the agent's absolute path (38 files in
  three top folders, lines only, no blocks), which the Coverage tab shows as a folder tree.

Besides, results-30451-top1/-last.json and results-30454-top1/-last.json name 9117's two test runs without failures
(the failed ones answer both ends with their failed results), and results-30480-* and results-30490-* the one test run of 9145
and of 9120, which the phone names too (the desktop names a test run only when there are several).

The manifest lines that answer them are written by hand (the "Test results and coverage" block in
fixtures/default/manifest.json).

Run from the repository root: python tools/fixtures/make_tests_coverage.py
"""

import json
import random
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "fixtures" / "default" / "pipelines" / "tests"
ORG = "https://dev.azure.com/fabrikam-sample"
PROJECT_ID = "5a3c1e00-0000-4000-8000-000000000101"
RANDOM = random.Random(4117)
# 9117's two failed test runs name their own assemblies.
API_TESTS = "Sample.Search.Api.Tests.dll"
INDEXER_TESTS = "Sample.Indexer.Tests.dll"


def web_url(test_run):
    return f"{ORG}/Sample%20Project/_TestManagement/Runs?runId={test_run}&_a=runCharts"


def api_url(test_run, result=None):
    base = f"{ORG}/{PROJECT_ID}/_apis/test/Runs/{test_run}"
    return base if result is None else f"{base}/Results/{result}"


def test_run(test_run_id, build, name, state, passed, failed, not_executed, started, completed, job=None, attempt=1):
    total = passed + failed + not_executed
    statistics = [{"state": state, "outcome": "Passed", "count": passed}]
    if failed:
        statistics.append({"state": state, "outcome": "Failed", "count": failed})
    if not_executed:
        statistics.append({"state": state, "outcome": "NotExecuted", "count": not_executed})
    entry = {
        "id": test_run_id,
        "name": name,
        "url": api_url(test_run_id),
        "build": {"id": str(build)},
        "isAutomated": True,
        "state": state,
        "totalTests": total,
        "incompleteTests": 0,
        "notApplicableTests": 0,
        "passedTests": passed,
        "unanalyzedTests": failed,
        "revision": 3,
        "webAccessUrl": web_url(test_run_id),
        "runStatistics": statistics,
        "startedDate": started,
    }
    if completed:
        entry["completedDate"] = completed
    if job:
        # Where it was published from (TestRun.pipelineReference, documented in 7.1): the stage, phase and job, each with
        # its attempt; a rerun of failed jobs raises the job's attempt.
        entry["pipelineReference"] = {
            "pipelineId": build,
            "stageReference": {"stageName": "Build", "attempt": 1},
            "phaseReference": {"phaseName": job, "attempt": attempt},
            "jobReference": {"jobName": "__default", "attempt": attempt},
        }
    return entry


def stack(namespace, cls, method, depth):
    frames = [f"   at {namespace}.{cls}.{method}() in /src/{cls}.cs:line {RANDOM.randint(20, 400)}"]
    for i in range(depth):
        frames.append(f"   at {namespace}.Support.Fixture{i}.RunAsync(Func`1 body) in /src/Support/Fixture{i}.cs:line {RANDOM.randint(10, 200)}")
    frames.append("--- End of stack trace from previous location ---")
    return "\n".join(frames)


def failed(test_run_id, result_id, namespace, cls, method, message, depth=3, outcome="Failed", storage="Sample.Tests.dll"):
    return {
        "id": result_id,
        "testCaseTitle": method,
        "automatedTestName": f"{namespace}.{cls}.{method}",
        "automatedTestStorage": storage,
        "outcome": outcome,
        "durationInMs": round(RANDOM.uniform(4, 2400), 1),
        "errorMessage": message,
        "stackTrace": stack(namespace, cls, method, depth),
        "url": api_url(test_run_id, result_id),
        "testRun": {"id": str(test_run_id), "name": "", "url": api_url(test_run_id)},
        "state": "Completed",
    }


def coverage(build, stats):
    return {
        "build": {"id": str(build), "url": f"{ORG}/{PROJECT_ID}/_apis/build/Builds/{build}"},
        "coverageData": [{
            "buildFlavor": "Release",
            "buildPlatform": "Any CPU",
            "coverageStats": [
                {"label": label, "position": position, "total": total, "covered": covered, "isDeltaAvailable": False, "delta": 0}
                for label, position, covered, total in stats
            ],
        }],
        "status": "finalized",
    }


def modules(names):
    entries = []
    for name in names:
        lines = RANDOM.randint(300, 4000)
        covered = int(lines * RANDOM.uniform(0.35, 0.97))
        partial = RANDOM.randint(0, max(1, (lines - covered) // 6))
        blocks = int(lines * 1.4)
        blocks_covered = int(blocks * covered / lines)
        entries.append({
            "name": name,
            "signature": "00000000-0000-0000-0000-000000000000",
            "signatureAge": 1,
            "statistics": {
                "blocksCovered": blocks_covered,
                "blocksNotCovered": blocks - blocks_covered,
                "linesCovered": covered,
                "linesNotCovered": lines - covered - partial,
                "linesPartiallyCovered": partial,
            },
            "functions": [],
            "blockCount": blocks,
            "blockData": "",
        })
    return {"count": 1, "value": [{"configuration": {"flavor": "Release", "platform": "Any CPU"}, "state": "finalized", "modules": entries}]}


def file_modules(prefix, files):
    """Coverage published as a report: one module per source file, named by the agent's path, lines only."""
    entries = [{
        "name": prefix + path,
        "signature": "00000000-0000-0000-0000-000000000000",
        "signatureAge": 1,
        "statistics": {"linesCovered": covered, "linesNotCovered": lines - covered},
        "functions": [],
        "blockCount": 0,
        "blockData": "",
    } for path, lines, covered in files]
    return {"count": 1, "value": [{"configuration": {"flavor": "Release", "platform": "Any CPU"}, "state": "finalized", "modules": entries}]}


def one_result(test_run_id, result_id, namespace, cls, method, storage):
    """One result of a test run, whatever its outcome ($top=1): what the run pane reads to name the test run."""
    return listing([{
        "id": result_id,
        "testCaseTitle": method,
        "automatedTestName": f"{namespace}.{cls}.{method}",
        "automatedTestStorage": storage,
        "outcome": "Passed",
        "durationInMs": 12.0,
        "url": api_url(test_run_id, result_id),
        "testRun": {"id": str(test_run_id), "name": "", "url": api_url(test_run_id)},
        "state": "Completed",
    }])


def listing(values):
    return {"count": len(values), "value": values}


def write(name, data):
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / name).write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def main():
    write("runs-none.json", listing([]))
    write("codecoverage-none.json", {"coverageData": [], "status": "noCoverageData"})
    write("modules-none.json", listing([]))

    # 9117: search-indexer CI, failed.
    ns = "Sample.Search.Indexer.Tests"
    write("runs-9117.json", listing([
        test_run(30450, 9117, "Search API tests", "Completed", 136, 9, 0, "2026-12-14T06:41:02Z", "2026-12-14T06:44:30Z", job="SearchApi", attempt=1),
        test_run(30451, 9117, "Unit tests", "Completed", 812, 0, 6, "2026-12-14T07:02:10Z", "2026-12-14T07:03:41Z", job="Unit"),
        test_run(30452, 9117, "Search API tests", "Completed", 141, 4, 0, "2026-12-14T07:04:02Z", "2026-12-14T07:07:55Z", job="SearchApi", attempt=2),
        test_run(30453, 9117, "Indexer tests", "Completed", 96, 2, 3, "2026-12-14T07:04:05Z", "2026-12-14T07:06:12Z", job="Indexer"),
        test_run(30454, 9117, "Contract tests", "Completed", 38, 0, 0, "2026-12-14T07:04:09Z", "2026-12-14T07:05:01Z", job="Contract"),
    ]))
    write("results-30452.json", listing([
        failed(30452, 100001, ns, "SynonymSearchTests", "Finds_couch_for_sofa", "Expected 3 results, got 0.\nQuery: sofa\nSynonym map: home-furnishing (v12)", storage=API_TESTS),
        failed(30452, 100002, ns, "SynonymSearchTests", "Ranks_exact_match_above_synonym",
               "Assert.Equal() Failure: Values differ\nExpected: \"sofa-grey-3\"\nActual:   \"couch-grey-2\"\n"
               + "\n".join(f"Ranking detail {i}: score {RANDOM.uniform(0.1, 9):.3f}" for i in range(1, 9)), depth=14, storage=API_TESTS),
        failed(30452, 100003, ns, "PagingTests", "Second_page_continues_after_the_first", "Timed out after 30000 ms waiting for the index to settle.", outcome="Timeout", storage=API_TESTS),
        failed(30452, 100004, ns, "HighlightTests", "Highlights_every_matched_word", "Expected 2 highlights, found 1.", storage=API_TESTS),
    ]))
    write("results-30453.json", listing([
        failed(30453, 100011, ns, "SynonymMapLoaderTests", "Rejects_a_map_with_a_cycle", "Expected an InvalidSynonymMapException, but no exception was thrown.", storage=INDEXER_TESTS),
        failed(30453, 100012, ns, "BatchWriterTests", "Flushes_after_five_hundred_documents", "Object reference not set to an instance of an object.", outcome="Error", storage=INDEXER_TESTS),
    ]))
    write("codecoverage-9117.json", coverage(9117, [("Lines", 4, 18342, 23710), ("Blocks", 2, 27311, 36004)]))
    write("modules-9117.json", modules([
        "Sample.Search.Indexer.dll", "Sample.Search.Api.dll", "Sample.Search.Synonyms.dll", "Sample.Search.Paging.dll",
        "Sample.Search.Highlighting.dll", "Sample.Search.Storage.dll", "Sample.Search.Contracts.dll", "Sample.Search.Hosting.dll",
    ]))

    # 9145: orders-api CI, succeeded: all green.
    write("runs-9145.json", listing([
        test_run(30480, 9145, "Unit tests", "Completed", 1204, 0, 0, "2026-12-13T16:10:00Z", "2026-12-13T16:12:31Z"),
    ]))
    write("codecoverage-9145.json", coverage(9145, [("Lines", 4, 9876, 11210)]))
    write("modules-9145.json", modules(["Sample.Orders.Api.dll", "Sample.Orders.Domain.dll", "Sample.Orders.Storage.dll"]))

    # 9120: orders-api CI, running: a test run in progress.
    write("runs-9120.json", listing([
        test_run(30490, 9120, "Unit tests", "InProgress", 640, 0, 0, "2026-12-14T09:21:40Z", None),
    ]))

    # 9151: !4809's orders-api CI check, failed.
    ns = "Sample.Orders.Domain.Tests"
    write("runs-9151.json", listing([
        test_run(30460, 9151, "Unit tests", "Completed", 1204, 5, 2, "2026-12-13T14:20:00Z", "2026-12-13T14:22:48Z"),
    ]))
    results = [
        failed(30460, 100101, ns, "OrderStateTests", "Renamed_states_keep_their_numbers", "Expected Shipped (4), found Dispatched (5)."),
        failed(30460, 100102, ns, "OrderStateTests", "Dispatched_is_after_packed", "Expected Dispatched to follow Packed."),
        failed(30460, 100103, ns, "OrderExportTests", "Exports_state_names", "Expected \"Shipped\" in column 4, found \"Dispatched\"."),
        failed(30460, 100104, ns, "OrderExportTests", "Exports_state_numbers", "Expected 4 in column 5, found 5."),
        failed(30460, 100105, ns, "OrderHistoryTests", "Lists_states_in_order", "Expected [Packed, Shipped], found [Packed, Dispatched]."),
    ]
    write("results-30460.json", listing(results))
    # The pull request check reads only the first three ($top=3).
    write("results-30460-top3.json", listing(results[:3]))
    write("codecoverage-9151.json", coverage(9151, [("Lines", 4, 9243, 11217)]))

    # 9117's test runs without failures, named by one result each.
    write("results-30451-top1.json", one_result(30451, 100201, "Sample.Search.Unit.Tests", "QueryParserTests", "Parses_a_query", "Sample.Search.Unit.Tests.dll"))
    write("results-30451-last.json", one_result(30451, 101018, "Sample.Search.Unit.Tests", "TokenizerTests", "Splits_on_hyphens", "Sample.Search.Unit.Tests.dll"))
    write("results-30454-top1.json", one_result(30454, 100211, "Sample.Search.Contract.Tests", "SearchContractTests", "Search_contract_is_stable",
                                                "Sample.Search.Contract.Tests.dll"))
    write("results-30454-last.json", one_result(30454, 100248, "Sample.Search.Contract.Tests", "PagingContractTests", "Cursor_is_opaque",
                                                "Sample.Search.Contract.Tests.dll"))

    # The only test runs of 9145 and 9120: the phone lists them by name.
    for run, last in ((30480, 1204), (30490, 640)):
        write(f"results-{run}-top1.json", one_result(run, 100401, "Sample.Orders.Domain.Tests", "OrderTests", "Adds_a_line",
                                                     "Sample.Orders.Domain.Tests.dll"))
        write(f"results-{run}-last.json", one_result(run, 100400 + last, "Sample.Orders.Domain.Tests", "OrderTotalsTests", "Rounds_to_the_cent",
                                                     "Sample.Orders.Domain.Tests.dll"))

    # 9111: search-indexer CI, succeeded: three result files published under one title.
    write("runs-9111.json", listing([
        test_run(30495, 9111, "Unit tests_1", "Completed", 418, 0, 0, "2026-12-12T14:20:02Z", "2026-12-12T14:21:10Z", job="Test"),
        test_run(30496, 9111, "Unit tests_2", "Completed", 302, 0, 4, "2026-12-12T14:20:02Z", "2026-12-12T14:20:48Z", job="Test"),
        test_run(30497, 9111, "Unit tests_3", "Completed", 96, 0, 0, "2026-12-12T14:20:02Z", "2026-12-12T14:20:20Z", job="Test"),
    ]))
    write("results-30495-top1.json", one_result(30495, 100301, "Sample.Indexer.Tests", "IndexWriterTests", "Indexes_a_document",
                                                "/agent/_work/1/s/tests/Sample.Indexer.Tests/bin/Release/net11.0/Sample.Indexer.Tests.dll"))
    write("results-30495-last.json", one_result(30495, 100718, "Sample.Indexer.Tests", "SegmentMergerTests", "Merges_two_segments",
                                                "/agent/_work/1/s/tests/Sample.Indexer.Tests/bin/Release/net11.0/Sample.Indexer.Tests.dll"))
    write("results-30496-top1.json", one_result(30496, 100311, "Sample.Indexer.Synonyms.Tests", "SynonymMapTests", "Expands_sofa",
                                                "Sample.Indexer.Synonyms.Tests.dll"))
    # One step ran two test DLLs into this test run: its ends name two assemblies ("… and others").
    write("results-30496-last.json", one_result(30496, 100616, "Sample.Indexer.Stemming.Tests", "StemmerTests", "Stems_plurals",
                                                "Sample.Indexer.Stemming.Tests.dll"))
    # A JUnit answer: a class name names no assembly, so the row keeps the run's name.
    write("results-30497-top1.json", one_result(30497, 100321, "Sample.Indexer.Ranking", "RankingTests", "ranksExactMatchFirst",
                                                "Sample.Indexer.Ranking.RankingTests"))
    write("results-30497-last.json", one_result(30497, 100416, "Sample.Indexer.Ranking", "BoostTests", "boostsTitleMatches",
                                                "Sample.Indexer.Ranking.BoostTests"))
    # Its coverage, one entry per source file under the agent's work folder: (path, lines, covered).
    files = []
    for folder, entries in (
        ("Sample.Indexer", [("Program.cs", 24, 1.0), ("IndexWriter.cs", 412, .81), ("IndexReader.cs", 288, .9),
                            ("Segments/SegmentMerger.cs", 356, .52), ("Segments/SegmentStore.cs", 198, .74), ("Segments/SegmentInfo.cs", 18, 1.0),
                            ("Analysis/Tokenizer.cs", 240, .88), ("Analysis/Stemmer.cs", 160, .61), ("Analysis/StopWords.cs", 12, .5),
                            ("Synonyms/SynonymMap.cs", 205, .93), ("Synonyms/SynonymLoader.cs", 96, .4), ("Synonyms/SynonymCache.cs", 54, .7),
                            ("Ranking/Scorer.cs", 301, .78), ("Ranking/Boosts.cs", 44, .95), ("Ranking/Bm25.cs", 88, .99)]),
        ("Sample.Search.Api", [("Program.cs", 31, .9), ("Controllers/SearchController.cs", 186, .72), ("Controllers/SuggestController.cs", 92, .48),
                               ("Controllers/HealthController.cs", 14, 1.0), ("Models/SearchRequest.cs", 22, 1.0), ("Models/SearchResponse.cs", 19, 1.0),
                               ("Models/Facet.cs", 11, .82), ("Paging/PageToken.cs", 64, .6), ("Paging/Cursor.cs", 58, .83),
                               ("Middleware/RateLimiter.cs", 120, .35), ("Middleware/RequestLogging.cs", 45, .2), ("Startup/ServiceSetup.cs", 77, .66)]),
        ("Sample.Shared", [("Text/Folding/Unicode/AccentFolder.cs", 143, .57), ("Text/Folding/Unicode/CaseFolder.cs", 61, .9),
                           ("Text/Normaliser.cs", 98, .85), ("Clock.cs", 9, 1.0), ("Retry/RetryPolicy.cs", 112, .45), ("Retry/Backoff.cs", 37, .73),
                           ("Collections/LruCache.cs", 133, .8), ("Collections/RingBuffer.cs", 71, .96), ("Guard.cs", 26, .5),
                           ("Json/JsonDefaults.cs", 17, 1.0), ("Json/Converters/DateOnlyConverter.cs", 41, .29)]),
    ):
        files += [(f"{folder}/{path}", lines, int(lines * ratio)) for path, lines, ratio in entries]
    random.Random(9111).shuffle(files)
    write("modules-9111.json", file_modules("/agent/_work/1/s/src/", files))
    write("codecoverage-9111.json", coverage(9111, [("Lines", 4, sum(c for _, _, c in files), sum(n for _, n, _ in files))]))


if __name__ == "__main__":
    main()
