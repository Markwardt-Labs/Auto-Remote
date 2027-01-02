# Unattended Work

The AI is trusted to develop unattended: users give inputs in different ways, the server decides when they run, and the AI does the work, splitting and combining it as it sees fit. The server never judges the work or waits for approval. It schedules, tells the AI what it has to know, carries out the commit settings and records what happened. It does all of this itself, so it happens whether or not any client is connected.

## Order of work

A chat (a workspace or a side session) does one thing at a time. What runs by itself goes in this order: the commit of work that ended, failed or interrupted work that is done again, bringing in the work of side sessions, and the queued inputs, among which the next run of a loop takes its turn. What a chat is going to do, and why each thing waits, is its agenda, which the server works out so that every client says the same (`GetAgenda`, `AgendaChanged`), including the one status line shown above the chat.

## Outcomes

Every piece of work (a sent message, a queued input, a loop run, a bring-in) is followed as a step until it ends:

- **Done**: the AI replied and was neither stopped nor failed. It is committed if its commit is on.
- **Unfinished**: the AI called `report_unfinished`, which every workspace's AI has. Nothing is committed for it. A bring-in that ends without confirming what it was given counts the same. A call made while the work is paused at the usage limit does not count, since it only says what the AI had to leave when told to pause: the work waits, flagged for nobody, and stays the same activity entry when it resumes.
- **Error**: any other end that was not the user's stop, whether the AI could not run (an outage, being signed out, an expired login, a tool or model server that cannot be reached) or its work failed. It pauses the chat.
- **Stopped**: the user stopped it.

What kind of failure an error was is said by Live AI (`PromptFailureKind`), not read from its text. Two things depend on it: whether it is a usage limit, and whether it passes, which means the AI could not run for now (a usage or rate limit, an expired login, an overloaded or unreachable service, a missing tool) rather than that the work went wrong.

Unfinished work holds nothing else up. It is flagged for the user's attention in the activity, and the AI is told with its next turn what was not finished and that its changes are still uncommitted, so it can repair them or work around them. A later commit takes them along.

## Errors

An error says something is wrong that more work would only run into again, using up the queue and filling the chat with failures, so the chat is held as after a stop until the user resumes it (`ResumeAutomation`), and says why. Nothing is retried by itself. Besides failed work this covers a queued input, loop run or bring-in that cannot be sent, and a commit whose message the AI cannot write (that commit is not made again; a later one takes its changes).

- Queued inputs stay queued, in order and editable.
- Failed work that was a queued input, work being done again or a sent message is kept, and done again on resume, with the AI told to check what was already done. A message sent while the chat is already held is not kept, since the user is trying something and sees the error. Skip Failed Work (`StopWorkspace` with nothing under way) gives the kept work up.
- A run of a loop is done again like a queued input, since the loop may have ended or been cancelled by then; a loop that goes on waits for it, then makes its next run.
- Bring-ins are asked for again by whoever asks for them.
- A usage limit needs nobody: such a failure is paused as the limit is, going on by itself, once the provider confirms it. A failure that passes while the work is already paused at the limit leaves it paused.

## Pause and resume notes

What the server does to pause or go on is not input of the user, so it never shows as one: the chat gets a note marked as an automatic pause or resume in its place (the AI is still sent "pause current work" or "resume unfinished work", or the work again), and the activity an entry of its own (source `Pause` or `Resume`). This covers the usage limit (also when nothing was under way, and going on past it by Continue), server updates, a pause after an error, and work sent again whose text the chat already has. The user's own pause and resume have notes of their own in the same way (see below), marked `isPause` and `isResume` with the activity sources `UserPause` and `UserResume`.

## Pause by the user

`PauseWorkspace` holds the chat like a stop does (`isStopped`, so no queued input, loop run, retry or bring-in starts) and marks it as paused by the user (`isPaused` in the agenda, kept in `automation.json`). A working AI is told "pause current work", which joins its work; an idle workspace is only marked. Its work is then not over: like work paused at the usage limit it is not committed and its activity entry waits, and what the AI says it could not finish does not count. Sending a message or queuing an input does not resume it.

