using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using SysBot.Base;

namespace SysBot.Pokemon.Discord;

/// <summary>
/// Handles Discord raid logging with embeds and images.
/// </summary>
public sealed class MaxLairDiscordLogger
{
    private static readonly Lock ShinyCountLock = new();
    private static readonly string ShinyCountPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shiny_count.txt");

    private readonly DiscordSocketClient _client;
    private readonly DynamaxAdventureConfig _config;

    public MaxLairDiscordLogger(DiscordSocketClient client, DynamaxAdventureConfig config)
    {
        _client = client;
        _config = config;
        EnsureShinyCountFile();
    }

    private async Task<List<IMessageChannel>> GetChannelsAsync(RemoteControlAccessList? list)
    {
        if (list is null || list.List.Count == 0)
            return [];

        List<IMessageChannel> result = new(list.List.Count);
        foreach (var entry in list.List)
        {
            if (entry.ID == 0)
                continue;

            var channel = _client.GetChannel(entry.ID) ?? await _client.GetChannelAsync(entry.ID).ConfigureAwait(false);
            if (channel is IMessageChannel messageChannel)
                result.Add(messageChannel);
            else
                LogUtil.LogError($"Could not resolve Discord channel {entry.ID} ({entry.Name}).", nameof(MaxLairDiscordLogger));
        }
        return result;
    }

    private static void EnsureShinyCountFile()
    {
        lock (ShinyCountLock)
        {
            try
            {
                if (!File.Exists(ShinyCountPath))
                    File.WriteAllText(ShinyCountPath, "0");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Shiny counter file error: {ex.Message}");
            }
        }
    }

    private static int IncrementShinyCount()
    {
        lock (ShinyCountLock)
        {
            var count = 0;
            try
            {
                if (File.Exists(ShinyCountPath) && int.TryParse(File.ReadAllText(ShinyCountPath).Trim(), out var saved))
                    count = saved;
                count++;
                File.WriteAllText(ShinyCountPath, count.ToString());
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Shiny counter error: {ex.Message}");
                count++;
            }
            return count;
        }
    }

