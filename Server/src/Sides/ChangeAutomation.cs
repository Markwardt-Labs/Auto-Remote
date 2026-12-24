namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Marks changes complete by themselves, those that are asked to be once their work is done.
/// </summary>
internal interface IChangeAutomation
{
    /// <summary>
    /// Starts looking for changes that can be marked complete.
    /// </summary>
    /// <param name="cancellation">Ends the looking.</param>
    void Open(CancellationToken cancellation);

    /// <summary>
    /// Marks complete the changes whose work is done and that nothing else waits for.
    /// </summary>
    /// <param name="cancellation">Cancels the marking.</param>
    /// <returns>A task that ends when they were looked through.</returns>
    Task Advance(CancellationToken cancellation);

    /// <summary>
    /// Has a change marked complete once the work it does now, or the next it is given, is done, or not.
    /// </summary>
    /// <param name="sessionId">The session of the change.</param>
    /// <param name="enabled">Whether it is.</param>
    /// <param name="byOwner">Whether the owner of the server asks.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>A task that ends when it is kept.</returns>
    /// <exception cref="RequestException">The session is not a change, or the change is being merged or is closed.</exception>
    Task SetAutoComplete(Guid sessionId, bool enabled, bool byOwner, CancellationToken cancellation);

    /// <summary>
    /// Has a change merged once it is marked complete, or not. One that is complete already is left as it is.
    /// </summary>
    /// <param name="sessionId">The session of the change.</param>
    /// <param name="enabled">Whether it is.</param>
    /// <param name="cancellation">Cancels the change.</param>
    /// <returns>A task that ends when it is kept.</returns>
    /// <exception cref="RequestException">The session is not a change, or the change is being merged or is closed.</exception>
    Task SetAutoMerge(Guid sessionId, bool enabled, CancellationToken cancellation);

    /// <summary>
    /// Takes the work a change did before as not done, since the user stepped in: the next work that ends completes it instead.
    /// </summary>
    /// <param name="sessionId">The session, which may be of no change.</param>
    /// <returns>A task that ends when it is kept.</returns>
    Task Interrupt(Guid sessionId);
}

/// <inheritdoc />
internal sealed class ChangeAutomation : IChangeAutomation
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ChangeAutomation" /> class.
    /// </summary>
    /// <param name="workspaces">The workspaces and their sessions.</param>
    /// <param name="changes">Marks changes complete.</param>
    /// <param name="followUps">Tells how work ended.</param>
    /// <param name="holding">Tells whether nothing is to be done, while the server updates.</param>
    public ChangeAutomation(IWorkspaceManager workspaces, IChanges changes, IFollowUps followUps, Func<bool>? holding = null)
    {
        this.workspaces = workspaces;
        this.changes = changes;
        this.holding = holding;
        followUps.Observe(Worked);
    }

    private readonly IWorkspaceManager workspaces;

    private readonly IChanges changes;

    private readonly Func<bool>? holding;

    private readonly TimeSpan every = TimeSpan.FromSeconds(1);

    /// <inheritdoc />
    public void Open(CancellationToken cancellation) => _ = Run(cancellation);

    /// <inheritdoc />
    public async Task Advance(CancellationToken cancellation)
    {
        if (holding?.Invoke() == true)
        {
            return;
        }

        foreach ((Guid id, StoredSideSession side) in workspaces.Sides().Where(entry => entry.Side is { AutoComplete: true, CompletionDue: true, State: SideSessionState.Ready, Phase: ChangePhase.Open }).ToList())
        {
            try
            {
                await changes.SetComplete(id, true, side.AutoCompleteByOwner, cancellation);
            }
            catch (RequestException exception)
            {
                // Refused while something of the change is still under way, which is looked at again. Once it is marked, what failed is the merging, which is told and not tried again.
                if (workspaces.GetSide(id) is { IsComplete: true })
                {
                    await workspaces.UpdateSide(id, current => current with { Error = exception.Message });
                }
            }
        }
    }

    /// <inheritdoc />
    public Task SetAutoComplete(Guid sessionId, bool enabled, bool byOwner, CancellationToken cancellation)
        => Mark(sessionId, side => side with { AutoComplete = enabled, AutoCompleteByOwner = byOwner, CompletionDue = false });

    /// <inheritdoc />
    public Task SetAutoMerge(Guid sessionId, bool enabled, CancellationToken cancellation)
        => Mark(sessionId, side => side with { AutoMerge = enabled });

    /// <inheritdoc />
    public async Task Interrupt(Guid sessionId)
    {
        if (workspaces.GetSide(sessionId) is { CompletionDue: true })
        {
            await workspaces.UpdateSide(sessionId, current => current with { CompletionDue = false });
        }
    }

    private async Task Mark(Guid sessionId, Func<StoredSideSession, StoredSideSession> change)
    {
        StoredSideSession side = workspaces.GetSide(sessionId) is { Title: not null } found ? found : throw new RequestException("This is not a change.");

        if (side.Phase is ChangePhase.Merging or ChangePhase.Closed)
        {
            throw new RequestException(side.WorkRefusal!);
        }

        await workspaces.UpdateSide(sessionId, change);
    }

    private void Worked(Guid id, WorkStep step, WorkEnd end)
    {
        // Work that waits to be done again has not ended.
        if (end.Outcome != ActivityOutcome.Waiting && workspaces.GetSide(id) is { Title: not null })
        {
            _ = workspaces.UpdateSide(id, current => current with { CompletionDue = end.Outcome == ActivityOutcome.Done && current is { AutoComplete: true, Phase: ChangePhase.Open } });
        }
    }

    private async Task Run(CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                await Task.Delay(every, cancellation);

                try
                {
                    await Advance(cancellation);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
