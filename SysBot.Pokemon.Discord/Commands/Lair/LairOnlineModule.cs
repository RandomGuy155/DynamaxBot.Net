using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using PKHeX.Core;

namespace SysBot.Pokemon.Discord;

[RequireContext(ContextType.Guild)]
public class LairOnlineModule<T> : SlashModuleBase where T : PKM, new()
{
    [SlashCommand("online", "Check the online status of the Max Lair bot.")]
    public async Task GoOnlineAsync()
    {
        var me = SysCord<T>.Runner;
        var lairBot = me.Bots.FirstOrDefault(b => b.Bot is DynamaxAdventureBot);
        if (lairBot == null)
        {
            await RespondAsync("No Max Lair bot is currently configured.", ephemeral: true).ConfigureAwait(false);
            return;
        }

        var queues = me.Hub.Queues;
        var isOnline = queues.IsOnline;
        var embed = new EmbedBuilder()
            .WithTitle("Max Lair Online Status")
            .WithColor(isOnline ? Color.Green : Color.Orange)
            .WithDescription(isOnline ? "Bot is online and hosting Dynamax Adventures." : "Bot is currently not hosting.")
            .AddField("Running", lairBot.IsRunning ? "Yes" : "No", true)
            .AddField("Online", isOnline ? "Yes" : "No", true)
            .AddField("Queue", queues.CanQueue ? "Open" : "Closed", true)
            .WithTimestamp(DateTimeOffset.UtcNow)
            .Build();

        await RespondAsync(embed: embed, ephemeral: true).ConfigureAwait(false);
    }
}
