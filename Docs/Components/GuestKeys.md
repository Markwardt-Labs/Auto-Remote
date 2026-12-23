# Guest keys

A guest key lets another person work in one workspace without the access key of the server. The wire side (handshake, commands, the permission table) is in the protocol document; this is how the server holds it together.

## Keys

`GuestKeys` stores `guestkeys.json` in the data folder: per key an identifier, the workspace, the name and email of who it is for, its level, the key it was made with, creation, optional expiry, the use count, the last use, whether it was revoked, and the SHA-256 hash of the secret. The secret exists only in the answer to `CreateGuestKey`. The handshake finds the key by the identifier inside the token and compares hashes in constant time, so a wrong secret and an unknown key look the same. Admitting a connection counts a use and registers a callback that drops the connection, which `Revoke` calls; the count of those callbacks is the live connections shown in the list. `KeyThrottle` limits the wrong keys an address may present; it checks a key under its lock, so guesses sent at once count one by one.

## Roles

A connection is an owner's unless the handshake produced a `GuestGrant`. `ConnectionServer` hands the grant to `RequestHandler` keyed by the connection's `TcpClient`, and the handler asks `GuestPermissions` before dispatching every request of an admitted connection. The table is a few sets of commands (by the level and permission they need) and a test enumerates `RemoteCommand` so that adding a command without deciding who may use it fails the build. A command that names a workspace other than the granted one is refused for a guest, `ListWorkspaces` is narrowed to the granted workspace, and the event queue of a guest connection drops events of other workspaces.

A key has a level: Reporter (only the tracker), Developer (the default), Manager or Admin; all but Developer are for workspaces tracked in managed mode. From Developer up a guest does in its workspace what the owner does, in the main session and in its side sessions or pending changes alike: chat, files, scripts, every git command, sessions and loops. A Manager also manages the keys below its level, and an Admin also changes the settings that stay within the workspace. What stays with the owner is what else configures the workspace (tracking, isolation, public access) or reaches beyond it. Changing a key's level drops its connections, so that none keeps what it had. A guest cannot set a git identity: its commits are made under the key's name and email, and a key made before keys had an email gets a placeholder address. The owner can change a key's name and email, which the server reads at each request rather than from the grant. 

## Who is named

While a workspace has a key that is not revoked, its chat, activity and queued inputs name everyone, the owner too (the workspace's Commit Name, the server's, or what git calls them); what happens by itself, such as auto commits, automatic pauses and a side session brought in once finished, has no name. A loop's runs are named after who set it, and a bring-in after who asked. Without such a key nothing is named. `SenderScope` carries who asked from the request to where the work is sent, and is no longer seen by background work once the request is over. What is stored always says who it was; `SenderNames` applies the rule as responses and events leave (`NamedEventHub`), so names appear and go with the keys, and clients read the chat again after a change to them.

The AI is told too: each message sent by someone in a shared workspace carries a host note naming them as the owner or a guest (with the message's beginning, since several queued messages can go as one). It is a note beside the text, so the chat shows only what was typed.

What people do themselves (git actions, stops and cancellations, merging, marking complete or deleting a session) is kept in the Activity by `RequestRecords`, only once the request succeeded, and in every workspace, shared or not. Syncing with the remote is left out, since clients do it by themselves. What happens to a side session is recorded in its workspace, which outlasts it.

## Isolation policy

A key above Reporter, which can run commands, needs an isolated workspace: creation or raising a Reporter is refused otherwise, and a request with `isolated` makes the workspace isolated first. Clients do not send it: isolating cannot be undone, so it is only done from the Isolation settings, and `allowsGuestKeys` of `GetIsolation` tells them to say why no key can be created instead of offering the key's fields. An isolated workspace needs no confirmation. The owner can opt out with `guestKeysWithoutIsolation` (default off); keys for a non-isolated workspace then need the client to confirm the warning (`force`).
