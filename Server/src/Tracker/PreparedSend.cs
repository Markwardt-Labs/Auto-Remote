namespace Markwardt.AutoRemote.Server;

/// <summary>
/// A prepared prompt that was taken to be given to the AI.
/// </summary>
/// <param name="SessionId">The session of the change, or <see langword="null" /> when this is the first prompt, for which one has to be made.</param>
/// <param name="Title">The title of the change.</param>
/// <param name="Text">The prompt.</param>
/// <param name="Contributors">Who wrote it, as far as they have an email to be credited by.</param>
/// <param name="Files">The files that go with it.</param>
/// <param name="Marks">What the change is marked with, when its session is yet to be made.</param>
internal sealed record PreparedSend(Guid? SessionId, string Title, string Text, IReadOnlyList<Contributor> Contributors, IReadOnlyList<PromptFile> Files, ChangeMarks? Marks = null);
