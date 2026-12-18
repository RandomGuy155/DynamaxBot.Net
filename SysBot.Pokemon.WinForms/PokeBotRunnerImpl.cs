using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PKHeX.Core;
using SysBot.Pokemon.Discord;

namespace SysBot.Pokemon.WinForms;

/// <summary>
/// Bot Environment implementation with Integrations added.
/// </summary>
public class PokeBotRunnerImpl<T> : PokeBotRunner<T> where T : PKM, new()
{
    public PokeBotRunnerImpl(PokeRaidHub<T> hub, RaidFactory<T> fac) : base(hub, fac) { }
    public PokeBotRunnerImpl(PokeBotHubConfig config, RaidFactory<T> fac) : base(config, fac) { }

    public required Form Owner { get; init; }

    protected override void AddIntegrations()
    {
        AddDiscordBot(Hub.Config.Discord.Token);
    }

    private void AddDiscordBot(string apiToken)
    {
        if (string.IsNullOrWhiteSpace(apiToken))
            return;
        var bot = new SysCord<T>(this);
        Task.Run(() => bot.MainAsync(apiToken, CancellationToken.None));
    }
}
