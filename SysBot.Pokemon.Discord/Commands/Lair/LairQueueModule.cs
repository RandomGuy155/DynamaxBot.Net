using System;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using PKHeX.Core;

namespace SysBot.Pokemon.Discord;

[RequireContext(ContextType.Guild)]
public class LairQueueModule<T> : SlashModuleBase where T : PKM, new()
{
    [SlashCommand("lairqueue", "Check the current raid request queue.")]
    public async Task CheckQueueAsync()
    {
        var me = SysCord<T>.Runner;
        var bot = me.Bots.FirstOrDefault(b => b.Bot is DynamaxAdventureBot);
        if (bot == null)
        {
            await RespondAsync("No Max Lair bot is currently running.", ephemeral: true).ConfigureAwait(false);
            return;
        }

        var queues = me.Hub.Queues;
        var check = queues.CheckPosition(Context.User.Id);
        var yourStatus = queues.GetPositionString(Context.User.Id);

        var embedBuilder = new EmbedBuilder()
            .WithTitle("Max Lair Raid Queue")
            .WithColor(queues.CanQueue ? Color.Blue : Color.Orange)
            .AddField("Queue Status", queues.CanQueue ? "Open" : "Closed", true)
            .AddField("Requests Waiting", check.QueueCount, true)
            .AddField("Your Position", yourStatus)
            .AddField("Bot Activity", queues.GetActiveActivitySummary(), true);

        if (check.InQueue)
            embedBuilder.AddField("Estimated Wait", queues.GetEstimatedWait(check.Position), true);

        var embed = embedBuilder
            .WithTimestamp(DateTimeOffset.UtcNow)
            .Build();

        await RespondAsync(embed: embed, ephemeral: true).ConfigureAwait(false);
    }
}
