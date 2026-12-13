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
    /// Gets what the button that gives or takes merge access says.
    /// </summary>
    public string MergeText => Info.CanMerge ? "Merge Access: On" : "Merge Access: Off";

    /// <summary>
    /// Gets how the key stands: its status, how often it was used, when it was last used, when it expires and how many guests are connected with it.
    /// </summary>
    public string Summary
    {
        get
        {
            List<string> parts = [Info.IsRevoked ? "Revoked" : Info.ExpiresAt is { } end && end <= DateTimeOffset.UtcNow ? "Expired" : "Active", Info.MaxUses is { } limit ? $"{Info.Uses} of {limit} uses" : $"{Info.Uses} uses"];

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
