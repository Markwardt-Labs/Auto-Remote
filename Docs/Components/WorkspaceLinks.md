# Workspace links

Addresses of the served web client that lead straight to one workspace. A link only says where to go: what it opens still depends on the key, account or anonymous access behind it. Only the web client has them; the apps only make guest links.

## Addresses

| Address | Opens |
| --- | --- |
| `/` | The whole app of the owner, with the list of workspaces; the address stays as it is. |
| `/<link name>` | One workspace. |
| `/<link name>/changes` | Its list of changes (managed workspaces). |
| `/<link name>/changes/<change id>` | One change; the identifier without hyphens. |
| `/<link name>/files/<path>` | A file, or a folder expanded in the tree; `#L120` jumps to a line. |
| `/<link name>/changes/<change id>/files/<path>` | The file in the change's own copy. |
| `/<link name>#<guest key>` | A guest link. |
| `/<link name>#invite=<secret>` | An invite link of a managed workspace. |
| `/<link name>#reset=<secret>` | A link that sets a new password. |

What stands after the `#` is never part of the request for the page, and is taken out of the address bar at once.

## Link names

Each workspace has a stored link name (lowercase letters, digits and hyphens, at most 64, unique). It is made from the folder name, with a number where that is taken, and stays when the folder is renamed or moved, so links survive both. The names cannot collide with the server's own files, which all have a dot. Only the owner changes one, in the workspace's settings, after being told that every existing link stops working. Old names are not forwarded: open tabs of others keep their old address, which leads nowhere once they reconnect. A name freed by a change or a deletion can be given out again, which gives nobody access: keys, accounts and invite links belong to one workspace whatever its name is, and anonymous access is off for a new one.

Change identifiers stay random rather than numbered, so an old change link can only be not found, never open another change.

## Opening a link

The plain address takes only the access key, so that everyone else has one way in and sees one workspace. A workspace link never shows the list of workspaces. It tries what the browser holds, what may do the most first: the access key, a saved guest key of the link, a saved session. A guest key, invite or reset secret in the address is used instead (an invite only when nothing is held). The handshake names the link, and the server takes a guest key only for the workspace of that name. With nothing that works, the client asks what the link offers: it then enters without an account where that is allowed, with Sign In and Sign Up beside it, and otherwise shows the sign-in. A wrong name, a workspace closed to strangers and a key for another workspace are answered the same, so nothing tells which workspaces exist. Names of workspaces open to everyone can be guessed, which is accepted since strangers are let in anyway.

Sign Out takes the place of the menu button and forgets what the browser keeps for the link (for the owner, the access key).

## The address follows the screen

The client works the address out from what is on screen after every change and pushes it to the history, so bookmarks and back and forward work. Applying an address picks the view that fits (a file the normal view, a change the changes view) without changing the preferred one. A change without a copy of its own (not started, or merged) opens as the change even from a file link. Reporters and those without an account cannot see files, so a file link shows them the list of changes. A missing file or change opens the workspace and says it was not found. Files of a side session that is not a change have no address.

The server answers every path that starts with a name of this form with the page itself, whether or not a workspace has it, and `/<link name>/manifest.webmanifest` with a manifest that starts at the link, which the page switches to so that a home screen icon opens it again. A notification pressed when no window can show its workspace opens the workspace's link.
