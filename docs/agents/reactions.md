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

## Reactions on the phone

A comment of a work item's Discussion has the chips under its text and the face at the end of the author's line
(`ReactionViews`); the face opens a sheet with the six (`ReactionSheet`, never saved). One tap gives or takes back: **no
question, no toast for a success**, not behind Change pull requests. The rules are the [likes'](pull-request-threads.md#likes-on-the-phone),
in one place (`Taps`, which `ReactionTaps` and `CommentLikes` use):

- Likes and reactions wait their turn in one line, and a second tap on the same one does nothing meanwhile.
- What shows changes once Azure DevOps has accepted it; a read begun before that does not undo it, also on a page opened
  again. Only the chips are drawn again (`ReactionSlot`, `WorkItemCommentSnapshot.WithoutReactions`), never the card.
- Without a clear answer the next tap after a read that failed only reads, one read at a time, and says that it is still
  not known. 409 is "already so". A refusal hides nothing, and has the sheet a comment has.
- On another project's item the counts alone show. The client reads the item's project before each write.

**Requests**: 3 for one (the project check, the write, the comments), plus the names the comments' texts need. Both
writes are exact lines of `PhoneWrites`: the type is one of the six, and there is no body.

**Not verified on a real organisation.** Documented (Comments Reactions, REST 7.1, read 2026-12-29): `PUT` and `DELETE`
with no body, scope `vso.work_write`; Get Comments' `$expand=reactions` gives `reactions[]` (`type`, `count`,
`isCurrentUserEngaged`), no names. Assumed: `$expand` changes nothing else beside `$top` and `order`; a second `PUT` of
the same, or a `DELETE` of one not given, is accepted or answers 409 (read as "already done", without Undo); one person
may give several kinds, as the web allows.
