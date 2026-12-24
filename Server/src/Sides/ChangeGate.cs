namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Keeps a change from being given work while it moves from one phase to another.
/// </summary>
internal interface IChangeGate
{
    /// <summary>
    /// Waits for the turn on a change. Whoever gives it work or moves it to another phase holds the turn meanwhile.
    /// </summary>
    /// <param name="sessionId">The session of the change.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>What ends the turn.</returns>
    Task<IDisposable> Enter(Guid sessionId, CancellationToken cancellation);

    /// <summary>
    /// Requires that nothing of a change is under way or waits, which it has to be for it to be complete or merged.
    /// </summary>
    /// <param name="sessionId">The session of the change.</param>
    /// <param name="endsLoop">Whether a loop that waits for its next run is cancelled rather than refused.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>A task that completes when the change is found settled.</returns>
    /// <exception cref="RequestException">Something of it is under way or waits.</exception>
    Task RequireSettled(Guid sessionId, bool endsLoop, CancellationToken cancellation);

    /// <summary>
    /// Ends the scripts of a change, which would go on changing its files.
    /// </summary>
    /// <param name="sessionId">The session of the change.</param>
    /// <returns>A task that completes once they ended.</returns>
    Task StopScripts(Guid sessionId);
}

/// <inheritdoc />
internal sealed class ChangeGate(IWorkspaceActivity activity, IPromptService prompts, IAgendaService agenda, IWorkspaceLoops loops, IWindowGuard guard, IScriptRunner scripts) : IChangeGate
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> turns = new();

    /// <inheritdoc />
    public async Task<IDisposable> Enter(Guid sessionId, CancellationToken cancellation)
    {
        SemaphoreSlim turn = turns.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(cancellation);
        return new Turn(turn);
    }

    /// <inheritdoc />
    public async Task RequireSettled(Guid sessionId, bool endsLoop, CancellationToken cancellation)
    {
        RequireIdle(sessionId);

        if (loops.Get(sessionId) is not null)
        {
            if (!endsLoop)
            {
                throw new RequestException("The change has a loop. Cancel it first.");
            }

            await loops.Cancel(sessionId);
        }

        if (guard.IsPaused(sessionId))
        {
            throw new RequestException("The change has work waiting for the usage limit. Stop it first.");
        }

        Agenda next = await agenda.Get(sessionId, cancellation);

        if (next.IsPaused || next is { IsStopped: true, Error: not null })
        {
            throw new RequestException("The change is paused. Resume it first.");
        }

        if (next.Items.Count > 0)
        {
            throw new RequestException($"The change still has work waiting: {next.Items[0].Title}");
        }

        // A run may have started while the rest was looked at.
        RequireIdle(sessionId);
    }

    /// <inheritdoc />
    public Task StopScripts(Guid sessionId) => scripts.StopAll(sessionId);

    private void RequireIdle(Guid sessionId)
    {
        if (activity.Get(sessionId) != WorkspaceState.Ready || prompts.IsBusy(sessionId))
        {
            throw new RequestException("The change is still being worked on.");
        }
    }

    private sealed class Turn(SemaphoreSlim turn) : IDisposable
    {
        public void Dispose() => turn.Release();
    }
}
