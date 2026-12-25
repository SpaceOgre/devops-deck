Azure DevOps has no merge queue of its own. A team that has one runs it as a pipeline or an extension, which posts a **status** on each pull request. The app reads that status. It knows no queue's words by itself, so you say in the team profile what they mean.

With that, the **Merge queue** page appears, and a pull request's row and pane show what the queue says of it.

## Describe your queue

Open [Settings › Team profile](place:settings-profile), then **Edit…** at Merge queue.

1. If the profile has no merge queue yet, tick **This project has a merge queue**. Then choose the check that the queue posts. The list has the checks on the pull requests the app has read.
2. Under **What its texts mean**, add one row for each kind of text. Type the text as the queue posts it, and put in a part where it changes, with the **Part** menu or by typing it.
3. Choose what the text means: in the queue, not ready yet, not in the queue, or removed from the queue.
4. Look at **On your pull requests now**: it shows what the pull requests the app has read would say, and which texts no row fits.

The rows are tried from the top, and **the first one that fits decides**. Nothing changes until you press **Apply**.

These are the parts:

- `{place}`: the number in line. A text that means "In the queue" needs it.
- `{suffix}`: what follows the number in 1st, 2nd, 3rd.
- `{priority: express}`: a word that is there only when the pull request has priority. A space after the colon belongs to the word.
- `{activity}`: what the queue is doing with it, which the page shows.
- `{anything}`: any text, or none.

So `Car {place}{priority: express}: {activity}` fits both "Car 2: inspection under way" and "Car 1 express: departing". Without `{anything}` first or last, the text must begin and end as you wrote it. Write `{{` for a brace.

A profile may have an expression that cannot be written this way. The form then shows it as it is, and never changes it by itself.

## The same as JSON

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

The form writes this for you. You can also write it with **Edit as JSON**, where a mistake is shown with its line.

## The fields

Only `statusContext` is required.

- `statusContext`: the status the queue posts, as genre and name with a `/` between. The latest one counts.
- `priorityLabel`: the tag (label) that puts a pull request first. It gives you **Make priority** and **Remove priority** on the Merge queue page.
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
- `activity`: what the queue is doing with it, which the page shows on the row.

Looking ahead or behind and referring back to an earlier part are not supported.

## A queue that is not joined by auto-complete

The Merge queue page always lists the active, published pull requests with auto-complete set, whatever puts them in your queue. Without `joinedBy` it says "No status from the queue yet" of one the queue has not posted on, not that the queue will pick it up. A queue that is joined another way, such as by a label, is not supported yet: a pull request in it without auto-complete is not on the page.

## When a text is not described

It shows as the queue posted it, without a place. That also holds for every text while the profile has no `statuses`: the page then says so in one line.
