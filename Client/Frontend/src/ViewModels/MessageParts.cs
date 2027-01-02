namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A user message split into what the user typed and the files attached to it.
/// </summary>
internal sealed record MessageParts
{
    /// <summary>
    /// Splits a prompt into its text and the trailing <c>Attached file: path</c> lines the clients add for each attachment the lines that carry what was chosen for running it and that of plan mode.
    /// </summary>
    /// <param name="text">The stored prompt.</param>
    /// <returns>The parts of the prompt.</returns>
    public static MessageParts Parse(string text)
    {
        string prefix = "Attached file: ";
        List<string> lines = [.. text.Split('\n').Select(line => line.TrimEnd('\r'))];
        List<AttachedFile> files = [];

        while (lines.Count > 0 && (RunChoice.IsLine(lines[^1]) || (lines[^1].StartsWith(prefix, StringComparison.Ordinal) && lines[^1].Length > prefix.Length)))
        {
            if (!RunChoice.IsLine(lines[^1]))
            {
                string path = lines[^1][prefix.Length..];
                string name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
                files.Insert(0, new AttachedFile { Name = Regex.Replace(name, "^[0-9a-f]{8}-(?=.)", string.Empty), Path = path });
            }

            lines.RemoveAt(lines.Count - 1);
        }

        return new MessageParts { Body = string.Join('\n', lines).TrimEnd(), Files = files, Run = RunChoice.Of(text), IsPlan = PlanMode.Of(text) };
    }

    /// <summary>
    /// Gets the text the user typed, without the lines the clients add.
    /// </summary>
    public required string Body { get; init; }

    /// <summary>
    /// Gets the attached files, in the order they were sent.
    /// </summary>
    public required IReadOnlyList<AttachedFile> Files { get; init; }

    /// <summary>
    /// Gets the capability and effort chosen for running it.
    /// </summary>
    public required RunChoice Run { get; init; }

    /// <summary>
    /// Gets a value indicating whether it was written to be planned rather than done.
    /// </summary>
    public required bool IsPlan { get; init; }

    /// <summary>
    /// Gets what is said beside the message about how it is dealt with, such as "Plan" or the chosen model, or an empty text when nothing is.
    /// </summary>
    public string Chip => string.Join(", ", new[] { IsPlan ? "Plan" : string.Empty, Run.Label }.Where(part => part.Length > 0));
}
