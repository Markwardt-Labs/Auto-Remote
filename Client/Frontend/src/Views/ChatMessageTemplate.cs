namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Builds the view of a chat message from the template of its kind (the user's prompt, the work the AI did on the way, the note of an Auto Commit, of an automatic or user's pause or resume, a note of the server, the answer to a question asked with Speculate, or what the AI said), so only the view that is shown is ever created: a template that held them all and hid all but one would render the formatted text of every message, user prompts and work included.
/// </summary>
public sealed class ChatMessageTemplate : IDataTemplate
{
    /// <summary>
    /// Gets or sets the template of a message the user wrote.
    /// </summary>
    public DataTemplate? User { get; set; }

    /// <summary>
    /// Gets or sets the template of a message that is work the AI did on the way, such as a tool call.
    /// </summary>
    public DataTemplate? Work { get; set; }

    /// <summary>
    /// Gets or sets the template of the note of an Auto Commit.
    /// </summary>
    public DataTemplate? Commit { get; set; }

    /// <summary>
    /// Gets or sets the template of the note of an automatic pause.
    /// </summary>
    public DataTemplate? AutoPause { get; set; }

    /// <summary>
    /// Gets or sets the template of the note of an automatic resume.
    /// </summary>
    public DataTemplate? AutoResume { get; set; }

    /// <summary>
    /// Gets or sets the template of the note that the user paused the workspace, which offers to resume it while it is paused.
    /// </summary>
    public DataTemplate? Pause { get; set; }

    /// <summary>
    /// Gets or sets the template of the note that the user resumed what they paused.
    /// </summary>
    public DataTemplate? Resume { get; set; }

    /// <summary>
    /// Gets or sets the template of a note of the server about what it did by itself.
    /// </summary>
    public DataTemplate? Notice { get; set; }

    /// <summary>
    /// Gets or sets the template of the answer to a question asked with Speculate, which shows the question above it.
    /// </summary>
    public DataTemplate? Response { get; set; }

    /// <summary>
    /// Gets or sets the template of a message the AI said.
    /// </summary>
    public DataTemplate? Answer { get; set; }

    /// <inheritdoc />
    public bool Match(object? data) => data is ChatMessage;

    /// <inheritdoc />
    public Control? Build(object? param) => param is ChatMessage message ? TemplateOf(message)?.Build(param) : null;

    private DataTemplate? TemplateOf(ChatMessage message) => message switch
    {
        { Role: MessageRole.User } => User,
        { IsWork: true } => Work,
        { IsCommit: true } => Commit,
        { IsAutoPause: true } => AutoPause,
        { IsAutoResume: true } => AutoResume,
        { IsPause: true } => Pause,
        { IsResume: true } => Resume,
        { IsResponse: true } => Response,
        { IsNotice: true } => Notice,
        _ => Answer
    };
}