    /// <summary>
    /// Log raid start with lobby information and screenshot.
    /// </summary>
    public async Task LogRaidStartAsync(string bossName, string raidCode, byte[]? lobbyScreenshot = null, string? hostName = null)
    {
        try
        {
            var channels = await GetChannelsAsync(_config.RaidInfoChannels).ConfigureAwait(false);
            if (channels.Count == 0)
                return;

            var isOpen = string.IsNullOrEmpty(raidCode);
            var requester = DynamaxAdventureBot.GetOrCreateRaidManager().CurrentRaid?.UserName;
            var requestTitle = string.IsNullOrWhiteSpace(requester) ? "Raid Starting!" : $"{requester}'s raid";
            var hasShot = lobbyScreenshot is { Length: > 0 };

            var embedBuilder = new EmbedBuilder()
                .WithTitle(isOpen ? "Open Lobby!" : requestTitle)
                .WithColor(Color.Blue)
                .AddField("Boss Pokemon", bossName, true)
                .AddField("Raid Code", isOpen ? "None (open lobby)" : $"`{raidCode}`", true);

            if (!string.IsNullOrEmpty(hostName))
                embedBuilder.AddField("Host", hostName, true);

            embedBuilder
                .AddField("Status", isOpen ? "Open to everyone - search for the host and join!" : "Waiting for players to join...", false)
                .WithTimestamp(DateTimeOffset.UtcNow);

            if (hasShot)
                embedBuilder.WithImageUrl("attachment://lobby.jpg");

            var embed = embedBuilder.Build();
            foreach (var channel in channels)
            {
                if (hasShot)
                {
                    await using var stream = new MemoryStream(lobbyScreenshot!);
                    await channel.SendFileAsync(stream, "lobby.jpg", embed: embed).ConfigureAwait(false);
                }
                else
                {
                    await channel.SendMessageAsync(embed: embed).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Discord raid log error: {ex.Message}", nameof(MaxLairDiscordLogger));
        }
    }

    /// <summary>
    /// Log adventure start once players have joined and the lobby closes.
    /// </summary>
    public async Task LogAdventureStartAsync(string bossName, byte[]? screenshot = null, string? hostName = null)
    {
        try
        {
            var channels = await GetChannelsAsync(_config.RaidInfoChannels).ConfigureAwait(false);
            if (channels.Count == 0)
                return;

            var requester = DynamaxAdventureBot.GetOrCreateRaidManager().CurrentRaid?.UserName;
            var title = string.IsNullOrWhiteSpace(requester) ? "Dynamax Adventure Started!" : $"{requester}'s Adventure Started!";
            var hasShot = screenshot is { Length: > 0 };

            var embedBuilder = new EmbedBuilder()
                .WithTitle(title)
                .WithColor(Color.Green)
                .AddField("Boss Pokemon", bossName, true);

            if (!string.IsNullOrEmpty(hostName))
                embedBuilder.AddField("Host", hostName, true);

            embedBuilder
                .AddField("Status", "Lobby closed — adventure is underway!", false)
                .WithTimestamp(DateTimeOffset.UtcNow);

            if (hasShot)
                embedBuilder.WithImageUrl("attachment://adventure_start.jpg");

            var embed = embedBuilder.Build();
            foreach (var channel in channels)
            {
                if (hasShot)
                {
                    await using var stream = new MemoryStream(screenshot!);
                    await channel.SendFileAsync(stream, "adventure_start.jpg", embed: embed).ConfigureAwait(false);
                }
                else
                {
                    await channel.SendMessageAsync(embed: embed).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Discord raid log error: {ex.Message}", nameof(MaxLairDiscordLogger));
        }
    }

    /// <summary>
    /// Log battle start with screenshot.
    /// </summary>
    public async Task LogBattleStartAsync(int battleNumber, string pokemonSpecies, byte[]? battleScreenshot = null)
    {
        try
        {
            var channels = await GetChannelsAsync(_config.RaidInfoChannels).ConfigureAwait(false);
            if (channels.Count == 0)
                return;

            var hasShot = battleScreenshot is { Length: > 0 };
            var battleBuilder = new EmbedBuilder()
                .WithTitle($"Battle {battleNumber} of 4")
                .WithColor(Color.Orange)
                .AddField("Opponent", pokemonSpecies, true)
                .AddField("Status", "Battle in progress...", true)
                .WithTimestamp(DateTimeOffset.UtcNow);

            if (hasShot)
                battleBuilder.WithImageUrl($"attachment://battle_{battleNumber}.jpg");

            var embed = battleBuilder.Build();
            foreach (var channel in channels)
            {
                if (hasShot)
                {
                    await using var stream = new MemoryStream(battleScreenshot!);
                    await channel.SendFileAsync(stream, $"battle_{battleNumber}.jpg", embed: embed).ConfigureAwait(false);
                }
                else
                {
                    await channel.SendMessageAsync(embed: embed).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Discord raid log error: {ex.Message}", nameof(MaxLairDiscordLogger));
        }
    }

    /// <summary>
    /// Log a shiny reward as an embed with the screenshot, stats and the PK8 file attached.
    /// </summary>
    public async Task LogShinyRewardAsync(string title, string stats, byte[]? screenshot, byte[] pkData, string fileName)
    {
        try
        {
            var totalShinies = IncrementShinyCount();
            var channels = await GetChannelsAsync(_config.ShinyResultsChannels).ConfigureAwait(false);
            if (channels.Count == 0)
                return;

            var hasShot = screenshot is { Length: > 0 };
            var builder = new EmbedBuilder()
                .WithTitle(title)
                .WithColor(Color.Gold)
                .WithDescription(stats)
                .WithTimestamp(DateTimeOffset.UtcNow)
                .WithFooter($"Max Lair Online Raid • Total shinies found: {totalShinies}");

            if (hasShot)
                builder.WithImageUrl("attachment://shiny.jpg");

            var embedToSend = builder.Build();
            foreach (var channel in channels)
            {
                await using var pkStream = new MemoryStream(pkData);
                if (hasShot)
                {
                    await using var shotStream = new MemoryStream(screenshot!);
                    FileAttachment[] attachments =
                    [
                        new(pkStream, fileName),
                        new(shotStream, "shiny.jpg"),
                    ];
                    await channel.SendFilesAsync(attachments, string.Empty, embed: embedToSend).ConfigureAwait(false);
                }
                else
                {
                    FileAttachment[] attachments = [new(pkStream, fileName)];
                    await channel.SendFilesAsync(attachments, string.Empty, embed: embedToSend).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Discord raid log error: {ex.Message}", nameof(MaxLairDiscordLogger));
        }
    }
}