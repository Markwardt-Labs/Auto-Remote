namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Whose names a commit is made with.
/// </summary>
internal sealed record CommitSignature
{
    /// <summary>
    /// Gets the author, or <see langword="null" /> for whoever git is set to name.
    /// </summary>
    public GitPerson? Author { get; init; }

    /// <summary>
    /// Gets the committer, or <see langword="null" /> for whoever git is set to name.
    /// </summary>
    public GitPerson? Committer { get; init; }

    /// <summary>
    /// Gets who else worked on what is committed.
    /// </summary>
    public IReadOnlyList<GitPerson> CoAuthors { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether the author and the message of a squash are given as they are to be, instead of being read from the commits that are squashed.
    /// </summary>
    public bool IsWhole { get; init; }

    /// <summary>
    /// Adds the co-authors to a commit message, the way git and code hosts read them.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The message with a line per co-author it does not already name.</returns>
    public string Message(string message)
    {
        string[] lines = [.. CoAuthors.Select(person => $"Co-authored-by: {person.Name} <{person.Email}>").Where(line => !message.Contains(line, StringComparison.Ordinal))];
        return lines.Length == 0 ? message : $"{message.TrimEnd()}\n\n{string.Join('\n', lines)}";
    }
}

/// <summary>
/// Reads people from the text git names them with.
/// </summary>
internal static class CommitSignatureExtensions
{
    extension(string text)
    {
        /// <summary>
        /// Gets the person written as <c>Name &lt;email&gt;</c>.
        /// </summary>
        public GitPerson AsPerson
        {
            get
            {
                int open = text.LastIndexOf('<');
                return open < 0 ? new GitPerson(text.Trim(), string.Empty) : new GitPerson(text[..open].Trim(), text[(open + 1)..].TrimEnd().TrimEnd('>'));
            }
        }
    }
}
