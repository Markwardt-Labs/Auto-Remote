namespace Markwardt.AutoRemote;

/// <summary>
/// Reads and writes an <see cref="AiService" /> as its name, also reading the name <c>OpenCode</c> that <see cref="AiService.Local" /> had before.
/// </summary>
public sealed class AiServiceConverter : JsonConverter<AiService>
{
    /// <inheritdoc />
    public override AiService Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.GetString() switch
        {
            "OpenCode" => AiService.Local,
            { } name when Enum.TryParse(name, true, out AiService service) => service,
            _ => throw new JsonException("Not the name of an AI service.")
        };

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, AiService value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());
}
