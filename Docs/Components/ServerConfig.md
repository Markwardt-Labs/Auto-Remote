# Server config

The server reads one JSON file at startup (the path passed as the first argument, `config.json` by default). Names are case-insensitive. A missing file, invalid JSON or a value that fails validation is printed and the server exits with code 1.

| Setting | Default | Description |
| --- | --- | --- |
| `key` | required | Key a client must send to connect; must not be empty. |
| `port` | `52679` | The one port every client connects to, over secure WebSocket, and paired servers of the swarm too (without the key); 1 to 65535. |
| `dataFolder` | `AutoRemote` folder in the server user's application data | Folder holding all data the server stores; created when missing. |
| `historyDays` | `30` | Days chat messages and activity are kept before they are removed; at least 1. |
| `defaultFolder` | the server user's home folder | Existing folder where browsing for a new workspace's folder starts. |
| `sessionsFolder` | `sessions` in `dataFolder` | Folder the files of new side sessions are kept under, as `<workspace id>/<session id>`; it must be outside every workspace. Changing it leaves existing sessions where they are. |
| `speechModel` | `small.en` | Whisper model that turns speech into text inside the server for voice input: a model name (`tiny.en`, `base.en`, `small.en`, `medium.en`, `small`, `large-v3-turbo` and so on, as named at `huggingface.co/ggerganov/whisper.cpp`) or the path of an existing `ggml` model file; empty turns the built-in voice input off. See Voice input below. |
| `speechCommand` | none | Executable that turns a recording into text instead of the built-in model; when set, `speechModel` is not used. |
| `speechArguments` | `[]` | Arguments of the speech command, in which `{file}` is replaced by the path of the recorded WAV file. |
| `dotnetCommand` | `dotnet` | .NET executable that runs scripts and tasks with `run --file`; only needed for scripts. |
| `certificateFile` | none | PFX certificate presented to clients, sent with the other certificates of the file as its chain. |
| `certificatePassword` | none | Password of the PFX certificate, if it has one. |
| `publicAddress` | none | Address guests reach the server at (`host` or `host:port`), named in the invitations and links of new guest keys in place of the address the owner connected with. Without a port it is `port`, or 443 when written as `https://host`. |
| `guestKeysWithoutIsolation` | `false` | Opt-out of requiring isolation for guest keys: when on, keys may be created for a workspace that is not isolated (a guest then runs commands as the server's user) after the client confirms a warning. |
| `incusCommand` | `incus` | Command that runs Incus for isolated workspaces. |
| `isolation` | `images:ubuntu/24.04`, 4 CPUs, 8GiB memory, 40GiB disk, bridge `armbr0` (`10.77.0.1/24`) | How an isolated workspace's virtual machine is made: `image`, `cpus`, `memory`, `disk`, `bridge`, `bridgeAddress`. |
| `localUsers` | not set | Accounts a desktop client on the same machine may get the port and key from, for its local connect button: not set allows every regular user account, `[]` turns it off, a list of account names allows exactly those. |

## Voice input

The clients record speech and the server turns it into text, so it works the same on every client. By default the server does it itself with Whisper (whisper.cpp through Whisper.net), with nothing to install: the native libraries are inside the server executable and are extracted into `native/` in the data folder on first use, and the model named by `speechModel` is downloaded once into `models/` there. The download starts when the server starts (it is about 470 MB for `small.en`; a model that is already on disk is used as it is), and a recording made before it is done waits for it. Voice input is optional: when the model cannot be downloaded or loaded (offline, a folder that cannot be written, a damaged file) the server still starts and runs everything else, the saved input made from a recording shows the reason, and the next recording tries the download again. The text is made on the GPU through Vulkan when the machine has a working Vulkan driver (NVIDIA, AMD and Intel all provide one), and on the CPU otherwise; the model is kept loaded for ten minutes after the last recording, so the first recording after that takes a few seconds longer. English-only models (`.en`) are faster and more accurate for English; the others detect the language.

`speechCommand` replaces all of this with any program: the recording is a temporary 16 kHz, mono, 16 bit WAV file, deleted afterwards, and the command runs with `speechArguments` (`{file}` replaced by the file's path, no shell involved, standard input closed), must print only the text to its standard output and exit with 0; a non-zero exit shows the last line of its standard error to the user, and it is ended after two minutes.

## Data location

The server stores all its data in `dataFolder`, by default the `AutoRemote` folder of the server user's application data (`~/.local/share/AutoRemote` on Linux) rather than the working directory: `workspaces.json` (the workspaces, each as its session and group, and the groups), `environment.json` (the AI environment), the `liveai` folder where Live AI links each workspace's session to the AI tool's own, the attached files AI work still needs in an `attachments` folder, the prompts waiting for the local AI in `queue.json`, the files of side sessions in a `sessions` folder (unless `sessionsFolder` names another), the swarm's keys, settings and tasks in a `swarm` folder (beside the chats, saved inputs and errors of the workspaces), the Whisper `models` and the extracted `native` libraries of voice input, and the self-signed `certificate.pfx` created on first start when `certificateFile` is not set.

## AI environment

Where the AI tools are and how they sign in is not in this file: it is the AI environment, which clients edit from the gear next to the workspace list and the server keeps in `environment.json` in the data folder (readable by the server user only, since it can hold API keys). It holds the default provider for new workspaces and what the AI session of a new workspace starts with (capability, effort, the sandbox, the web and image generation, the instructions and whether its AI may delegate), whether local AI work waits in a queue (and how many delegated tasks run at once when it does not), the executables and configuration folders of Claude Code, Codex and OpenCode, their API keys, the address of the local model server with the model for each capability, and the command that starts Ollama, and the image generation service (OpenAI, or a local Stable Diffusion server with a checkpoint for each capability). Changes apply to every workspace from its next session on. A server that starts without the file takes over `claudeCommand`, `codexCommand`, `openCodeCommand` and `localModelUrl` from a config written for an older release, once, and stores them in it; the config no longer reads them. Without those it uses the defaults (`claude`, `codex` and `opencode` on the path, Ollama at `http://localhost:11434/v1`, Claude Code as the provider).

Nothing there grows for good. At startup and every six hours, chat messages and activity older than `historyDays` are removed (activity of work that still runs or waits stays), as are the chats, activity, saved inputs and errors of workspaces that are gone once they are that old (errors themselves are kept 30 days), folders earlier releases left, voice input libraries of other releases, downloaded models other than the set one, and swarm caches and undelivered packages older than 90 days, and AI conversations the server started for folders that are no longer workspaces (unused for a day; `historyDays` when there is no workspace at all). A chat also stays within 5000 messages and 16 MB. Saved and queued inputs are not aged out, and conversations of existing workspaces are left to the AI tools.

The files are versioned and upgraded by newer releases, which keep the original as a `.bak` file next to it.

## Fixed behavior

Prompts run through Live AI with the AI's own file tools and a shell instead of the tool's, never ask for permission, and always do their work in the foreground. Which provider a workspace uses is chosen when it is created and never changes; the executables are only needed for the providers in use.
