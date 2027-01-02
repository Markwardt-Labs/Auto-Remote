# Workspace links

Addresses of the served web client that lead straight to one workspace. A link only says where to go: opening one takes the access key, like the whole app. Only the web client opens them.

## Addresses

| Address | Opens |
| --- | --- |
| `/` | The whole app, with the list of workspaces; the address stays as it is. |
| `/<link name>` | One workspace. |
| `/<link name>/files/<path>` | A file, or a folder expanded in the tree; `#L120` jumps to a line. |

## Link names

Each workspace has a stored link name (lowercase letters, digits and hyphens, at most 64, unique). It is made from the folder name, with a number where that is taken, and stays when the folder is renamed or moved, so links survive both. The names cannot collide with the server's own files, which all have a dot. The settings of a workspace in the web client show it with Copy Link, and change it after telling that every existing link stops working. Old names are not forwarded, and a name freed by a change or a deletion can be given out again.

## Opening a link

The page asks for the access key when the browser holds none, and then shows the one workspace, without the list of the others. Sign Out takes the place of the menu button and forgets the key, which the browser holds once for the whole server. The server does not say whether a link name exists: a workspace that is not there is only found missing once connected.

## The address follows the screen

The client works the address out from what is on screen after every change and pushes it to the history, so bookmarks and back and forward work. A missing file opens the workspace and says it was not found. Files of a side session have no address. When the link name is changed while the workspace is open, the address changes with it.

The server answers every path that starts with a name of this form with the page itself, whether or not a workspace has it, and `/<link name>/manifest.webmanifest` with a manifest that starts at the link, which the page switches to so that a home screen icon opens it again. A notification pressed when no window can show its workspace opens the workspace's link.
