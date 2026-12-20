using System.ComponentModel;

// ReSharper disable AutoPropertyCanBeMadeGetOnly.Global

namespace SysBot.Pokemon;

public sealed class PokeBotHubConfig
{
    private const string FeatureToggle = nameof(FeatureToggle);
    private const string Operation = nameof(Operation);
    private const string Debug = nameof(Debug);
    private const string Bots = nameof(Bots);
    private const string Integration = nameof(Integration);

    [Category(Debug), Description("Skips creating bots when the program is started; helpful for testing integrations.")]
    public bool SkipConsoleBotCreation { get; set; }

    [Category(FeatureToggle), Description("Method for detecting the overworld. Original method may not work consistently for some users, while ConsoleLanguageSpecific method requires your Switch console language.")]
    public ScreenDetectionMode ScreenDetection { get; set; } = ScreenDetectionMode.ConsoleLanguageSpecific;

    [Category(FeatureToggle), Description("ConsoleLanguageSpecific screen detection method only. Set your Switch console language here for bots to work properly. All consoles should be using the same language.")]
    public ConsoleLanguageParameter ConsoleLanguage { get; set; }

    [Category(Operation), Description("Add extra time for slower Switches.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public TimingSettings Timings { get; set; } = new();

    [Category(Operation), Description("Settings for managing the raid request queue.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public QueueSettings Queues { get; set; } = new();

    // Bots
    [Category(Bots)]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public DynamaxAdventureConfig DynamaxAdventure { get; set; } = new();

    // Integration

    [Category(Integration)]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public DiscordSettings Discord { get; set; } = new();
}