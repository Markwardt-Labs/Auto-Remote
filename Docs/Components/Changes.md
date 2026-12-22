# Changes

A workspace has a tracking mode that decides how git is managed: None (no repository is shown or touched), Full (git works as a repository is used by hand, with raw views and controls) and Simple (Auto Remote manages git and sessions, so the user works in changes and never sees git). It is set when the workspace is created and in its settings; new workspaces take the default of the AI environment. Side sessions follow their workspace.

## None

The server answers git status with "not a repository" and refuses every git command, so every client hides the version section, the history tab and the commit options. An existing `.git` folder is left alone.

## Simple

Switching to Simple prepares the folder: it becomes a repository when it is none (never inside a larger one), gets a repository-local identity when git knows none, gets a first commit when it has none, and must have a branch checked out. The main session is the workspace itself and stays on the head of its branch with no changes, so it always shows the current stable state. It takes no prompts, loops, delegated tasks or side sessions (changes take their place); git commands that change anything are refused, the list of uncommitted changes is always empty, and the version section, uncommitted changes, refs, remotes and session controls are not shown.

### Pending changes

A change is a side session the server manages. Sending a message with no change focused starts one: the AI of the workspace titles the request in the way commit messages are written, and a session on a branch of its own is made from the current commit. The first commit of the branch is empty and holds the title as its message, and the request is the session's first task. Every change has its own session, which is shown at once.

Whenever the session of a change ends its work, its title is written again by the AI as the title of the whole change and a commit with that title as message is made on the branch, with whatever the work left uncommitted. The title is shown at the top of its chat tab.

A change can be marked complete by the user while it is focused; it becomes incomplete again as soon as it starts working. Auto Merge in the workspace settings can also mark it to be merged then: Off never does, Owner does when the owner marks it complete, and On also does when a guest who may merge marks it. The list under the workspace title holds the pending changes with complete ones first, each with a Merge button once complete, and a New Change row that focuses no change. The web client also shows the changes as a tracker. With no change focused the chat holds no history, only a message to prompt for a new change.

### Integration

Merge marks a complete change to be merged. While any change is marked, the list shows an Integrating row that cannot be switched to. The server takes the marked changes one at a time: the branch is checked out and squashed to one commit with the change's title, rebased onto the main branch with the AI of the workspace resolving conflicts, and the main branch is fast-forwarded to it, which updates the files of the workspace to the new head. The branch is deleted and the session removed, then the next change is taken. A change that fails stays complete, shows the error and can be merged again. Marked changes continue once the server is up again (and, in an isolated workspace, its machine): the branch to merge into is remembered, a rebase or merge that was cut short is aborted first, and a branch that is already gone counts as merged.

The main session must have no uncommitted changes for a merge, so marking a change for merge is refused while it has some, and with no change focused the chat offers Discard Changes (a reset of the workspace, which is the one git command Simple allows, and is refused while a merge runs). Tracking cannot be switched away from Simple while changes are pending, and cannot be switched to Simple while the folder has uncommitted changes or the main session is working.

### History

The history tab lists the main line of the branch (first parents only, so the graph is a straight line) with title, author and date; refs and hash are left out. Focusing a commit shows its author, co-authors, committer and changed files. A merged change is authored by whoever started it, with everyone else who prompted it as co-authors, and committed by whoever asked for the merge.
