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
        [Summary("species", "Boss Pokémon name, or 'Any' for a random boss."), Autocomplete(typeof(LairBossAutocompleteHandler))] string species,
        [Summary("code", "Optional link code (0-99999999; leave blank for a random code).")] string? code = null)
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

            var queues = me.Hub.Queues;
            string raidCode;
            if (!string.IsNullOrWhiteSpace(code))
            {
                if (!TryParseRaidCode(code, out var parsed) || parsed is null)
                {
                    await RespondAsync("The adventure code must be between 0 and 99999999.", ephemeral: true).ConfigureAwait(false);
                    return;
                }
                raidCode = parsed;
            }
            else
            {
                raidCode = queues.GetRandomRaidCodeString();
            }

            var lairBot = me.Bots.FirstOrDefault(b => b.Bot is DynamaxAdventureBot);
            if (lairBot == null)
            {
                await RespondAsync("No Max Lair bot is currently available. Please ensure a Dynamax Adventure bot is configured.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            if (!queues.IsOnline && !lairBot.IsRunning)
                lairBot.Start();

            if (!queues.HasDiscordLogger && Context.Client is DiscordSocketClient discordClient)
            {
                queues.SetUserNotifier(async (userId, message) =>
                {
                    var user = await discordClient.GetUserAsync(userId).ConfigureAwait(false)
                        ?? throw new InvalidOperationException($"User {userId} not found.");
                    await user.SendMessageAsync(message).ConfigureAwait(false);
                });

                var logger = new MaxLairDiscordLogger(discordClient, config);
                queues.SetDiscordLogger((botKey, boss, c, shot, host, req) => logger.LogRaidStartAsync(botKey, boss, c, shot, host, req));
                queues.SetLobbyUpdateLogger((botKey, count, players, shot, host) => logger.UpdateRaidLobbyAsync(botKey, count, players, shot, host));
                queues.SetAdventureStartLogger((botKey, boss, shot, host, req) => logger.LogAdventureStartAsync(botKey, boss, shot, host, req));
                queues.SetBattleLogger((num, sp, shot) => logger.LogBattleStartAsync(num, sp, shot));
                queues.SetShinyLogger((title, stats, shot, data, name) => logger.LogShinyRewardAsync(title, stats, shot, data, name));
            }

            var raid = new MaxLairRaidRequest(
                Context.User.Id,
                Context.User.Username,
                Context.Interaction.Id,
                requestedSpecies,
                $"Requested by {Context.User.Mention}",
                raidCode
            );

            var isSudo = SysCordSettings.Manager.IsTeamOrOwner(Context.User.Id);
            var bypass = isSudo && me.Hub.Config.Queues.BypassQueueLimitsForSudo;
            var addResult = queues.TryEnqueue(raid, bypass, out var position);
            if (addResult != QueueResultAdd.Success)
            {
                var errMsg = addResult switch
                {
                    QueueResultAdd.QueueClosed => "Sorry, I am not currently accepting queue requests!",
                    QueueResultAdd.QueueFull => "Sorry, the queue is currently full! Please try again later.",
                    QueueResultAdd.AlreadyInQueue => queues.GetActiveRaidForUser(Context.User.Id) is { } active
                        ? $"Sorry, you are already in the queue! Your raid for **{(active.Request.RequestedSpecies == LairSpecies.None ? "Any" : active.Request.RequestedSpecies.ToString())}** is currently being processed."
                        : (queues.CheckPosition(Context.User.Id) is { InQueue: true } existing
                            ? $"Sorry, you are already in the queue. Position: {existing.Position}/{existing.QueueCount}, Boss: {(existing.Detail == null || existing.Detail.RequestedSpecies == LairSpecies.None ? "Any" : existing.Detail.RequestedSpecies.ToString())}."
                            : "Sorry, you are already in the queue."),
                    QueueResultAdd.UserOnCooldown => $"Sorry, you are on cooldown! Please wait {FormatRemaining(queues.GetCooldownRemaining(Context.User.Id))} before joining the queue again.",
                    _ => "Unable to add you to the queue.",
                };
                await RespondAsync(errMsg, ephemeral: true).ConfigureAwait(false);
                return;
            }

            var estimate = queues.GetEstimatedWait(position);
            var speciesName = requestedSpecies == LairSpecies.None ? "Any" : requestedSpecies.ToString();
            var imageUrl = GetPokemonImageUrl(requestedSpecies);
            var joinMessage = $"Added to the Max Lair queue. Current Position: {position}. Boss: {speciesName}. Estimated: {estimate}.";

            var embed = new EmbedBuilder()
                .WithAuthor($"{Context.User.GlobalName ?? Context.User.Username}'s Dynamax Adventure", Context.User.GetAvatarUrl())
                .WithColor(GetBossEmbedColor(requestedSpecies))
                .WithThumbnailUrl(imageUrl)
                .WithTitle($"Max Lair Boss: {speciesName}")
                .AddField("\u200B", $"{Context.User.Mention} - Added to the Lair queue")
                .WithFooter($"Current Position: {position}\nEstimated Wait Time: {estimate}")
                .Build();

            await RespondAsync(embed: embed).ConfigureAwait(false);

            try
            {
                var channelRef = $"<#{Context.Channel.Id}>";
                var dmMessage = $"""
                                 {joinMessage}
                                 Adventure Code: **{RaidQueueInfo.FormatRaidCode(raidCode)}**
                                 I'll message you here when your adventure is starting.
                                 """;
                await Context.User.SendMessageAsync(dmMessage).ConfigureAwait(false);
            }
            catch (Exception)
            {
                await FollowupAsync(
                    "Unable to send you a direct message! Please enable private messages so I can send you your adventure code when it's your turn.",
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
        var queues = SysCord<T>.Runner.Hub.Queues;
        var (result, _) = queues.Remove(Context.User.Id);
        var msg = result switch
        {
            QueueResultRemove.Removed => "Removed you from the queue.",
            QueueResultRemove.CurrentlyProcessing => "Looks like you're currently being processed! Did not remove from the queue.",
            _ => "Sorry, you are not currently in the queue.",
        };
        await RespondAsync(msg, ephemeral: true).ConfigureAwait(false);
    }

    private static string FormatRemaining(TimeSpan remaining)
    {
        var totalSeconds = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
        var minutes = totalSeconds / 60;
        var seconds = totalSeconds % 60;
        return minutes > 0 ? $"{minutes}m {seconds}s" : $"{seconds}s";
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

    private static bool TryParseRaidCode(string input, out string? result)
    {
        result = null;
        var cleaned = input.Replace(" ", string.Empty).Replace("-", string.Empty).Trim();
        if (!uint.TryParse(cleaned, out var parsed) || parsed > 99_999_999)
            return false;

        result = parsed.ToString("00000000");
        return true;
    }

    private static Color GetBossEmbedColor(LairSpecies species)
    {
        if (species == LairSpecies.None)
            return Color.Green;

        var info = PersonalTable.SWSH.GetFormEntry((ushort)species, 0);
        return ((PersonalColor)info.Color).ToDiscordColor();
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

