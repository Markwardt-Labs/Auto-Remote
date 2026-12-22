namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One guest key in the list of a workspace's keys.
/// </summary>
/// <param name="Info">What the server knows about the key.</param>
/// <param name="IsEditing">Whether its name and email are being edited.</param>
internal sealed record GuestKeyRow(GuestKeyInfo Info, bool IsEditing = false)
{
    /// <summary>
    /// Gets the identifier of the key.
    /// </summary>
    public Guid Id => Info.Id;

    /// <summary>
    /// Gets the name of who the key is for.
    /// </summary>
    public string Label => Info.Label;

    /// <summary>
    /// Gets their email.
    /// </summary>
    public string Email => Info.Email;

    /// <summary>
    /// Gets a value indicating whether the key can still be revoked, which it cannot once it was.
    /// </summary>
    public bool CanRevoke => !Info.IsRevoked;

    /// <summary>
    /// Gets how the key stands: its level when it is not Developer, its status, how often it was used, when it was last used, when it expires and how many guests are connected with it.
    /// </summary>
    public string Summary
    {
        get
        {
            List<string> parts = [Info.IsRevoked ? "Revoked" : Info.ExpiresAt is { } end && end <= DateTimeOffset.UtcNow ? "Expired" : "Active", $"{Info.Uses} uses"];

            if (Info.Level != GuestLevel.Developer)
            {
                parts.Insert(0, Info.Level.ToString());
            }

            if (Info.LastUsedAt is { } last)
            {
                parts.Add($"last used {last.LocalDateTime:g}");
            }

            if (Info.ExpiresAt is { } expires)
            {
                parts.Add($"expires {expires.LocalDateTime:g}");
            }

            if (Info.Connections > 0)
            {
                parts.Add($"{Info.Connections} connected");
            }

            return string.Join(", ", parts);
        }
    }
}
