# Side sessions

A workspace can be worked by several AI sessions at once: the main session, which is the workspace itself, and any number of side sessions. Each side session has its own copy of the files, its own chat, scripts and loops, and its AI starts with what main's AI knew. There is no limit on how many exist; the user decides. A side session ends in one of two ways: it is deleted, which throws its work away, or it is integrated, which has main's AI bring its work into main. Both are permanent. There is no undo, backup or recovery.

To the server a side session is a hidden child workspace. It has its own identifier, so prompts, files, git, scripts, loops, saved inputs and events work on it as on any workspace, and clients get it in the catalog's `sessions` rather than among the workspaces.

## Where the files are

A side session is a git worktree on a branch of its own, so the workspace must be the top folder of a git repository with at least one commit. Its folder is `<root>/<workspace id>/<session id>`, where the root is `sessions` in the data folder unless the config names another. It is outside the workspace on purpose: tools that walk the workspace (builds, searches, file watchers, the AI itself) never see the copies. Changing the root only affects sessions made afterwards, since each one records its own. The branch is named from the session's identifier, so renaming a session changes only its label. Renaming or moving the workspace repairs the links between the repository and its worktrees.

A finished delegated task can also become a side session to go on with by hand (Continue Here): its files are the task's result, the changes since its start are what the task changed, its AI is forked from the chat the task came from as for any session, its chat shows the task's report, and it is not brought in by itself.

Otherwise it starts from one of two things, captured when it is made:

- **Current Commit**: the files of main's current commit.
- **Current Files**: main's files as they are, uncommitted changes and new files included. They stay uncommitted in the session.

Clients preselect Current Commit while main is working (its AI or a git action), so that half finished work is left behind, and Current Files otherwise. Either way the server records the starting files as a tree, kept alive by a ref of its own. That snapshot is what "changes since session start" and integration compare with, so what the session commits is covered too. It is built in a copy of the index, which leaves the real one untouched.

Files git ignores are not copied. A workspace can list files and folders to copy into new sessions and name a setup script to run in them. A first task given when the session is made is sent once both succeed, as unattended work, unless a usage window is at or past the maximum, since going past it takes the user's word. When it is not sent, the session is still usable, and it keeps the reason and the unsent task until the user prompts it.

## Speculation

