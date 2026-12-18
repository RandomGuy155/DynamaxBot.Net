using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;

namespace SysBot.Pokemon.Discord;

[RequireContext(ContextType.Guild)]
public class BossesModule : SlashModuleBase
{
    [SlashCommand("bosses", "Show list of available Max Lair boss Pokémon.")]
    public async Task ShowBossesAsync()
    {
        var bosses = Enum.GetValues<LairSpecies>()
            .Where(x => x != LairSpecies.None)
            .Select(x => x.ToString())
            .Order();

        var embed = new EmbedBuilder()
            .WithTitle("Available Max Lair Bosses")
            .WithColor(Color.Gold)
            .WithDescription(string.Join(", ", bosses))
            .AddField("Usage",
                "`/lair request <boss>` - Request a specific boss\n" +
                "`/lairqueue` - Check queue status",
                false)
            .WithTimestamp(DateTimeOffset.UtcNow)
            .WithFooter("Max Lair Online Raids")
            .Build();

        await RespondAsync(embed: embed, ephemeral: true).ConfigureAwait(false);
    }
}

