# Accounts

Who gets into a workspace tracked in managed mode besides the owner. Such a workspace takes accounts, made for it alone, instead of guest keys, and only the web client signs in to them: the apps reach a managed workspace with the access key only. The wire side is in the protocol document; this is how the server holds it together.

## Getting in

| Way | Gives |
| --- | --- |
| Invite link | A Reporter account. The link is for a number of accounts (one unless set) or any number, may expire, and says whether approval is needed or leaves it to the workspace. |
| The workspace's page | A Reporter account, while Allow Sign-Up is on. |
| No account | Anonymous access, as the workspace allows it: none (the default), reading the changes, or also reporting and commenting on them. |

Nothing but a Manager or above raises an account past Reporter, so that no link ever hands out access to the machine. Active invite links are listed with what is left of them and can be changed or revoked; a use is spent when the account is made, also when it is later turned down. No email is sent: links are copied and passed on by hand, which also goes for the link that sets a new password.

Approval is whether a new account has to be looked at before it can be used. One that waits has what anonymous access gives, and nothing where there is none; approving, deleting and changing levels take effect at once, since they drop the connections concerned.

## Levels

| Level | May also |
| --- | --- |
| Reporter | See the changes, report one, comment, and edit prepared prompts it was given access to. Reaches nothing else of the workspace, so the normal view refuses it. |
| Developer | Send prepared prompts, pause, resume and stop, mark complete or incomplete, merge, decline, reopen and delete changes, delete comments, manage access to prompts, lock comments, and use the normal view. |
| Manager | Approve, verify, raise or lower, deactivate and delete the accounts below Manager, give out password links for them, manage invite links, and block and unblock those without an account. |
| Admin | The same for Managers, decide who gets in without being invited, and change the workspace settings that stay within the workspace (not tracking, sandboxing or what else reaches beyond it). |

What is done to an account (approving, verifying, levels, deactivating, deleting, password links) and blocking are kept as a history of who did it to whom and when, which Managers and up see.

The owner is above every level and the only one who makes Admins. An account manages only accounts below its own level and gives only levels below it. Where an account came from does not matter once it can be used.

A level above Reporter runs commands, so raising a Reporter needs an isolated workspace, or the owner's opt-out (`guestKeysWithoutIsolation`) together with a confirmation.

## Verification

Anyone can type any name, so an account starts unverified and is fully usable that way. A Manager or above verifies one below it after making sure the person is who the account says, which puts a checkmark beside the name wherever it shows: the changes, the members, the chat, the queue and the activity, in the apps too. The owner always has one where the workspace has accounts. Changing the name or email takes the checkmark away, and names cannot hold a checkmark or be `Anonymous`, so it cannot be imitated.

Git history carries no checkmark, so it names verified accounts only. An unverified account is left out as author, co-author and committer, and the commit falls back to another verified contributor, else to the owner. This is decided when the commit is made. The AI is also told of such a sender only as an unverified user, so the name cannot find its way into a commit it writes itself.

## Without an account

Someone without an account is called `Anonymous` and nothing else, and is never in git history. To tell them apart, the browser keeps a secret from which the server derives a symbol (a color and a shape) that differs from workspace to workspace. They can be limited on the change they reported but never given more. An account waiting for approval shows the same way until it is approved.

## Limits

Anonymous access and open sign-up let strangers in, so the server bounds them: 100 connections without an account per workspace and 10 per address, 10 writes a minute per address or Reporter account and 60 per workspace, 900 prompt edits a minute, and 10 new accounts an hour per address. That rate is all that holds back a flood of sign-ups: accounts, those waiting for approval and invite links have no cap. A wrong password counts like a wrong key and is slow to check.

## Storage

`Accounts` keeps `accounts.json` in the data folder, readable only by the server's user: per workspace the settings, the history, the accounts (name, email, level, flags and a salted PBKDF2 hash of the password), their sessions and reset link (both as SHA-256 hashes) and the invite links (whose secrets are kept, so that they can be copied again). The browser keeps only the session, which ends after 90 days without use, on signing out, on deactivation and with a new password set elsewhere. Deleting the workspace removes it all. An account is one workspace's: the same person elsewhere is another account.
