There is an Android app of DevOpsDeck, for reading your work, pipelines, wiki and code, and answering on the way.

## Installing it

It needs Android 15 or later and is not in Google's store. Download the `.apk` file of a release on the phone and open it; Android asks once whether the browser may install apps. A later version goes over it in the same way and keeps the token and the settings.

## New versions

A released app asks GitHub once a day, when you open it, whether there is a newer one, without your token. A card in My work and a dot on Settings say so; **Download in browser** in About gets the file. It installs over the app you have. The switch in About turns the question off.

## What it can change

It can comment (on a pull request as a new comment, not a reply), edit your own comments and those long texts of a work item that are Markdown, change a work item's status, approve or reject a deployment that waits for you and, only when you turn on **Change pull requests** in its Settings, vote on pull requests, publish your own drafts, set or cancel auto-complete, edit their descriptions, and add images there. Images in work items need no switch. **Start deployments** in its Settings, off at first too, lets it deploy, redeploy and roll back what the team profile describes, and tag the next version; each asks for your fingerprint or screen lock. It changes nothing else in Azure DevOps.

## Its token

The phone has a token of its own, which it keeps encrypted. Reading needs **Code**, **Work Items** and **Project and Team** (Read), and more for pipelines, tests and the wiki; the app says which boxes to tick.

Writing is optional: **Work Items** (Read & write), **Pull Request Threads** (Read & write) and **Pipeline Resources** (Use), each only for what you want to do. What **Change pull requests** turns on needs **Code** (Read & write), which would also let whoever has the token push code. **Start deployments** needs **Build** (Read & execute), and **Code** (Read & write) to tag a version.
