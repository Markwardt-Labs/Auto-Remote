# Protocol

How the client and server talk after the WebSocket connection is up.

## Transport

Every connection is a WebSocket over TLS (`wss`) on the single `port`; there is no plaintext mode and no other transport, so the desktop, mobile and web clients all connect the same way, and a reverse proxy or tunnel that forwards WebSockets (such as a Cloudflare tunnel) can front the one port. Every message is one line of this protocol (a trailing newline is optional when sending) and each line the server sends is one text message, so everything below applies unchanged. An HTTPS request that is not a WebSocket upgrade is answered with the web client: `GET /` (or `/index.html`), with `/manifest.webmanifest`, `/icon.png` and `/sw.js` beside it, compressed for a browser that takes gzip and answered `304` when its `ETag` is still current; every other path is `404`. The served page carries the server's version in a `<meta name="autoremote-server">` element, which is how it knows that it is served and when it is out of date, and every response forbids other sites to frame it. No origin check is made because the access key is the authentication. Both ends send WebSocket pings every 20 to 30 seconds when idle, which keeps proxies from closing an idle connection; the Avalonia clients also drop a connection whose pings go unanswered for 20 seconds, so a connection that died silently (a phone leaving the network or sleeping) fails promptly instead of hanging. A client whose connection was lost opens a new one, with the same key handshake, on its next request and re-sends its last `WatchWorkspace`, since the server forgets a connection's watch with it; events pushed while it was away are not replayed.

The server presents one certificate: the PFX named by `certificateFile`, or a self-signed one it creates on first start as `certificate.pfx` in the data folder (private key, readable by its owner only). The other certificates of the PFX are sent with it as its chain, and the SHA-256 fingerprint of the certificate itself is logged at startup. The Avalonia clients accept whatever certificate the server presents without validating or pinning it, so the connection is encrypted but the server is not authenticated by its certificate; the access key is the only authentication.

## Framing

Every line in both directions, including the handshake, is one JSON object, camelCase, nulls omitted. `IMessageChannel` owns this framing so server and client cannot drift apart; the handshake itself reads byte by byte so no buffered reader can swallow bytes meant for the channel that follows.

## Handshake

The client opens the WebSocket connection and sends one JSON line (at most 4096 bytes, within 5 seconds), then the server replies with one JSON line. On acceptance the connection carries requests and responses; on rejection the server closes it. The key is compared in constant time. A line that is not valid JSON, or has no key, is a rejection. An address that presented 10 wrong keys or passwords within a minute gets no reply to further ones: the connection closes without the key being tried, which a client treats as a failed connection and not as a refused key. After that a message (one line) may be up to 40 MB, which holds the largest attachment or image in base64; a longer one ends the connection.

| Direction | Property | Type | Meaning |
| --- | --- | --- | --- |
| Client to server | `accessKey` | string | The access key the client was configured with. |
| Client to server | `guestKey` | string, optional | A guest key, sent with an empty `accessKey` to connect as a guest; see Guest keys. |
| Client to server | `link` | string, optional | The link name of the workspace the web client's address names. A guest key is then accepted only for that workspace, refused like a wrong key otherwise. |
| Client to server | `email`, `password` | strings, optional | With `link`: signs in to an account of the workspace. |
| Client to server | `name`, `invite` | strings, optional | With `name`, `email`, `password` and `link`: makes an account, through an invite link when `invite` holds its secret. `invite` without `name` asks what the link offers and whether the invite still works. |
| Client to server | `reset` | string, optional | With `password` and `link`: sets the password a reset link allows and signs in. |
| Client to server | `token` | string, optional | With `link`: the session kept from an earlier sign-in. |
| Client to server | `visitor` | string, optional | With `link`: a secret (16 to 200 characters) that the client keeps. Alone it enters without an account; beside the fields above it lets an account that waits for approval in as anonymous. |
| Server to client | `accepted` | bool | `true` if the connection was let in. |
| Server to client | `guest` | object, optional | Sent with every acceptance but the owner's: `workspaceId`, `workspaceName`, `label`, `level`, `accountId`, `email`, `isVerified`, `isAnonymous`, `isPending`, `canWrite` and `look` (the symbol of someone without an account). |
| Server to client | `token` | string, optional | The session to keep, sent when one was just made. |
| Server to client | `isPending` | bool, optional | `true` when the account waits for approval: accepted as anonymous where the workspace allows it, refused otherwise. |
| Server to client | `entry` | object, optional | With a refusal of a line that only asks: `anonymous` (`Disallowed`, `View` or `Create`), `signUp` and `isInviteSpent`. A closed workspace, an unmanaged one and an unknown name answer alike. |
| Server to client | `reason` | string, optional | Why it was refused. |
| Server to client | `version` | string | The server's version (`major.minor.patch`), sent only with an acceptance and left out by a server that predates version checks. The Avalonia clients compare it with their own on every connect and reconnect. |

```json
{"accessKey": "change-me"}
{"accepted": true, "version": "1.2.3"}
```

## Guest keys

A guest key (`ar1.<id>.<secret>`) opens exactly one workspace. The owner creates it with `CreateGuestKey`, which answers the key in `guestKey` once; the server keeps only its SHA-256 hash, with the name and email, expiry, use count, last use and the live connections, and lists them with `ListGuestKeys` for auditing. A key that is revoked or expired is rejected like a wrong key, each accepted handshake counts as one use, and `RevokeGuestKey` closes the connections that opened with the key. An invitation is the text `arguest://host:port/key` that clients take in place of address and key, and a guest link is `https://host:port/<link name>#key`, which opens the served web client at the workspace with the key and is accepted wherever an invitation is. The answer to `CreateGuestKey` has the workspace's `linkName` for it, and `publicAddress` (`host:port`) when the server's config names one, which clients then use in both instead of the address they connected to. Deleting the workspace removes its keys.

Guest keys work only for workspaces tracked as None or Full.

## Permissions

