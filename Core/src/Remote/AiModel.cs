namespace Markwardt.AutoRemote;

/// <summary>
/// A model a provider offers, which is chosen by name and runs its latest version unless one is chosen too.
/// </summary>
public sealed record AiModel
{
    /// <summary>
    /// Gets what the model is chosen by.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets the name to show for the model.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the version that runs when none is chosen.
    /// </summary>
    public required AiModelVersion Latest { get; init; }

    /// <summary>
    /// Gets the versions that can be chosen, the newest first and the latest among them, or none for a model without versions.
    /// </summary>
    public IReadOnlyList<AiModelVersion> Versions { get; init; } = [];

    /// <summary>
    /// Gets what runs for a chosen version: that version when it is offered, else the latest.
    /// </summary>
    /// <param name="number">The version number, or <see langword="null" /> for the latest.</param>
    /// <returns>The version.</returns>
    public AiModelVersion Version(string? number) => number is null ? Latest : Versions.FirstOrDefault(version => version.Number == number) ?? Latest;
}

/// <summary>
/// Looks models up and names them.
/// </summary>
public static class AiModelExtensions
{
    extension(IReadOnlyList<AiModel> models)
    {
        /// <summary>
        /// Finds the model a name means: by what it is chosen by, else by its name, which for a local model is its identifier without the provider it is served by.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The model, or <see langword="null" />.</returns>
        public AiModel? Named(string? name) => name is null ? null
            : models.FirstOrDefault(model => string.Equals(model.Id, name, StringComparison.OrdinalIgnoreCase))
                ?? models.FirstOrDefault(model => string.Equals(model.Name, name, StringComparison.OrdinalIgnoreCase) || model.Id.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase));
    }

    extension(string model)
    {
        /// <summary>
        /// Gets the name to show for a model that is only known by what it is chosen by: capitalized when that is a plain word, as it is otherwise.
        /// </summary>
        /// <returns>The name.</returns>
        public string ModelName() => model.Length > 0 && model.All(char.IsAsciiLetter) ? char.ToUpperInvariant(model[0]) + model[1..] : model;
    }
}
