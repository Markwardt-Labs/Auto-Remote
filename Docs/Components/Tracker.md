# Tracker

The simple interface of a workspace tracked in simple mode: its pending changes as a list of tickets. Only the web client has it. `ChangeBoard` holds it on the server; the wire side is in the protocol document.

## Who gets in

Every connection to the tracker has a level, and each level does what the one below it does.

| Level | May also |
| --- | --- |
| Reporter | See the changes, report one, comment, and edit prepared prompts it was given access to. Reaches nothing else of the workspace, so the full interface and the apps refuse it. |
| Developer | Send prepared prompts, pause, resume and stop, mark complete or incomplete, merge, delete changes, manage access to prompts, lock comments, and use the full interface. |
| Manager | Create, edit and revoke keys below Manager, and move them between those levels. |
| Admin | Change the workspace settings that stay within the workspace (not tracking, sandboxing or what else reaches beyond it). |

The owner is always highest. A guest key has one level. Its holder manages only keys below that level and gives only levels below it, so a Developer or Reporter manages none, a Manager makes Developers and Reporters, an Admin Managers too, and only the owner makes Admins. The level is what counts rather than a separate right, so that each really holds everything below it. A key made by a key never outlasts it, and revoking a key can take the keys it made, and theirs, with it.

Public access is a switch of the workspace. It lets anyone with the link (`https://host:port/#public=<workspace id>`) in as a Reporter under a name they type, without a key, so it needs no isolation: what a Reporter writes reaches the AI only when a Developer sends it. Someone from the public can never be given more; their say over the first prompt of their own change can only be taken away. A guest key is what gets anyone more.

A typed name is shown apart from the name of a key or the owner, with a short tag from a secret the browser keeps, so that nobody passes for another. The public is limited: 100 connections per workspace and 10 per address, 10 writes a minute per address and 60 per workspace, and 900 prompt edits a minute per address. Ending public access, or simple tracking, drops them.

## Changes

A change is a ticket with a discussion and an AI work thread. The discussion is the people's comments, which a Developer can lock against Reporters. The work thread is what was sent to the AI and what it answered, without the work on the way.

A change has no session until its first prompt is sent, which starts one as `StartChange` does but with the change's title; later prompts are queued in it. A change made in the full interface appears in the tracker, and one deleted there disappears. Its status (Open, Working, Paused, Ready, Complete, Merging, Done) is read from the session, not stored. A merged change stays, with its conversation saved when its session is removed; its unsent prompts are discarded.

## Prepared prompts

Prompts are written before they are sent, several at a time, so that a small one can go to the AI while a larger one is still being written. A new change starts with one, which its reporter may edit. Developers may edit all of them, and may give a reporter, or a key holder of the Reporter level who commented, one prompt or all of them.

Everyone who sees a prompt watches it change. The server orders the edits: each replaces one stretch of the text at the revision its author saw, and the server restates it over the edits made since (it keeps the last 200) before applying and announcing it. A client keeps the server's text, at most one edit of its own on the way, and what was typed since; it restates its pending edit the same way (`TextSplice.After`) when another's arrives. Sending names the revision, so nobody sends text they have not seen. Those who wrote a prompt and have a key, and the owner, are credited as co-authors of the change.

## Storage

`changes/<workspace id>.json` in the data folder holds the changes of a workspace and whether it is public, written shortly after each change to it; `changes/<change id>.work` holds the conversation of a merged change. Neither carries a version.
