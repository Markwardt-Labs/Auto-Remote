# Servers

A client keeps any number of servers connected at once. Nothing about the server's trust model changes: each connection authenticates with its own access key, as a single one always did.

## Structure

`MainViewModel` is the root. It owns one `ServerSession` per saved server, the `ServerSwitcherViewModel` behind the sidebar dropdown, and the add or change dialog (`ConnectViewModel`, shown over whatever screen is up). A session owns what used to be the root's job for one connection: the connection, the main screen (`HomeViewModel`), the screens that replace it (new workspace, move, AI environment, updating, version mismatch), the retry while the server is down and the update wait. A session's `Screen` is what shows while the server is the selected one; `MainViewModel.Current` follows it, or is the empty `OfflineViewModel` when there is no server.

Every session connects at start and stays connected while another server shows, so work, notifications and the ready ding keep running for all of them. Only the shown server's screen counts as on screen and in front (resources are read only for it, and a workspace that finishes is only counted as watched on it). A notification opens the workspace on the server that has it, switching to that server.

## Offline sidebar

A server that is connecting, down or rejected shows `OfflineViewModel`: the same sidebar, with the dropdown and nothing to list, the connection's status or error and the Retry, Edit Server and Add Server buttons. With no server at all the same screen shows without a dropdown. The sidebar of the main screen cannot be closed while no workspace is open, so it is never hidden behind an empty screen.

## Shared workspaces

The last dropdown entry is Shared. Its screen (`SharedViewModel`) lists the shared workspaces the client holds a guest key for, each with Remove (after a confirmation) and an Add Shared Workspace button that opens a dialog for the invitation and an optional name (the workspace's own name when empty). A shared workspace is a `ServerSession` like a server, with a connection that was made with the guest key alone, but it is kept apart from the servers, listed only under Shared and saved in the `Shared` list of the settings. It has no update tracking, a version that differs from the client's takes it offline with a message, and its main screen hides what a guest cannot use: workspace settings and the AI environment, new workspaces and groups, moving, side sessions, git changes and Edit Server; it also does not read what a guest may not (resources, workspace settings).

## Saved settings

`ISettingsStore` keeps the servers and the shared workspaces (identifier, name, connection) in the order they were added, the one that showed last and whether the Shared list showed. A file holding a single connection is read as one server whose identifier derives from its address, so it keeps the same identifier until it is saved. The wait for an update to restart the server is still one marker, shared by the sessions, so an unrelated server that is down during it also waits on the updating screen.

The web client has no Shared entry: guests use workspace links. It keeps the servers in `localStorage` (`autoRemote.servers`, with the older `autoRemote.connection` read once as the first server) and what it holds for each workspace link (a guest key or the session of an account) in `autoRemote.links`. Its `Server` object stands in as the app for the main screen and the screens covering it, and `App` is the manager that holds them, the dropdown and the dialog; `LinkApp` is the manager at a workspace link, with one `Server` and no dropdown.
