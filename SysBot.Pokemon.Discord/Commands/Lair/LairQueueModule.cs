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

        var raidManager = DynamaxAdventureBot.GetOrCreateRaidManager();
        var queued = raidManager.QueueCount;
        var position = raidManager.GetQueuePosition(Context.User.Id);
        var current = raidManager.CurrentRaid;

        string yourStatus;
        if (position > 0)
        {
            var request = raidManager.GetQueuedRequest(Context.User.Id);
            var boss = request == null || request.RequestedSpecies == LairSpecies.None ? "Any" : request.RequestedSpecies.ToString();
            yourStatus = $"#{position} of {queued} ({boss})";
        }
        else if (current != null && current.UserId == Context.User.Id)
        {
            yourStatus = $"Your raid for {current.RequestedSpecies} is running now";
        }
        else
        {
            yourStatus = "You have no request in the queue";
        }

        var embedBuilder = new EmbedBuilder()
            .WithTitle("Max Lair Raid Queue")
            .WithColor(Color.Blue)
            .AddField("Your Position", yourStatus)
            .AddField("Requests Waiting", queued, true)
            .AddField("Bot Activity", raidManager.GetPhaseDescription(), true);

        if (position > 0)
            embedBuilder.AddField("Estimated Wait", raidManager.GetEstimatedWait(position), true);

        var embed = embedBuilder
            .WithTimestamp(DateTimeOffset.UtcNow)
            .Build();

        await RespondAsync(embed: embed, ephemeral: true).ConfigureAwait(false);
    }
}
