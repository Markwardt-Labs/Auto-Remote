namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class IncusFactAttribute : FactAttribute
{
    public IncusFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AUTO_REMOTE_INCUS")))
        {
            Skip = "Creates real virtual machines; set AUTO_REMOTE_INCUS to an executable that runs incus with the rights to manage them.";
        }
    }
}
