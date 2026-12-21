using System.ComponentModel;
using PKHeX.Core;
using SysBot.Base;

namespace SysBot.Pokemon;

public class DynamaxAdventureConfig : IBotStateSettings
{
    public override string ToString() => "Dynamax Adventure Settings";

    [Category("General"), Description("When enabled, the screen will be turned off during normal bot loop operation to save power.")]
    public bool ScreenOff { get; set; } = false;

    [Category("Online"), Description("Failsafe: if a raid is still running this many minutes after it started, close and restart the game so the bot can't stay stuck. Set to 0 to disable.")]
    public int RaidTimeLimitMinutes { get; set; } = 40;

    [Category("Online"), Description("Wait this many seconds in a lobby before acting: on idle lobbies with no other players, leave early; on partial lobbies where all joined players are ready, start early. Full lobbies (4/4) where all players are ready always start immediately. Set to 0 to disable the timer.")]
    public int LobbyWaitSeconds { get; set; } = 90;

    [Category("Online"), Description("When enabled, automatically leave idle lobbies where matchmaking placed the bot as a guest instead of the host and move on to the next boss.")]
    public bool LeaveGuestLobbies { get; set; } = false;

    [Category("Online"), Description("Link code behavior for random raids: RaidAlwaysOpen, RaidAlwaysCoded, or RemakeOpen (coded first, reopen with no code if empty).")]
    public LairLobbyMode LobbyMode { get; set; } = LairLobbyMode.RaidAlwaysOpen;

    [Category("RaidCode"), Description("Fixed link code (0-99999999) to use for coded idle raids. Leave blank to generate a random code between MinRaidCode and MaxRaidCode.")]
    public string RaidCode { get; set; } = string.Empty;

    [Category("RaidCode"), Description("Minimum Link Code.")]
    public int MinRaidCode { get; set; } = 8180;

    [Category("RaidCode"), Description("Maximum Link Code.")]
    public int MaxRaidCode { get; set; } = 8199;

    /// <summary>
    /// Gets a random raid code based on the range settings.
    /// </summary>
    public int GetRandomRaidCode()
    {
        var min = Math.Clamp(MinRaidCode, 0, 99_999_999);
        var max = Math.Clamp(MaxRaidCode, min, 99_999_999);
        return Util.Rand.Next(min, max + 1);
    }

    [Category("Online"), Description("Optional starting Legendary boss to host when no Discord requests are queued. Set to None to pick a random boss.")]
    public LairSpecies StartingBoss { get; set; } = LairSpecies.None;

    [Category("Online"), Description("Keep hosting the same idle/starting boss instead of rotating to a random boss after each lobby or raid. Queued Discord requests are still processed.")]
    public bool KeepHostingBoss { get; set; } = false;

    [Category("Max Lair"), Description("Reset the caught flag of every Legendary before each raid, so they can keep being hunted after one is caught.")]
    public bool ResetLegendaryCaughtFlag { get; set; } = true;

    [Category("Catching"), Description("Catch the regular Pokémon found during the adventure so they can be checked for shininess. The Legendary is always caught.")]
    public bool CatchLairPokemon { get; set; } = true;

    [Category("Catching"), Description("Catch a regular Pokémon and swap it in when its total stats are higher than your current Pokémon's.")]
    public bool UpgradePokemon { get; set; } = false;

    [Category("Catching"), Description("Ball used to catch the regular Pokémon. It is injected automatically so you never run out.")]
    public LairBall LairBall { get; set; } = LairBall.Poke;

    [Category("Catching"), Description("Ball used to catch the Legendary boss. It is injected automatically so you never run out.")]
    public LairBall BossBall { get; set; } = LairBall.Poke;

    [Category("Embed"), Description("Custom check mark for when a player is ready.")]
    public string CustomCheckMark { get; set; } = string.Empty;

    [Category("Discord"), Description("Discord channel IDs for raid information logs (boss, code, battles, results). Embeds are posted to every channel listed.")]
    public RemoteControlAccessList RaidInfoChannels { get; set; } = new();

    [Category("Discord"), Description("Discord channel IDs where shiny Pokémon results and files will be posted. Posted to every channel listed.")]
    public RemoteControlAccessList ShinyResultsChannels { get; set; } = new();

    [Category("Discord"), Description("Discord channel IDs where raid request commands are allowed. If empty, any channel can be used.")]
    public RemoteControlAccessList RaidRequestChannels { get; set; } = new();

    [Category("Max Lair"), Description("Dynamax or Gigantamax when the option is available during an online raid battle.")]
    public bool UseDynamax { get; set; } = true;

    [Category("Max Lair"), Description("Pick the move that does the most estimated damage each turn instead of always using the highlighted move.")]
    public bool SmartMoveSelection { get; set; } = true;

    private int _attemptedAdventures;
    private int _wonAdventures;
    private int _lostAdventures;
    private int _shiniesFound;

    [Category("Stats"), Description("Total number of Dynamax Adventures attempted.")]
    public int AttemptedAdventures { get => _attemptedAdventures; set => _attemptedAdventures = value; }

    [Category("Stats"), Description("Total number of Dynamax Adventures won (boss defeated).")]
    public int WonAdventures { get => _wonAdventures; set => _wonAdventures = value; }

    [Category("Stats"), Description("Total number of Dynamax Adventures lost or timed out before defeating the boss.")]
    public int LostAdventures { get => _lostAdventures; set => _lostAdventures = value; }

    [Category("Stats"), Description("Total number of shiny Pokémon found during Dynamax Adventures.")]
    public int ShiniesFound { get => _shiniesFound; set => _shiniesFound = value; }

    public int AddAttempt() => Interlocked.Increment(ref _attemptedAdventures);
    public int AddWin() => Interlocked.Increment(ref _wonAdventures);
    public int AddLoss() => Interlocked.Increment(ref _lostAdventures);
    public int AddShiny() => Interlocked.Increment(ref _shiniesFound);
}