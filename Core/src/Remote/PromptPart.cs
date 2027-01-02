namespace Markwardt.AutoRemote;

/// <summary>
/// One of the prompts a prompt is made of: a saved prompt as it was when it was taken, or one of the user's own. A loop keeps the parts of its prompt, so that every client can name them, and the server keeps its saved prompts as they are now.
/// </summary>
public sealed record PromptPart
{
    /// <summary>
    /// Makes the part a saved prompt is, as it is now.
    /// </summary>
    /// <param name="saved">The saved prompt.</param>
    /// <returns>The part.</returns>
    public static PromptPart From(SavedPrompt saved) => new() { SavedPromptId = saved.Id, Name = saved.Name, Text = saved.Prompt };

    /// <summary>
    /// Makes the prompt that parts are together: their texts in order with a blank line between each, leaving out those without any.
    /// </summary>
    /// <param name="parts">The parts.</param>
    /// <returns>The prompt.</returns>
    public static string Join(IEnumerable<PromptPart> parts) => string.Join("\n\n", parts.Select(part => part.Text).Where(text => text.Length > 0));

    /// <summary>
    /// Splits a prompt into its text and the lines at its end that go along with it: those that name attached files, those that carry a <see cref="RunChoice" /> and that of <see cref="PlanMode" />.
    /// </summary>
    /// <param name="prompt">The prompt.</param>
    /// <returns>The text, and the lines.</returns>
    public static (string Body, string Files) Split(string prompt)
    {
        string prefix = "Attached file: ";
        string[] lines = prompt.Split('\n');
        int first = lines.Length;

        while (first > 0 && lines[first - 1].TrimEnd('\r') is { } line && (line.StartsWith(prefix, StringComparison.Ordinal) && line.Length > prefix.Length || RunChoice.IsLine(line)))
        {
            first--;
        }

        return (string.Join('\n', lines[..first]).TrimEnd(), string.Join('\n', lines[first..]));
    }

    /// <summary>
    /// Adds the lines that name attached files to a text.
    /// </summary>
    /// <param name="text">What is said, which may be nothing.</param>
    /// <param name="files">The lines of the files, as <see cref="Split" /> tells them.</param>
    /// <returns>The prompt.</returns>
    public static string Attach(string text, string files) => string.Join('\n', new[] { text, files }.Where(part => part.Length > 0));

    /// <summary>
    /// Tells what a prompt is made of, attached files aside. Parts that do not make the prompt say nothing about it, and neither do none: it then counts as the user's own as a whole.
    /// </summary>
    /// <param name="prompt">The prompt.</param>
    /// <param name="parts">The parts it was said to be made of, if any.</param>
    /// <returns>The parts of the prompt.</returns>
    public static IReadOnlyList<PromptPart> Of(string prompt, IReadOnlyList<PromptPart>? parts)
        => parts is { Count: > 0 } && parts.All(part => part?.Text is not null) && Join(parts).Trim() is { } made && (made == prompt.Trim() || made == Split(prompt).Body.Trim()) ? parts : [new PromptPart { Text = prompt }];

    /// <summary>
    /// Tells which parts are kept with a prompt: those of <see cref="Of" />, except that nothing needs to be kept about a prompt that is the user's own as a whole.
    /// </summary>
    /// <param name="prompt">The prompt.</param>
    /// <param name="parts">The parts it was said to be made of, if any.</param>
    /// <returns>The parts, or <see langword="null" /> when none need keeping.</returns>
    public static IReadOnlyList<PromptPart>? Kept(string prompt, IReadOnlyList<PromptPart>? parts) => Of(prompt, parts) is IReadOnlyList<PromptPart> made && made is not [{ IsCustom: true }] ? made : null;

    /// <summary>
    /// Gets the identifier of the saved prompt this is, or <see langword="null" /> for one of the user's own.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SavedPromptId { get; init; }

    /// <summary>
    /// Gets what the saved prompt was listed as, or <see langword="null" /> for one of the user's own.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the text.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is a prompt of the user's own rather than a saved one.
    /// </summary>
    [JsonIgnore]
    public bool IsCustom => SavedPromptId is null;

    /// <summary>
    /// Gets what the part is called: the name of the saved prompt, or "Custom".
    /// </summary>
    [JsonIgnore]
    public string Title => IsCustom ? "Custom" : Name ?? string.Empty;
}
