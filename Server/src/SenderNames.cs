namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Names who messages, activity and queued inputs are from as they leave the server: in a workspace with a guest key everyone is named, the owner too, and only what happened by itself has no name; in any other workspace nothing is named. What is stored says who it was either way, so names appear and go as keys do.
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

    extension(IReadOnlyList<Contributor> senders)
    {
        /// <summary>
        /// Gets the names to store, the owner's being empty since it is read when shown; <see langword="null" /> for nobody.
        /// </summary>
        public string? Label => senders.Count == 0 ? null : string.Join(Separator, senders.Select(sender => sender.Guest?.Name ?? string.Empty).Distinct());
    }

    /// <summary>
    /// Writes the note that says someone added to work under way.
    /// </summary>
    /// <param name="label">Who it was, as stored.</param>
    /// <param name="text">What they sent.</param>
    /// <returns>The note to store.</returns>
    public static string AlsoSent(string? label, string text) => label is null ? $"Also sent: {text}" : $"Also sent by {label}{Separator}: {text}";
}

/// <inheritdoc />
internal sealed class SenderNames(Func<Guid, bool> isShared, Func<Guid, GitPerson?> owner, Func<Guid, CancellationToken, Task<string?>> gitName) : ISenderNames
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
    public string? Introduce(Guid id, IReadOnlyList<Contributor> senders) => senders.Count == 0 || !isShared(id) ? null : string.Join(" and ", senders.Select(sender => sender.Guest is { } guest ? $"{guest.Name} (a guest)" : $"{Owner(id)} (the owner)").Distinct());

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
        SavedInputs = answer.SavedInputs is null ? null : [.. answer.SavedInputs.Select(input => Named(id, input))],
        SavedInput = answer.SavedInput is null ? null : Named(id, answer.SavedInput)
    };

    private string Owner(Guid id) => owner(id)?.Name ?? fromGit.GetValueOrDefault(id) ?? "Owner";

    private string? Shown(Guid id, string? label) => label is null || !isShared(id) ? null : string.Join(", ", label.Split(SenderLabel.Separator).Select(name => name.Length > 0 ? name : Owner(id)).Distinct());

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
    private SavedInput Named(Guid id, SavedInput input) => input with { Sender = input.IsQueued && isShared(id) ? new GitPerson(input.Sender?.Name ?? Owner(id), string.Empty) : null };
}
