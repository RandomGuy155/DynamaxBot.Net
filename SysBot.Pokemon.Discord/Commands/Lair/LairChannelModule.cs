using System;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;

namespace SysBot.Pokemon.Discord;

[Group("lair-channel", "Manage Max Lair Discord log and request channels.")]
[DefaultMemberPermissions(GuildPermission.Administrator)]
[RequireTeamOrOwner]
public class LairChannelModule : SlashModuleBase
{
    private static DynamaxAdventureConfig Config => SysCordSettings.HubConfig.DynamaxAdventure;

    private async Task AddAsync(Func<DynamaxAdventureConfig, RemoteControlAccessList> select, string label)
    {
        var channel = Context.Interaction.Channel;
        var list = select(Config);
        if (list.Contains(channel.Id))
        {
            await RespondAsync($"This channel is already in the {label} list.", ephemeral: true).ConfigureAwait(false);
            return;
        }

        list.AddIfNew(GetReference(channel));
        await RespondAsync($"Added this channel to the {label} list.").ConfigureAwait(false);
    }

    private async Task RemoveAsync(Func<DynamaxAdventureConfig, RemoteControlAccessList> select, string label)
    {
        var id = Context.Interaction.Channel.Id;
        var removed = select(Config).RemoveAll(z => z.ID == id);
        await RespondAsync(removed > 0
            ? $"Removed this channel from the {label} list."
            : $"This channel is not in the {label} list.", ephemeral: true).ConfigureAwait(false);
    }

    [SlashCommand("add-raid-info", "Adds this channel to the raid info channels (lobby, battle and completion embeds).")]
    public Task AddRaidInfoChannelAsync() => AddAsync(c => c.RaidInfoChannels, "raid info");

    [SlashCommand("remove-raid-info", "Removes this channel from the raid info channels.")]
    public Task RemoveRaidInfoChannelAsync() => RemoveAsync(c => c.RaidInfoChannels, "raid info");

    [SlashCommand("add-shiny", "Adds this channel to the shiny results channels.")]
    public Task AddShinyChannelAsync() => AddAsync(c => c.ShinyResultsChannels, "shiny results");

    [SlashCommand("remove-shiny", "Removes this channel from the shiny results channels.")]
    public Task RemoveShinyChannelAsync() => RemoveAsync(c => c.ShinyResultsChannels, "shiny results");

    [SlashCommand("add-raid-request", "Adds this channel to the channels where raid requests are allowed.")]
    public Task AddRaidRequestChannelAsync() => AddAsync(c => c.RaidRequestChannels, "raid request");

    [SlashCommand("remove-raid-request", "Removes this channel from the raid request channels.")]
    public Task RemoveRaidRequestChannelAsync() => RemoveAsync(c => c.RaidRequestChannels, "raid request");
}
