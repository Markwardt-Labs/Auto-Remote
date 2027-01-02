namespace Markwardt.AutoRemote;

/// <summary>
/// Where a sign-in stands.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SignInState
{
    /// <summary>
    /// The user has yet to finish on the page.
    /// </summary>
    Waiting,

    /// <summary>
    /// What was entered is being checked.
    /// </summary>
    Checking,

    /// <summary>
    /// The account is signed in.
    /// </summary>
    Completed,

    /// <summary>
    /// The sign-in failed.
    /// </summary>
    Failed,

    /// <summary>
    /// The user took too long.
    /// </summary>
    Expired,

    /// <summary>
    /// The sign-in was canceled.
    /// </summary>
    Canceled
}
