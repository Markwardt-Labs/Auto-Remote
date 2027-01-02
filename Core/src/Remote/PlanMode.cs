namespace Markwardt.AutoRemote;

/// <summary>
/// The plan mode of a message: a line at its end that tells the AI to work it into the plan in <see cref="FileName" /> instead of doing it.
/// </summary>
public static class PlanMode
{
    /// <summary>
    /// Gets the name of the file at the top of a workspace that holds its plan.
    /// </summary>
    public static string FileName { get; } = "PLAN.md";

    /// <summary>
    /// Gets the line a message in plan mode ends with.
    /// </summary>
    public static string Line { get; } = "Plan only: work this into the plan in PLAN.md at the top of the workspace, revising what is there rather than only adding to it, and implement nothing. Reply with what changed and what is still open.";

    /// <summary>
    /// Gets the message that has the plan implemented.
    /// </summary>
    public static string Implement { get; } = "Implement the plan in PLAN.md, removing items from it as they are done, and delete the file once nothing is left.";

    /// <summary>
    /// Checks whether a line is the one of plan mode.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns><see langword="true" /> if it is.</returns>
    public static bool IsLine(string line) => line.TrimEnd('\r') == Line;

    /// <summary>
    /// Checks whether a message is in plan mode: whether the line is among those at its end that go along with its text.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns><see langword="true" /> if it is.</returns>
    public static bool Of(string message) => PromptPart.Split(message).Files.Split('\n').Any(IsLine);

    /// <summary>
    /// Puts a message in plan mode, where it is to be and is not already.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="planning">Whether it is to be in plan mode.</param>
    /// <returns>The message, which is unchanged unless the line was added.</returns>
    public static string Mark(string message, bool planning) => !planning || Of(message) ? message : PromptPart.Attach(message, Line);

    /// <summary>
    /// Checks whether a message is the one that has the plan implemented.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns><see langword="true" /> if it is.</returns>
    public static bool IsImplement(string message) => PromptPart.Split(message).Body == Implement;
}
