namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The guard of the usage windows that also holds the AI back for a server update, so that whatever heeds the one heeds the other.
/// </summary>
/// <param name="guard">The guard of the usage windows.</param>
/// <param name="updates">What an update paused.</param>
internal sealed class UpdateGuard(IWindowGuard guard, IUpdatePause updates) : IWindowGuard
{
    /// <inheritdoc />
    public void Open(CancellationToken cancellation) => guard.Open(cancellation);

    /// <inheritdoc />
    public async Task<bool> Hold(Guid id, AiService service, CancellationToken cancellation, string? text = null)
        => updates.IsHolding || updates.IsSuspended(id) || await guard.Hold(id, service, cancellation, text);

    /// <inheritdoc />
    public Task<LimitPause?> Over(Guid id, AiService service, string text, CancellationToken cancellation) => guard.Over(id, service, text, cancellation);

    /// <inheritdoc />
    public void Exempt(Guid id) => guard.Exempt(id);

    /// <inheritdoc />
    public void Unexempt(Guid id) => guard.Unexempt(id);

    /// <inheritdoc />
    public Task Continue(Guid id, CancellationToken cancellation) => guard.Continue(id, cancellation);

    /// <inheritdoc />
    public void Cancel(Guid id) => guard.Cancel(id);

    /// <inheritdoc />
    public LimitPause? Get(Guid id) => guard.Get(id);

    /// <inheritdoc />
    public bool IsPaused(Guid id) => updates.IsHolding || updates.IsSuspended(id) || guard.IsPaused(id);

    /// <inheritdoc />
    public bool IsSuspended(Guid id) => updates.IsSuspended(id) || guard.IsSuspended(id);
}
