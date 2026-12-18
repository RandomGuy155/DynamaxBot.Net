using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using PKHeX.Core;

namespace SysBot.Pokemon.Discord;

public static class ReusableActions
{
    public static string GetModuleName(string name)
    {
        name = name.Replace("Module", "");
        var gen = name.IndexOf('`');
        if (gen != -1)
            name = name[..gen];
        return name;
    }

    extension(IInteractionContext context)
    {
        public async Task SendFileAsync(PKM pk, string message = "", Embed? embed = null)
            => await context.SendFileAsync([pk], message, embed).ConfigureAwait(false);

        public async Task SendFileAsync(IEnumerable<PKM> list, string message = "", Embed? embed = null)
        {
            var attach = list.Select(ToFileAttachment);
            var interaction = context.Interaction;
            var task = interaction.HasResponded
                ? interaction.FollowupWithFilesAsync(attach, message, embed: embed)
                : interaction.RespondWithFilesAsync(attach, message, embed: embed);
            await task.ConfigureAwait(false);
        }
    }

    extension(PKM pk)
    {
        public FileAttachment ToFileAttachment()
        {
            Span<byte> data = stackalloc byte[pk.SIZE_PARTY];
            pk.WriteDecryptedDataParty(data);
            var result = data.ToArray();

            var stream = new MemoryStream(result);
            var fileName = PathUtil.CleanFileName(pk.FileName);
            return new FileAttachment(stream, fileName);
        }
    }
}