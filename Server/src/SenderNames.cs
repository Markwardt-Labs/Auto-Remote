namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Names who messages, activity and queued inputs are from as they leave the server: in a workspace with a guest key or an account everyone is named, the owner too, and only what happened by itself has no name; in any other workspace nothing is named. What is stored says who it was either way, so names appear and go as keys and accounts do.
/// </summary>
internal interface ISenderNames
{
    /// <summary>
    /// Reads what git calls the owner of a session, which names them when neither the workspace nor the server settings do.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>A task that completes once it is read.</returns>
    Task Prepare(Guid id, CancellationToken cancellation);

    /// <summary>
    /// Tells the AI who sent a message.
    /// </summary>
    /// <param name="id">The session.</param>
    /// <param name="senders">Who sent it.</param>
    /// <returns>Their names, saying whether they are the owner or a guest, or <see langword="null" /> when nobody is to be named.</returns>
    string? Introduce(Guid id, IReadOnlyList<Contributor> senders);

    /// <summary>
    /// Names the senders in an event.
    /// </summary>
    /// <param name="heard">The event as stored.</param>
    /// <returns>The event as clients are to see it.</returns>
    RemoteEvent Name(RemoteEvent heard);

    /// <summary>
    /// Names the senders in the answer to a request.
    /// </summary>
    /// <param name="id">The session asked about.</param>
    /// <param name="answer">The answer as stored.</param>
    /// <returns>The answer as clients are to see it.</returns>
    RemoteResponse Name(Guid id, RemoteResponse answer);
}

/// <summary>
/// The forms in which who work is from is stored.
/// </summary>
internal static class SenderLabel
{
    /// <summary>
    /// Gets what separates the names of several senders of one message.
    /// </summary>
    public static char Separator { get; } = '\u001f';

    /// <summary>
    /// Gets what separates the name of a sender from their account.
    /// </summary>
    public static char AccountSeparator { get; } = '\u001e';

    /// <summary>
    /// Gets what follows the name of the owner and of a verified account. Names cannot hold it.
    /// </summary>
    public static char Checkmark { get; } = '\u2713';

    extension(IReadOnlyList<Contributor> senders)
    {
        /// <summary>
        /// Gets the names to store, the owner's being empty since it is read when shown, each with the account it is of; <see langword="null" /> for nobody.
        /// </summary>
        public string? Label => senders.Count == 0 ? null : string.Join(Separator, senders.Select(sender => sender.Guest is not { } guest ? string.Empty : guest.Account is { } account ? $"{guest.Name}{AccountSeparator}{account:N}" : guest.Name).Distinct());
    }

    /// <summary>
    /// Writes the names of a stored label as they are shown: an account by its name of now, with a checkmark while it is verified.
    /// </summary>
    /// <param name="label">What was stored.</param>
    /// <param name="accounts">Finds an account.</param>
    /// <param name="owner">The name of the owner.</param>
    /// <param name="markOwner">Whether the owner gets a checkmark, as where there are accounts.</param>
    /// <returns>The names.</returns>
    public static string Show(string label, Func<Guid, Account?> accounts, string owner, bool markOwner) => string.Join(", ", label.Split(Separator).Select(part =>
    {
        string[] pieces = part.Split(AccountSeparator);

        if (pieces.Length == 2 && Guid.TryParseExact(pieces[1], "N", out Guid id))
        {
            Account? account = accounts(id);
            return account?.IsVerified == true ? $"{account.Name} {Checkmark}" : account?.Name ?? pieces[0];
        }

        return part.Length > 0 ? part : markOwner ? $"{owner} {Checkmark}" : owner;
    }).Distinct());

    /// <summary>
    /// Writes the note that says someone added to work under way.
    /// </summary>
    /// <param name="label">Who it was, as stored.</param>
    /// <param name="text">What they sent.</param>
    /// <returns>The note to store.</returns>
    public static string AlsoSent(string? label, string text) => label is null ? $"Also sent: {text}" : $"Also sent by {label}{Separator}: {text}";
}

