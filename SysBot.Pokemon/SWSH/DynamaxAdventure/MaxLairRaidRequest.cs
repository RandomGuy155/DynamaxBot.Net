using System;

namespace SysBot.Pokemon;

/// <summary>
/// Represents a Discord user's request for a Max Lair raid.
/// </summary>
public class MaxLairRaidRequest
{
    public ulong UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public ulong MessageId { get; set; }
    public DateTime RequestTime { get; set; }
    public LairSpecies RequestedSpecies { get; set; } = LairSpecies.None;
    public string? RequestedCode { get; set; }
    public string Note { get; set; } = string.Empty;

    public MaxLairRaidRequest()
    {
    }

    public MaxLairRaidRequest(ulong userId, string userName, ulong messageId, LairSpecies species, string note = "", string? requestedCode = null)
    {
        UserId = userId;
        UserName = userName;
        MessageId = messageId;
        RequestedSpecies = species;
        RequestedCode = requestedCode;
        RequestTime = DateTime.Now;
        Note = note;
    }

    public override string ToString() => $"{UserName}'s request for {RequestedSpecies}";
}
