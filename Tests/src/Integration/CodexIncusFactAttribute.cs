namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class CodexIncusFactAttribute : FactAttribute
{
    public CodexIncusFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AUTO_REMOTE_INCUS")) || Environment.GetEnvironmentVariable("AUTO_REMOTE_CODEX") != "1")
        {
            Skip = "Creates a real virtual machine and spends Codex usage; set AUTO_REMOTE_INCUS as for the other machine tests and AUTO_REMOTE_CODEX to 1.";
        }
    }
}
