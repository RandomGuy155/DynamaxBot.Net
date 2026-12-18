using System.Text.Json.Serialization;
using SysBot.Base;

namespace SysBot.Pokemon;

public class ProgramConfig : BotList<PokeBotState>
{
    public ProgramMode Mode { get; set; } = ProgramMode.Switch;
    public PokeBotHubConfig Hub { get; set; } = new();
    public bool? DarkMode { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

public enum ProgramMode
{
    None, // invalid
    Switch,
}

[JsonSerializable(typeof(ProgramConfig))]
[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
public sealed partial class ProgramConfigContext : JsonSerializerContext;
