# Tracker

The changes view of a workspace tracked in managed mode: its pending changes as a list of tickets. Only the web client has it. `ChangeBoard` holds it on the server; the wire side is in the protocol document.

## Who gets in

The owner, the accounts of the workspace and, where it is allowed, people without an account. Each has a level (Reporter, Developer, Manager or Admin, each doing what the one below it does); a Reporter and someone without an account reach the tracker and nothing else of the workspace.

People are shown by their account's name of now, with a checkmark while it is verified, and those without an account as `Anonymous` with their symbol.

## Changes

A change is a ticket with a discussion and an AI work thread. The discussion is the people's comments, which a Developer can lock against Reporters. The work thread is what was sent to the AI and what it answered, without the work on the way.

A change has no session until its first prompt is sent, which starts one as `StartChange` does but with the change's title; later prompts are queued in it. A change made in the normal view appears in the tracker, and one deleted there disappears. Its status (Open, Working, Paused, Ready, Complete, Merging, Done) is read from the session, not stored. A merged change stays, with its conversation saved when its session is removed; its unsent prompts are discarded.

## Prepared prompts

Prompts are written before they are sent, several at a time, so that a small one can go to the AI while a larger one is still being written. A new change starts with one, which its reporter may edit. Developers may edit all of them, and may give a reporter, or a Reporter account that commented, one prompt or all of them.

Everyone who sees a prompt watches it change. The server orders the edits: each replaces one stretch of the text at the revision its author saw, and the server restates it over the edits made since (it keeps the last 200) before applying and announcing it. A client keeps the server's text, at most one edit of its own on the way, and what was typed since; it restates its pending edit the same way (`TextSplice.After`) when another's arrives. Sending names the revision, so nobody sends text they have not seen. Those who wrote a prompt and have a verified account, and the owner, are credited as co-authors of the change.

## Storage

`changes/<workspace id>.json` in the data folder holds the changes of a workspace, written shortly after each change to it; `changes/<change id>.work` holds the conversation of a merged change. Neither carries a version.
