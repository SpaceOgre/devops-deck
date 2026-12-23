Azure DevOps has no merge queue of its own. A team that has one runs it as a pipeline or an extension, which posts a **status** on each pull request. The app reads that status. It knows no queue's words by itself, so the team profile's `mergeQueue` section says what they mean.

With the section, the **Merge queue** page appears, and a pull request's row and pane show what the queue says of it.

## An example

An invented queue, the "release train". It posts texts such as `Car 2: inspection under way` and `On the platform, missing: 1 reviewer`.

```json
"mergeQueue": {
  "statusContext": "release-train/position",
  "joinedBy": "autoComplete",
  "priorityLabel": "express",
  "runTag": "train-run",
  "priorityNote": "The train reads the label when it next leaves.",
  "joinNote": "Boarding is always by the last car.",
  "statuses": [
    { "means": "removed", "state": "failed" },
    { "means": "placed", "text": "^Car (?<place>\\d+)(?<priority> express)?: (?<activity>.+)$" },
    { "means": "waiting", "text": "^On the platform, (?<activity>.+)$" },
    { "means": "left", "text": "^No ticket" }
  ],
  "waitingActivity": "^next departure"
}
```

Write it in [Settings › Team profile](place:settings-profile), **Edit as JSON**. A mistake is shown with its line. The form shows the status context and the priority label, and leaves the rest as it is.

## The fields

Only `statusContext` is required.

- `statusContext`: the status the queue posts, as genre and name with a `/` between. The latest one counts.
- `priorityLabel`: the label that puts a pull request first. It gives you **Make priority** and **Remove priority**.
- `runTag`: the build tag on the runs the queue starts, so a check can say that a newer run is the queue's.
- `joinedBy`: `autoComplete` when setting auto-complete on a published pull request is what puts it in the queue. The dialogs of auto-complete then say so. Without it the app says nothing about joining (see below).
- `joinNote`: a sentence on where or when a pull request joins, shown as you wrote it. It follows what the dialogs of auto-complete say of the queue, so it needs `joinedBy`, and it is left out for a draft.
- `priorityNote`: a sentence on when the label counts, shown as you wrote it after the label is added or removed.
- `statuses`: what each kind of status means, below. At most 50, and each expression at most 1000 characters.
- `waitingActivity`: which activities of a pull request with a place mean that it only waits, for its colour.

## What the texts mean

Each entry of `statuses` says what a status `means`, and which statuses it is about: by `text`, by `state` (`pending`, `succeeded` or `failed`), or by both. They are tried in order and **the first that fits counts**.

- `placed`: it has a place in the queue. The text needs the part `(?<place>\\d+)`.
- `waiting`: it is in the queue without a place.
- `left`: it is not in the queue.
- `removed`: the queue took it out. Without auto-complete it shows as a problem.

A pull request that left or was removed may have been put back since. So while auto-complete is set, the line says both: that the queue has not picked it up yet, and its last word with its age. Where the app knows that the status is newer than the auto-complete, as on the Merge queue page, it counts as out: the page does not list it.

`text` is a regular expression, as .NET writes them. Upper and lower case differ, unless it starts with `(?i)`. In JSON, write each `\` twice. It may name these parts:

- `place`: the number in line.
- `suffix`: what follows the number in 1st, 2nd, 3rd. It must be the right one for the number.
- `priority`: there when the text says that the pull request has priority.
- `activity`: what the queue is doing with it, which the page shows in its own column.

Looking ahead or behind and referring back to an earlier part are not supported.

## A queue that is not joined by auto-complete

The Merge queue page always lists the active, published pull requests with auto-complete set, whatever puts them in your queue. Without `joinedBy` it says "No status from the queue yet" of one the queue has not posted on, not that the queue will pick it up. A queue that is joined another way, such as by a label, is not supported yet: a pull request in it without auto-complete is not on the page.

## When a text is not described

It shows as the queue posted it, without a place. That also holds for every text while the profile has no `statuses`: the page then says so in one line.
