# Changes

A workspace has a tracking mode that decides how git is handled: None (no repository is shown or touched), Full (git works as a repository is used by hand, with raw views and controls) and Managed (Auto Remote manages git and sessions, so the user works in changes and never sees git). It is set when the workspace is created and in its settings; new workspaces take the default of the AI environment. Side sessions follow their workspace.

## None

The server answers git status with "not a repository" and refuses every git command, so every client hides the version section, the history tab and the commit options. An existing `.git` folder is left alone.

## Managed

Switching to Managed prepares the folder: it becomes a repository when it is none (never inside a larger one), gets a repository-local identity when git knows none, gets a first commit when it has none, and must have a branch checked out. The main session is the workspace itself and stays on the head of its branch with no changes, so it always shows the current stable state. It takes no prompts, loops or side sessions (changes and their cycles take their place); git commands that change anything are refused, the list of uncommitted changes is always empty, and the version section, uncommitted changes, refs, remotes and session controls are not shown.

### Pending changes

A change is a side session the server manages. Sending a message with no change focused starts one: the AI of the workspace titles the request in the way commit messages are written, and a session on a branch of its own is made from the current commit. The first commit of the branch is empty and holds the title as its message, and the request is the session's first task. Every change has its own session, which is shown at once.

Whenever the session of a change ends its work, its title is written again by the AI as the title of the whole change and a commit with that title as message is made on the branch, with whatever the work left uncommitted. The title is shown at the top of its chat tab.

A change can be marked complete by the user while it is focused. Auto Merge in the workspace settings can also mark it to be merged then: Off never does, Owner does when the owner marks it complete, and On also does when a guest marks it. The list under the workspace title holds the pending changes with complete ones first, each with a Merge button once complete, and a New Change row that focuses no change. The web client also shows the changes as a tracker. With no change focused the chat holds no history, only a message to prompt for a new change.

### States

A change is open, complete, being merged or closed, and only an open one is worked on: prompts, queued inputs, loops and resuming are refused otherwise, and while it is being merged so is whatever would change its files (scripts, stopping, deleting). Marking incomplete is the way back from complete. It is marked complete only once it is settled: nothing running, queued, paused, held for the usage limit or looping, so nothing arrives after the mark. A loop is cancelled along with it only when the user confirms that. One turn per change (`ChangeGate`) covers both what gives it work and what marks it, and `PromptService` checks the state again as a prompt is delivered, so no path around the request handler reaches a complete change.

A message sent with Repeat starts a change that loops: the loop runs inside the one change, which shows as looping until the loop ends.

### By itself

Auto Complete on a change marks it complete once the work it does now, or the next it is given, ends well and nothing else waits; a loop counts as one piece of work, so it is over first. Work that fails, is stopped or is reported as unfinished does not count, and neither does work done before the user stopped, cancelled or marked it incomplete. Auto Merge on a change marks it to be merged when it is marked complete, by hand or by itself, whatever the workspace setting says; turning it on for a complete change does not merge it. A merge that fails leaves the change complete with the error and is not tried again. Both are off for a new change and can be chosen as it is started.

### Cycles

A change cycle starts a new change with the same prompt time after time: the loop of managed mode across changes rather than inside one. It waits its interval, ends by the same conditions as a loop (runs count changes), and keeps two counts of its changes. Working ones are open: with fewer than the minimum one is started at once, and at the maximum none is. Completed ones are complete or being merged: below the minimum (together with those working) one is started at once, and none is while they would pass the maximum, counting the working ones where the cycle completes by itself. A cycle's changes complete by themselves unless turned off and do not merge unless turned on.

A cycle starts one change at a time, holds while one of its changes has an error or the usage limit is reached, and pauses with the reason when a change cannot be started. It is refused when its counts contradict each other, when it has no time between changes and no maximum of working ones, and when it merges its changes yet wants some kept complete. Its first change is titled by the AI and the later ones are numbered after it. Cycles are kept with their workspace, which tells the clients of them in the catalog, and are listed in the main view below the place to prompt. Developers manage them.

### Integration

Merge marks a complete change to be merged. While any change is marked, the list shows an Integrating row that cannot be switched to. The server takes the marked changes one at a time: the branch is checked out and squashed to one commit with the change's title, rebased onto the main branch with the AI of the workspace resolving conflicts, and the main branch is fast-forwarded to it, which updates the files of the workspace to the new head. The branch is deleted and the session removed, then the next change is taken. A change that fails stays complete, shows the error and can be merged again. Marked changes continue once the server is up again (and, in an isolated workspace, its machine): the branch to merge into is remembered, a rebase or merge that was cut short is aborted first, and a branch that is already gone counts as merged.

The main session must have no uncommitted changes for a merge, so marking a change for merge is refused while it has some, and with no change focused the chat offers Discard Changes (a reset of the workspace, which is the one git command Managed allows, and is refused while a merge runs). Tracking cannot be switched away from Managed while changes are pending or cycles exist, and cannot be switched to Managed while the folder has uncommitted changes or the main session is working.

### History

The history tab lists the main line of the branch (first parents only, so the graph is a straight line) with title, author and date; refs and hash are left out. Focusing a commit shows its author, co-authors, committer and changed files. A merged change is authored by whoever started it, with everyone else who prompted it as co-authors, and committed by whoever asked for the merge.
