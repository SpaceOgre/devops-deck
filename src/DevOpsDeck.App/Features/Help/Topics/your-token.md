DevOpsDeck signs in with a personal access token, or with the Azure CLI (below). You make the token in Azure DevOps. It is kept by the system's secret store (Windows Credential Manager, or the macOS Keychain), never in a file, the team profile or the log.

## What to tick when you make it

Needed:

- **Code**: read and write
- **Build**: read and execute
- **Work Items**: read and write
- **Project and Team**: read

Optional, and what you miss without it:

- **Pipeline Resources**: use. Without it you cannot answer a deploy approval from the app.
- **Identity**: read. Without it some mentioned people show as unknown users.
- **Graph**: read. Without it you see initials instead of pictures.
- **Test Management**: read. Without it there are no test results or coverage.
- **Wiki**: read. Without it there is no Wiki page, and the search finds no wiki pages.
- **Wiki for editing**: Wiki: read and write, in place of read. Without it the wiki can be read, not edited.
- **Variable Groups**: read. Without it the Pipelines page has no Library tab.
- **Variable Groups for editing**: Variable Groups: read, create & manage, in place of read. Without it the Library can be read and not changed. It lets the token change every group you may change.
- **Code for tag messages**: Code: read, write & manage, in place of read and write. Only a message on a new tag needs it, and it also lets the token create and manage repositories. Without it a new tag has no message.

Microsoft is retiring tokens made for all organisations. Make one for yours only.

## What it can do

[Settings › Connection](place:settings-connection) lists it. A check sends one small read per scope and changes nothing. It runs once by itself before you finish connecting, so you see what will be missing, once after you replace the token, and when you press **Check again**. The result and its time stay on this computer until the token changes, never the token itself.

- **Works** means that reading works. **Writing is never tested**; **Show each scope** says so, or what you have done for real with the token.
- **Refused**: Azure DevOps said no: the scope is missing, or your account lacks the permission. Azure DevOps does not always say which.
- **Could not check** means that no clear answer came. Try again later.
- **Deploy approvals** cannot be checked with a read. Once you have answered an approval it says when that worked. It stays "not certain", because another scope allows it too.

To change what the token may do, edit it in Azure DevOps (**Add it** opens the page), then check again.

## Connect to another organisation

**Switch…** in [Settings › Connection](place:settings-connection) asks for that organisation, a token for it, and the project and team. Until the last step nothing changes: the connection you have, its token and its stored lists stay. The last step says what is then removed, and can export the team profile first.

## Replace it

**Replace…** checks the new token first. The old one is used until the new one has signed in and sees your project. If the new one belongs to someone else, the app says whose it is and asks once more. It does the same when the new one cannot see another of your projects.

## With the Azure CLI

If you use the Azure CLI (`az`) on this computer, the app can use its sign-in in place of a token. There is nothing to make, store or renew. It can do everything you can do in Azure DevOps; a token can be limited to what the app needs. Every change still asks first, as with a token.

Choose it when you connect, or with **Change…** in [Settings › Connection](place:settings-connection). Your project, team, lists and drafts stay, and your token is removed only once the new way has worked.

- **Sign in…** opens a window where the Azure CLI signs you in on this computer. Other tools that use it are then signed in too. The app opens it only when you press the button, and reads nothing in it. You can also copy the command and run it yourself.
- **When the sign-in expires**, a line at the top says so. Sign in there, or press **Try again**.
- **If it does not work**, your company may not allow it, or your organisation may not be connected to Microsoft Entra ID. An access token may still work.

The app asks the Azure CLI for a key about once an hour and keeps it in memory only, never on disk or in the log.

## Where it is sent

To your organisation's own address, and to two Microsoft services: `vssps.dev.azure.com`, for profile pictures and for names of mentioned people, and `almsearch.dev.azure.com`, when you search work items, code or the wiki.