`ResumeAutomation` on such a chat tells an AI that was told to pause "resume unfinished work", which continues the same activity entry, and then lets everything go on; the commit follows once the work ended. When the AI cannot be told, the chat stays paused. The chat's Resume buttons all call it, and on a chat that is only stopped or paused by an error it changes nothing but the hold. The pause and resume leave a Pause and a Resume note in the chat (the Pause note offers the Resume button while it is the latest pause and the chat is paused) and an entry in the activity, in place of the prompts sent to the AI.

## Resuming with another model

Every Resume button also offers to go on with another model, version or effort (`run` of `ResumeAutomation`; right-click or hold in the clients), for work that failed on a model or a limit of one. The choice becomes the settings of the workspace before anything goes on, and unfinished work that is sent again loses what it said of its own about how to run, so it follows the settings. Queued inputs keep what they were given. It is refused while the AI is still pausing, since a message would join that work, which goes on as it is.

## What the AI is told

What the AI is sent for new work may get an addition the chat does not show: what did not end well since its last turn (kept until a turn the AI answered), why work is being done again, and, for work that runs unattended, that nobody may be there, so it decides for itself, says what it assumed and calls `report_unfinished` when it cannot finish. A message that joins running work gets nothing. The standing instructions say what an unattended message means.

## Commits

A commit is the one the Auto Commit action makes: the AI writes the message, then everything uncommitted is committed and pushed when there is an `origin`. It takes all uncommitted changes, whoever made them. Nothing is done with tracking off or outside a git repository or when there is nothing to commit, and that is no failure.

No commit without changes is ever left behind. Before it asks for a message, the server leaves out what a commit cannot take, which is the files only inside a submodule that otherwise shows the workspace as changed. Git itself decides whether there is something to commit before it runs the pre-commit hook, so a hook that takes the changes back, such as a formatter undoing edits that were only formatting, would leave an empty commit. After every commit the server therefore compares it with the one before, and takes back one that changes nothing before anything is pushed; a merge is kept, since it records the merge whatever its files. A commit or push that fails is flagged and told to the next turn. Only a message the AI cannot write is an error that pauses the chat, when it has anything that runs by itself.

The chat notes every commit made this way with its message, since the chat is where the user follows what happened. The note is the last step of the git action, because an action that is stopped or fails before it ends is undone, commit included: a note therefore only ever names a commit that stays, and it is in the chat while the workspace is still taken, ahead of any new work. A failed push does not undo a commit. The version menu's Auto Commit commits with an ordinary `GitCommit`, so it says with `autoCommit` that its commit is to be noted.

- **Sent messages** are only committed when the user chose Commit for one (`Prompt` with `autoCommit`), so plain sends leave questions and unfinished replies uncommitted. That commit is turned on before the prompt is submitted, so its work cannot end ahead of it, and a send that fails leaves the commit as it was. A message that joins running work is committed with it if its commit is on, and one sent with Commit turns it on.
- **Queued inputs** each keep their own setting, on unless turned off.
- **Loops** set to commit do so after each run, or once when they end. That one is made whether the loop ends by itself or by Cancel Loop, after a run still under way, but not when the loop is dropped because its workspace changes under it, stops on a server error, made no run, or is in a stopped chat; stopping or turning the commit off meanwhile gives it up. It waits out a pause and a run that is to be done again, and goes before queued inputs, bring-ins and the runs of a newer loop. Queued inputs sent between the runs are committed as they chose, which takes along what the loop left uncommitted so far.
- **Bringing in** commits by default, which can be turned off in the agenda.
- Users can turn the commit of running work on or off, loop runs included.

So that every piece of work gets a commit of its own, queuing an input that is to be committed (also by changing a stored one) while other work is under way (running or paused at the usage limit) turns the commit of that work on, and it is committed before the queued input is sent. It does not while a loop runs, whose own commit choice stands, when the user turned that work's commit off, or when that work is a queued step kept uncommitted, which the user did to group it with the next. A commit that only queuing turned on goes off again once nothing queued is to be committed.