A speculation is a side session that only answers one question, which Speculate in Send Options starts from the main session (`Speculate`, with the starting files and the question; capability and effort travel in the question as for any prompt). It is named Speculation, which any number of sessions may share, runs on this server, and is brought into nothing. It is made like any side session (worktree, setup, a fork of main's finished exchanges) but its standing instructions tell the AI to change and commit nothing and to give a complete answer, and the question is sent as unattended work once it is set up. Its record says it is a speculation (`isSpeculation`) and keeps the question as the user wrote it, without the lines that carry capability, effort and attached files.

The server refuses everything on it except deleting it, and clients list it but never open it. When the work of its AI ends well, its last reply is added to the main workspace's chat as a response (a message with `isResponse` and the `question`, stored and published like any message) and the session is removed as a deleted one is. Any other end (the AI could not finish, the work was stopped or failed, the question could not be sent, setup failed, or a usage window is at or past the maximum) removes it too and leaves a note in the main chat instead; a pause for the usage limit waits. A speculation that is still there when the server starts was cut off and is removed with a note. Deleting one by hand adds nothing to the chat.

## Changes

In a workspace tracked in Simple mode the sessions are pending changes the server manages: they have a title, are completed and merged by the integration, and are not renamed, brought in or compared by hand.

## What the AI knows

The session's AI conversation is a fork of main's that holds only main's finished exchanges: work main is in the middle of is left out, and the side's AI could otherwise believe it should continue it. A main session without any gives the side a fresh conversation. The fork is closed and loaded again for the side, so it takes over none of the tools that act for main. It starts with main's AI settings, and with a copy of main's own saved prompts and the global ones main turns off.

The chat is separate from the conversation and starts empty. An empty log is stored when the session is made, and it is never filled from the AI conversation, even if the log is lost, so main's history can never show up as the side's. Standing instructions, which are not part of the chat, tell the AI where it works, what it started from, that the earlier conversation is background it must not continue, and what git it must not do.

## Git

A side session can read history and changes, commit and discard. The server refuses branch switching, merging, rebasing, squashing, pulling, remote and tag changes there, and syncing does nothing. Its commits are never pushed. In main, git actions refuse the branches of side sessions, and history shows each one as its own kind of ref under the session's name, from the moment the session exists. The AI and scripts are only told these rules; the shell is not a sandbox.

## Bringing it into main

A session is brought into main by main's AI rather than by git (the server calls this an integration). The AI can adapt the work to whatever main has become, handle conflicts as it goes, and use git or edit files as it sees fit. It runs unattended, so the AI decides conflicts itself, and nothing checks its result.

1. It can start once the session has no AI work, loop, queued work, queued input, work to be done again, commit still to come, running script or delegated task under way (including results its AI has yet to be told), and is not paused at the usage limit. From then on nothing in the server can prompt it. The session is locked as `Integrating`; a client showing it switches to main.
2. A fork of the side's AI writes a short handoff about the side's own work. The server writes it, the list of changed files and the diff against the starting snapshot into a folder beside the session's.
3. Main's AI is given read-only access, for its file tools, to the session's folder and that folder. The access is given again whenever main's AI session is reopened.
4. The request gets a turn of its own, once main is free (it never joins other work, so its changes get a commit of their own). Every session ready to come into the same chat is asked for in the same turn, and the AI decides how to combine them. The turn goes before main's queued inputs and loop, but does not wait for tasks main's AI delegated.
5. Main's AI calls `finish_integration` for each session it brought in. From then on, the work main is doing can be stopped but not cancelled, because reverting it would throw away the only copy of the session's work. The server then removes the access and everything of the session: folder, branch, starting snapshot, chat, AI conversation, saved inputs, records of delegated tasks and integration files. The handoff and the changed files stay in main's activity. The turn's changes are committed when `commitBringIn` is on (the default), which the Queued section of the stored inputs can turn off.

The finish tool is on every workspace's AI at all times, not only during a bring-in, because an AI only sees a change of its tools from its next prompt on. It also confirms delegated results, and does nothing for an identifier that is not under way. A delegated workspace is not offered it.

While a session is being integrated, its workspace cannot be renamed or moved, since the request names its folder. A workspace with side sessions can only be moved to a folder holding the same repository.

A turn that ends without confirming a session is followed by one more. A session still unconfirmed after that, or that the AI said it could not bring in (`report_unfinished`), is given back as it is: `Ready` with the reason, no longer brought in by itself, flagged in main's activity, and main's AI is told that main may hold part of its changes. A turn that did not commit because of this holds nothing up. A turn the AI never really had (it could not run) or that the user stopped does not count; a stopped or paused chat gets it once resumed. After a server restart the request is given again. When an integration cannot even be prepared, the session is `Ready` again with the reason, and main reports the failure.

**Bring Into Main when done** (`integrateWhenFinished`) is set for sessions started with a task unless the user chose otherwise, and off for others. Such a session is brought in once work in it ended well and nothing of it is left to run. Work that is stopped, fails or the AI cannot finish does not count, and neither does it once new work is given to the session, until that ends well too.

## Cancelling

Bringing a session in can be cancelled until the finish succeeds. The session is unlocked first, which makes a late finish do nothing, so a cancellation racing the AI leaves the session either whole or gone. Then the access and integration files are removed, a request still waiting is withdrawn and never sent again, and when main's AI already has it and is working, it is told to stop; one that is on its way while it is cancelled is followed by the same message if it still arrives. The rest of main's work goes on. Nothing is undone: main may hold some of the session's changes, which is the user's to clean up, and the AI may make a few more edits before it stops. Integrating again is no different from the first time.

## Deleting, and what protects other files

Deleting a session ends its work and removes all of it, after the client has asked. An integrating session must be cancelled first. A session still being made or set up is first waited for to end, so nothing is added to it afterwards. Deleting the workspace deletes its sessions and their branches even when the workspace folder is kept; a deletion that is refused, such as of a folder too important to delete, is refused before any of them goes. A session that was still being made or removed when the server stopped is removed when it starts.

Removal deletes only what the server recorded making. The recorded folder must be exactly where the server would put one under the recorded root, still resolve to a place inside that root, hold no workspace, other session or home folder, and hold no git repository of its own; links are never followed out. A damaged record or a changed setting therefore leaves files in place and reports it, rather than deleting a workspace or an unrelated folder. The report on the main workspace is a notice, which does not end its loop. A side session whose main workspace cannot be listed is not listed either, until it can be again.

## Clients

All clients show the sessions in a list that opens from the workspace's title, main first. The header names a side session as `workspace / session` with a marker, and so do notifications. The drawer keeps listing workspaces only, and one counts as working when any of its sessions does. A session that is being set up or integrated cannot be opened, and a removed one takes its notification with it. A first task given from a client is followed to its end whatever is on screen. "Changes Since Session Start" is a mode of the file tree. The chat of a side session shows a failed setup, with the unsent task put back into the message box.
