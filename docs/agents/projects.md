# One organisation and its projects

How a connection is built so that it can hold more than one project of an organisation, and what every change must do to
keep two projects apart. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. The app can hold up to four, but shows
the first one only and nothing in it adds another: a second project comes from a fixture set, `fixtures/two-projects`.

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

## Adding and removing a project

`ConnectionService` holds them: `Session`, `Projects` (`Primary` first) and `Now(connection)`, a project's connection as it is
now, null once the app no longer works with it.

- **`AddProject`** saves the project and puts it on the session there is. It sends nothing. **`RemoveProjectAsync`** takes it
  out of the settings, stops its sources (`SyncEngine.StopProjectAsync`) and then deletes its lists
  (`ISnapshotStore.DeleteProjectAsync`); `ProjectKey.Owns` says which are its. Both raise `ProjectsChanged` and never `Changed`,
  which drops every page and tab. The other projects' connections stay the same objects. The first project is not removed
  this way.
- **What a removal leaves**: what is stored under the organisation alone ([Stored keys](#stored-keys)), what the token was
  seen to do, and the choices kept for the project in the settings, as Disconnect does. Disconnect removes every project.
- **A new session takes every project along**: a profile applied and Clear stored lists make all connections again on one
  session, because the transport tells only the last session about people. A new token or team does it on a new transport.
- **Saved** as `SavedConnection.MoreProjects` (`SavedProject`: project, team, `Follow`, profile) beside the first project's
  fields, which are as before; with one project it is not written. A version from before it reads the file and works with
  the first project. When that version writes the file, the others are gone from it: they are added again by hand, their
  stored lists stay until Disconnect or Clear stored lists. No project has a token of its own.
- **Refused access** is known for the first project only: `AccessKeeper` passes over the reads of another, and
  `AccessSettings.Of` with a project's key answers nothing for one it is not of.

## Whose connection

- **A row, a list, a pane or a tab** uses the connection it was made with (`Lists.Connection`, the one its constructor got).
- **`ConnectionService.Primary`** is for the app itself and for what is about to be made: the start page, the rail, Settings,
  a new page or tab. Code that has a row and asks `Primary` would act on another project once there are two.
- **A dialog that asks for the connection as it is now** asks `ConnectionService.Now` with its own. It sends only while that
  has the transport (and for a deploy the profile) it was opened with, so a project added meanwhile stops nothing, and a
  new token or a removed project does (`SecondProjectTests`).
- **Left, to be changed before a second project is shown**: `PlanBoard`, `PlanReviewSend` and `DeploymentsViewModel` compare their
  connection with `Primary` and would send or show nothing for another project; `TokenAccess` keeps a write under the
  primary project; notifications follow the primary project only.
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
is given on `ActiveConnection` too; a new field of a profile's sections goes into `SavedProject` as well.
