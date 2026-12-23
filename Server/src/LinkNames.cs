namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The names workspaces are opened by in the addresses of the web client.
/// </summary>
internal interface ILinkNames
{
    /// <summary>
    /// Tells whether a name can stand in an address: lowercase letters, digits and hyphens, and not too many.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns><see langword="true" /> when a workspace may have the name.</returns>
    bool IsValid(string name);

    /// <summary>
    /// Names a workspace after its folder, with a number after it where the name is taken.
    /// </summary>
    /// <param name="folder">The folder of the workspace.</param>
    /// <param name="taken">The names other workspaces have.</param>
    /// <returns>A name that is valid and not taken.</returns>
    string Suggest(string folder, IReadOnlySet<string> taken);
}

/// <inheritdoc />
internal sealed class LinkNames : ILinkNames
{
    private readonly int maxLength = 64;

    // Leaves room for the number that makes a name unique.
    private readonly int suggestedLength = 56;

    /// <inheritdoc />
    public bool IsValid(string name) => name.Length > 0 && name.Length <= maxLength && name.All(letter => char.IsAsciiLetterLower(letter) || char.IsAsciiDigit(letter) || letter == '-');

    /// <inheritdoc />
    public string Suggest(string folder, IReadOnlySet<string> taken)
    {
        StringBuilder written = new();

        // Decomposed, so that a letter with an accent keeps its letter.
        foreach (char letter in Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)).Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(letter))
            {
                written.Append(char.ToLowerInvariant(letter));
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark && written.Length > 0 && written[^1] != '-')
            {
                written.Append('-');
            }
        }

        string name = written.ToString();
        name = name[..Math.Min(name.Length, suggestedLength)].Trim('-');

        if (name.Length == 0)
        {
            name = "workspace";
        }

        string free = name;

        for (int number = 2; taken.Contains(free); number++)
        {
            free = string.Create(CultureInfo.InvariantCulture, $"{name}-{number}");
        }

        return free;
    }
}
