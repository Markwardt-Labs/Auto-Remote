namespace Markwardt.AutoRemote.Tests;

/// <summary>
/// The models the providers of a test offer.
/// </summary>
internal sealed class TestModels
{
    private readonly string[] levels = ["low", "medium", "high", "xhigh", "max"];

    public ModelCatalog Of(AiService service, RunChoice? workspace = null) => new()
    {
        Service = service,
        Workspace = workspace,
        Models = service switch
        {
            AiService.Codex => [Model("sol", "Sol", [.. levels, "ultra"], "5.6"), Model("terra", "Terra", levels, "5.6"), Model("luna", "Luna", ["low", "medium", "high"], "5.6")],
            AiService.Local => [Model("ollama/gemma4:26b", "gemma4:26b", []), Model("ollama/qwen3:8b", "qwen3:8b", ["low", "high"])],
            _ => [Model("fable", "Fable", levels, "5.2", "5.1"), Model("opus", "Opus", levels, "5.6", "5.5"), Model("sonnet", "Sonnet", levels, "5.6"), Model("haiku", "Haiku", [], "5.5")]
        }
    };

    private AiModel Model(string id, string name, string[] efforts, params string[] numbers)
    {
        AiModelVersion[] versions = [.. numbers.Select(number => new AiModelVersion { Number = number, Efforts = efforts })];
        return new AiModel { Id = id, Name = name, Latest = versions.FirstOrDefault() ?? new AiModelVersion { Efforts = efforts }, Versions = versions };
    }
}
