namespace Markwardt.AutoRemote;

/// <summary>
/// A name and email as git records them on a commit.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Email">The email.</param>
public sealed record GitPerson(string Name, string Email);
