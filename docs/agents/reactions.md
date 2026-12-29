# Reactions guide

Reactions on a work item's comments. A pull request's comments have [likes](pull-request-threads.md#likes).

## Reactions on a comment

The six of the web (`like`, `dislike`, `heart`, `hooray`, `smile`, `confused`, in that order), in `CommentReactions`
(`DevOpsDeck.Core`, one place for both apps: model, order, emoji, words, when one may be given, what a refusal says). A
kind the app does not know is left out. They come with the comments (`$expand=reactions`, no request more).

- A comment shows a chip under its text for each kind with a count above 0, mine in the accent colours; a click gives or
  takes back. Azure DevOps gives counts and whether one is mine, never names.
- A face on the author's line (`ReactionFace`, `CommentBlock.Face`) shows as a pull request comment's thumb does and opens
  the six in a small box: arrows move, Enter or a click gives or takes back and closes, Esc closes. The box and its buttons
  keep their keys (`ListKeyboard.KeepsItsKeys`); a chip and the face take Enter while they show the focus ring
  (`ListKeyboard.PressedByEnter`). Several kinds by one person are allowed.
- [Direct actions](actions.md#direct-actions) (`add-reaction:<comment>:<kind>`, `remove-reaction:…`, only in fixture mode
  by `--action`; `reactions:<comment>` opens the box and sends nothing): what shows changes once Azure DevOps has
  accepted, and a discussion read started before is stopped, so it cannot land after. Pressed quickly after each other,
  they are sent one after the other; the same one twice is not. Each costs the project check, the write and one re-read
  of the comments.
- Reactions queued so share one notice: each failure names its reaction and comment, and every Undo stays. The same
  item open in another pane shows what was accepted (`AcceptedReactions`, no request; a read on its way there is asked
  again).
- Nothing is pressable on another project's item, or once Azure DevOps refused a change to a work item with this token (F5
  tries again); counts still show. A deleted comment is not listed.

**Not verified on a real organisation.** Documented (Comments Reactions, REST 7.1, read 2026-12-29): `PUT` and `DELETE`
with no body, scope `vso.work_write`; Get Comments' `$expand=reactions` gives `reactions[]` (`type`, `count`,
`isCurrentUserEngaged`), no names. Assumed: `$expand` changes nothing else beside `$top` and `order`; a second `PUT` of
the same, or a `DELETE` of one not given, is accepted or answers 409 (read as "already done", without Undo); one person
may give several kinds, as the web allows.
