using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using PKHeX.Core;

namespace SysBot.Pokemon.Discord;

[Group("lair", "Commands for Max Lair raids.")]
[RequireContext(ContextType.Guild)]
public class MaxLairModule<T> : SlashModuleBase where T : PKM, new()
{
    [SlashCommand("request", "Request a Max Lair raid path with a specific Pokémon.")]
    public async Task RequestRaidAsync(
        [Summary("species", "Boss Pokémon name, or 'Any' for a random boss."), Autocomplete(typeof(LairBossAutocompleteHandler))] string species)
    {
        try
        {
            var me = SysCord<T>.Runner;
            var config = me.Hub.Config.DynamaxAdventure;

            if (config.RaidRequestChannels.List.Count != 0 && !config.RaidRequestChannels.Contains(Context.Channel.Id))
            {
                var allowed = string.Join(", ", config.RaidRequestChannels.List.Select(c => $"<#{c.ID}>"));
                await RespondAsync($"Please use {allowed} for raid requests.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            if (!TryParseSpecies(species, out var requestedSpecies))
            {
                await RespondAsync($"Invalid Pokémon: **{species}**. Use `/bosses` to see valid options.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            var raidManager = DynamaxAdventureBot.GetOrCreateRaidManager();
            var lairBot = me.Bots.FirstOrDefault(b => b.Bot is DynamaxAdventureBot);
            if (lairBot == null)
            {
                await RespondAsync("No Max Lair bot is currently available. Please ensure a Dynamax Adventure bot is configured.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            if (raidManager.GetQueuedRequest(Context.User.Id) is { } existing && !SysCordSettings.Manager.IsTeamOrOwner(Context.User.Id))
            {
                var pos = raidManager.GetQueuePosition(Context.User.Id);
                await RespondAsync($"You already have a queued request for **{existing.RequestedSpecies}** at position #{pos}. Use `/lair cancel` first if you want to change it.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            if (!raidManager.IsOnline && !lairBot.IsRunning)
                lairBot.Start();

            if (!raidManager.HasDiscordLogger && Context.Client is DiscordSocketClient discordClient)
            {
                raidManager.SetUserNotifier(async (userId, message) =>
                {
                    var user = await discordClient.GetUserAsync(userId).ConfigureAwait(false)
                        ?? throw new InvalidOperationException($"User {userId} not found.");
                    await user.SendMessageAsync(message).ConfigureAwait(false);
                });

                if (config.RaidInfoChannels.List.Count != 0 || config.ShinyResultsChannels.List.Count != 0)
                {
                    var logger = new MaxLairDiscordLogger(discordClient, config.RaidInfoChannels, config.ShinyResultsChannels);
                    raidManager.SetDiscordLogger((boss, code, shot, host) => logger.LogRaidStartAsync(boss, code, shot, host));
                    raidManager.SetBattleLogger((num, sp, shot) => logger.LogBattleStartAsync(num, sp, shot));
                    raidManager.SetShinyLogger((title, stats, shot, data, name) => logger.LogShinyRewardAsync(title, stats, shot, data, name));
                }
            }

            var raid = new MaxLairRaidRequest(
                Context.User.Id,
                Context.User.Username,
                Context.Interaction.Id,
                requestedSpecies,
                $"Requested by {Context.User.Mention}"
            );

            raidManager.EnqueueRaid(raid);

            var position = raidManager.QueueCount;
            var estimate = position == 1 && raidManager.CurrentRaid == null
                ? "Next up (~1-3 minutes)"
                : $"~{position * 15}-{position * 25} minutes";
            var speciesName = requestedSpecies == LairSpecies.None ? "Any" : requestedSpecies.ToString();
            var imageUrl = GetPokemonImageUrl(requestedSpecies);

            var embed = new EmbedBuilder()
                .WithTitle("Raid Request Confirmed")
                .WithColor(Color.Green)
                .WithThumbnailUrl(imageUrl)
                .AddField("Species", speciesName, false)
                .AddField("Requested By", Context.User.Mention, false)
                .AddField("Queue Position", $"{position}", true)
                .AddField("Estimated Wait", estimate, true)
                .WithTimestamp(DateTimeOffset.UtcNow)
                .WithFooter("Max Lair Online Raids")
                .Build();

            await RespondAsync(embed: embed).ConfigureAwait(false);

            try
            {
                await Context.User.SendMessageAsync(
                    $"Your raid request for **{speciesName}** has been queued at position **#{position}** (estimated wait: {estimate}). I'll DM you your raid code when your lobby is ready!"
                ).ConfigureAwait(false);
            }
            catch (Exception)
            {
                await FollowupAsync(
                    "I couldn't send you a DM — please enable DMs from server members so I can send your raid code when it's your turn.",
                    ephemeral: true
                ).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            await RespondAsync($"Error: {ex.GetType().Name}: {ex.Message}", ephemeral: true).ConfigureAwait(false);
        }
    }

    [SlashCommand("cancel", "Cancel your pending raid request(s) in the queue.")]
    public async Task CancelRequestAsync()
    {
        var raidManager = DynamaxAdventureBot.GetOrCreateRaidManager();
        var removed = raidManager.CancelUserRequests(Context.User.Id);
        var msg = removed > 0
            ? $"Cancelled {removed} pending raid request(s) from the queue."
            : "You have no pending raid requests in the queue.";
        await RespondAsync(msg, ephemeral: true).ConfigureAwait(false);
    }

    private static bool TryParseSpecies(string? input, out LairSpecies result)
    {
        result = LairSpecies.None;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var normalized = input.Trim().Replace(" ", string.Empty).Replace("-", string.Empty);
        if (normalized.Equals("any", StringComparison.OrdinalIgnoreCase) || normalized.Equals("random", StringComparison.OrdinalIgnoreCase))
            return true;

        return Enum.TryParse(normalized, ignoreCase: true, out result) && Enum.IsDefined(result) && result != LairSpecies.None;
    }

    private static string GetPokemonImageUrl(LairSpecies species)
    {
        if (species == LairSpecies.None)
            return "https://media.tenor.com/OPn74TiVetgAAAAj/pokemon-emerald-question-mark.gif";

        return $"https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/pokemon/other/official-artwork/{(int)species}.png";
    }
}

public sealed class LairBossAutocompleteHandler : AutocompleteHandler
{
    private static readonly string[] BossNames =
    [
        "Any",
        .. Enum.GetValues<LairSpecies>()
            .Where(s => s != LairSpecies.None)
            .Select(s => s.ToString())
            .Order(),
    ];

    public override Task<AutocompletionResult> GenerateSuggestionsAsync(
        IInteractionContext context,
        IAutocompleteInteraction autocompleteInteraction,
        IParameterInfo parameter,
        IServiceProvider services)
    {
        var query = autocompleteInteraction.Data.Current.Value?.ToString()?.Trim() ?? string.Empty;
        IEnumerable<string> matches = string.IsNullOrEmpty(query)
            ? BossNames
            : BossNames.Where(b => b.Contains(query, StringComparison.OrdinalIgnoreCase));

        var results = matches.Take(25).Select(b => new AutocompleteResult(b, b));
        return Task.FromResult(AutocompletionResult.FromSuccess(results));
    }
}

