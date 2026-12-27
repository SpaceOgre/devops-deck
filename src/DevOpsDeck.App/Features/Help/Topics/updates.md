A released version of the app asks GitHub once a day whether there is a newer one, and fetches it from there when you ask, or on its own if you turn on **Download new versions automatically**. The request names only the app. Your Azure DevOps token is never sent to GitHub. An app built from the source never asks. The Android app asks too, when you open it, and leaves the download to your browser.

## What you do

[Settings › About](place:settings-about) shows the new version and what is new. On Windows, **Download** fetches it and **Restart and update** installs it. Nothing is installed until you press that. On a Mac, **Open in browser** leads to its page.

**Look for new versions** turns the daily question off. **Skip this version** hides one.

## What is checked

Only a file signed with the project's key is installed, never an older one. If the new version fails to start, the one before comes back.
