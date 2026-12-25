namespace Markwardt.AutoRemote;

/// <summary>
/// The models a provider offers on the server, with the version of the tool that runs them.
/// </summary>
public sealed record ModelCatalog
{
    /// <summary>
    /// Gets the provider.
    /// </summary>
    public required AiService Service { get; init; }

    /// <summary>
    /// Gets the models, the strongest first where their names say which that is.
    /// </summary>
    public IReadOnlyList<AiModel> Models { get; init; } = [];

    /// <summary>
    /// Gets the model, version and effort of the workspace the models were listed for, which is what a message that chooses none runs on; <see langword="null" /> when no workspace was named or its AI cannot be read.
    /// </summary>
    public RunChoice? Workspace { get; init; }

    /// <summary>
    /// Gets the version of the provider's tool as it is installed on the server, or <see langword="null" /> when it could not be read or the reader may not see it.
    /// </summary>
    public string? ToolVersion { get; init; }
}
