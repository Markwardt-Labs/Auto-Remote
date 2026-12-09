# Servers

A client keeps any number of servers connected at once. Nothing about the server's trust model changes: each connection authenticates with its own access key, as a single one always did.

## Structure

`MainViewModel` is the root. It owns one `ServerSession` per saved server, the `ServerSwitcherViewModel` behind the sidebar dropdown, and the add or change dialog (`ConnectViewModel`, shown over whatever screen is up). A session owns what used to be the root's job for one connection: the connection, the main screen (`HomeViewModel`), the screens that replace it (new workspace, move, AI environment, updating, version mismatch), the retry while the server is down and the update wait. A session's `Screen` is what shows while the server is the selected one; `MainViewModel.Current` follows it, or is the empty `OfflineViewModel` when there is no server.

Every session connects at start and stays connected while another server shows, so work, notifications and the ready ding keep running for all of them. Only the shown server's screen counts as on screen and in front (resources are read only for it, and a workspace that finishes is only counted as watched on it). A notification opens the workspace on the server that has it, switching to that server.

## Offline sidebar

A server that is connecting, down or rejected shows `OfflineViewModel`: the same sidebar, with the dropdown and nothing to list, the connection's status or error and the Retry, Edit Server and Add Server buttons. With no server at all the same screen shows without a dropdown. The sidebar of the main screen cannot be closed while no workspace is open, so it is never hidden behind an empty screen.

## Saved settings

`ISettingsStore` keeps the servers (identifier, name, connection) in the order they were added and the one that showed last. A file holding a single connection is read as one server whose identifier derives from its address, so it keeps the same identifier until it is saved. The wait for an update to restart the server is still one marker, shared by the sessions, so an unrelated server that is down during it also waits on the updating screen.

The web client keeps the same list in `localStorage` (`autoRemote.servers`, with the older `autoRemote.connection` read once as the first server). Its `Server` object stands in as the app for the main screen and the screens covering it, and `App` is the manager that holds them, the dropdown and the dialog.
