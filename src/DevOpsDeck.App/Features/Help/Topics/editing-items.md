You can change a work item, your own comments and a pull request's description. Nobody else's change is overwritten without you seeing it first.

## A work item

**Shift+E** or **Edit…** opens one form: title, assignee, state, parent, tags, and the description and acceptance criteria. Only what you changed is sent, after a review that names each change, and there is no Undo. It needs **Work Items** (Read & write).

The app reads the item again when the form opens. If somebody changed it meanwhile, nothing is saved: **Show their change** lists the differences, **Use theirs** takes their value for a field you both changed, and **Put my changes on the new version** keeps your own.

What you typed and did not save is kept until the app closes.

## Text in the older format (HTML)

A text that is not Markdown cannot be typed in. **Edit as Markdown…** converts it, but only when nothing would be lost. If something would be, such as colours, merged cells or mentions, the app says what, and the text is left for the browser. Saving the converted text is for good: Azure DevOps does not turn Markdown back into HTML.

## Your comments and the description

The pencil beside your comment on a pull request or work item changes it, and so does the pencil beside a pull request's description. Only your own comments, and only on a pull request that is still active. A pull request needs **Code** (Read & write) on the token, a work item **Work Items** (Read & write). A work item's comment that is not Markdown cannot be edited here.

The text is read again just before it is sent. If it changed, nothing is sent and you see both texts, to **Use theirs** or **Replace theirs with mine**.
