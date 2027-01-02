namespace Markwardt.AutoRemote.Server;

/// <summary>
/// A client request that cannot be carried out; the message is sent back to the client.
/// </summary>
/// <param name="message">What the client should be told.</param>
internal sealed class RequestException(string message) : Exception(message)
{
    /// <summary>
    /// Gets a value indicating whether the request failed because the user stopped or cancelled the work while it was starting.
    /// </summary>
    public bool IsHalted { get; init; }

    /// <summary>
    /// Gets what kind of failure of the AI it was, or <see langword="null" /> when the AI did not fail.
    /// </summary>
    public PromptFailureKind? Kind { get; init; }
}

/// <summary>
/// Turns failures of the AI into what a client is told.
/// </summary>
internal static class RequestExceptionExtensions
{
    extension(Exception exception)
    {
        /// <summary>
        /// Makes the exception a client is told of, with the kind of the failure when the AI failed.
        /// </summary>
        /// <returns>The exception to throw.</returns>
        public RequestException Reported() => exception as RequestException ?? new RequestException(exception.Message) { Kind = (exception as PromptException)?.Failure.Kind };
    }
}