Nothing may start between work and its commit, so the workspace goes from `Working` straight into `Managing` with no ready moment in between: the work's end is told while the workspace is still taken, and passes the state on. Prompts are refused while a commit is under way. Clients learn of a git action by reading the git status, which is too late here, so `AutoCommitChanged` with `Committing` is sent before the AI is said to have stopped, and clients count it as git working.

Work paused at the usage limit or for a server update is not over: its commit waits until the work was resumed and ended, or until the automatic resume of the usage limit is cancelled.

## Stop and resume

A stop holds work back as an error does. When a chat has anything that runs by itself (queued inputs, a loop, work to be done again, work to bring in or automated work under way), stopping its work, cancelling it or cancelling an automatic resume leaves the chat paused as the user's pause does (`isStopped` and `isPaused`, with a Pause entry in the chat saying what was stopped), until the user resumes it (`ResumeAutomation`). The stop cuts the AI's work off for good, so unlike a pause it tells the AI nothing: resuming lets what runs by itself go on and never resumes the work that was cut off, also when the AI had been told to pause it (`isCutOff` in `automation.json` keeps this over a restart). Meanwhile no queued input, loop run, retry or bring-in starts, and a loop is paused rather than ended. Sending a message or queuing an input does not resume it. Nothing of the stopped work is committed or done again, and `StopWorkspace` on a chat with nothing under way gives up on the work that waits to be done again, which nothing else would end. A stop during a commit holds at whatever point it comes.

## Restarts

What every chat does is kept in `automation.json` and loops in `loops.json`. After a restart, queued inputs are sent as before (a chat whose queue an older release had paused is stopped instead), loops go on, stopped and paused chats stay so, a commit that was still to come is made, and work that was under way, waiting for the local AI included, is sent again with a note that the server restarted, so the AI checks what was already done before repeating anything. Work paused at the usage limit is taken up too, without counting the restart against it. Work paused by the user or for a server update is not sent again, even when the restart came while it was still pausing: it stays as it was and is told to resume. Work that was under way through three restarts is given up, since it may be what stops the server. Bring-ins are asked for again by whoever asks for them.

## Activity

Each chat keeps the newest 500 entries of its activity, one for each piece of work: what it was asked, how it went and why, the AI's final reply (which says what it assumed), its commit and whether it was pushed, what happened on the way (retries, restarts, messages that joined) and, for a bring-in, what the brought sessions and tasks said and which files they changed, which stays after they are removed. It is for finding what to repair and is not a backup. Clients are told of every change (`ActivityChanged`), and show a notification for an entry that needs attention.

## Locks

A change of a workspace's state is published while the states are locked, and a stop is acted on right then. So following the work never takes its own lock and then reads or changes a state: it takes the two together, the states first (`Together`), or the two directions would lock each other up. What a stop has to know about work that is kept elsewhere is looked up ahead of time for the same reason.

## Queued inputs

A queued input is a saved input marked `isQueued`. Queued inputs are listed first, in the order they will be sent (the order they are stored in: a new one goes last and the user can move one); the others are drafts. A queued input can be changed while it stays queued in its place; one that is being sent is waited for and then refused. A queued input is sent once the chat is ready and nothing goes before it: no commit, retry, bring-in, run under way or next run of a loop queued ahead of it, no pause at the usage limit and the usage limit allowing new work. It never joins other work. It leaves the list only once it was sent, and one that was sent is never sent again, also when the list could not be written. A queue holds at most 200 inputs, and queued ones are never dropped to make room.

An input that repeats (`repeat`) starts its loop when its turn comes, and the loop's next run takes its place. What is queued behind it follows the whole loop unless it is moved ahead, so one-time inputs and loops can be mixed in the order wanted. The settings are checked when the input is queued; one whose end time passed while it waited cannot run as chosen and is set aside as a draft, with a note in the chat, so the queue goes on.
