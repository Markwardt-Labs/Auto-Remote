namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The instructions every workspace's AI always gets from the server, beside the ones the user sets, which the user never sees.
/// </summary>
internal interface IBuiltInInstructions
{
    /// <summary>
    /// Writes the built-in instructions.
    /// </summary>
    /// <param name="note">What else the AI has to know about where it works, or <see langword="null" />.</param>
    /// <returns>The instructions for the session.</returns>
    string Compose(string? note = null);

    /// <summary>
    /// Takes the instructions an earlier release put in front of the user's own off what a session was stored with, whichever wording they have, leaving what the user wrote.
    /// </summary>
    /// <param name="stored">The instructions of the session.</param>
    /// <returns>The user's own instructions, trimmed, or <see langword="null" /> when there are none.</returns>
    string? Visible(string? stored);
}

/// <inheritdoc />
internal sealed class BuiltInInstructions : IBuiltInInstructions
{
    private readonly string open = "<auto-remote-instructions>\n";

    private readonly string close = "\n</auto-remote-instructions>";

    private readonly string earlier = "Do all of the work yourself, in the foreground. Never use subagents, background tasks, background commands, scheduled or recurring work. Run every command to completion and wait for it, and only reply once all of the work is finished. While you work, write a short status update as a normal message, saying what you have done and what comes next, at least once every five minutes so the user can follow along; split the work so that no single step runs much longer than five minutes.";

    private readonly string text = "Do all of the work yourself, in the foreground: your turn stays open until all of the work is finished, so do not reply or stop before then. Start any command or task that may take more than about a minute in the background, with the background option of the shell and delegate tools (a command in the foreground is stopped after two minutes), and follow it with task_wait, task_output and task_stop; handing independent parts to several helpers at once is fine too. While background tasks run, wait for them no longer at once than until your next status message is due. Before you reply, wait for every background task and helper to end, and never leave anything running after your reply. Never use scheduled or recurring work. Your reply, once all of the work is finished, is the final summary of what you completed. Auto Remote also gives you work that runs unattended, which the message says at its end: nobody may answer, so do not stop to ask. Make reasonable decisions yourself and say in your final reply what you assumed. Whenever you cannot finish what a message asks for, call report_unfinished with the reason before your final reply, so the work is not taken for done.";

    /// <inheritdoc />
    public string Compose(string? note = null) => note is null ? text : $"{text}\n\n{note}";

    /// <inheritdoc />
    public string? Visible(string? stored)
    {
        string own = stored?.Trim() ?? string.Empty;

        if (own.StartsWith(open, StringComparison.Ordinal) && own.IndexOf(close, StringComparison.Ordinal) is int end and >= 0)
        {
            own = own[(end + close.Length)..].Trim();
        }
        else if (own.StartsWith(earlier, StringComparison.Ordinal))
        {
            own = own[earlier.Length..].Trim();
        }

        return own.Length == 0 ? null : own;
    }
}
