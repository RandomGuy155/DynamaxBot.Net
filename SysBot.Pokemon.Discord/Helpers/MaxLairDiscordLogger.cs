using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    private readonly Lock _lobbyLock = new();
    private readonly Dictionary<string, ActiveLobbyState> _activeLobbies = new(StringComparer.Ordinal);

    private sealed class ActiveLobbyState(ActiveLobbyEmbed info, List<IUserMessage> messages)
    {
        public ActiveLobbyEmbed Info { get; } = info;
        public List<IUserMessage> Messages { get; } = messages;
        public int ShotRevision { get; set; }
    }

    private sealed record ActiveLobbyEmbed(
        string Title,
        string BossName,
        string RaidCode,
        string? HostName,
        bool IsOpen,
        bool HasShot,
        int AttemptedAdventures,
        int WonAdventures,
        int LostAdventures);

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
                LogUtil.LogError($"Shiny counter file error: {ex.Message}", nameof(MaxLairDiscordLogger));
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
                LogUtil.LogError($"Shiny counter error: {ex.Message}", nameof(MaxLairDiscordLogger));
                count++;
            }
            return count;
        }
    }

    private static Embed BuildLobbyEmbed(ActiveLobbyEmbed info, int joinedCount, IReadOnlyList<string> joinedPlayers, string? imageAttachmentName, string? hostNameOverride = null)
    {
        var clampedCount = Math.Clamp(joinedCount, 0, 3);
        var embedBuilder = new EmbedBuilder()
            .WithTitle(info.Title)
            .WithColor(Color.Blue)
            .AddField("Boss Pokemon", info.BossName, true)
            .AddField("Raid Code", info.IsOpen ? "Open Lobby" : $"`{info.RaidCode}`", true);

        var displayHost = !string.IsNullOrEmpty(hostNameOverride) ? hostNameOverride : info.HostName;
        if (!string.IsNullOrEmpty(displayHost))
            embedBuilder.AddField("Host", displayHost, true);

        var playersValue = joinedPlayers.Count > 0
            ? string.Join("\n", joinedPlayers.Select((name, i) => $"Player {i + 1}: {name}"))
            : "None yet";

        embedBuilder
            .AddField($"Players ({clampedCount}/3)", playersValue, false)
            .AddField("Status", info.IsOpen ? "Open to everyone - search for the host and join!" : "Waiting for players to join...", false)
            .WithFooter($"Adventures: {info.AttemptedAdventures} | Wins: {info.WonAdventures} | Losses: {info.LostAdventures}");

        if (!string.IsNullOrEmpty(imageAttachmentName))
            embedBuilder.WithImageUrl($"attachment://{imageAttachmentName}");

        return embedBuilder.Build();
    }

    /// <summary>
    /// Log raid start with lobby information and screenshot.
    /// </summary>
    public async Task LogRaidStartAsync(string botKey, string bossName, string raidCode, byte[]? lobbyScreenshot = null, string? hostName = null, string? requesterName = null)
    {
        try
        {
            lock (_lobbyLock)
                _activeLobbies.Remove(botKey);

            var channels = await GetChannelsAsync(_config.RaidInfoChannels).ConfigureAwait(false);
            if (channels.Count == 0)
                return;

            var isOpen = string.IsNullOrEmpty(raidCode);
            var requestTitle = string.IsNullOrWhiteSpace(requesterName) ? "Raid Starting!" : $"{requesterName}'s raid";
            var hasShot = lobbyScreenshot is { Length: > 0 };

            var lobbyInfo = new ActiveLobbyEmbed(
                isOpen ? "Open Lobby!" : requestTitle,
                bossName,
                raidCode,
                hostName,
                isOpen,
                hasShot,
                _config.AttemptedAdventures,
                _config.WonAdventures,
                _config.LostAdventures);

            var embed = BuildLobbyEmbed(lobbyInfo, 0, [], hasShot ? "lobby.jpg" : null);
            List<IUserMessage> posted = new(channels.Count);
            foreach (var channel in channels)
            {
                if (hasShot)
                {
                    await using var stream = new MemoryStream(lobbyScreenshot!);
                    posted.Add(await channel.SendFileAsync(stream, "lobby.jpg", embed: embed).ConfigureAwait(false));
                }
                else
                {
                    posted.Add(await channel.SendMessageAsync(embed: embed).ConfigureAwait(false));
                }
            }

            lock (_lobbyLock)
                _activeLobbies[botKey] = new ActiveLobbyState(lobbyInfo, posted);
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Discord lobby start embed error: {ex.Message}", nameof(MaxLairDiscordLogger));
        }
    }

    /// <summary>
    /// Update the active lobby embed(s) in place with the current player count, trainer names, optional host override, and optional updated screenshot.
    /// </summary>
    public async Task UpdateRaidLobbyAsync(string botKey, int playerCount, IReadOnlyList<string> joinedPlayers, byte[]? screenshot = null, string? hostNameOverride = null)
    {
        try
        {
            ActiveLobbyEmbed? lobbyInfo;
            List<IUserMessage> messages;
            int shotRevision;
            lock (_lobbyLock)
            {
                if (!_activeLobbies.TryGetValue(botKey, out var state))
                    return;

                lobbyInfo = state.Info;
                messages = [.. state.Messages];
                shotRevision = screenshot is { Length: > 0 } ? ++state.ShotRevision : state.ShotRevision;
            }

            if (messages.Count == 0)
                return;

            var hasNewShot = screenshot is { Length: > 0 };
            var fileName = hasNewShot
                ? $"lobby_{shotRevision}.jpg"
                : (shotRevision > 0 ? $"lobby_{shotRevision}.jpg" : (lobbyInfo.HasShot ? "lobby.jpg" : null));
            var embed = BuildLobbyEmbed(lobbyInfo, playerCount, joinedPlayers, fileName, hostNameOverride);
            foreach (var msg in messages)
            {
                try
                {
                    if (hasNewShot)
                    {
                        await using var stream = new MemoryStream(screenshot!);
                        using var attachment = new FileAttachment(stream, fileName!);
                        await msg.ModifyAsync(m =>
                        {
                            m.Embed = embed;
                            m.Attachments = new[] { attachment };
                        }).ConfigureAwait(false);
                    }
                    else
                    {
                        await msg.ModifyAsync(m => m.Embed = embed).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    LogUtil.LogError($"Discord lobby embed update error: {ex.Message}", nameof(MaxLairDiscordLogger));
                }
            }
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Discord lobby embed update error: {ex.Message}", nameof(MaxLairDiscordLogger));
        }
    }

    /// <summary>
    /// Log adventure start once players have joined and the lobby closes.
    /// </summary>
    public async Task LogAdventureStartAsync(string botKey, string bossName, byte[]? screenshot = null, string? hostName = null, string? requesterName = null)
    {
        try
        {
            lock (_lobbyLock)
                _activeLobbies.Remove(botKey);
            var channels = await GetChannelsAsync(_config.RaidInfoChannels).ConfigureAwait(false);
            if (channels.Count == 0)
                return;

            var title = string.IsNullOrWhiteSpace(requesterName) ? "Dynamax Adventure Started!" : $"{requesterName}'s Adventure Started!";
            var hasShot = screenshot is { Length: > 0 };

            var embedBuilder = new EmbedBuilder()
                .WithTitle(title)
                .WithColor(Color.Green)
                .AddField("Boss Pokemon", bossName, true);

            if (!string.IsNullOrEmpty(hostName))
                embedBuilder.AddField("Host", hostName, true);

            embedBuilder
                .AddField("Status", "Adventure is underway!", false)
                .WithFooter(RaidQueueInfo.GetAdventureCompletionEstimate(MaxLairBotPhase.Starting));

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
            LogUtil.LogError($"Discord adventure start embed error: {ex.Message}", nameof(MaxLairDiscordLogger));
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

            var phase = battleNumber switch
            {
                1 => MaxLairBotPhase.Battle1,
                2 => MaxLairBotPhase.Battle2,
                3 => MaxLairBotPhase.Battle3,
                _ => MaxLairBotPhase.Battle4,
            };
            var hasShot = battleScreenshot is { Length: > 0 };
            var battleBuilder = new EmbedBuilder()
                .WithTitle($"Battle {battleNumber} of 4")
                .WithColor(Color.Orange)
                .AddField("Opponent", pokemonSpecies, true)
                .AddField("Status", "Battle in progress...", true)
                .WithFooter(RaidQueueInfo.GetAdventureCompletionEstimate(phase));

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
            LogUtil.LogError($"Discord battle embed error: {ex.Message}", nameof(MaxLairDiscordLogger));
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
            LogUtil.LogError($"Discord shiny reward embed error: {ex.Message}", nameof(MaxLairDiscordLogger));
        }
    }
}