Every connection is the owner's or someone else's: a guest key, an account or someone without one. An account has a level, `Reporter`, `Developer`, `Manager` or `Admin`, each of which may send whatever the one before it may; a guest key is a `Developer` without what needs an account, and someone without an account a `Reporter` who may only read (`ListChanges`, `GetChange`, `GetChangeFile`, `SearchChanges`, and `SeeChange`) where the workspace does not let them write. The server checks every request before the command runs. A permission table puts each `RemoteCommand` in exactly one set: reporting (`ListChanges`, `GetChange`, `CreateChange`, `CommentChange`, `EditPreparedPrompt`, `SeeChange`, `GetChangeFile`, `SearchChanges`), which with the next set is all a `Reporter` may use; scoped to the one workspace and its sessions from `Developer` up (prompting, stopping, pausing and resuming, the queue and saved inputs, files, every git command, side sessions and pending changes, the rest of the tracker, loops, scripts, errors and activity); managing (the member, invite and visitor blocking commands, for a `Manager` or `Admin` account); administering (`GetWorkspaceSettings`, `SetWorkspaceSettings`, which keeps tracking, sandboxing and the rest that reaches beyond the workspace as they are, and `SetAccountSettings`, for an `Admin` account); for every account and nobody without one (`UpdateProfile`, `SignOut`, `TrackChange`, `SetPromptFile`); allowed without a workspace (`ListWorkspaces`, answered with only that workspace, `GetUsage`, `RenderDiagram`); or refused (the other workspace configuration, guest keys, creating, renaming, moving or deleting workspaces and groups, the AI environment, updates, the server's resources and `SetLinkName`). A test fails when a command has no entry or has two. A request for another workspace is refused, and events of other workspaces are not sent; that the list of workspaces changed is, since it names none. A `Reporter` gets only `TrackerChanged` and `PreparedPromptEdited`, and `MembersChanged` goes to `Manager` and up. Raising an account above `Reporter`, or creating a guest key, for a workspace that is not isolated is refused unless the `guestKeysWithoutIsolation` setting allows it, and then needs `force`: the server answers an error that says they can run commands on the whole machine and use the server's AI account until the client sends the request again with `force`.

## Message formats

Every message is one line of JSON. Property names are camelCase, enums are strings, GUIDs are lowercase hyphenated strings, and properties that are `null` are omitted. Unknown properties are ignored.

### Request

```json
{"id": 7, "command": "Prompt", "workspaceId": "0b9c...", "text": "Fix the build"}
```

| Property | Type | Required | Meaning |
| --- | --- | --- | --- |
| `id` | number | always | Client-chosen number echoed in the response. |
| `command` | string | always | The command name. |
| `workspaceId` | GUID | per command | The workspace targeted. |
| `groupId` | GUID | per command | The group targeted; for `MoveWorkspace`, omitted means no group; for `CreateWorkspace` and `CloneWorkspace`, the group the new workspace is filed in (omitted: the top level), refused when it no longer exists. |
| `parentId` | GUID | no | `CreateGroup` and `MoveGroup`: the group to put the group in; omitted means the top level. |
| `inputId` | GUID | `SaveInput`, `QueueInput` (optional), `DiscardSavedInput`, `MoveQueuedInput`, `SetBringInCommit` | The saved input meant, or the one that is replaced; for `SetBringInCommit`, the bring-in. |
| `autoCommit` | bool | no | `SaveInput` and `QueueInput`: whether the work the input starts is committed, `true` when omitted. `Prompt`: `true` commits the work the prompt starts or joins; otherwise it never turns the commit on. `GitCommit`: `true` for the commit of the Auto Commit action, which the chat then notes. |
| `bringIn` | bool | no | `CreateSideSession`: whether the session is brought into the main one by itself once its work is done; when omitted, it is when a first task is given. |
| `before` | string | no | `GetActivity`: the `older` cursor of the page before. `GetHistory`: read the messages before this cursor (the `older` of an earlier chunk); omitted means the newest. The cursor is the position, counted from the oldest message the client may be shown (work messages count only while the workspace shows its work), of the first message after it: a client that drops the oldest messages it holds adds their number to the cursor it has to read before the first message it keeps, and clients ask for 100 messages at a time. |
| `characters` | number | no | `GetHistory`: the most characters of text to read, at least one message always; 20,000 when omitted, at most 400,000. A chunk ends at whichever of `limit` and `characters` is reached first. |
| `limit` | number | no | `GetHistory`: the most messages to read; 50 when omitted, at most 200. `GetGitHistory`: the most commits to read; 30 when omitted, at most 200. `GetActivity`: the most entries to read; 30 when omitted, at most 100. |
| `offset` | number | `ShiftGroup`, `MoveQueuedInput` | How many places to move: negative is up, positive is down. |
| `skip` | number | no | `GetGitHistory` only: how many of the newest commits to skip; zero when omitted. |
| `service` | string | `CreateWorkspace`, `CloneWorkspace`, `GetUsage`, `ListModels` | `ClaudeCode`, `Codex` or `Local` (the models of a server on the server's machine such as Ollama, run through OpenCode); the provider a new workspace runs on for good, which is the default of the environment when omitted. `OpenCode` is accepted as `Local`. |
| `apiKey` | string | no | `CreateWorkspace`, `CloneWorkspace`: an API key for just the new workspace's AI session (Claude Code and Codex), which Live AI stores with the session; the server keeps no copy. Refused for `Local`. |
| `settings` | workspace settings | `SetWorkspaceSettings` | How the workspace's AI session is run. |
| `aiEnvironment` | ai environment | `SetAiEnvironment` | The environment of the server's AI. |
| `loop` | loop settings | `StartLoop`, `UpdateLoop`; `SaveInput`, `QueueInput`, `StartChange` and `SendPreparedPrompt` (optional) | What the loop sends, how often and when it ends; for a stored input, a change or a prepared prompt, how it is repeated. |
| `autoComplete`, `autoMerge` | bool, optional | `StartChange` | What the change is marked with. |
| `cycle`, `cycleId` | cycle settings, GUID | `SaveCycle` (`cycle`; `cycleId` to change one), `SetCycleEnabled`, `DeleteCycle` | What a change cycle does, and the cycle meant. |
| `parts` | array of prompt part, optional | `SaveInput`, `QueueInput` | The parts the text is made of. |
| `loopStartedAt` | timestamp, optional | `UpdateLoop`, `CancelLoop` | The `startedAt` of the loop meant, exactly as the server told it, so a loop that took its place is left as it is; omitted means whichever runs. |
| `name` | string | per command | A folder name, a group name, a side session name, a branch or tag name, the git user name for `GitSetIdentity`, the name of the folder `CloneWorkspace` creates, or the file name for `UploadAttachment`. |
| `data` | string | `UploadAttachment`, `TranscribeSavedInput` | The file content or the WAV recording, base64 encoded. |
| `path` | string | per command | A folder or file path; for `CloneWorkspace` the existing folder to clone into; for the script commands the `.cs` or `.task` file. |
| `environment` | object, optional | `RunScript` | The client's `DISPLAY`, `WAYLAND_DISPLAY`, `XAUTHORITY` and `XDG_SESSION_TYPE`, when it has them. |
| `url` | string | `CloneWorkspace`, `GitSetRemote`, `ListLocalModels`, `ListImageModels` | A git repository URL; for the two list commands the optional address of the model server or image server to ask, the one of the environment when omitted. |
| `enabled` | bool | `SetIntegrateWhenFinished`, `SetBringInCommit`, `SetAutoCommit`, `SetChangeComplete`, `SetChangeAutoComplete`, `SetChangeAutoMerge`, `SetCycleEnabled`, `SetCommentsLocked`, `SetPromptAccess`, `TrackChange`, `SetPromptFile`, `SetMemberVerified`, `SetMemberActive`, `ApproveMember` (optional: also verify) | What the command switches on or off (required for each). |
| `changeId`, `promptId` | GUID | tracker commands | The change and the prepared prompt meant; `SetPromptAccess` without `promptId` means every prompt of the change. |
| `revision`, `splice`, `editId` | number, object, string | `EditPreparedPrompt`, `SendPreparedPrompt` (`revision`) | The revision of the prompt the client has; the replaced stretch (`start`, `length` in UTF-16 code units, `text`); and the client's own name for the edit, told back with it. |
| `collaboratorId` | string | `SetPromptAccess` | A collaborator of the change. |
| `files` | array of file, optional | `CreateChange`, `CommentChange` | Attached files, each a `name` and base64 `data`: at most 10, 20 MB together. |
| `fileId`, `commentId` | GUID | `GetChangeFile`, `SetPromptFile` (`fileId`), `DeleteComment`, `BlockVisitor` (`commentId`, optional there) | The file or comment of the change meant. |
| `duplicateOf` | GUID, optional | `CloseChange` | The change that already covers the closed one. |
| `blockId` | GUID | `UnblockVisitor` | The block to lift. |
| `level` | string | `SetMemberLevel` | The new level of the account. |
| `memberId` | GUID | member commands | The account meant. |
| `inviteId`, `invite` | GUID, object | `CreateInvite` (`invite`), `UpdateInvite` (both), `RevokeInvite` (`inviteId`) | The invite link, and what it allows: `uses` (at least 1, omitted for any number), `approval` (`Default`, `Required` or `NotRequired`) and `expiresAt` (optional). |
| `accounts` | object | `SetAccountSettings` | `anonymous` (`Disallowed`, `View` or `Create`), `signUp`, `approveSignUps` and `approveInvited`. |
| `password`, `currentPassword` | strings | `UpdateProfile` (optional) | The new password, and the one in use that it needs. |
| `start` | string | `CreateSideSession`, `Speculate` | What the session's files start from: `Commit` (main's current commit) or `Files` (main's files as they are, uncommitted changes included). |
| `commit` | string | per command | A commit hash, 4 to 64 hexadecimal characters. |
| `base` | string | per command | The branch to compare with, rebase onto, squash against or merge into. |
| `email` | string | `GitSetIdentity`, `CreateGuestKey`, `UpdateGuestKey`, `UpdateProfile` | The git email, or the email of who a guest key is for or of the account. |
| `force` | bool | no | `GitCheckout`: discard changes that are not committed first. `CreateGuestKey` and `SetMemberLevel`: confirm the warning for a workspace that is not isolated. Omitted means false. |
| `isolated` | bool | `CreateWorkspace`, `CloneWorkspace`, `CreateGuestKey` | Makes the new workspace (or the one the key is for) isolated in its own virtual machine. |
| `text` | string | `CreateSideSession` (optional first task), `Speculate` (the question), `Prompt`, `GitCommit`, `SaveInput`, `QueueInput`, `SendScriptInput`, `SearchFiles`, `RenderDiagram`, `GitSquash`, `GitRebase`, `GitMerge` | The prompt text, the commit message (of the squashed commit for the last three, optional for `GitRebase` and `GitMerge`), the input to store, the line written to a script, the text to search for or the Mermaid source. |
| `deleteFolder` | bool | no | `DeleteWorkspace` only; defaults to `true` when omitted. |
| `showWork` | bool | `SetShowWork` | Whether the chat of the workspace shows the AI's work (required for that command). |
| `ignoreLimit` | bool | no | `Prompt` only: the user confirmed that the work starts although a usage window is at or past the maximum; the workspace then ignores the maximum until the work is done. |
| `keep` | bool | no | `CancelQueuedWork`: keep the text of the removed prompt as a saved input. |
| `knownVersion` | string | no | `ReadFile`: the `version` of the image the client has of the file, whose bytes are then left out of the answer while they are the same. |
| `showHidden` | bool | no | `ListFiles` and `SearchFiles`; includes the entries a `.filehide` file hides. |
| `searchContent` | bool | no | `SearchFiles` only; searches the contents of the files instead of their names. |

Properties a command does not use are omitted.

### Response

```json
{"id": 7, "history": {"messages": [{"role": "Assistant", "text": "Done."}], "older": "48"}}
```

Exactly one payload property is set on success (commands whose response column below says none have none, such as `DeleteWorkspace` and the git actions, every `Git...` command except the `GetGit...` reads; a `Prompt` has `queue` only when it had to wait); on failure only `error` is set (see Errors). A response with `id` zero answers no request and carries `event` instead (see Events).

| Property | Type | Set for |
| --- | --- | --- |
| `id` | number | Always; the request's `id`. |
| `error` | string | Failure only. |
| `catalog` | catalog | `ListWorkspaces` |
| `workspace` | workspace | `CreateWorkspace`, `CloneWorkspace`, `RenameWorkspace`, `MoveWorkspace`, `MoveWorkspaceToFolder`, `SetShowWork`, `CreateSideSession`, `RenameSideSession` |
| `group` | group | `CreateGroup`, `RenameGroup`, `MoveGroup` |
| `listing` | listing | `ListFolders`, `CreateFolder` |
| `history` | history | `GetHistory` |
| `usage` | usage | `GetUsage` |
| `resources` | resources | `GetResources` |
| `agenda` | agenda | `GetAgenda` |
| `activity` | activity | `GetActivity` |
| `settings` | workspace settings | `GetWorkspaceSettings`, `SetWorkspaceSettings` |
| `aiEnvironment` | ai environment | `GetAiEnvironment`, `SetAiEnvironment` |
| `loop` | loop, optional | `GetLoop` |
| `names` | array of string | `ListLocalModels`, `ListImageModels` |
| `models` | model catalog | `ListModels` |
| `files` | files | `ListFiles` |
| `searchResults` | array of search result | `SearchFiles` |
| `content` | content | `ReadFile` |
| `diagram` | string | `RenderDiagram`: the SVG document. |
| `attachmentPath` | string | `UploadAttachment`: the path of the stored file on the server. |
| `state` | string | `GetWorkspaceState`: the workspace's state, as in the `StateChanged` event. |
| `git` | git status | `GetGitStatus` |
| `gitBranch` | branch state | `GetGitBranchState` |
| `gitChanges` | git changes | `GetGitChanges`, `GetGitCommitChanges`, `GetSessionChanges` |
| `gitHistory` | git history | `GetGitHistory` |
| `gitDiff` | git diff | `GetGitDiff`, `GetSessionDiff` |
| `commitMessage` | string | `GenerateCommitMessage` |
| `savedInputs` | array of saved input | `GetSavedInputs`, `SaveInput`, `QueueInput`, `TranscribeSavedInput`, `DiscardSavedInput`, `MoveQueuedInput` |
| `savedPrompts` | array of saved prompt | `GetSavedPrompts` |
| `errors` | array of error | `GetErrors` |
| `board` | tracker board | `ListChanges` |
| `accounts` | object | The member, invite and account setting commands, but not `UpdateProfile` or `SignOut`: `members` (`id`, `name`, `email`, `level`, `isPending`, `isDeactivated`, `isVerified`, `createdAt`, `lastUsedAt`, `canManage`; those waiting first), `invites` (`id`, `token`, `uses` left, `used`, `approval`, `createdAt`, `expiresAt`), `settings`, `blocked` (`id`, `look`, `blockedAt`) and `history`, the newest first (`time`, `actor` and `target` as persons, `action` of `Approved`, `Verified`, `Unverified`, `ChangedLevel`, `Deactivated`, `Reactivated`, `Deleted`, `ResetPassword`, `Blocked` or `Unblocked`, and `level` for a change of level), with `linkName` and, for the owner, `publicAddress`. |
| `resetToken` | string | `CreatePasswordReset` |
| `change` | change detail | `GetChange`, `CreateChange`, `CommentChange`, `DeleteComment`, `SetCommentsLocked`, `AddPreparedPrompt`, `RemovePreparedPrompt`, `SendPreparedPrompt`, `SetPromptAccess`, `SetPromptFile`, `TrackChange`, `CloseChange`, `ReopenChange` |
| `changeIds` | array of GUID | `SearchChanges` |
| `file` | file | `GetChangeFile` |
| `overLimit` | limit pause | `Prompt`, together with `error`: the window that made the server refuse the prompt. |
| `scripts` | script runs | `GetScripts` |
| `queue` | queued work, optional | `GetQueuedWork`, `CancelQueuedWork` (what was removed), and a `Prompt` that had to wait; omitted when nothing waits. |
| `event` | event | Pushed by the server, with `id` zero (see Events). |

### Commands

A missing required property fails with a message that starts `The request needs` and names it (usually `a <field>.`; `workspaceId` reports `a workspace` and `groupId` reports `a group`).

A side session is a workspace to every command that takes a `workspaceId`, with these exceptions. Until it is `Ready` it refuses everything but `CancelIntegration` while `Integrating` and `DeleteSideSession` while `Creating`. It refuses renaming, moving and deleting it as a workspace, side sessions of its own, and `GitCheckout`, `GitCreateBranch`, `GitCreateTag`, `GitSetRemote`, `GitDeleteBranch`, `GitDeleteTag`, `GitSquash`, `GitRebase`, `GitMerge` and `GitFetch`. `GitSync` succeeds without doing anything, `GitCommit` does not push, and `GetGitStatus` gives the session's name as its branch. The git actions of any workspace refuse the branches of side sessions. The server itself sends a session that is not `Ready` no prompt.

| Command | Request properties | Response property | Notes |
| --- | --- | --- | --- |
| `ListWorkspaces` | none | `catalog`, `publicAddress` | The owner also gets `publicAddress` when the config names one. The groups in their custom order and the workspaces, each with when its AI session was last loaded (`lastUpdated`), read from Live AI at each call. Clients put the working workspaces of a group (`busy`) first, then those that run a loop (`looping`), and order each of these by it, latest first. |
| `CreateWorkspace` | `path` (existing folder on the server), optional `service`, optional `apiKey`, optional `groupId`, optional `isolated` | `workspace` | The workspace runs on `service` (the environment's default provider when omitted) for good; the provider cannot be changed afterwards. The AI session is made together with the workspace, on `apiKey` when one is given. A workspace whose session cannot be made (a key for a provider that takes none, or a local workspace without a default model) refuses the request and nothing is created. With `isolated` the workspace runs in its own virtual machine, and nothing is created when that cannot be done. |
| `RenameWorkspace` | `workspaceId`, `name` (new folder name) | `workspace` | Refused unless the workspace is Ready, and while a side session of it is being integrated. The link name stays. |
| `SetLinkName` | `workspaceId`, `name` | `workspace` | Owner only. Changes the link name; refused for a side session, for a name that is not lowercase letters, digits and hyphens (at most 64) and for one another workspace has. |
| `MoveWorkspaceToFolder` | `workspaceId`, `path` (existing folder the workspace works in from now on) | `workspace` | Tells the workspace's AI session that the workspace is in `path` now, which is what tracks the place of a workspace; no file is moved by the server, so the folder has to exist already (the project may have been moved on disk, even from a folder that is gone). The workspace keeps its identifier, session, group and place. Refused unless the workspace is Ready, while a side session of it is being integrated, when `path` does not exist, when it already hosts another workspace, and when the workspace has side sessions that `path` is not the repository of. Moving it to the folder it is in changes nothing. |
| `MoveWorkspace` | `workspaceId`, optional `groupId` | `workspace` | Omitting `groupId` takes the workspace out of any group. The group must exist. It goes to the end of the group. |
| `CreateGroup` | `name`, optional `parentId` | `group` | Names are trimmed, must be non-empty and unique ignoring case among the groups with the same parent. The parent must exist. |
| `RenameGroup` | `groupId`, `name` | `group` | Same name rules as `CreateGroup`. |
| `MoveGroup` | `groupId`, optional `parentId` | `group` | Omitting `parentId` moves it to the top level. Refused into itself or anything inside it, and when the name is taken in the new place. It goes to the end of its new parent. |
| `ShiftGroup` | `groupId`, `offset` | none | Moves the group among the groups with the same parent; it stops at the first or last place. |
| `DeleteGroup` | `groupId` | none | Its workspaces and groups are kept and move into its parent. |
| `DeleteWorkspace` | `workspaceId`, optional `deleteFolder` | none | Also removes the workspace's waiting work and permanently deletes its side sessions and their branches and its AI conversations, even when the folder is kept. Refused unless the workspace is Ready. |
| `CreateSideSession` | `workspaceId` (the main workspace), `name`, `start`, optional `text`, optional `bringIn` | `workspace` | Makes a side session, answering while it is still `Creating`; it turns `Ready` once its files are set up, and then `text` is sent to it as unattended work. Needs the workspace to be the top folder of a git repository with a commit, and the side session storage to be outside every workspace. Names are unique among the workspace's sessions ignoring case, at most 60 characters, and not `Main`. |
| `SetTracking` | `workspaceId`, `tracking` (`None`, `Full` or `Managed`) | `workspace` | Sets how the workspace is tracked; Managed prepares the repository first. Refused for side sessions. The mode is also in `WorkspaceSettings` and the new workspace defaults. |
| `StartChange` | `workspaceId`, `text`, `loop`, `autoComplete`, `autoMerge` | `workspace` | Managed mode: titles the request, makes the session of a pending change with it as first task, repeated in a loop when `loop` is given, and returns the session. |
| `SetChangeComplete` | `workspaceId` (the change), `enabled`, `force` | `workspace` | Marks a pending change complete or incomplete. Completing is refused while anything of the change runs or waits; `force` cancels a loop that waits for its next run. Refused while it is merged or closed. |
| `SetChangeAutoComplete`, `SetChangeAutoMerge` | `workspaceId` (the change, or the workspace with `changeId`), `changeId`, `enabled` | `workspace`, or `change` with `changeId` | `Developer` up. Has the change completed once its work is done, or merged once it is completed. |
| `SaveCycle` | `workspaceId`, `cycle`, `cycleId` | `workspace` | `Developer` up. Makes a change cycle, or changes the one given. |
| `SetCycleEnabled`, `DeleteCycle` | `workspaceId`, `cycleId`, `enabled` | `workspace` | `Developer` up. Resumes or pauses a cycle, or ends it, leaving its changes. |
| `MergeChange` | `workspaceId` (the change) | none | Marks a complete change to be merged by the integration of its workspace. |
| `ListChanges` | `workspaceId` | `board` | The changes of the tracker of a managed workspace, those the caller tracks first and each part the last active first; the owner also gets `publicAddress`. |
| `GetChange` | `workspaceId`, `changeId` | `change` | One change with what the caller may see of it. |
| `CreateChange` | `workspaceId`, `name` (title, 1 to 200 characters), `text`, optional `files` | `change` | Reports a change with its first prepared prompt, which its files are sent with. A prompt holds at most 100,000 characters, 20,000 from a `Reporter`. Files need an account. |
| `CommentChange` | `workspaceId`, `changeId`, `text` (at most 4000 characters, optional with `files`), optional `files` | `change` | Comments on a change; refused to a `Reporter` while comments are locked. |
| `DeleteComment` | `workspaceId`, `changeId`, `commentId` | `change` | `Developer` up. Removes the comment and its files. |
| `TrackChange` | `workspaceId`, `changeId`, `enabled` | `change` | An account or the owner tracks the change, or stops. |
| `SeeChange` | `workspaceId`, `changeId` | none | The caller looked at the change, which ends its being unread. |
| `CloseChange` | `workspaceId`, `changeId`, `text` (the reason, optional with `duplicateOf`), optional `duplicateOf` | `change` | `Developer` up. Declines the change or closes it as a duplicate; refused while it is worked on. Holds whatever of it waits, as a pause by the user. |
| `ReopenChange` | `workspaceId`, `changeId` | `change` | `Developer` up. Opens a closed change again. |
| `GetChangeFile` | `workspaceId`, `changeId`, `fileId` | `file` | A file of the change. |
| `SetPromptFile` | `workspaceId`, `changeId`, `promptId`, `fileId`, `enabled` | `change` | An account that may edit the prompt sends a file of the change with it, or not. |
| `SearchChanges` | `workspaceId`, `text` | `changeIds` | The changes whose title, report, comments, prepared prompts, closing reason, file names or writers' names hold the text. Sent prompts and replies of the AI are not searched. |
| `BlockVisitor` | `workspaceId`, `changeId`, optional `commentId` | none | `Manager` up. Stops whoever without an account wrote the comment, or reported the change, writing again, by browser and address, and drops those without an account. |
| `UnblockVisitor` | `workspaceId`, `blockId` | `accounts` | `Manager` up. Lifts a block. |
| `SetCommentsLocked` | `workspaceId`, `changeId`, `enabled` | `change` | Locks or unlocks the comments. |
| `AddPreparedPrompt`, `RemovePreparedPrompt` | `workspaceId`, `changeId` (`promptId` to remove) | `change` | Adds an empty prepared prompt, at most 20, or removes one. |
| `EditPreparedPrompt` | `workspaceId`, `changeId`, `promptId`, `revision`, `splice`, optional `editId` | none | Applies an edit, restated over those made since `revision`, and tells `PreparedPromptEdited`. |
| `SendPreparedPrompt` | `workspaceId`, `changeId`, `promptId`, `revision`, `loop` | `change` | Sends a prompt to the AI, which starts the session of the change or queues it there, repeated in a loop when `loop` is given; refused when the prompt has moved on from `revision` or the change takes no work. |
| `SetPromptAccess` | `workspaceId`, `changeId`, optional `promptId`, `collaboratorId`, `enabled` | `change` | Gives or takes a collaborator's right to edit; someone without an account can only be limited on the first prompt. |
| `DeleteChange` | `workspaceId`, `changeId` | none | Removes the change and, when it is not merged, its session. |
| `ListMembers` | `workspaceId` | `accounts` | `Manager` up. Accounts, invite links and settings of a managed workspace. |
| `SetMemberLevel` | `workspaceId`, `memberId`, `level`, optional `force` | `accounts` | `Manager` up, for accounts and levels below its own. Drops the account's connections. |
| `SetMemberVerified`, `SetMemberActive` | `workspaceId`, `memberId`, `enabled` | `accounts` | `Manager` up. Marks the account verified or not; reactivates or deactivates it, which signs it out. |
| `ApproveMember` | `workspaceId`, `memberId`, optional `enabled` | `accounts` | `Manager` up. Approves a waiting account, and verifies it with `enabled`. |
| `DeleteMember` | `workspaceId`, `memberId` | `accounts` | `Manager` up. Signs the account out and frees its email. |
| `CreatePasswordReset` | `workspaceId`, `memberId` | `accounts`, `resetToken` | `Manager` up. The secret of a link that sets a new password once, within a day. |
| `CreateInvite`, `UpdateInvite`, `RevokeInvite` | `workspaceId`, `invite`, `inviteId` | `accounts` | `Manager` up. |
| `SetAccountSettings` | `workspaceId`, `accounts` | `accounts` | `Admin` up. Changing anonymous access drops those without an account. |
| `UpdateProfile` | `workspaceId`, `name`, `email`, optional `password`, `currentPassword` | none | An account, about itself. A new name or email ends its verification, a new password its other sessions. |
| `SignOut` | `workspaceId` | none | Ends the session of the connection. |
| `Speculate` | `workspaceId` (the main workspace), `start`, `text` (the question, with model, version, effort and attached file lines as for a prompt) | none | Asks the question in a hidden side session named Speculation (`isSpeculation`; names are not unique among these, and the name rules and `bringIn` do not apply). It answers once the session is made, before it is set up. When its AI ends well, the chat of `workspaceId` gets a message with `isResponse` holding its last reply and the question, and the session is deleted; any other end deletes it with a note (`isNotice`) in the chat instead. Same requirements as `CreateSideSession`, and refused for a side session and in Managed mode. Every command but `DeleteSideSession` is refused on the session it makes. |
| `RenameSideSession` | `workspaceId` (the side session, as for the next six, which answer that it no longer exists for any other), `name` | `workspace` | Changes the label only, under the name rules of `CreateSideSession`. |
| `DeleteSideSession` | `workspaceId` | none | Permanently discards the session. Refused while it is integrating. |
| `IntegrateSideSession` | `workspaceId` | none | Starts bringing the session into its main workspace, whose AI does it in a turn of its own and confirms it, which removes the session. Refused while the session has AI work, a loop, queued work, a running script, queued inputs, work to be done again, a commit still to come, or is paused at the usage limit. |
| `CancelIntegration` | `workspaceId` | none | Gives the session back; nothing main's AI already changed is undone. |
| `SetIntegrateWhenFinished` | `workspaceId`, `enabled` | none | Whether the session is brought into main by itself once its work ends well and nothing of it is left to run. |
| `GetSessionChanges` | `workspaceId` | `gitChanges` | The files that differ from what the session started with, committed or not. |
| `GetSessionDiff` | `workspaceId`, `path` | `gitDiff` | One of those files compared with what it was when the session started. |
| `ListFolders` | optional `path` (absolute; the server's `defaultFolder` when omitted) | `listing` | `listing.path` is empty when listing file system roots. |
| `CreateFolder` | `path` (the parent), `name` | `listing` | Listing of the parent, including the new folder. |
| `GetHistory` | `workspaceId`, optional `before`, `limit`, `characters` | `history` | One chunk, oldest first, of the chat the server keeps: the user's prompts and the AI's messages. |
| `GetUsage` | `service` | `usage` | The service's usage limits as the server last read them, at most a minute old. A reading is kept for a little less than a minute, counted from when it began, so a client asking once a minute gets a new one each time. Clients ask once a minute for the focused workspace's service and as soon as they reconnect, and go on asking after a failed ask, since a lost connection reopens by itself. |
| `GetResources` | none | `resources` | What the server's computer has and what the workspaces take of it now, at most 1.5 seconds old. Clients ask every 3 seconds, only while it is on screen. |
| `StartLoop` | `workspaceId`, `loop` | none | Starts a loop of the AI: the prompt is sent over and over on the interval until the condition ends it or it is cancelled. A run that fails does not end it: the chat is paused, and the loop goes on once it is resumed. It is kept across restarts. The first run starts when the AI and the workspace are free, the chat is not stopped and nothing goes first. Refused unless the workspace is Ready or Working or the changes are being committed after work, while a loop already runs there, for settings that are not valid, and for a usage window the service does not report. |
| `UpdateLoop` | `workspaceId`, `loop`, optional `loopStartedAt` | none | Changes the settings of the loop that runs, from its next run on; it keeps `startedAt` and its runs, and a `LoopChanged` event tells of it. When `condition` and what it goes by (`until`, `durationSeconds`, `runs`, or `window` and `percent`) are as they were, the end stays where it was; otherwise it counts from now, except that `runs` includes the runs made. `nextRunAt` moves with the interval. Accepted in any state. Refused for settings `StartLoop` would refuse, a changed number of runs below the runs made (or equal to them with no started run under way), when no loop runs, and when the one that runs is not the one `loopStartedAt` names. |
| `CancelLoop` | `workspaceId`, optional `loopStartedAt` | none | Cancels the loop at once without stopping the run in progress, which finishes, and removes a run that waits for the local AI unless a message of the user joined it. A loop other than the one `loopStartedAt` names is left running. A `LoopChanged` event tells what runs afterwards also when nothing was cancelled. |
| `GetLoop` | `workspaceId` | `loop` | The loop that runs in the workspace, or none. |
| `GetWorkspaceSettings` | `workspaceId` | `settings` | How the workspace's AI session is run, as the session stores it (the server keeps none of its own): the provider, model, version, effort, whether it is sandboxed and whether the web and image generation are on, the instructions, the workspace's own saved prompts, the global ones and which of those it has turned off, and descriptors, which are lines the session writes about how it runs (the model it chose and so on). Also the workspace's `commitName` and `commitEmail`, and the environment's as `globalCommitName` and `globalCommitEmail` (read only). Makes the session when the workspace has none yet. |
| `SetWorkspaceSettings` | `workspaceId`, `settings` | `settings` | Gives the session every value in `settings` (the provider, the descriptors and the global prompts in it are ignored) from its next prompt on; the session stores them. The saved prompts and those turned off, the status interval, `commitName` and `commitEmail` (both or neither, else refused) and what new side sessions get (`sessionFiles`, `sessionSetupScript`, ignored on a side session) are stored with the workspace instead, and an omitted or blank one of these clears it (an identifier in `disabledPrompts` that no global prompt has is dropped). Refused for a saved prompt list that breaks its rules, a model, version or effort that is not a valid name, instructions the session refuses and combinations the provider cannot do; nothing is changed then. |
| `GetAiEnvironment` | none | `aiEnvironment` | The environment of the server's AI. API keys are never sent, only whether one is set. |
| `SetAiEnvironment` | `aiEnvironment` | `aiEnvironment` | Replaces the environment and applies it to every workspace from the next session on. A key left out stays as it is and an empty one is removed. A request that leaves `savedPrompts` out keeps the list there is; an empty list removes them all. Refused for an empty command, an address that is not http or https, OpenAI image generation without a key, local image generation without a checkpoint for every capability and an unknown `localWorkMode`. A change of the mode applies to waiting work at once. |
| `ListModels` | `workspaceId` or `service` | `models` | What the provider offers: of the workspace's provider with what the workspace runs, or of `service`. The list is empty when the tool cannot say. |
| `ListLocalModels` | optional `url` | `names` | The models the local model server offers (Ollama by default). Refused when the server cannot be reached. |
| `ListImageModels` | optional `url` | `names` | The checkpoints the Stable Diffusion server offers. Refused when the server cannot be reached. |
| `Prompt` | `workspaceId`, `text` (`ignoreLimit`, `autoCommit` optional) | none, or `queue` | In a Local workspace the prompt may have to wait for the local AI: the answer then carries `queue`, its `MessageAdded` arrives once it starts, and further prompts join the waiting one. Otherwise answers as soon as the server has the text, also while the AI is working, when it is steered into the work in progress and, if the AI may have missed it, asked again as a turn of its own afterwards. The message and the AI's replies arrive as events. Refused unless the workspace is Ready or Working (so while a git action runs). Also refused, with `overLimit` in the response, while a usage window of the workspace's provider is at or past the maximum (or the workspace is in an automatic pause), unless `ignoreLimit` is true or the text is the pause prompt (`pause current work`). |
| `CancelLimitPause` | `workspaceId` | none | Ends the automatic pause of the workspace without telling the AI to resume, and gives up on the paused work: the commit is turned off (unless it is under way), and when the chat has anything that runs by itself it is stopped until `ResumeAutomation`. The AI is not paused again while it finishes what it is doing. |
| `ContinueLimitPause` | `workspaceId` | none | Lets a paused workspace go on: a paused AI is told to resume at once, and the workspace is only paused when a window is used up (100%) until it has nothing left to run by itself, its work is stopped or the window it was paused for is below the maximum again. Refused when the workspace is not paused, when a window is used up by a new reading (the pause then carries that reading) or when the AI cannot be told to resume, and the pause stays. |
| `UploadAttachment` | `workspaceId`, `name`, `data` | `attachmentPath` | Stores the file in the data folder, outside the workspace, and answers its server path (up to 20 MB). A client sends one for each attachment and then a `Prompt` with a line `Attached file: <path>` for each, so the AI can read it. Accepted in any state, since an input queued during a git action may need it. |
| `TranscribeSavedInput` | `workspaceId`, `data` (a 16 kHz, mono, 16 bit WAV recording) | `savedInputs` | Adds a saved input that is `isConverting` and answers the list with it at once; the server turns the recording (up to 4 MB) into text in the background with its built-in Whisper model, or its speech command when one is set (two minutes of processing at most), and every client gets a `SavedInputsChanged` event at each step. When the text is ready the entry keeps its `id` and `time` and gets the `text`, becoming a saved input like any other (subject to the same limits); when it fails, because nothing was heard, voice input is turned off on the server or its model cannot be loaded, it stays with the reason in `error`. Refused for an empty recording. A conversion that is not finished is not stored, so it does not survive a restart of the server. |
| `DiscardSavedInput` | `workspaceId`, `inputId` | `savedInputs` | Removes the saved input without taking it, which for the entry that is a loop's next run cancels the loop: a conversion that is running is cancelled and its text is never saved, and an entry with an `error` is dismissed. Nothing happens when it is gone. Every client gets a `SavedInputsChanged` event. |
| `GetSavedInputs` | `workspaceId` | `savedInputs` | The chat inputs saved in the workspace: the queued ones first, in the order they will be sent, then the others, the last saved first. |
| `GetSavedPrompts` | `workspaceId` | `savedPrompts` | The saved prompts the workspace offers: the environment's that it has not turned off, then its own, each list in its order. It makes no AI session, so it is quick and works whatever the workspace does. A client sends one as an ordinary prompt with its text. |
| `QueueInput` | `workspaceId`, `text`, optional `autoCommit`, `parts`, `loop`, `inputId` | `savedInputs` | Queues an input behind those already queued, or with `inputId` in place of a stored one: a queued one keeps its place and a draft goes to the end. The server sends it once nothing is in its way, at once when the workspace is free, or with `loop` starts that loop then, and removes it from the list; the next run of a running loop is an entry of it (`isLoop`), and what is queued behind that waits for the loop to end. A repeated input that would stand ahead of that entry is put behind it. With the `inputId` of that entry and a `loop`, the running loop is changed as by `UpdateLoop`; without one the entry becomes an input like any other and the loop is cancelled. The loop's settings are checked at once, as `StartLoop` does. One to be committed also turns on the commit of other work under way, so it is committed first (not while a loop runs, when the user turned that off, or when that work is a queued input kept uncommitted), and a commit that only queuing turned on goes off again once nothing queued is to be committed. A stopped chat is not resumed. Refused for an empty text, one longer than 100000 characters, when 200 inputs are queued already, or when the input to replace is gone. Accepted in any state. |
| `MoveQueuedInput` | `workspaceId`, `inputId`, `offset` | `savedInputs` | Moves a queued input that many places in the queue, which is the order they are sent in; it stops at either end. Refused once the input is no longer queued, and when it would put a repeated input ahead of the next run of the running loop. Every client gets a `SavedInputsChanged` event. |
| `PauseWorkspace` | `workspaceId` | none | Pauses the chat: a working AI is told to pause, and queued inputs, the loop, retries and bring-ins wait until `ResumeAutomation`. Refused unless the workspace is ready or working; changes nothing when it is paused already; fails, leaving the chat as it was, when the AI cannot be told. |
| `ResumeAutomation` | `workspaceId` | none | Lets a paused, stopped or error paused chat go on: an AI told to pause is told to resume, and failed work, queued inputs, the loop and bring-ins follow. Fails, keeping the chat paused, when the AI cannot be told. Changes nothing when it was not held. |
| `SetBringInCommit` | `workspaceId` (the chat brought into), `inputId`, `enabled` | none | Whether the changes are committed after the bring-in that `inputId` names (an agenda item of kind `BringIn`). |
| `GetAgenda` | `workspaceId` | `agenda` | What the chat is going to run by itself and why it waits. |
| `MarkOpened` | `workspaceId` (a workspace or a side session of it) | none | A client has the workspace on screen, so it no longer counts as finished for any client. Does nothing for one that is not among `finished`; one whose work is not over yet still counts as finished once it is. |
| `GetActivity` | `workspaceId`, optional `before`, optional `limit` | `activity` | A page of the chat's activity, newest first, at most 100 entries (30 when `limit` is omitted). `before` is the `older` cursor of the page before. |
| `SetAutoCommit` | `workspaceId`, `enabled` | none | Turns the commit of the work under way on or off, loop runs included; every client gets `AutoCommitChanged`. Turning it on is refused unless the AI works, its work is paused at the usage limit or waits for the local AI, or work waits to be done again; once the commit is under way, turning it off is refused (turning it on changes nothing), since only stopping the workspace ends it. |
| `SaveInput` | `workspaceId`, `text`, optional `autoCommit`, `parts`, `loop`, `inputId` | `savedInputs` | Stores the text exactly as it is, with what was chosen, as the newest draft, or with `inputId` in place of a stored input, which then is a draft (a loop whose next run it was is cancelled); beyond 200 entries the oldest drafts are dropped, never a queued one or the one just stored. Refused for an empty text, one longer than 100000 characters, or when the input to replace is gone. Every client gets a `SavedInputsChanged` event. |
| `SetShowWork` | `workspaceId`, `showWork` | `workspace` | Sets whether the chat of the workspace shows the AI's work, for every client: the server keeps it with the workspace (it starts as the `showWork` of `newWorkspaces`) and sends a `ShowWorkChanged` event when it changed. Nothing happens when it already is so. |
| `GetErrors` | `workspaceId` | `errors` | The errors the AI of the workspace ended with in the last 30 days, the newest first. Entries older than that are removed by the server, when it starts, every 12 hours and whenever the list is read or an error is added. Only the errors of the workspace named are listed. |
| `CreateGuestKey` | `workspaceId`, `name` (of who the key is for, 1 to 80 characters without angle brackets), `email`, `expiresAt`, `isolated`, `force` | `guestKey`, `guestKeys`, `publicAddress`, `linkName` | Owner only, and not for a managed workspace. Creates a guest key for the workspace; `guestKey` is the only time the key is shown. Refused for a workspace that is not isolated unless `isolated` makes it so or the server opted out, and then `force` confirms the warning. |
| `GetIsolation` | optional `workspaceId` | `isolation` | Owner only. Whether the server can isolate (`available`, else a `notice` saying what is missing), and for the workspace `isIsolated`, `allowsGuestKeys` (isolated, or the owner opted out of requiring it) and its `snapshots`. |
| `GetIsolationSetup` | none | `isolationSetup` | Owner only. Checks the server's computer for isolated workspaces: `isSupported`, `isReady`, the distribution `family` and the `checks`, each met or not with a `detail`. |
| `ConfigureIsolation` | none | `isolationSetup` | Owner only. Runs the setup script with administrator rights when the server may get them without a password and answers the state afterwards with the script's `output`; otherwise runs nothing and gives the `manualCommand` for a terminal. When the setup gave the server's user a group the running server lacks and a restart can apply it, it pauses the AI work and restarts the server like `UpdateServer` does, and answers with `willRestart`. |
| `GetIsolationInstructions` | none | `isolationSetup` | Owner only. The setup script as `output` and the `manualCommand` that runs it, without running anything. |
| `MakeIsolated` | `workspaceId` | `workspace` | Owner only. Moves the workspace into its own virtual machine; refused with the notice when Incus is unusable, while work runs, for a workspace with side sessions and for one that does not run on Claude Code or OpenAI Codex. An isolated workspace is refused `RenameWorkspace`, `MoveWorkspaceToFolder` and side sessions. |
| `CreateSnapshot`, `ResetToSnapshot`, `DeleteSnapshot` | `workspaceId`, `name` | `isolation` | Owner only, isolated workspaces only. |
| `SetGitCredential` | `workspaceId`, `url` (host), `name` (user), `text` (token) | none | Owner only, isolated workspaces only. Stores the git login inside the workspace's machine. |
| `ListGuestKeys` | `workspaceId` | `guestKeys` | Owner only. The keys of the workspace with their use. |
| `UpdateGuestKey` | `workspaceId`, `keyId`, `name`, `email` (as for `CreateGuestKey`) | `guestKeys` | Owner only. Changes who the key is for; connected guests are credited under the new name and email from their next request. |
| `RevokeGuestKey` | `workspaceId`, `keyId` | `guestKeys` | Owner only. Revokes the key and closes the connections made with it. |
| `UpdateServer` | none | none | Makes the server look for the newest release on GitHub, download its server executable and restart with it, which closes every connection. It then pauses the AI work of every workspace and resumes it after the restart; meanwhile `Prompt`, `ContinueLimitPause`, `CreateSideSession`, `IntegrateSideSession`, `GenerateCommitMessage`, `CloneWorkspace` and the git commands that change or fetch are refused. Answers once the download is complete and the work is paused, which can take minutes, a second before the restart. Refused when there is no newer release, GitHub cannot be reached, the server does not run from an installed executable or the folder is not writable. Not tied to a workspace and allowed in any state. |
| `ListFiles` | `workspaceId`, optional `path` (relative to the workspace folder; empty or omitted for the folder itself), optional `showHidden` | `files` | Entries matched by a `.filehide` file are left out unless `showHidden` is true. |
| `ReadFile` | `workspaceId`, `path` (relative to the workspace folder), optional `knownVersion` | `content` | A text file, cut off after 256 KiB, or a whole image file of up to 20 MB (a larger one is refused, except an SVG, which is then read as text). PNG, JPEG, GIF, WebP, BMP and ICO files are told by how their content starts; an SVG by the end of its name. Any other file with a zero byte near its start is refused. |
| `RenderDiagram` | `text` (Mermaid source) | `diagram` | Draws the diagram as SVG in the colors of the clients' dark theme. Not tied to a workspace and allowed in any state. Refused when the text is empty or over 100,000 characters, cannot be drawn or takes over 20 seconds. |
| `SearchFiles` | `workspaceId`, `text`, optional `searchContent`, optional `showHidden` | `searchResults` | Walks the workspace folder, skipping `.git`, symbolic links and (unless `showHidden`) what `.filehide` files hide. By name it matches `text` as a case insensitive subsequence of the path, ranking file name matches and runs of consecutive characters higher, and returns at most 50 files. By content it returns at most 200 lines containing `text`, ignoring case, skipping binary files and files over 1 MB. |
| `WatchWorkspace` | `workspaceId` | none | Says that this connection has the workspace open, in place of the one it had open before. The server watches the whole folder of every workspace some connection has open, however deep, and pushes what changes in it to every connection as `FilesChanged` and `GitChanged` events, also when the change was made outside Auto Remote. The watch ends with the connection, and a connection that reconnects sends it again. |
| `CloneWorkspace` | `url`, `path` (existing folder on the server), optional `name`, optional `service`, optional `apiKey`, optional `groupId`, optional `isolated` | `workspace` | The server runs `git clone` into a new folder of that name (the repository's name when omitted) inside `path` and creates a workspace in it. Refused when the folder exists; a failed clone leaves nothing behind. It answers when the clone is done, which can take minutes. With `isolated` the clone runs inside the new workspace's virtual machine instead. |
| `GetGitStatus` | `workspaceId` | `git` | `isRepo` is false for a folder that is not the root of a repository, and when git is not installed on the server. |
| `GetGitChanges` | `workspaceId` | `gitChanges` | Paths that differ from the head commit plus the ones git ignores; empty for a folder that is not a repository, and always in a workspace tracked in managed mode. |
| `GetGitHistory` | `workspaceId`, optional `skip`, `limit` | `gitHistory` | Commits of every branch and tag, newest first; empty before the first commit. |
| `GetGitCommitChanges` | `workspaceId`, `commit` | `gitChanges` | The paths a commit changed relative to its first parent. |
| `GetGitDiff` | `workspaceId`, `path`, optional `commit` | `gitDiff` | The whole file with its changes marked: the commit against its first parent, or without `commit` the working tree against the head. |
| `GitCommit` | `workspaceId`, `text`, optional `autoCommit` | none | Stages everything, commits, then pushes the branch to `origin` when there is one; a failing push is ignored. With `autoCommit` the chat gets a message with `isCommit` once the commit is made. Refused unless the workspace is Ready, for an empty `text` and when there is nothing to commit. |
| `GenerateCommitMessage` | `workspaceId` | `commitMessage` | Asks the AI for a message of eight words or less for the pending changes (the changed paths and the diff of tracked files, cut at 30000 characters). On a local model it first waits for the local AI, and it fails when the AI has not answered 20 minutes after that. Refused unless the workspace is Ready, when there is nothing to commit, when the AI gives no message and when the message it ends with has twelve words or more. |
| `GitReset` | `workspaceId` | none | Discards every change that is not committed, new files included. Refused unless the workspace is Ready. |
| `GitCreateBranch` | `workspaceId`, `name` | none | Creates the branch at the head and checks it out. Refused unless the workspace is Ready, and for an invalid or taken name. |
| `GitCreateTag` | `workspaceId`, `name` | none | Creates an annotated tag at the head; refused unless the workspace is Ready, for an invalid or taken name or before the first commit. |
| `GitSetRemote` | `workspaceId`, `url` | none | Sets `origin`, creating the repository first when the workspace has none. Refused unless the workspace is Ready. |
| `GitCheckout` | `workspaceId`, `name`, optional `force` | none | Checks out a branch, a tag or a commit (the last two detach the head); a branch that exists only on the remote gets a local tracking branch. Without `force` it fails when changes are not committed. Refused unless the workspace is Ready. |
| `GitDeleteBranch` | `workspaceId`, `name` | none | Deletes the branch locally and, when it exists there, on the remote. The checked out branch cannot be deleted. Refused unless the workspace is Ready. |
| `GitDeleteTag` | `workspaceId`, `name` | none | Deletes the tag locally and on the remote. Refused unless the workspace is Ready. |
| `GetGitBranchState` | `workspaceId`, `name`, `base` | `gitBranch` | How many commits the branch has that `base` lacks, whether it is built on `base`, and its tip's subject. |
| `GitSquash` | `workspaceId`, `name`, `base`, `text` | none | Collapses the branch's commits that `base` lacks into one commit with message `text` without touching the working tree, then force-pushes the branch. Refused unless the workspace is Ready. |
| `GitRebase` | `workspaceId`, `name`, `base`, optional `text` | none | Rebases the branch onto `base` (it is checked out for that and the original branch is checked out again), squashing its own commits first when `text` is given, then force-pushes it. Conflicts are handed to the AI of the workspace, up to three attempts, otherwise the rebase is aborted. Needs a clean working tree. Refused unless the workspace is Ready. |
| `GitMerge` | `workspaceId`, `name` (source), `base` (target), optional `text` | none | Rebases the source onto the target when needed (squashing with `text` when given), fast-forwards the target to it, pushes the target and deletes the source locally and on the remote; the target stays checked out. Conflicts are handled as in `GitRebase`. Needs a clean working tree. Refused unless the workspace is Ready. |
| `GitFetch` | `workspaceId` | none | Fetches `origin` with tags and pruning, moves local branches that have no commits of their own to match the remote, and detaches and deletes the checked out branch when its remote counterpart was deleted. Refused unless the workspace is Ready; does nothing without a remote. |
| `GitSync` | `workspaceId` | none | `GitFetch`, then fast-forwards the checked out branch onto its remote counterpart, stashing changes that are not committed and restoring them (the AI resolves conflicts of the restore). Does nothing unless the workspace is Ready, without a remote, or when the branch has diverged. |
| `GitSetIdentity` | `workspaceId`, `name`, `email` | none | Sets the git user name and email in the server user's global git configuration. Owner only: a guest commits under its key's name and email. |
| `GitCancel` | `workspaceId` | none | Cancels the git action running in the workspace; that action then fails with a message saying it was cancelled and undone (an automatic Sync stopped while restoring changes keeps them in the stash and says so). While the workspace is Managing it is the same as `StopWorkspace`. |
| `StopWorkspace` | `workspaceId` | none | Ends the work of the AI or the git action at once and answers when the workspace is Ready again, keeping what the work did (a git action is undone). When the chat has anything that runs by itself, it is paused (`isPaused`) until `ResumeAutomation`, which goes on with that and never resumes the work that was cut off. With nothing under way, it gives up on work that waits to be done again instead. Otherwise refused when nothing runs or the workspace is already Stopping or Canceling. |
| `CancelWorkspace` | `workspaceId` | none | Ends the AI's work and reverts what it did, answering when the workspace is Ready again. None of the clients sends it. Only for the AI's work: refused for a git action (stop it), when nothing runs, when it is already Stopping or Canceling, in a workspace that is not a git repository, and once the work under way finished integrating a side session, which reverting would lose. |
| `GetQueuedWork` | `workspaceId` | `queue` | The work of the workspace that waits for the local AI. |
| `CancelQueuedWork` | `workspaceId`, optional `keep` | `queue` | Removes what waits, never touching what runs, and answers what was removed. When anything waited, its commit goes off and a chat with anything that runs by itself is stopped; with `keep` its text becomes a saved input. |
| `GetWorkspaceState` | `workspaceId` | `state` | Reads the state, which a client does when it opens a workspace and then follows with `StateChanged` events. |
| `GetScripts` | `workspaceId` | `scripts` | The runs the server holds for the workspace, with their output. |
| `RunScript` | `workspaceId`, `path` (a `.cs` or `.task` file) | none | Starts the run and answers once it started; progress arrives as events. Accepted in every state of the workspace, since scripts run beside any work; refused for a file that is already running (or that a running task lists), for a path outside the workspace folder or that is missing, and for a task that lists anything but existing `.cs` files. A kept run of the same file is replaced. The `environment` is added to the environment of the scripts only when the connection comes from the server's own machine (a loopback address, or the address the server is listening on), and only the four display variables are taken from it. |
| `StopScript` | `workspaceId`, `path` | none | Kills the script, or every script of the task, and the task stops. Does nothing when the run is not in progress. |
| `SendScriptInput` | `workspaceId`, `path`, `text` | none | Writes the line to the standard input of the running script and adds it, with a newline, to the output. Refused when the script is not running. |
| `RemoveScript` | `workspaceId`, `path` | none | Forgets a finished run, and the runs of a task's scripts. Refused while it is in progress. |

### Payload objects

Nested objects are shown after the table of the object that contains them. Optional properties are omitted when null.

**workspace**

| Property | Type | Meaning |
| --- | --- | --- |
| `id` | GUID | The workspace's identifier. |
| `folder` | string | Absolute path of the workspace's folder on the server. The display name is not sent; clients take the last segment of this. |
| `linkName` | string, optional | The name the web client's address opens the workspace by; omitted for a side session. |
| `sessionId` | string, optional | The live AI session that holds the workspace's folder, provider and AI configuration (32 hexadecimal digits). Informational: the server manages it and replaces it, keeping the workspace, when the session can no longer be used. |
| `groupId` | GUID, optional | The group the workspace is filed in; omitted when it is at the top level. |
| `lastUpdated` | timestamp, optional | When the workspace's AI session was last loaded, which is what workspaces are ordered by in their group (the latest first, after the ones a loop runs in); refreshed whenever the workspaces are listed. |
| `service` | string | The provider the workspace's prompts run on, chosen when the workspace is created and never changed; `ClaudeCode`, `Codex` or `Local`. |
| `showWork` | bool | Whether the chat of the workspace shows the AI's work (see `SetShowWork`). |
| `isSandboxed` | bool | Whether its AI is sandboxed; omitted when it is not. |
| `statusMinutes` | number, optional | The status interval the workspace has of its own; omitted when it uses the environment's. |
| `sessionFiles`, `sessionSetupScript` | string, optional | What is copied into new side sessions of the workspace (one relative path per line) and the script run in them. |
| `cycles` | array of change cycle, optional | The change cycles of a managed workspace, the oldest first. |
| `side` | side session, optional | What makes the workspace a side session of another; omitted for a workspace of its own. Clients show such a one as `parentName / name`. |

**side session** (`workspace.side`)

| Property | Type | Meaning |
| --- | --- | --- |
| `parentId` | GUID | The main workspace. |
| `parentName`, `name` | string | The main workspace's name and the session's. |
| `state` | string | `Creating`, `Ready`, `Integrating` or `Deleting`. |
| `startedFrom` | string | `Commit` or `Files`. |
| `integrateWhenFinished` | bool | Whether it is brought into main by itself once its work is done (`SetIntegrateWhenFinished`). |
| `isSpeculation` | bool | Whether it only answers a question (`Speculate`): clients list it, show it as answering, and neither open nor manage it; only `DeleteSideSession` is taken. |
| `commitBringIn` | bool | Whether the changes are committed after it was brought in (`SetBringInCommit`). |
| `error` | string, optional | Why setting it up, or starting its integration, failed. |
| `title` | string, optional | The title of a session that is a pending change, which the others below are about. |
| `isComplete`, `isClosed`, `isMerging` | bool | Where the change stands. |
| `autoComplete`, `autoMerge` | bool | Whether it is completed once its work is done, and merged once completed. |
| `cycleId` | GUID, optional | The cycle that started it. |
| `unsentTask` | string, optional | A first task that has not been sent: it waits for the setup while the session is `Creating`, and stays when the setup or sending it failed, or when the usage limit is reached. `error` and `unsentTask` are cleared when the session is prompted, an input is queued in it or a queued one is sent, a loop is started in it or its integration starts, and `unsentTask` when it is sent. |

**change cycle** (`workspace.cycles`): `id`, `settings` (cycle settings), `created` (changes started), `nextAt` (when the interval is next over), `endsAt` (for one that ends at a time), `isPaused`, `error` (why it was paused) and `holding` (why it starts nothing although it is not paused).

**cycle settings**: `repeat` (loop settings: the prompt, the interval and the condition), `minWorking`, `maxWorking`, `minCompleted`, `maxCompleted` (the maxima omitted when there is none), `autoComplete` and `autoMerge`.

**catalog** (`ListWorkspaces`)

| Property | Type | Meaning |
| --- | --- | --- |
| `groups` | array of group | The groups in their custom order. |
| `workspaces` | array of workspace | The workspaces, whose order means nothing: clients sort them (see `ListWorkspaces`). |
| `sessions` | array of workspace | The side sessions of all workspaces in the order they were made; they are not among `workspaces`, and `busy`, `looping` and `queued` cover them too. `WorkspacesChanged` says when they or their `side` changed. |
| `busy` | array of GUID | The workspaces in any state but `Ready` right now; `StateChanged` events keep it current. |
| `looping` | array of GUID | The workspaces a loop of the AI runs in right now; `LoopChanged` events keep it current. |
| `queued` | array of GUID | The workspaces with work waiting for the local AI; `QueueChanged` events keep it current. |
| `isSandboxPartial` | bool | The server runs on a system (Windows) where a sandbox is not complete; clients warn of it wherever a sandbox is on. |
| `finished` | array of finished workspace | The workspaces whose AI finished working and that no client has opened since (`MarkOpened`), the one that finished last first: `workspaceId` (never a side session, whose work counts for its workspace) and `at` (ISO 8601 UTC). `FinishedChanged` events keep it current. |

**group** (also the items of `catalog.groups`)

| Property | Type | Meaning |
| --- | --- | --- |
| `id` | GUID | The group's identifier. |
| `name` | string | The group's name. Groups only organize workspaces in Auto Remote and are unrelated to folders on disk. |
| `parentId` | GUID, optional | The group it is inside; omitted at the top level. |

**listing** (`ListFolders`, `CreateFolder`)

| Property | Type | Meaning |
| --- | --- | --- |
| `path` | string | Absolute path of the folder; empty for the list of file system roots. |
| `parent` | string, optional | Absolute path of the containing folder; omitted when nothing is above. |
| `folders` | array of folder | Visible sub-folders, ordered by name. |

**folder** (item of `listing.folders`)

| Property | Type | Meaning |
| --- | --- | --- |
| `name` | string | Display name. |
| `path` | string | Absolute path on the server. |

**history** (`GetHistory`)

| Property | Type | Meaning |
| --- | --- | --- |
| `messages` | array of message | The chunk, oldest first. |
| `older` | string, optional | The cursor to send as `before` to read the messages before this chunk, the decimal position of the chunk's first message; omitted when there are none. |
| `working` | bool | `true` while the AI is working in the workspace. |
| `autoCommit` | string, optional | `Off` (also when omitted), `On` while the changes are to be committed once the work is over, or `Committing` while they are being committed. |
| `limitPause` | limit pause, optional | The automatic pause the workspace is in because of a usage window; omitted when it is in none. A client takes it from here when it opens the workspace, reconnects or reads the history again, and follows it with `LimitPauseChanged` events. |
| `showWork` | bool | `true` when the workspace shows the AI's work: then `messages` include the work messages (`isWork`) and the chunks count them; otherwise they leave them out and the chunks count only what was said. Also the way a client learns the state, after it opens the workspace, reconnects or reads the history again on `ShowWorkChanged` or `MessageDelta`. |

**limit pause** (`limitPause` of the history and of `LimitPauseChanged`)

| Property | Type | Meaning |
| --- | --- | --- |
| `window` | string | The name of the usage window that is at or past the maximum, as the provider reports it. |
| `percentUsed` | number | The share of that window that is used, in percent, as of the last reading. |
| `maxPercent` | number | The maximum the window is held to: the one of the global settings, or 100 for a workspace that was let go on. A client offers `ContinueLimitPause` while `percentUsed` is below 100. |
| `pausedAt` | string | When the AI was told to pause, ISO 8601 UTC. |
| `nextCheckAt` | string | When the server reads the windows again, ISO 8601 UTC. |

**loop settings** (`loop` of `StartLoop` and `UpdateLoop`, and `settings` of a loop)

| Property | Type | Meaning |
| --- | --- | --- |
| `prompt` | string | The prompt every run sends. |
| `parts` | array of prompt part, optional | What `prompt` is made of, in order. The server keeps it only if the parts' non-empty `text`, joined with a blank line between, is `prompt` (both without surrounding white space), and leaves it out when it is one part of the user's own. Absent means `prompt` is the user's own as a whole. |
| `intervalSeconds` | number | Seconds from the start of one run to the start of the next; 0 runs again as soon as the last run is done. At most 86400. |
| `condition` | string | `Forever`, `UntilTime`, `ForDuration`, `Runs` or `UntilWindow`. |
| `until` | string, optional | ISO 8601 time the loop ends, within 24 days, for `UntilTime`. |
| `durationSeconds` | number, optional | Seconds the loop may run, at most 24 days, for `ForDuration`. |
| `runs` | number, optional | How many runs, at least 1, for `Runs`. |
| `window` | string, optional | The name of the usage window to watch, one `GetUsage` returns, for `UntilWindow`. |
| `percent` | number, optional | The share of the window's limit, 1 to 100, at which the loop ends, for `UntilWindow`. |
| `autoCommit` | bool | Whether the loop's changes are committed; `false` when omitted. |
| `commitAtEnd` | bool | With `autoCommit`: commit once when the loop ends instead of after each run; `false` when omitted. |

**prompt part** (items of `parts` of loop settings)

| Property | Type | Meaning |
| --- | --- | --- |
| `savedPromptId` | GUID, optional | The saved prompt the part is; absent for a prompt of the user's own. While that saved prompt exists (in the environment, turned off or not, or among the workspace's own), the server keeps `name`, `text` and the loop's `prompt` as it is now: on `StartLoop` and `UpdateLoop` whatever the client sent, on `SetAiEnvironment` and `SetWorkspaceSettings`, followed by `LoopChanged` for each loop that changed, and when it restores loops. |
| `name` | string, optional | What the saved prompt is listed as; absent for a prompt of the user's own. |
| `text` | string | The part's text. |

**loop** (`GetLoop`, and `loop` of `LoopChanged`)

| Property | Type | Meaning |
| --- | --- | --- |
| `settings` | loop settings | What the loop runs with: what it was started with, or what `UpdateLoop` changed it to. |
| `startedAt` | string | When the loop was started, ISO 8601 UTC. |
| `nextRunAt` | string, optional | The earliest time the next prompt is sent (the interval after the start of the last run), absent before the first run; it waits further while the workspace is busy. |
| `isRunning` | bool | `true` while a run is under way, from when its prompt is sent (also while it waits for the local AI) until its work is over. |
| `runs` | number | How many runs the loop has made; one the AI could not run is not counted. |

**run choice** (`newWorkspaces`, `models.workspace`)

| Property | Type | Meaning |
| --- | --- | --- |
| `model`, `version`, `effort` | string, optional | As in the workspace settings below. |

**model catalog** (`ListModels`)

| Property | Type | Meaning |
| --- | --- | --- |
| `service` | string | The provider. |
| `models` | array of model | Each with `id` (what it is chosen by), `name`, `latest` (the version that runs when none is chosen) and `versions` (newest first, the latest among them; empty for a model without versions). A version has an optional `number`, `efforts` and an optional `defaultEffort`. |
| `workspace` | run choice, optional | What the workspace named in the request runs. |
| `toolVersion` | string, optional | The installed version of the provider's tool; not told to accounts. |

**workspace settings** (`GetWorkspaceSettings`, `SetWorkspaceSettings`)

| Property | Type | Meaning |
| --- | --- | --- |
| `service` | string | The provider, fixed when the workspace was created. |
| `model` | string, optional | The model by name, such as `opus`, `sol` or a local model's identifier; omitted when setting leaves it and its version as they are. |
| `modelVersion` | string, optional | The version of the model, such as `5.5`; omitted means the latest. |
| `effort` | string, optional | An effort level of the model, such as `high` or `xhigh`; omitted when setting leaves it. |
| `isSandboxed` | bool | Whether the AI is sandboxed: no shell, and file tools limited to the workspace folder and what the server shares with it. Off by default. |
| `isWebAllowed` | bool | Whether the AI may use the web. |
| `isImageGenerationAllowed` | bool | Whether the AI may generate images; needs an image service in the environment. |
| `instructions` | string, optional | Standing instructions for the AI. |
| `commitName`, `commitEmail` | string, optional | The owner's name and email for commits of this workspace; omitted means what git is set to. They belong to the workspace, not the session. |
| `savedPrompts` | array of saved prompt | The saved prompts of the workspace's own. They belong to the workspace, not to the session. |
| `disabledPrompts` | array of GUID | The environment's saved prompts the workspace does not offer; one added to the environment later is offered. It belongs to the workspace too. |
| `statusMinutes` | number, optional | The status interval of the workspace itself, 1 to 1440; omitted (or omitted when setting) means the environment's. It belongs to the workspace, not to the session. |
| `sessionFiles`, `sessionSetupScript` | string, optional | As on the workspace; omitted (or blank when setting) means none. Ignored when setting a side session's settings. |
| `globalStatusMinutes` | number | The environment's status interval, which applies while the workspace has none of its own; read only. |
| `globalSavedPrompts` | array of saved prompt | The saved prompts of the environment, those turned off included; read only. |
| `descriptors` | object | What the session says about how it runs, text by name; read only. |

**ai environment** (`GetAiEnvironment`, `SetAiEnvironment`)

| Property | Type | Meaning |
| --- | --- | --- |
| `defaultService` | string | The provider new workspaces start with. |
| `claudeCommand`, `codexCommand`, `localCommand` | string | The executables of Claude Code, Codex and OpenCode. |
| `claudeConfigFolder`, `codexConfigFolder` | string, optional | The folder a tool keeps its configuration in. |
| `hasClaudeApiKey`, `hasCodexApiKey`, `hasOpenAiApiKey` | bool | Whether the server holds the key; set by the server. |
| `claudeApiKey`, `codexApiKey`, `openAiApiKey` | string, optional | Write only: a key to set (empty removes it, omitted keeps it). Never sent by the server. |
| `localServer` | string | Address of the OpenAI compatible model server. |
| `ollamaCommand` | string | The command that starts Ollama (`ollama` by default; blank sets the default), which the server runs itself when `localServer` is on this machine and nothing answers there. |
| `localServerNote` | string, optional | Read only: what the server can say about the Ollama of the local models (that it started Ollama, that it could not start it, or that it did not answer). Never stored and ignored when setting. |
| `legacyLocalModels` | capability names, optional | Read only: the local model of each capability as an earlier release stored them, for sessions and messages that name a capability. |
| `imageGeneration` | string | `None`, `OpenAi` or `Local`. |
| `localImageServer` | string | Address of the Stable Diffusion server. |
| `localImageModels` | capability names | The checkpoint for each capability; all four when `imageGeneration` is `Local`. |
| `localWorkMode` | string | `Yield` (default: one local AI session at a time) or `Simultaneous`. |
| `statusMinutes` | number | How often, in minutes (1 to 1440, default 5), the AI is told to report its status in every workspace that has no interval of its own. |
| `claudeMaxWindowPercent`, `codexMaxWindowPercent` | number | The share of a usage window of Claude Code and of OpenAI Codex, the providers that report usage windows, from 1 to 100 (default 95, fractions allowed, one number for each provider), at which the server tells the AI of a workspace that uses it to pause. There is no single maximum, and the local models, which report none, have no such setting; omitted by an older server and then 95. |
| `commitName`, `commitEmail` | string, optional | The owner's name and email for commits of workspaces that set none, both or neither; omitted means what git is set to. |
| `savedPrompts` | array of saved prompt | The saved prompts every workspace offers unless it turns one off. A new server has two, `Review` (`review workspace and fix any problems or inconsistencies`) and `Expand` (`expand upon content in workspace in areas that make sense`); an empty list stays empty. |
| `newWorkspaces` | workspace defaults | What the AI session of a new workspace starts with: `claudeRun`, `codexRun` and `localRun` (each a run choice; the model of `localRun` is the default local model), `isSandboxed`, `isWebAllowed`, `isImageGenerationAllowed` (which only takes effect while `imageGeneration` is set) and `instructions`, a string where empty means none (the wire leaves out what is null, so none is not null). It starts on `sonnet`, `terra` and no local model, all at `high` effort, not sandboxed, with the web allowed, image generation not allowed, and no instructions. `showWork` says whether the chat of a new workspace shows the AI's work (tool calls and results, dimmed), off by default. A workspace keeps the values it was created with whatever this says later. |

**resources** (`GetResources`)

| Property | Type | Meaning |
| --- | --- | --- |
| `supported` | boolean | `false` when the server cannot measure (it is not on Linux); everything else is then empty. |
| `machine` | machine, optional | The whole computer. |
| `workspaces` | array of resource workspace | The workspaces that work or still have processes running, the one taking the most memory first. |
| `server` | resource usage | The server's own process. |
| `other` | resource usage | Processes the server started that belong to no workspace. |

**machine** (`resources.machine`): `totalMemory`, `availableMemory` (what can be taken without swapping), `totalSwap` and `freeSwap` in bytes, `cores`, and `cpu` (how busy all cores together are, 0 to 100, omitted until measured twice).

**resource workspace** (items of `resources.workspaces`): `id` (the main session), `name`, `isWorking` (any session works or runs a script), `total` (resource usage) and `sessions`, the ones that work or have processes, the main session first, each with `id`, `name` (`Main` for the main session), `isWorking` and `usage` (resource usage).

**resource usage**

| Property | Type | Meaning |
| --- | --- | --- |
| `memory` | number | Bytes, with shared memory divided between those sharing it. |
| `cpu` | number, optional | Share of the whole computer's processor, 0 to 100; omitted until measured twice. |
| `processes` | number | How many processes. |
| `heaviest` | array of process | The ones taking the most memory plus any keeping the processor busy, the one taking the most memory first; each with `id`, `command` (shortened when long), `memory` and optional `cpu`. |

**usage** (`GetUsage`)

| Property | Type | Meaning |
| --- | --- | --- |
| `service` | string | The AI service the limits belong to. |
| `windows` | array of period | Every window the service reports, in the order it reports them; empty when it reports none. |

**period** (items of `usage.windows`)

| Property | Type | Meaning |
| --- | --- | --- |
| `name` | string | The name the service gives the window, such as `Session`, `Week` or `Week (Opus)`. |
| `percentUsed` | number | How much of the window's limit is used, 0 to 100. |
| `windowMinutes` | number | Length of the window. |
| `resetsAt` | string, optional | When the window resets, ISO 8601 UTC; omitted when unknown. |

The client colors only the session window (the shortest one with a known length, so the week when the service reports no session) and the usage icon with it, by its pace: percent used minus the percent of the window already passed. Within 5 points is even and under is low or very low, none of which show a color; 5 to 15 over is high (orange) and beyond that very high (red); a used up limit is always very high, and an unknown or passed reset time is even.

**saved prompt** (items of `savedPrompts` and `globalSavedPrompts`)

A list that is set is trimmed, a line break in a name becomes a space and an entry with neither a name nor a text is left out. It is refused when an entry lacks one of the two, a name is longer than 100 characters, a text longer than 100000 or the list longer than 100 entries.

| Property | Type | Meaning |
| --- | --- | --- |
| `id` | GUID | What `disabledPrompts` names it by, kept through edits. A new entry is sent with the all zero GUID and the server gives it one, as it does an entry that repeats another's. |
| `name` | string | What the clients list it by. |
| `prompt` | string | The text that is sent. |

**saved input** (items of `savedInputs`)

| Property | Type | Meaning |
| --- | --- | --- |
| `id` | GUID | What `inputId` names it by. |
| `text` | string | The prompt, with a line naming each attached file; empty while the entry is being converted from speech or when that failed. |
| `time` | string | When it was saved (for a recording, when it was sent), ISO 8601 UTC. |
| `isConverting` | bool, optional | `true` while the server turns the recording of the entry into text; omitted for `false`. |
| `isQueued` | bool, optional | `true` for a queued input, which the server sends by itself; omitted for `false`. |
| `autoCommit` | bool | Whether the work the input starts is committed, for one that repeats when `commitAtEnd` of `repeat` says; `true` unless turned off. |
| `parts` | array of prompt part, optional | The parts the text is made of; omitted when it is the user's own as a whole. |
| `repeat` | loop settings, optional | How the input is repeated as a loop once it runs; omitted when it is sent once. |
| `isLoop` | bool, optional | The entry is the next run of the loop that runs, queued like any input; omitted when it is not. Its `text`, `autoCommit`, `parts` and `repeat` are the loop's. |
| `error` | string, optional | Why the recording could not be turned into text; omitted otherwise. |
| `sender` | object, optional | Who queued it, by `name` (`email` is empty), on queued inputs of a workspace with a guest key or an account. |

**error** (items of `errors`, and the `errors` of `ErrorsChanged` events)

| Property | Type | Meaning |
| --- | --- | --- |
| `time` | string | When the error happened, ISO 8601 UTC. |
| `message` | string | The message the `Failed` event carried. |

**message** (items of `history.messages`, and carried by `MessageAdded` events)

| Property | Type | Meaning |
| --- | --- | --- |
| `role` | string | Author: `User` (the person using the client) or `Assistant` (the AI). |
| `sender` | string, optional | In a workspace with a guest key or an account, who sent a `User` message or paused or resumed, the owner included, a verified account and (where there are accounts) the owner with a checkmark after the name; omitted for what happened by itself and in every other workspace. |
| `text` | string | The message text. |
| `isWork` | bool, optional | `true` for work the AI did on the way, a tool call as one short line made by the server from the tool and its arguments (`Read src/Program.cs`, `Run dotnet build`, `Write notes.md (12 lines)`; a tool without a wording of its own is its name with up to three short arguments), its result as a count or one short line that never carries the content (`→ 120 lines`, `→ 3 matches`, `→ Failed: no such file`, `→ No output`), or the reasoning of the AI (also `isThought`). Omitted for what the user or the AI said. Always `Assistant`. Published as `MessageAdded` events whatever the workspace shows; a client that does not show the work ignores them. |
| `isThought` | bool, optional | `true` for the reasoning of the AI, always work too (so only shown with the work): the text it reasoned, cut at 20,000 characters, with the time it started, stored and published when the reasoning ends in the place it happened. A client that streamed `MessageDelta` pieces with `thought` replaces them with this message. Omitted for everything else. |
| `isCommit` | bool, optional | `true` for the note the server adds to the chat for an Auto Commit, its own or that of a `GitCommit` with `autoCommit`: `role` is `Assistant`, though the AI did not write it, and `text` is the commit message. It is published and stored once the commit is made, and is never work, so it shows whether or not the workspace shows its work. Omitted for everything else. |
| `isResponse` | bool, optional | `true` for the answer to a question asked with `Speculate`: `role` is `Assistant`, though the AI of this workspace did not write it, `text` is the last reply of the AI of the hidden session, and `question` is what was asked. It is published and stored like any message, and is never work. Omitted for everything else. |
| `question` | string, optional | The question a response answers, without the lines that carry model, version, effort and attached files; only with `isResponse`. |
| `isNotice` | bool, optional | `true` for a note the server adds to the chat about what it did by itself, such as that it stopped a loop that made no changes: `role` is `Assistant`, though the AI did not write it, and `text` is the note. It is published and stored like any message, and is never work. Omitted for everything else. |
| `isAutoPause`, `isAutoResume` | bool, optional | `true` for the note of an automatic pause or resume, which shows in place of what the server sent the AI; `isNotice` is `true` too. |
| `isPause`, `isResume` | bool, optional | `true` for the note of a pause or resume the user made, which shows in place of what the server sent the AI; `isNotice` is `true` too. |
| `time` | string, optional | When the message was written, ISO 8601 UTC; the time the server published it (a message taken over from an older server's conversation has the time the conversation tool stored, absent when it stored none). |

**files** (`ListFiles`)

| Property | Type | Meaning |
| --- | --- | --- |
| `path` | string | Folder path relative to the workspace folder; empty for the workspace folder. |
| `parent` | string, optional | Relative path of the containing folder; omitted at the workspace folder. |
| `entries` | array of entry | Folders first, then files, each ordered by name. |

**search result** (item of `searchResults`)

| Property | Type | Meaning |
| --- | --- | --- |
| `path` | string | File path relative to the workspace folder, using `/` separators. |
| `line` | number | One-based matching line; 0 for a match on the file name. |
| `text` | string | The trimmed matching line; empty for a match on the file name. |

**entry** (item of `files.entries`)

| Property | Type | Meaning |
| --- | --- | --- |
| `name` | string | Entry name. |
| `path` | string | Path relative to the workspace folder, using `/` separators. |
| `isFolder` | bool | Whether the entry is a folder. |
| `size` | number | Size in bytes; 0 for a folder. |

**content** (`ReadFile`)

| Property | Type | Meaning |
| --- | --- | --- |
| `path` | string | File path relative to the workspace folder. |
| `text` | string | The file text, cut short when the file is large; empty for an image. |
| `truncated` | bool | `true` when `text` is only the start of the file. |
| `image` | image, optional | Set for an image file. |

**image** (`content.image`)

| Property | Type | Meaning |
| --- | --- | --- |
| `mediaType` | string | `image/png`, `image/jpeg`, `image/gif`, `image/webp`, `image/bmp`, `image/x-icon` or `image/svg+xml`. |
| `version` | string | A stamp of the content, to send back as `knownVersion`. |
| `size` | number | Size of the file in bytes. |
| `data` | string, optional | The whole file, base64 encoded; omitted when `version` is the `knownVersion` of the request. |

**git status** (`GetGitStatus`)

| Property | Type | Meaning |
| --- | --- | --- |
| `isRepo` | bool | Whether the workspace folder is the root of a git repository; the rest is meaningful only then. |
| `branch` | string, optional | The checked out branch; omitted when the head is detached. |
| `tag` | string, optional | A tag at the head. |
| `commit` | string | The abbreviated hash of the head commit; empty before the first commit. |
| `message` | string | The head commit's subject. |
| `hasChanges` | bool | Whether the working tree has changes that are not committed. |
| `hasIdentity` | bool | Whether git knows who commits; clients ask for a name and email first when it is false. Always true for a guest. |
| `busy` | bool | `true` while a git action that the user waits for runs in the workspace, whichever client started it; the automatic fetch and pull do not count. |
| `remote` | string, optional | The URL of `origin`. |

**branch state** (`GetGitBranchState`)

| Property | Type | Meaning |
| --- | --- | --- |
| `unique` | number | Commits the branch has that the base lacks. |
| `isBased` | bool | Whether the base's tip is part of the branch's history. |
| `subject` | string | The subject of the branch's tip, the default message of a squash. |

**git changes** (`GetGitChanges`, `GetGitCommitChanges`)

| Property | Type | Meaning |
| --- | --- | --- |
| `changes` | array of change | Ordered by path. |

**change** (item of `gitChanges.changes`)

| Property | Type | Meaning |
| --- | --- | --- |
| `path` | string | Relative to the workspace folder, with `/` separators; an ignored folder ends with `/`. |
| `status` | string | `Added` (new or untracked), `Modified` (changed or renamed, by its new path), `Deleted` or `Ignored` (working tree only). |

**git history** (`GetGitHistory`)

| Property | Type | Meaning |
| --- | --- | --- |
| `commits` | array of commit | Newest first. |
| `hasMore` | bool | `true` when older commits exist beyond the chunk. |

**commit** (item of `gitHistory.commits`)

| Property | Type | Meaning |
| --- | --- | --- |
| `hash` | string | The full hash. |
| `subject` | string | The first line of the message. |
| `author` | string | The author's name. |
| `authorEmail` | string | The author's email. |
| `committer` | object, optional | The `name` and `email` of who committed it. |
| `coAuthors` | array | The `name` and `email` of each `Co-authored-by` line of the message. |
| `date` | string | ISO 8601. |
| `parents` | array of string | The full hashes of the commit's parents, the first being the one it continues; clients lay out the history graph from them. |
| `refs` | array of ref | The branches and tags pointing at the commit. |

**ref** (item of `commit.refs`)

| Property | Type | Meaning |
| --- | --- | --- |
| `name` | string | The short name. |
| `kind` | string | `Branch`, `Remote`, `Tag` or `Session`: the branch of a side session, named as the session; `isCurrent` marks it in that session's own history. |
| `isCurrent` | bool | `true` for the checked out branch. |

**script runs** (`GetScripts`)

| Property | Type | Meaning |
| --- | --- | --- |
| `runs` | array of script run | Earliest started first, a task followed by the scripts it runs. |

**script run** (item of `scripts.runs`, and `event.script`)

| Property | Type | Meaning |
| --- | --- | --- |
| `path` | string | The file relative to the workspace folder, which identifies the run. |
| `name` | string | The file name without its extension. |
| `state` | string | `Pending` (a script of a task waiting for its turn), `Running`, `Succeeded`, `Failed`, `Stopped` or `Skipped` (a script of a task that stopped before its turn). |
| `isTask` | bool | `true` for a `.task` file. |
| `taskPath` | string, optional | The task that runs this script. |
| `scripts` | array of string, optional | The scripts a task runs, in order. |
| `output` | string, optional | Everything written so far, the earliest part cut beyond 500000 characters; omitted in events. |
| `trimmed` | bool | `true` when the earliest part of the output was cut. |

**git diff** (`GetGitDiff`)

| Property | Type | Meaning |
| --- | --- | --- |
| `path` | string | The file. |
| `lines` | array of line | The whole file in order, added and removed lines mixed in; empty for a binary file. |
| `isBinary` | bool | `true` for a binary file. |
| `truncated` | bool | `true` when `lines` is only the start (5000 lines). |

**line** (item of `gitDiff.lines`)

| Property | Type | Meaning |
| --- | --- | --- |
| `kind` | string | `Unchanged`, `Added` or `Removed`. |
| `text` | string | The line without its terminator. |
| `oldNumber` | number, optional | The line number before the change; absent for an added line. |
| `newNumber` | number, optional | The line number after the change; absent for a removed line. |

**queued work** (`queue`)

| Property | Type | Meaning |
| --- | --- | --- |
| `position` | number | Its place in the queue, 1 being next. |
| `text` | string | The waiting prompt, with its attachment and model, version and effort lines at the end; empty for other waiting work such as a commit message. |
| `running` | array of string | The names of the workspaces whose local AI work runs. |

## Events

The server pushes events to every authenticated connection, as responses with `id` zero and the `event` property set. Client request ids start at one, so zero never collides. Events of one connection are delivered in order.

**agenda** (`GetAgenda`, and `agenda` of `AgendaChanged`)

| Property | Type | Meaning |
| --- | --- | --- |
| `items` | array of agenda item | What the chat runs by itself, in order. |
| `status` | string, optional | The one line clients show above the chat, saying what it waits for; omitted when there is nothing to explain. |
| `isStopped` | bool | `true` while what runs by itself is held, after the user stopped it, paused it or an error paused it, until `ResumeAutomation`. |
| `isPaused` | bool | `true` while the user's pause holds the chat (`isStopped` is `true` too). |
| `error` | string, optional | The error that paused it; omitted when no error did. |

**agenda item**

| Property | Type | Meaning |
| --- | --- | --- |
| `kind` | string | `Resume` (work paused for a server update), `Commit`, `Retry`, `BringIn`, `Loop`, `Queued` or `LocalAi`. |
| `id` | GUID, optional | The queued saved input, the one that is the next run of a `Loop`, or what a `BringIn` brings in. |
| `title` | string | A short line. |
| `waiting` | string, optional | Why it does not run yet. |
| `autoCommit` | bool, optional | Whether it is committed after it, for `Queued` and `BringIn`. |
| `at` | string, optional | When it is due, for items that wait for a time. |

**activity** (`GetActivity`): `entries` (activity entries, newest first) and `older` (optional cursor for older entries). `ActivityChanged` carries one `activityEntry` that is new or changed.

**activity entry**

| Property | Type | Meaning |
| --- | --- | --- |
| `id` | GUID | The entry. |
| `startedAt`, `endedAt` | string | When the work started and ended; `endedAt` is omitted while it has not. |
| `source` | string | `Send`, `Queue`, `Loop` or `BringIn`; `Pause` or `Resume` for an entry that is no work but says what was paused or went on automatically, `UserPause` or `UserResume` for the user's own pause or resume, and `Git`, `Stop` or `Action` for what someone did beside giving the AI work, all said in `title`. |
| `title`, `text` | string | A short line naming the work, and what the AI was asked, cut when long. |
| `sender` | string, optional | In a workspace with a guest key or an account, whose work, pause or resume it is (written as for messages), the owner included; omitted for what happened by itself and in every other workspace. |
| `outcome` | string | `Running`, `Waiting`, `Done`, `Unfinished`, `Failed` or `Stopped`. |
| `reason` | string, optional | Why it did not end well or waits. |
| `report` | string, optional | The AI's final reply. |
| `commit`, `pushed`, `commitError` | string, bool, string, optional | The subject of the commit after it, whether it was pushed (omitted when there was nowhere to push), and why committing or pushing failed. |
| `handoff` | string, optional | What brought-in sessions and tasks said about their work. |
| `files` | array of string | The files they changed. |
| `notes` | array of string | What else happened, oldest first. |
| `needsAttention` | bool | Whether there is something for the user to look at. |

**event**

| Property | Type | Meaning |
| --- | --- | --- |
| `kind` | string | `MessageAdded`, `WorkingChanged`, `FilesChanged`, `GitChanged`, `Failed`, `ScriptChanged`, `ScriptOutput`, `ScriptRemoved`, `StateChanged`, `WorkspacesChanged`, `LoopChanged`, `SavedInputsChanged`, `ErrorsChanged`, `ShowWorkChanged`, `LimitPauseChanged`, `MessageDelta`, `QueueChanged`, `AutoCommitChanged`, `AgendaChanged`, `ActivityChanged`, `FinishedChanged`, `TrackerChanged`, `PreparedPromptEdited` or `MembersChanged` (the accounts, invite links or access settings of a workspace changed). |
| `workspaceId` | GUID | The workspace concerned; the empty GUID for `WorkspacesChanged`, which is about all of them. |
| `message` | message | `MessageAdded`: the message, from the user or the AI. |
| `working` | bool | `WorkingChanged`: whether the AI is working now. |
| `limitPause` | limit pause | `LimitPauseChanged`: the automatic pause the workspace is in now, sent when it starts and each time the server reads the windows again and they are still past the maximum; omitted when the pause ended. |
| `path` | string | `FilesChanged`: a folder relative to the workspace folder whose entries or their contents changed (empty for the workspace folder itself); one event per folder. `ScriptOutput` and `ScriptRemoved`: the file of the run. |
| `script` | script run | `ScriptChanged`: the run that started or changed state, without its output. |
| `state` | string | `StateChanged`: the state the workspace entered: `Ready`, `Working`, `Managing`, `Stopping` or `Canceling`. |
| `loop` | loop, optional | `LoopChanged`: the loop that runs in the workspace, absent once it ended. These events come in the order the loops changed: none tells of a loop after the one that said it ended. |
| `savedInputs` | array of saved input | `SavedInputsChanged`: the saved inputs of the workspace now, in the order of `GetSavedInputs`. |
| `agenda` | agenda | `AgendaChanged`: what the chat runs by itself now. |
| `activityEntry` | activity entry | `ActivityChanged`: the entry that is new or changed. |
| `autoCommit` | string | `AutoCommitChanged`: `Off`, `On` or `Committing`. `Committing` is sent before the `WorkingChanged` that says the AI stopped, and the workspace goes from `Working` to `Managing` without being `Ready` in between, so a client counts a committing workspace as git working. |
| `showWork` | bool | `ShowWorkChanged`: whether the workspace shows the AI's work now; a client reads the history again, which includes or leaves out the work messages. |
| `errors` | array of error | `ErrorsChanged`: the errors of the workspace now, the newest first; sent right after the `Failed` event of the same workspace, and only for that workspace. |
| `text` | string | `FilesChanged`: `all` when too much changed to say where, so everything is read again. `QueueChanged`: `dropped` when a waiting prompt was removed or could not start, as opposed to starting, so a client that sent it stops waiting for its result. `ScriptOutput`: what the run wrote since the last event. `LoopChanged`: why a loop ended by itself. `MessageDelta`: the next piece of the message the AI is writing, in order; only sent for a workspace that shows the AI's work, about every 100 milliseconds with what was written meanwhile. The finished message follows as `MessageAdded` (for the reasoning, the message with `isThought`), and a client puts it in the place of the pieces; pieces of a message that never finishes (the AI stopped or failed) are dropped, and nothing of them is stored. |
| `thought` | bool, optional | `MessageDelta`: `true` when the piece is the reasoning of the AI and not its answer; omitted for the answer. |
| `error` | string | `Failed`: what went wrong, usually why the AI could not do its work. |
| `isNotice` | bool, optional | `Failed`: `true` when what went wrong is beside the work of the workspace, which goes on: an integration that could not start, or files of a removed side session left on disk. A loop does not end for it. |
| `queue` | queued work, optional | `QueueChanged`: what of the workspace waits now, omitted once nothing does; sent for every waiting workspace whenever the queue changes, since positions move. |
| `changeId` | GUID, optional | `TrackerChanged` (omitted when more than one change may differ) and `PreparedPromptEdited`: the change. |
| `promptId`, `revision`, `splice`, `editId` | GUID, number, object, string | `PreparedPromptEdited`: the prompt, its new revision, the edit as applied and the name its author gave it. |
| `editor`, `editorLook` | string, number | `PreparedPromptEdited`: who made the edit, with a checkmark after a verified name; `editorLook` is the symbol of someone without an account. |
| `time` | string (ISO 8601) | `Failed`: when the failure happened, taken by the server so every client shows the same time (the error history records the same one). A client shows the failure as the error line of the chat with this time and clears it when a user `MessageAdded` of the workspace arrives, whichever client sent that input. `FinishedChanged`: when the workspace finished, omitted once it no longer counts as finished. |

`TrackerChanged` says the tracker of a workspace changed, so a client reads it again.

**tracker board**: `name` and `linkName` (of the workspace) and `changes`, each a change summary: `id`, `sessionId` (the side session that holds the change's copy, omitted before it is started and after it is merged), `title`, `status` (`Open`, `Working`, `Looping`, `Paused`, `Ready`, `Complete`, `Merging`, `Done`, `Declined` or `Duplicate`), `isComplete`, `reporter` (a person), `createdAt`, `comments` (their number), `lastActivityAt`, `lastNewsAt` (the last comment, reply of the AI, merge, closing or reopening, omitted when there was none) and, for the caller, `isTracked`, `isMine` (reported or commented on) and `isUnread` (theirs or tracked, with news since they looked). A person has `name`, `isVerified` (the owner, or a verified account) and, without an account, `look`, a number from 0 to 119 from which clients draw a color and a shape.

**change detail**: `summary`, `sessionId` (of the change's session, omitted when it has none), `error`, `loop` (the loop of the change, when it has one), `autoComplete`, `autoMerge`, `isLocked`, `files` (those of the report, each `id`, `name` and `size`), `closedBy` (a person), `closeReason`, `duplicateOf` and `duplicateTitle` (omitted when that change was deleted) of a closed change, `comments` (`id`, `author`, `text`, `time`, `files`), `work` (`role`, `text`, `time`, `sender`, `isQueued` and `inputId` of one still queued), `prompts` (`id`, `text`, `revision`, `canEdit` for the caller, `editors`, the collaborators who may edit it, and `files`, the identifiers of the files sent with it) and `collaborators` (`id`, `person`, `hasAll`, `isAnonymous`, `ownPromptId`), which only `Developer` and up are told of.

`ScriptChanged` is pushed when a run starts and each time its state changes, a task and each of its scripts separately; `ScriptOutput` carries what a running script wrote, batched about every 100 milliseconds, in order with the state events; `ScriptRemoved` says a run was forgotten or replaced by a new run of the same file. A client reads `GetScripts` after subscribing and applies the events it received meanwhile.

`WorkspacesChanged` says the workspaces or groups changed on the server (one was created, deleted, renamed, moved, reordered or configured, by any client); it carries no details, so a client lists the workspaces again with `ListWorkspaces`, which it also does after reconnecting. A new AI session being attached to a workspace is not announced. The client keeps what it has open: the focused workspace stays open untouched unless it was deleted (the view clears and the drawer opens) or its folder or AI settings changed (it is reopened). A side session on screen that is removed or starts to be integrated gives way to its main session.

`FinishedChanged` says a workspace (`workspaceId`, never a side session) came to count as finished, or no longer does because a client opened it or its AI took up work again. A workspace finishes once its AI worked in any of its sessions and every one of them is `Ready`, none is paused at the usage limit, and none has anything pending in its agenda or, unless stopped, a running loop. Git work alone does not count, since clients start some of it by themselves.

`GitChanged` says a git action started or finished in the workspace (the automatic fetch and pull only say it when they changed something), so a client reads the git state again; the server also sends it when the head, the index or the refs of the repository change outside Auto Remote, and a client does the same when a `FilesChanged` event arrives, when a `WorkingChanged` event says the AI stopped, and after its own git actions.

A client that opens a workspace subscribes first and then reads the newest history chunk, holding the events that arrive meanwhile: the leading `MessageAdded` events whose messages the chunk already ends with are duplicates and are dropped, the rest are appended, and later events are appended as they come. A client that may have missed events reads the newest chunk again the same way. `WorkingChanged` is not guaranteed to be balanced; the last one received is the truth.

## Requests are multiplexed

Every `RemoteRequest` carries a client-chosen `id` that the matching `RemoteResponse` echoes. The server handles each request on its own task and serializes only the writes, and the client keeps a table of pending requests fed by a single read loop. This lets slow requests such as renaming or deleting a large folder run without freezing the file browser and workspace list. The trade-off is that the client must tolerate responses and events in any order relative to each other.

## Errors

A request the server understands but refuses (missing folder, name taken, workspace busy) comes back as a normal response with `error` set, and the client raises it as `RemoteException`. Only a malformed line or a broken socket closes the connection. When the connection drops, every pending request fails together with an `IOException`.

## Disconnects do not cancel the AI's work

The AI keeps working after a client leaves, because the server records every message as it happens. A reconnecting client sees the conversation by reading the history and learns whether the AI is still working from it. A connection's file watch ends with the connection. Events are not replayed to a connection that was away, so a client that loses its connection reopens it by itself (retrying after one second, then two, four, eight and every fifteen), replays its file watch, and reads again everything its screens show: the newest messages and whether the AI works, the scripts, the git state, the files and the workspace state. A mobile or browser client that was in the background for a few seconds does not trust its connection, which may have died without telling, and replaces it the same way when it comes back.
