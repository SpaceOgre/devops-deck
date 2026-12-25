# Images in texts

How an image is added to a comment, a description or acceptance criteria on the desktop: from paste, drop or a file to the
address in the text. The root [AGENTS.md](../../AGENTS.md) rules apply: read it first. How images that are already in a text
are shown is in [Markdown](markdown.md#markdown). The phone adds them to a comment on a work item: [its own part](android-writing.md#images).

## What must stay true

- **Nothing leaves before the last yes.** Adding, removing, writing, the preview, Review and Edit's check upload nothing.
  `TextImages.UploadAsync` is called by the message dialog's confirmed send (`DialogImages.SendAsync`) and by Edit's Save
  (`EditImages.UploadAsync`) alone; `Only_a_confirmed_send_reaches_an_upload` lists the callers.
- **Each image is uploaded once.** One that is in Azure DevOps has its address (`UploadedImage`) and is never sent again: not
  by Try again, not after a refused text. The clients send an upload once and never repeat it (`AdoHttp.PostBytesOnceAsync`).
- **A text never goes without its images.** The first upload that does not go through ends the send: no other image and no
  text is sent.
- **Only what the text shows is uploaded.** `ImagePlaces.Find` asks the preview's own parser where the text shows a listed
  image, so one whose line was deleted, or stands in code, is not uploaded, and its row and the count say so.
- **The answered address is data from outside.** `AttachmentAddress` takes it only when `AdoOrganization.Owns` it (not
  widened) and it is exactly the uploaded file's, however the answer escapes it; it is written as .NET writes it. Anything
  else is not used, not asked for again, and the person is told to remove the image.
- **A file goes to the organisation alone**: an upload follows no redirect. One answered with a redirect did not arrive; one to the sign-in page is `SignInRequired`.
- **What was typed outlives a failed upload and a refusal**: the dialog comes back, or a comment that can be a draft becomes
  one ([below](#sending)).
- **The app stays on its connection.** Before each upload, and before the text, it checks that the connection is the one that
  was confirmed.
- **Where the picture was taken stays on the computer** ([below](#what-is-taken-out-of-a-file)).
- **Never in the log**: a name, a size, an address. A refused upload is not recorded as a refusal of the comment's or the
  edit's scope (`ActionFailedException.IsBeforeWrite`).

## The parts

| Part | What it does |
|---|---|
| `PrepareImage`, `ImageFormats`, `ImageHeader`, `ImageMetadata`, `ImagePlaces`, `TextImage` (Core, shared with the phone) | A file checked by its content (PNG, JPEG, GIF, WebP; never SVG), at most 20 MB and 70 million pixels (read from its header, nothing is decoded), an ASCII name the text does not use yet, not even in a line without its image (`image-1.png` for a screenshot), what is in it taken out; where a text shows an image |
| `ImageTarget` | Where a text's images go: the request the dialog shows and the upload that sends it. `ForWiki` puts them among [the wiki's own](wiki.md#pictures-new-pages-access). A new place is a new builder here |
| `TextImages` | One text's list, at most ten: add, remove, count, what a dialog says, the uploads and what failed. No Avalonia type |
| `LocalImages` | The preview's images, from memory. Every other image stays a placeholder and nothing is requested |
| `UprightPicture` | Turns a photo stored lying for the preview and the small picture: the app's decoder does not. One already sent still shows lying in the app |
| `ImageInput`, `TextImagesView` | The view's side: a box's paste and drop, and the row and list under it |
| `DialogImages` (`ActionPipeline.Imaging`), `DialogImageInput` | The message dialog's, beside its mentions and drafts |
| `EditImages` | The Edit form's texts as one |

**Another editor** makes a `TextImages` with its target and its words (`ImageWords`), sets `img:ImageInput.Images` on its box,
puts a `TextImagesView` under it and `Failure` where it always shows, gives the list's `LocalImages` to its `MarkdownView` (`Images` and `Addresses`), tells
`TextChanged`, and calls `UploadAsync` in its confirmed send.

A message takes images when its request has them: `ActionRequest.WithImages(ImageTarget…)`. The four are a comment on a work
item, and on a pull request a comment, a reply and a comment on a line.

## Adding one

- **Paste**: the box pastes text itself, untouched, so mentions stay. Beside it `ImageInput` looks at the clipboard: only when
  that holds **no text** is a file or a picture on it added. A cell copied from an office program comes as both: the text wins.
- **Drop** files on the box, or **Add image…** (the file dialog). A folder, or a file that cannot be read, is refused in words.
- The text gets `![name](name.png)` on a line of its own at the caret (at the end, when the box was never clicked into).
  × takes the image and its lines out. The change goes through the box's own editing, after `MentionDraft.Expect`, so Undo
  brings the line back, and the image with it (`TextImages` keeps the last ten removed).
- From the paste until the file is read, Confirm and Save as draft are off. A clipboard that does not answer in 2 s adds nothing.
- A line the box has no room for is refused, never cut. One over 10 MB says that the app will not show it.
- A line that names an image file nobody added is said (`Missing`), not refused: an older text can hold one.

## Sending

| When | Requests, in order |
|---|---|
| A work item's comment, or Edit's Save | the project check, `POST {project}/_apis/wit/attachments?fileName=` once per image, then the comment or the PATCH |
| A pull request's comment | `POST {project}/_apis/git/repositories/{id}/pullRequests/{id}/attachments/{name}` once per image, then the comment |

A pull request's file has its name in its address, so the app adds twelve random characters (`ImageTarget.NewFileName`); the
technical block shows that name. The technical block shows the uploads first, their body in words, and an address not known
yet as "(the address … gets when it is uploaded)".

What can happen:

- **An upload is refused**: the dialog opens again with the text, its people and the images, "Not sent" and why; the button
  says Try again. Edit goes back to its fields and says it above them; Review and its check come again.
- **An upload has no clear answer**: the same, and it says that trying again can leave a copy no text shows. On a pull request
  the next try has another name.
- **The text is refused after the uploads**: the dialog opens again and says that the images are in Azure DevOps already. No
  draft is made beside it (`MessageDraft.ComesBack`, decided anew at each send). Edit closes as before and keeps the text,
  now with the addresses.
- **A dialog that came back is closed, or the connection, profile or project changes during the uploads**: a comment on a pull
  request is kept as a draft, with the addresses known, without the other images, and the notice says both. A work item's comment has
  no drafts, so its text goes, as without images.
- **The text may have arrived**: the rules for that stay as they are. The dialog does not come back, and a draft that is kept
  has the addresses.
- **Cancel after an upload** leaves the image in Azure DevOps, where no text shows it. The app deletes nothing.

**A draft comment cannot hold images yet**: Save as draft says so while the text shows one that is not uploaded.
Edit keeps them in memory with the typed text (`KeptEdit.Images`), until the app closes: at most 200 MB for all edits, then
the images of the oldest go, and the notice says whose.

## What is taken out of a file

`ImageMetadata.Remove` copies only what a picture needs to look the same (its size, colours, colour profile, animation) and
leaves the rest out, also what stands after the image's end. The picture's own data is copied as it is, so nothing is lost
in quality. What goes:

- **JPEG**: EXIF (place, camera, time, its small picture), XMP, IPTC, comments and what a program added.
- **PNG**: text, time, EXIF and every chunk the app does not know. **WebP**: EXIF and XMP. **GIF**: comments, texts to draw
  and program data, but not the repeat count.
- **A colour profile stays**, since the colours need it. It can name the screen or the camera model it was made for.
- **Which way is up** is kept as one number in an EXIF part that holds nothing else, because turning a JPEG means
  compressing it again.
- A file it cannot read to its end is refused, not sent as it is.

## Documented and assumed

- Documented: Attachments - Create (work items: `id` and `url` in the answer, 200 or 201; larger files in chunks, which the app
  never needs) and Pull Request Attachments - Create (201).
- Assumed: that the answered `url` works as an image's address in a work item's comment and Markdown field and in a pull
  request's comment, and that a file whose EXIF holds only its orientation is shown upright.
- Not said: whether a file no text names is ever removed. An image that is only in a text is not in the work item's
  Attachments list, as on the web.
- Not yet tried against Azure DevOps.

The client's 60 seconds are for the whole upload, so a large image on a slow line can end without a clear answer. The app
shows no image over 10 MB, so a larger one stays a placeholder in the app after it is sent.

## Fixtures and `--action`

`add-image:<path>` adds a file to the message shown, `description-image:<path>` and `acceptance-image:<path>` to Edit's texts.
Nothing is uploaded: Confirm stays the person's. In the manifest a path ending in `*` answers any last
segment, and `{fileName}` in the answer is the uploaded file's name. `fixtures/default/uploads/ledger-import.png` is an invented one
(`make_attachment.py`). An upload for a work item works, unless the file is called `not-allowed.png` (403); a comment on 4101
with "refuse this comment" is refused after its image was taken. !4821 takes uploads.

What must change together: `Shared/Images/` (both projects), `AttachmentAddress`, `GitClient.Attachments`,
`WorkItemsClient.UploadAttachmentAsync`, `DialogImages`, `EditImages`, and `AttachmentTests`, `ImageMetadataTests`,
`PrepareImageTests`, `ImagePlacesTests`, `DialogImagesTests`, `EditImagesTests`, `ImageInputWindowTests`,
`UprightPictureTests`.
