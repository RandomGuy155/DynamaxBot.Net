using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace SysBot.Pokemon.Discord;

/// <summary>
/// Handles Discord raid logging with embeds and images.
/// </summary>
public sealed class MaxLairDiscordLogger
{
    private static readonly Lock ShinyCountLock = new();
    private static readonly string ShinyCountPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shiny_count.txt");

    private readonly DiscordSocketClient _client;
    private readonly RemoteControlAccessList _raidInfoChannels;
    private readonly RemoteControlAccessList _shinyResultsChannels;

    public MaxLairDiscordLogger(DiscordSocketClient client, RemoteControlAccessList raidInfoChannels, RemoteControlAccessList shinyResultsChannels)
    {
        _client = client;
        _raidInfoChannels = raidInfoChannels;
        _shinyResultsChannels = shinyResultsChannels;
        EnsureShinyCountFile();
    }

    private List<ITextChannel> GetChannels(RemoteControlAccessList? list)
    {
        if (list is null || list.List.Count == 0)
            return [];

        List<ITextChannel> result = new(list.List.Count);
        foreach (var entry in list.List)
        {
            if (entry.ID != 0 && _client.GetChannel(entry.ID) is ITextChannel channel)
                result.Add(channel);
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
            var channels = GetChannels(_raidInfoChannels);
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
                .WithTimestamp(DateTimeOffset.UtcNow)
                .WithFooter("Max Lair Online Raid");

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
            Debug.WriteLine($"Discord logging error: {ex.Message}");
        }
    }

    /// <summary>
    /// Log battle start with screenshot.
    /// </summary>
    public async Task LogBattleStartAsync(int battleNumber, string pokemonSpecies, byte[]? battleScreenshot = null)
    {
        try
        {
            var channels = GetChannels(_raidInfoChannels);
            if (channels.Count == 0)
                return;

            var hasShot = battleScreenshot is { Length: > 0 };
            var battleBuilder = new EmbedBuilder()
                .WithTitle($"Battle {battleNumber} of 4")
                .WithColor(Color.Orange)
                .AddField("Opponent", pokemonSpecies, true)
                .AddField("Status", "Battle in progress...", true)
                .WithTimestamp(DateTimeOffset.UtcNow)
                .WithFooter("Max Lair Online Raid");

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
            Debug.WriteLine($"Discord logging error: {ex.Message}");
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
            var channels = GetChannels(_shinyResultsChannels);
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
            Debug.WriteLine($"Discord logging error: {ex.Message}");
        }
    }
}