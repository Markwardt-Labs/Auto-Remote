namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The rules for the name and email set for commits, and how git names people.
/// </summary>
internal static class CommitIdentity
{
    extension(AiEnvironment environment)
    {
        /// <summary>
        /// Gets who the server settings name, or <see langword="null" /> when they name none.
        /// </summary>
        public GitPerson? Owner => environment is { CommitName: { Length: > 0 } name, CommitEmail: { Length: > 0 } email } ? new GitPerson(name, email) : null;
    }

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

    /// <summary>
    /// Tells why a name and email cannot be used.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="email">The email.</param>
    /// <returns>The reason, or <see langword="null" /> when both are usable or both are blank.</returns>
    public static string? Problem(string? name, string? email)
    {
        string trimmed = name?.Trim() ?? string.Empty;
        string mail = email?.Trim() ?? string.Empty;

        if ((trimmed.Length == 0) != (mail.Length == 0))
        {
            return "Enter both a commit name and email, or neither.";
        }

        return trimmed.IndexOfAny(['<', '>', '\n', '\r']) >= 0 || (mail.Length > 0 && !Regex.IsMatch(mail, @"^[^\s<>@]+@[^\s<>@]+$")) ? "The commit name or email is not valid." : null;
    }
}
