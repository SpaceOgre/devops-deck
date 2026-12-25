The app creates git tags: a new version from the Releases page, or any other tag. Tags on pull requests and work items are something else; see [Sent at once](help:sent-at-once).

## Where

- **Releases page**: **New tag…**, or the tag button on the next version to tag. This needs versioning in the [team profile](help:team-profile).
- **Any repository**: "New tag" in the palette (Ctrl+K).
- **More** on a pipeline run, or on a completed pull request.

## What a new tag can start

A tag can start pipelines, and those can deploy. The dialog says what the last tags like it started. When it cannot tell, it lists what your [team profile](help:team-profile) deploys from tags and guards production; without such deploy targets it cannot warn you. A pipeline of another repository that starts on these tags may not be listed.

If the tag may deploy to production a version older than what runs there, or one that cannot be compared, you type the environment's name.

Only a click, or Space on the focused button, creates the tag, never Enter. Right before sending, the app checks again that the name is free, that the commit is still on the branch, and what runs where.

The app never moves or deletes a tag, and there is no Undo. Remove one in the browser.

## The token

A tag needs **Code** (Read & write). A tag with a message needs **Code** (Read, write & manage), which also lets the token create and manage repositories. If the message is refused, **Create without the message** makes the tag without it.
