namespace Markwardt.AutoRemote;

/// <summary>
/// The model, version and effort chosen for one message, which lines at its end carry wherever it goes: queued, stored, looped or given to another session. What is not chosen is what the workspace's settings say. It is also what new workspaces of a provider start with.
/// </summary>
public sealed record RunChoice
{
    private static readonly string modelPrefix = "Run with model: ";

    private static readonly string versionPrefix = "Run with version: ";

    private static readonly string effortPrefix = "Run with effort: ";

    private static readonly string capabilityPrefix = "Run with capability: ";

    private static readonly Regex modelName = new(@"^[A-Za-z0-9][A-Za-z0-9._:/@+\[\]-]*$", RegexOptions.CultureInvariant);

    private static readonly Regex versionNumber = new(@"^\d+(\.\d+)*$", RegexOptions.CultureInvariant);

    private static readonly Regex effortLevel = new("^[a-z][a-z0-9_-]*$", RegexOptions.CultureInvariant);

    // What messages stored by earlier releases say: the four capabilities, and the four efforts with a capital.
    private static readonly string[] capabilities = ["Fast", "Balanced", "Strong", "Max"];

    private static readonly string[] formerEfforts = ["Low", "Medium", "High", "Max"];

    /// <summary>
    /// Gets the choice that leaves everything to the workspace's settings.
    /// </summary>
    public static RunChoice Default { get; } = new();

    /// <summary>
    /// Checks whether a line is one of those that go along with the text of a message and say how it is to be dealt with: a choice, or <see cref="PlanMode" />.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns><see langword="true" /> if it is.</returns>
    public static bool IsLine(string line) => PlanMode.IsLine(line) || Of(line) != Default;

    /// <summary>
    /// Reads the choice from the lines at the end of a message, the later of two for the same thing winning.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The choice, <see cref="Default" /> where the message carries none.</returns>
    public static RunChoice Of(string message)
    {
        string? model = null;
        string? version = null;
        string? effort = null;
        string? capability = null;

        foreach (string line in message.Split('\n').Reverse().Select(line => line.TrimEnd('\r')))
        {
            if (Value(line, modelPrefix) is { } chosenModel && modelName.IsMatch(chosenModel))
            {
                model ??= chosenModel;
            }
            else if (Value(line, versionPrefix) is { } chosenVersion && versionNumber.IsMatch(chosenVersion))
            {
                version ??= chosenVersion;
            }
            else if (Value(line, effortPrefix) is { } chosenEffort && (effortLevel.IsMatch(chosenEffort) || formerEfforts.Contains(chosenEffort)))
            {
                effort ??= chosenEffort.ToLowerInvariant();
            }
            else if (Value(line, capabilityPrefix) is { } chosenCapability && capabilities.Contains(chosenCapability))
            {
                capability ??= chosenCapability;
            }
            else if (!PlanMode.IsLine(line) && !line.StartsWith("Attached file: ", StringComparison.Ordinal))
            {
                break;
            }
        }

        return new() { Model = model, Version = version, Effort = effort, Capability = model is null ? capability : null };
    }

    private static string? Value(string line, string prefix) => line.StartsWith(prefix, StringComparison.Ordinal) ? line[prefix.Length..] : null;

    /// <summary>
    /// Gets the model, by the name its provider takes, or <see langword="null" /> for the workspace's.
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// Gets the version of the model, or <see langword="null" /> for the latest one (the workspace's version when no model is chosen either).
    /// </summary>
    public string? Version { get; init; }

    /// <summary>
    /// Gets the effort level, by the name its provider has for it, or <see langword="null" /> for the workspace's.
    /// </summary>
    public string? Effort { get; init; }

    /// <summary>
    /// Gets the capability an earlier release chose in place of a model (<c>Fast</c>, <c>Balanced</c>, <c>Strong</c> or <c>Max</c>), or <see langword="null" />. <see cref="For" /> turns it into a model.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Capability { get; init; }

    /// <summary>
    /// Gets the lines that carry the choice, empty for <see cref="Default" />.
    /// </summary>
    [JsonIgnore]
    public string Lines => string.Join('\n', new[]
    {
        Model is { } model ? modelPrefix + model : null,
        Model is null && Capability is { } capability ? capabilityPrefix + capability : null,
        Version is { } version ? versionPrefix + version : null,
        Effort is { } effort ? effortPrefix + effort : null
    }.OfType<string>());

    /// <summary>
    /// Gets what the choice is called where a message is shown, empty for <see cref="Default" />.
    /// </summary>
    [JsonIgnore]
    public string Label => string.Join(", ", new[]
    {
        Model is { } model ? string.Join(' ', new[] { model.ModelName(), Version }.OfType<string>()) : Version is { } version ? $"version {version}" : null,
        Model is null && Capability is { } capability ? $"{capability} capability" : null,
        Effort is { } effort ? $"{effort.EffortName()} effort" : null
    }.OfType<string>());

    /// <summary>
    /// Gets what is wrong with the names of the choice, or <see langword="null" /> when nothing is.
    /// </summary>
    [JsonIgnore]
    public string? Problem => Model is { } model && !modelName.IsMatch(model) ? "The name of the model is not valid."
        : Version is { } version && !versionNumber.IsMatch(version) ? "The version of the model is not valid."
        : Effort is { } effort && !effortLevel.IsMatch(effort) ? "The effort level is not valid." : null;

    /// <summary>
    /// Turns the capability and effort of an earlier release into the model and the level they stood for on a provider. A local server's models stood for no capability by themselves, so there it is left to the workspace's settings.
    /// </summary>
    /// <param name="service">The provider the choice is run on.</param>
    /// <returns>The choice with a model in place of a capability.</returns>
    public RunChoice For(AiService service) => Capability is null ? this : this with { Capability = null, Model = Model ?? service.ModelOf(Capability), Effort = Effort?.ToLowerInvariant() };
}
