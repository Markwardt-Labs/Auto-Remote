namespace Markwardt.AutoRemote;

/// <summary>
/// The capability and effort chosen for one message, which lines at its end carry wherever it goes: queued, stored, looped or given to another session. What is not chosen is what the workspace's settings say.
/// </summary>
public sealed record RunChoice
{
    /// <summary>
    /// Gets the choice that leaves both to the workspace's settings.
    /// </summary>
    public static RunChoice Default { get; } = new();

    /// <summary>
    /// Checks whether a line is one of those that carry a choice.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns><see langword="true" /> if it is.</returns>
    public static bool IsLine(string line) => Of(line) != Default;

    /// <summary>
    /// Reads the choice from the lines at the end of a message, the later of two for the same thing winning.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The choice, <see cref="Default" /> where the message carries none.</returns>
    public static RunChoice Of(string message)
    {
        string capabilityPrefix = "Run with capability: ";
        string effortPrefix = "Run with effort: ";
        AiCapability? capability = null;
        AiEffort? effort = null;

        foreach (string line in message.Split('\n').Reverse().Select(line => line.TrimEnd('\r')))
        {
            if (line.StartsWith(capabilityPrefix, StringComparison.Ordinal) && Enum.TryParse(line[capabilityPrefix.Length..], out AiCapability chosenCapability) && chosenCapability.ToString() == line[capabilityPrefix.Length..])
            {
                capability ??= chosenCapability;
            }
            else if (line.StartsWith(effortPrefix, StringComparison.Ordinal) && Enum.TryParse(line[effortPrefix.Length..], out AiEffort chosenEffort) && chosenEffort.ToString() == line[effortPrefix.Length..])
            {
                effort ??= chosenEffort;
            }
            else if (!line.StartsWith("Attached file: ", StringComparison.Ordinal))
            {
                break;
            }
        }

        return new() { Capability = capability, Effort = effort };
    }

    /// <summary>
    /// Gets the capability, or <see langword="null" /> for the workspace's.
    /// </summary>
    public AiCapability? Capability { get; init; }

    /// <summary>
    /// Gets the effort, or <see langword="null" /> for the workspace's.
    /// </summary>
    public AiEffort? Effort { get; init; }

    /// <summary>
    /// Gets the lines that carry the choice, empty for <see cref="Default" />.
    /// </summary>
    [JsonIgnore]
    public string Lines => string.Join('\n', new[] { Capability is { } capability ? $"Run with capability: {capability}" : null, Effort is { } effort ? $"Run with effort: {effort}" : null }.OfType<string>());

    /// <summary>
    /// Gets what the choice is called where a message is shown, empty for <see cref="Default" />.
    /// </summary>
    [JsonIgnore]
    public string Label => string.Join(", ", new[] { Capability is { } capability ? $"{capability} capability" : null, Effort is { } effort ? $"{effort} effort" : null }.OfType<string>());
}
