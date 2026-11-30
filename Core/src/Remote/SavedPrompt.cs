namespace Markwardt.AutoRemote;

/// <summary>
/// A prompt kept under a name, which the saved prompts button of a client's message box offers. The server's environment holds the ones every workspace has, and each workspace may have more of its own.
/// </summary>
public sealed record SavedPrompt
{
    /// <summary>
    /// Gets the prompt every server starts with that has the work reviewed.
    /// </summary>
    public static SavedPrompt DefaultReview { get; } = new() { Id = new Guid("04803bc7-1578-4a9f-b2d2-b085de1dc3a6"), Name = "Review", Prompt = "review workspace and fix any problems or inconsistencies" };

    /// <summary>
    /// Gets the prompt every server starts with that has the content expanded.
    /// </summary>
    public static SavedPrompt DefaultExpand { get; } = new() { Id = new Guid("06df53cb-8af4-4a24-8413-cd82053f35b3"), Name = "Expand", Prompt = "expand upon content in workspace in areas that make sense" };

    /// <summary>
    /// Gets the saved prompts of an environment that was never given any: <see cref="DefaultReview" /> and <see cref="DefaultExpand" />. It is one list, so that two untouched environments are equal.
    /// </summary>
    public static IReadOnlyList<SavedPrompt> Defaults { get; } = [DefaultReview, DefaultExpand];

    /// <summary>
    /// Gets what the prompt is told apart by, which stays the same when it is renamed or reworded, and is what a workspace turns a prompt of the environment off by. A client sends the empty identifier for a new prompt, which the server then gives one.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets what the prompt is listed as.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets what is sent to the AI.
    /// </summary>
    public required string Prompt { get; init; }
}
