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

public static class PersonalColorExtensions
{
    private static readonly Dictionary<PersonalColor, Color> Map = new()
    {
        [PersonalColor.Red] = new Color(0xE5, 0x3D, 0x3D),
        [PersonalColor.Blue] = new Color(0x3D, 0x7D, 0xE5),
        [PersonalColor.Yellow] = new Color(0xE5, 0xD3, 0x3D),
        [PersonalColor.Green] = new Color(0x4C, 0xAF, 0x50),
        [PersonalColor.Black] = new Color(0x2C, 0x2C, 0x2C),
        [PersonalColor.Brown] = new Color(0x8D, 0x5B, 0x3D),
        [PersonalColor.Purple] = new Color(0x9B, 0x59, 0xB6),
        [PersonalColor.Gray] = new Color(0x95, 0xA5, 0xA6),
        [PersonalColor.White] = new Color(0xEC, 0xF0, 0xF1),
        [PersonalColor.Pink] = new Color(0xE9, 0x1E, 0x8C),
    };

    extension(PKM pk)
    {
        public Color ToDiscordColor() =>
            Map.TryGetValue((PersonalColor)pk.PersonalInfo.Color, out var c) ? c : Color.Default;
    }

    extension(PersonalColor color)
    {
        public Color ToDiscordColor() =>
            Map.TryGetValue(color, out var c) ? c : Color.Default;
    }
}