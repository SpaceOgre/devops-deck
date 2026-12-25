# Code health: eleven rules

What keeps the code from growing the same thing twice. The root [AGENTS.md](../../AGENTS.md) rules apply: read it
first.

The rules come from a survey of the whole code in December 2026, which found one rule written in up to seven places,
two classes of over 1,600 lines and guides that had doubled in five days. Each rule says what checks it. The tests are
in `tests/DevOpsDeck.App.Tests/CodeHealth/` (`CodeHealthTests`, `GuideTests`). Where today's code does not follow a
rule, the test holds a list of the places. **A list only shrinks**: something new follows the rule, and an entry that
is no longer true fails the test until it is taken out. Adding to a list is a decision for the review, and the pull
request says why.

1. **Search before you write a helper or a rule.** Look in the slice, in `Shared/` and in `DevOpsDeck.Core` for one
   that takes the same type, and name in the pull request where you looked. An enum of the client
   (`DevOpsDeck.AzureDevOps`) is put in words, or in another type, in one file. *Test: the enums; the searching is for
   the review.*
2. **A class over 800 lines gets a new class for a new area**, never another partial file. *Test: the lines of a
   class, its partial files added up.*
3. **A second place that shows a diff, a list, tabs or a filter uses the first one's class, with options.** The Files
   tab and a commit had a copy each of 25 actions; both are `DiffFiles` now. *For the review.*
4. **A list that is read again and again derives from `ConnectionList<T>`**; something read once a day is a
   `DailyList<T>`. *Test: every class that shares its sources, and every place that makes one.*
5. **Whether a failed write may have arrived is asked in one place**: `AdoApiException.WriteMayHaveArrived`, never a
   range of status numbers. A production deploy sent twice is what this prevents. *Test: the source.*
6. **Text that may be long is never in a horizontal `StackPanel`**: it gets all the width it asks for there, so it
   neither wraps nor gets its ellipsis, and the end is cut off. Use a `Grid` with `Auto,*`. *Test: the views.*
7. **A test never waits by time and never asserts how long something took.** It waits for what it needs and fails,
   saying what it waited for, when that does not come. On a busy machine a wait by time is a test that fails now and
   then. How to do without: [AGENTS.md](../../AGENTS.md#which-tests-to-run-and-when). *Test: the tests' source.*
8. **A slice uses another slice's public types only in the directions the test lists**, and `Shared/` never uses
   `Shell/` or `Features/`. A new direction is a decision, made with the change that needs it. *Test: the `using`
   lines.*
9. **What you replace, you delete in the same change**, with its tests. No public member that only a test uses: a test
   calls what the app calls. *For the review.*
10. **A guide says what must stay true, and why.** A number, a wording or a list that the code or a test holds is
    linked, not copied. A change edits the sentence that was true before instead of adding one after it. A guide has
    at most 8,000 words and a section 1,500, so that it is read. Release notes are one line in the coming version's
    file ([Releasing](../../AGENTS.md#releasing)). *Test: the limits, every link, and that each `Type.Member` and
    design token a guide names exists.*
11. **A switch over an enum of ours, a union or a closed record names every case**, so that the build stops at a new one
    (CS8509; CS8524, for a number without a name, is off). `_`, `var x` and a `default:` that does not throw are for
    values from elsewhere, such as an enum of what Azure DevOps sends. The compiler checks no switch statement: use an
    expression where a forgotten case could look like success; a nullable enum needs a `null` arm, last, and no build misses it. An answer with several outcomes is a union, or a closed
    record when the cases share members or are written as JSON; a view binds a union's `Value`. *Test: the arms for the
    rest over our enums; unions, closed records and statements are for the review.* A nullable enum without a `null` arm
    builds: `NullArmTests` fails on it.
