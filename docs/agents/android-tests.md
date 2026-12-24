# Tests on the phone

What a run's tests are on the phone: a row on the run, a page of them and a page of one failed test (`TestsPage`, `TestWords`,
`TestViews`). It only reads.

- **Requests.** Opening a run costs 1 for the numbers ([What a screen reads](android.md#what-a-screen-reads)). The page of tests: what
  the run needs when it is due, then 1 for each test run with failures (at most 5), 1 or 2 for each test run's name (at most 12
  of them) and 1 for the coverage of a run that ended. The fixtures: 11 for 6 failed tests in 4 test runs. None again for a
  finished run. One failed test: none of its own; after a restart, the same as the page.
- **The row "Tests" on a run** has only their numbers, says "so far" while they can grow, and is not there when none
  were published. An empty answer is asked again for ten minutes after the run ended (`RunTestRules.PublishWindow`).
- **`TestsPage`** (`RunPage.Results`) reads what the numbers do not say when it is opened: the failed tests, the test
  runs' names and the coverage. The rules are `RunTestRules`' ([Tests](run-logs-and-tests.md#tests)), so what may be a
  rerun is not added up. **What is not known is left out**: a number without an answer has no box, and coverage that
  was refused or not published is not mentioned. "All tests passed" is said only of a run that ended, when every test
  run was read, completed and accounts for each of its tests (`RunTests.AllPassed`). The list is headed "Test
  projects" only when each name was read and is another than the others, else "Test runs"; two of one name say where
  they ran. One with failures opens in the browser. What was read of an attempt before a rerun is not shown.
- **A failed test** has more of its message and stack than the desktop's list (`TestTextLimits.Page`), and says when
  they were cut. They are plain text: nothing in them is a link, and long lines wrap. Copy takes the name and what is
  shown. "Open in browser" is there only for an address of the organisation's own (`RunTestRules.OwnedWebUrl`).

`TestsPageTests` holds these. On the desktop: [Tests](run-logs-and-tests.md#tests).