/// <inheritdoc />
internal sealed class SenderNames(Func<Guid, bool> isShared, Func<Guid, GitPerson?> owner, Func<Guid, CancellationToken, Task<string?>> gitName, IAccounts? accounts = null, Func<Guid, bool>? hasAccounts = null) : ISenderNames
{
    private readonly ConcurrentDictionary<Guid, string> fromGit = new();

    private readonly Regex alsoSent = new($"^Also sent by (?<label>.*){SenderLabel.Separator}: ", RegexOptions.Singleline);

    /// <inheritdoc />
    public async Task Prepare(Guid id, CancellationToken cancellation)
    {
        if (isShared(id) && owner(id) is null)
        {
            if (await gitName(id, cancellation) is { Length: > 0 } name)
            {
                fromGit[id] = name;
            }
        }
    }

    /// <inheritdoc />
    public string? Introduce(Guid id, IReadOnlyList<Contributor> senders) => senders.Count == 0 || !isShared(id) ? null : string.Join(" and ", senders.Select(sender => sender.Guest switch
    {
        null => $"{Owner(id)} (the owner)",
        // The name of someone nobody has verified stays out of what the AI might write into a commit.
        { Account: { } account } => accounts?.Get(account) is { IsVerified: true } known ? $"{known.Name} (a user)" : "an unverified user",
        { } guest => $"{guest.Name} (a guest)"
    }).Distinct());

    /// <inheritdoc />
    public RemoteEvent Name(RemoteEvent heard) => heard with
    {
        Message = heard.Message is null ? null : Named(heard.WorkspaceId, heard.Message),
        ActivityEntry = heard.ActivityEntry is null ? null : Named(heard.WorkspaceId, heard.ActivityEntry),
        SavedInputs = heard.SavedInputs is null ? null : [.. heard.SavedInputs.Select(input => Named(heard.WorkspaceId, input))]
    };

    /// <inheritdoc />
    public RemoteResponse Name(Guid id, RemoteResponse answer) => answer with
    {
        History = answer.History is null ? null : answer.History with { Messages = [.. answer.History.Messages.Select(message => Named(id, message))] },
        Activity = answer.Activity is null ? null : answer.Activity with { Entries = [.. answer.Activity.Entries.Select(entry => Named(id, entry))] },
        SavedInputs = answer.SavedInputs is null ? null : [.. answer.SavedInputs.Select(input => Named(id, input))]
    };

    private string Owner(Guid id) => owner(id)?.Name ?? fromGit.GetValueOrDefault(id) ?? "Owner";

    private string? Shown(Guid id, string? label) => label is null || !isShared(id) ? null : SenderLabel.Show(label, account => accounts?.Get(account), Owner(id), hasAccounts?.Invoke(id) == true);

    // Who did it shows beside a named pause or resume, so its text no longer says it was the reader.
    private string Impersonal(string text) => text switch
    {
        "Paused by you." => "Paused.",
        "Resumed by you." => "Resumed.",
        _ => text
    };

    private ChatMessage Named(Guid id, ChatMessage message)
    {
        string? sender = Shown(id, message.Sender);
        return message with { Sender = sender, Text = sender is not null && (message.IsPause || message.IsResume) ? Impersonal(message.Text) : message.Text };
    }

    private ActivityEntry Named(Guid id, ActivityEntry entry)
    {
        string? sender = Shown(id, entry.Sender);
        return entry with
        {
            Sender = sender,
            Title = sender is not null && entry.Source is ActivitySource.UserPause or ActivitySource.UserResume ? Impersonal(entry.Title) : entry.Title,
            Notes = [.. entry.Notes.Select(note => alsoSent.Replace(note, match => Shown(id, match.Groups["label"].Value) is { } names ? $"Also sent by {names}: " : "Also sent: "))]
        };
    }

    // Only what is queued is someone's message; a draft is not sent yet. The email is left out, which naming does not need.
    private SavedInput Named(Guid id, SavedInput input) => input with { Sender = input.IsQueued && Shown(id, new[] { new Contributor { Guest = input.Sender } }.Label) is { } name ? new GitPerson(name, string.Empty) : null };
}
