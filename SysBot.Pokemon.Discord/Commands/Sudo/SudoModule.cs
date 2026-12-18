using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using PKHeX.Core;

namespace SysBot.Pokemon.Discord;

[Group("sudo", "Power-user commands.")]
public class SudoModule<T> : SudoModuleBase where T : PKM, new()
{
    [SlashCommand("blacklist-user", "Blacklists a Discord user.")]
    public async Task BlackListUser(IUser user)
    {
        SysCord<T>.Runner.Hub.Config.Discord.UserBlacklist.AddIfNew(GetReference(user));
        await RespondAsync("Done.").ConfigureAwait(false);
    }

    [SlashCommand("blacklist-comment", "Adds a comment for a blacklisted Discord user ID.")]
    public async Task BlackListComment(ulong id, string comment)
    {
        var obj = SysCord<T>.Runner.Hub.Config.Discord.UserBlacklist.List.Find(z => z.ID == id);
        if (obj is null)
        {
            await RespondAsync($"Unable to find a user with that ID ({id}).").ConfigureAwait(false);
            return;
        }

        var old = obj.Comment;
        obj.Comment = comment;
        await RespondAsync($"Done. Changed existing comment ({old}) to ({comment}).").ConfigureAwait(false);
    }

    [SlashCommand("unblacklist-user", "Removes a Discord user from the blacklist.")]
    public async Task UnBlackListUser(IUser user)
    {
        SysCord<T>.Runner.Hub.Config.Discord.UserBlacklist.RemoveAll(z => z.ID == user.Id);
        await RespondAsync("Done.").ConfigureAwait(false);
    }

    [SlashCommand("blacklist-ids", "Blacklists comma-separated Discord user IDs.")]
    public async Task BlackListIDs(string ids)
    {
        SysCord<T>.Runner.Hub.Config.Discord.UserBlacklist.AddIfNew(GetIDs(ids).Select(z => GetReference(z, nameof(BlackListIDs))));
        await RespondAsync("Done.").ConfigureAwait(false);
    }

    [SlashCommand("unblacklist-ids", "Removes comma-separated Discord user IDs from the blacklist.")]
    public async Task UnBlackListIDs(string ids)
    {
        var set = GetIDs(ids).ToHashSet();
        SysCord<T>.Runner.Hub.Config.Discord.UserBlacklist.RemoveAll(z => set.Contains(z.ID));
        await RespondAsync("Done.").ConfigureAwait(false);
    }

    [SlashCommand("blacklist-summary", "Prints the list of blacklisted Discord users.")]
    public async Task PrintBlacklist()
    {
        var summary = string.Join('\n', SysCord<T>.Runner.Hub.Config.Discord.UserBlacklist.Summarize());
        await RespondAsync(string.IsNullOrWhiteSpace(summary) ? "No blacklisted users." : Format.Code(summary)).ConfigureAwait(false);
    }

    private static IEnumerable<ulong> GetIDs(string content)
    {
        return content.Split([",", ", ", " "], StringSplitOptions.RemoveEmptyEntries)
            .Select(z => ulong.TryParse(z, out var x) ? x : 0).Where(z => z != 0);
    }
}

