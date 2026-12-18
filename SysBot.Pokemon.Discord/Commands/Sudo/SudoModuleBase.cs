using Discord;
using Discord.Interactions;

namespace SysBot.Pokemon.Discord;

[DefaultMemberPermissions(GuildPermission.PrioritySpeaker)]
[CommandContextType(InteractionContextType.Guild)]
[RequireContext(ContextType.Guild)]
[RequireSudo]
public abstract class SudoModuleBase : SlashModuleBase;

