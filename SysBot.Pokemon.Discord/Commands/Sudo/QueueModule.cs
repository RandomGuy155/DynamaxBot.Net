using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using PKHeX.Core;

namespace SysBot.Pokemon.Discord;

[Group("queue", "Queue management commands.")]
public class QueueModule<T> : SudoModuleBase where T : PKM, new()
{
    [SlashCommand("toggle", "Toggles the raid request queue open or closed.")]
    public async Task ToggleAsync()
    {
        var open = SysCord<T>.Runner.Hub.Queues.ToggleQueue();
        var message = open
            ? "Users are now able to join the raid queue."
            : $"Changed queue settings: {Format.Bold("Users CANNOT join the queue until it is turned back on.")}";
        await RespondAsync(message, ephemeral: true).ConfigureAwait(false);
    }

    [SlashCommand("open", "Opens the raid request queue.")]
    public async Task OpenAsync()
    {
        SysCord<T>.Runner.Hub.Queues.SetQueueOpen(true);
        await RespondAsync("Users are now able to join the raid queue.", ephemeral: true).ConfigureAwait(false);
    }

    [SlashCommand("close", "Closes the raid request queue.")]
    public async Task CloseAsync()
    {
        SysCord<T>.Runner.Hub.Queues.SetQueueOpen(false);
        await RespondAsync($"Changed queue settings: {Format.Bold("Users CANNOT join the queue until it is turned back on.")}", ephemeral: true).ConfigureAwait(false);
    }

    [SlashCommand("mode", "Changes how queueing is controlled.")]
    public async Task ChangeQueueModeAsync(
        [Summary("mode", "The mode to set for queueing.")] QueueOpening mode)
    {
        SysCord<T>.Runner.Hub.Config.Queues.QueueToggleMode = mode;
        await RespondAsync($"Changed queue mode to {mode}.", ephemeral: true).ConfigureAwait(false);
    }

    [SlashCommand("status", "Shows queue settings and per-bot queue status.")]
    public async Task StatusAsync()
    {
        var queues = SysCord<T>.Runner.Hub.Queues;
        var cfg = queues.Settings;
        var bots = queues.GetBotSnapshots();
        var maxText = cfg.MaxQueueCount > 0 ? cfg.MaxQueueCount.ToString() : "Unlimited";
        var cooldownText = cfg.UserCooldownSeconds > 0 ? $"{cfg.UserCooldownSeconds}s" : "Off";

        var botLines = bots.Count > 0
            ? string.Join('\n', bots.Select(b =>
            {
                var status = b.IsOnline ? "Online" : "Offline";
                var active = b.ActiveRaid != null ? $" — {b.ActiveRaid.RequestedSpecies} ({b.ActiveRaid.UserName})" : string.Empty;
                return $"- **{b.BotKey}**: {status} | {RaidQueueInfo.GetPhaseDescription(b.Phase)}{active}";
            }))
            : "No bots have reported status yet.";

        var embed = new EmbedBuilder()
            .WithTitle("Queue Status")
            .WithColor(queues.CanQueue ? Color.Green : Color.Orange)
            .AddField("State", queues.CanQueue ? "Open" : "Closed", true)
            .AddField("Mode", cfg.QueueToggleMode.ToString(), true)
            .AddField("Queued", $"{queues.QueueCount} / {maxText}", true)
            .AddField("Cooldown", cooldownText, true)
            .AddField("Sudo Bypass", cfg.BypassQueueLimitsForSudo ? "Yes" : "No", true)
            .AddField("Bots", botLines, false)
            .WithTimestamp(DateTimeOffset.UtcNow)
            .Build();

        await RespondAsync(embed: embed, ephemeral: true).ConfigureAwait(false);
    }

    [SlashCommand("list", "Lists active and queued raid requests.")]
    public async Task ListAsync()
    {
        var queues = SysCord<T>.Runner.Hub.Queues;
        var active = queues.GetBotSnapshots().Where(b => b.ActiveRaid != null).ToList();
        var entries = queues.GetQueueSnapshot();

        if (active.Count == 0 && entries.Count == 0)
        {
            await RespondAsync("Queue list is empty.", ephemeral: true).ConfigureAwait(false);
            return;
        }

        var sb = new StringBuilder();
        if (active.Count > 0)
        {
            sb.AppendLine("**Active Raids:**");
            foreach (var bot in active)
            {
                var r = bot.ActiveRaid!;
                var boss = r.RequestedSpecies == LairSpecies.None ? "Any" : r.RequestedSpecies.ToString();
                var codeText = !string.IsNullOrEmpty(r.RequestedCode) ? RaidQueueInfo.FormatRaidCode(r.RequestedCode) : "Random";
                sb.AppendLine($"- {bot.BotKey} - {r.UserName} - Boss: {boss} - Code: {codeText}");
            }
            sb.AppendLine();
        }

        if (entries.Count > 0)
        {
            sb.AppendLine($"**Queued ({entries.Count}):**");
            var shown = 0;
            foreach (var entry in entries)
            {
                var r = entry.Request;
                var boss = r.RequestedSpecies == LairSpecies.None ? "Any" : r.RequestedSpecies.ToString();
                var codeText = !string.IsNullOrEmpty(r.RequestedCode) ? RaidQueueInfo.FormatRaidCode(r.RequestedCode) : "Random";
                var line = $"#{shown + 1} - {r.UserName} - Boss: {boss} - Code: {codeText}";
                if (sb.Length + line.Length + 32 > 1900)
                {
                    sb.AppendLine($"...and {entries.Count - shown} more.");
                    break;
                }
                sb.AppendLine(line);
                shown++;
            }
        }

        await RespondAsync(sb.ToString(), ephemeral: true).ConfigureAwait(false);
    }

    [SlashCommand("remove", "Removes all queued requests for a user.")]
    public async Task RemoveAsync(IUser user)
    {
        var (result, _) = SysCord<T>.Runner.Hub.Queues.Remove(user.Id);
        var msg = result switch
        {
            QueueResultRemove.Removed => $"Removed **{user.Username}** from the queue.",
            QueueResultRemove.CurrentlyProcessing => $"Looks like **{user.Username}** is currently being processed! Did not remove from the queue.",
            _ => $"Sorry, **{user.Username}** is not currently in the queue.",
        };
        await RespondAsync(msg, ephemeral: true).ConfigureAwait(false);
    }

    [SlashCommand("clear", "Clears all pending requests from the queue.")]
    public async Task ClearAsync()
    {
        var cleared = SysCord<T>.Runner.Hub.Queues.ClearQueue();
        var message = cleared > 0 ? $"Cleared all in the queue ({cleared})." : "Cleared all in the queue.";
        await RespondAsync(message, ephemeral: true).ConfigureAwait(false);
    }
}

