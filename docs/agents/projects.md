# One organisation and its projects

How a connection is built so that it can hold more than one project of an organisation, and what every change must do to
keep two projects apart. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. The app connects to one project
today; the tests run two (`TwoProjectsTests`).

## The two objects

- **`OrganisationSession`** (Core) is what every project of the organisation shares: the transport, so one token and one
  rate limit; the clients that know no project; who is signed in, asked once; the people learned from any answer. The
  transport tells one listener about people. With one per project only the last made would learn, and pictures would go
  missing without an error.
- **`ActiveConnection`** (Core) is one project on a session: its id, team, profile, own clients, `Memory` and `Key`. It gives
  the session's members too, so code that has a row's connection needs nothing else. The constructor that takes a transport
  makes a session of its own: a connection that replaces another (a profile applied, Clear stored lists) starts with nobody
  learned.

What is kept per project hangs on the `ActiveConnection` object: leases (`ConnectionShared<T>`), `SessionMemory`,
`SharedRead<T>`, and every `ConditionalWeakTable` keyed by it. Never keep something of a project in a static keyed by the
organisation: states, areas, iterations and repositories differ per project.

## Whose connection

- **A row, a list, a pane or a tab** uses the connection it was made with (`Lists.Connection`, the one its constructor got).
- **`ConnectionService.Primary`** is for the app itself and for what is about to be made: the start page, the rail, Settings,
  a new page or tab. Code that has a row and asks `Primary` would act on another project once there are two.
- **Left, to be changed before there is a second project**: these still take `Primary` for a row or a tab, as "the connection
  as it is now" or for its address: `PipelineRunItemTab`, `PipelineRunPanel`, `ProjectPipelineRunPanel`, `PipelineListPanel`,
  `DeploymentTargetDetailViewModel` and `ItemRefusals`. Do not add another.
- A project's profile and its id stay on one object and are not passed apart, so a deploy cannot offer another project's
  targets.

## Stored keys

- **`ProjectKey`** (`ActiveConnection.Key`) builds every key the desktop app stores for a project: `Source` and `TeamSource` for
  the snapshot store, its text and `Team` for the settings. The phone app has a store of its own and writes its own keys.
  `TokenAccess` stores per organisation and names the project inside the value, as its id with dashes.
- **The texts never change**: they are in people's settings and stores, and another text loses what is there.
- **`ActiveConnection.CacheKey`** is the organisation alone. Stopping and deleting work on it, and so do people and the token.
  A few things of a project are still stored under it (comment drafts, viewed marks, runs hidden from My work, what was
  notified); `ProjectKeyTests` lists the files, and the list only shrinks.

What must change together: a new list or stored value takes its key from `Key` through a function whose name ends in `Key`
and whose first parameter is the connection, which `ProjectKeyTests` finds in the compiled code; a new member of the session
is given on `ActiveConnection` too.
