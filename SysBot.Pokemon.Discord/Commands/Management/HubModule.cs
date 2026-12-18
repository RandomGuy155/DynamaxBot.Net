using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using PKHeX.Core;
using SysBot.Base;

namespace SysBot.Pokemon.Discord;

[RequireContext(ContextType.Guild)]
public class HubModule<T> : SlashModuleBase where T : PKM, new()
{
    [SlashCommand("status", "Gets the status of the bot environment.")]
    public async Task GetStatusAsync()
    {
        var me = SysCord<T>.Runner;
        var all = me.Bots.ConvertAll(z => z.Bot);
        var manager = DynamaxAdventureBot.GetOrCreateRaidManager();

        var builder = new EmbedBuilder { Color = Color.Gold };
        builder.AddField(x =>
        {
            x.Name = "Summary";
            x.Value =
                $"Bot Count: {all.Count}\n" +
                $"Bot State: {SummarizeBots(all)}\n" +
                $"Raid Hosting: {(manager.IsOnline ? "Online" : "Offline")}\n";
            x.IsInline = false;
        });

        builder.AddField(x =>
        {
            x.Name = "Dynamax Adventure Queue";
            var current = manager.CurrentRaid;
            var currentText = current != null ? $"{current.RequestedSpecies} (requested by {current.UserName})" : "None / Open Lobby";
            x.Value = $"Current Raid: {currentText}\nQueued Requests: {manager.QueueCount}";
            x.IsInline = false;
        });

        await RespondAsync("Bot Status", ephemeral: true, embed: builder.Build()).ConfigureAwait(false);
    }

    private static string SummarizeBots(List<RoutineExecutor<PokeBotState>> bots)
    {
        if (bots.Count == 0)
            return "No bots configured.";
        var summaries = bots.Select(z => $"- {z.GetSummary()}");
        return Environment.NewLine + string.Join(Environment.NewLine, summaries);
    }
}
