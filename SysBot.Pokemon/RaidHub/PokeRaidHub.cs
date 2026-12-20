using PKHeX.Core;

namespace SysBot.Pokemon;

/// <summary>
/// Centralizes hub configuration for bot routines.
/// </summary>
/// <typeparam name="T">Type of <see cref="PKM"/>.</typeparam>
public class PokeRaidHub<T>(PokeBotHubConfig config) where T : PKM, new()
{
    public readonly PokeBotHubConfig Config = config;
    public readonly RaidQueueInfo Queues = new(config);
}
