namespace Markwardt.AutoRemote;

/// <summary>
/// A name and email as git records them on a commit.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Email">The email.</param>
public sealed record GitPerson(string Name, string Email)
{
    /// <summary>
    /// Gets the account of a workspace tracked in managed mode that this is, which is credited only while verified, or <see langword="null" />.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? Account { get; init; }
}
