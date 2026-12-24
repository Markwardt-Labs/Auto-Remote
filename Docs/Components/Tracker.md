# Tracker

The changes view of a workspace tracked in managed mode: its pending changes as a list of tickets. Only the web client has it. `ChangeBoard` holds it on the server; the wire side is in the protocol document.

## Who gets in

The owner, the accounts of the workspace and, where it is allowed, people without an account. Each has a level (Reporter, Developer, Manager or Admin, each doing what the one below it does); a Reporter and someone without an account reach the tracker and nothing else of the workspace.

People are shown by their account's name of now, with a checkmark while it is verified, and those without an account as `Anonymous` with their symbol.

## Changes

A change is a ticket with a discussion and an AI work thread. The discussion is the people's comments, which a Developer can lock against Reporters. The work thread is what was sent to the AI and what it answered, without the work on the way.

A change has no session until its first prompt is sent, which starts one as `StartChange` does but with the change's title; later prompts are queued in it. A change made in the normal view appears in the tracker, and one deleted there disappears. Its status (Open, Working, Looping, Paused, Ready, Complete, Merging, Done) is read from the session, not stored, except that a closed change is Declined or Duplicate. A prompt can be sent to repeat in a loop, and a complete change takes none. Developers set Auto Complete and Auto Merge on a change, also before it has a session, which the session then starts with. A merged change stays, with its conversation saved when its session is removed; its unsent prompts are discarded.

Developers close a change that will not be done, with a reason or the change that already covers it. Closing keeps the session and its work, so reopening loses nothing, but refuses one that is being worked on or merged and pauses whatever of it waits (a queued prompt, a loop, work held for the usage limit). A closed change takes no prompts and cannot be completed, in the normal view either, while its discussion goes on, and it stays even when its session is deleted.

## Following

The list is not grouped by status. What the reader tracks comes first, and each part is ordered by last activity: a report, a comment, an edit or sending of a prompt, a prompt or reply in the session, a merge, closing or reopening. Accounts and the owner track changes; someone without an account cannot.

A change follows someone who reported it, commented on it or tracks it. It is unread while it has news (a comment, a reply of the AI, a merge, closing or reopening) since they last looked, which the client says with `SeeChange` once the change is on screen. Only those a change follows are remembered. The web client raises a browser notification for such news and for a change becoming ready, merged or closed, only while the page is open, since nothing is sent otherwise.

## Files

Accounts and the owner attach files to a report or a comment; someone without an account cannot, so that the server stores nothing for those it cannot tell apart. A post carries up to 10 files and 20 MB, and `Reporter` accounts upload at most 100 MB an hour each and 500 MB a workspace. Prepared prompts name which of the change's files go with them, the first prompt the files of the report; sending attaches them to the session as files of a chat message. Only PNG, JPEG, GIF and WebP are drawn in the page, and everything else is downloaded, so that an uploaded file cannot run as part of it.

## Moderation

Developers delete comments. Managers block someone without an account from the comment or change they posted: both the browser and the address it posted from can no longer report, comment or edit, while accounts from that address are not affected. A new address and a new browser get around it, and behind a proxy that hides addresses one block stops everyone without an account who posted through it.

## Prepared prompts

Prompts are written before they are sent, several at a time, so that a small one can go to the AI while a larger one is still being written. A new change starts with one, which its reporter may edit. Developers may edit all of them, and may give a reporter, or a Reporter account that commented, one prompt or all of them.

Everyone who sees a prompt watches it change. The server orders the edits: each replaces one stretch of the text at the revision its author saw, and the server restates it over the edits made since (it keeps the last 200) before applying and announcing it. A client keeps the server's text, at most one edit of its own on the way, and what was typed since; it restates its pending edit the same way (`TextSplice.After`) when another's arrives. Sending names the revision, so nobody sends text they have not seen. Those who wrote a prompt and have a verified account, and the owner, are credited as co-authors of the change.

## Storage

`changes/<workspace id>.json` in the data folder holds the changes of a workspace and those blocked from it, including the address each anonymous post came from, written shortly after each change to it; `changes/<change id>.work` holds the conversation of a merged change, and `changes/files/<change id>/` its attached files, which go with the change. None carries a version.
