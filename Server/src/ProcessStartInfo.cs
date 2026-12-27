namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Keeps the processes that run code of an AI or a user away from the server.
/// </summary>
internal static class ProcessStartInfoExtensions
{
    /// <summary>
    /// What the shell that waits for a program apart from the server runs.
    /// </summary>
    public static readonly string Waiting = "setsid \"$@\"; exit $?";

    extension(ProcessStartInfo start)
    {
        /// <summary>
        /// Has the program run in a session of its own below a shell, so that a signal it sends to its process group (<c>kill 0</c>) or its parent (<c>kill $PPID</c>) cannot reach the server. Windows has neither, and the program starts as it is there.
        /// </summary>
        /// <returns>The same start information.</returns>
        public ProcessStartInfo Apart()
        {
            if (OperatingSystem.IsLinux())
            {
                // The shell waits instead of becoming setsid, which is what stands between the program and the server.
                string[] wrapper = ["-c", Waiting, "sh", start.FileName];

                for (int index = 0; index < wrapper.Length; index++)
                {
                    start.ArgumentList.Insert(index, wrapper[index]);
                }

                start.FileName = "/bin/sh";
            }

            return start;
        }
    }
}
