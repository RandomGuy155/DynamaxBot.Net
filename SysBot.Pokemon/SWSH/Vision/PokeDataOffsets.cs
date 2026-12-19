namespace SysBot.Pokemon;

/// <summary>
/// Sword &amp; Shield RAM offsets.
/// </summary>
public static class PokeDataOffsets
{
    public const string SWSHGameVersion = "1.3.2";
    public const string SwordID = "0100ABF008968000";
    public const string ShieldID = "01008DB008C2C000";

    public const uint TrainerDataOffset = 0x45068F18;
    public const uint TextSpeedOffset = 0x450690A0;
    // Bitmasks within the 32-bit ConfigSave options bitfield at TextSpeedOffset.
    public const uint OptionSendToBoxesAutoMask = 1u << 21; // 0 = Manual, 1 = Automatic
    public const uint OptionGiveNicknamesOffMask = 1u << 26;  // 0 = Give, 1 = Don't give
    public const uint ItemTreasureAddress = 0x45068970;
    public const uint IsConnectedOffset = 0x30C7CCA8;
    // Pointer chains from main to the EventFlag and EventWork libc++ std::unordered_map<ulong, T>.
    public static readonly long[] EventFlagMapPointer = [0x26364F0, 0x1B8, 0x9F0, 0x0];
    public static readonly long[] EventWorkMapPointer = [0x26364F0, 0x1B8, 0xA10, 0x0];
    // 64-bit FNV-1a key for KMaxLairSpeciesID1Noted (top saved Max Lair route).
    public const ulong LairNotedBossSlot1Key = 0x83ED55156F669A35UL;

    // Lair screen detection (MiscScreen is a main offset).
    public const uint LairMiscScreenOffset = 0x2955BA0;
    public const ushort LairBattleIntroScreen = 0x009D;
    public const ushort LairLoadingScreen = 0x02FA;
    public const ushort LairBattleMenuScreen = 0x032E;
    public const ushort LairMovesMenuScreen = 0x0387;
    public const ushort LairCatchScreen = 0x03C9;
    public const ushort LairSummaryScreen = 0x048F;
    public const ushort LairDmaxScreen = 0x0B8B;
    public const ushort LairWaitingForOthersScreen = 0x0CBE;
    public const ushort LairDmaxAnimScreen = 0x0D51;
    public const ushort LairDmaxEndAnimScreen = 0x0D89;
    public const ushort LairCatchAnimScreen = 0x0DEE;
    public const uint LairPartyP1Offset = 0x886B67C8;
    public const uint LairPartyP2Offset = 0x886BC348;
    public const uint LairPartyP3Offset = 0x886B9588;
    public const uint LairPartyP4Offset = 0x886BF108;
    // PP of the current Pokémon's moves, 0xC apart.
    public const uint LairMove1Offset = 0x840A5B10;
    // First rental Pokémon offered on the rental selection screen. Valid once the raid starts.
    public const uint RentalMon1 = 0x83E93070;
    // Pointer chain from main to the Legendary boss of the current adventure.
    public static readonly long[] LairBossPointer = [0x26365B8, 0x68, 0x78, 0x88, 0xD08, 0x950, 0xD0];

    // Pointer chain from main to the ball currently highlighted in the Lair catch menu.
    // The trailing 0 dereferences the last pointer, yielding the address of the ball item ID.
    public static readonly long[] LairBallSelectionPointer = [0x2951270, 0x1D8, 0x818, 0x2B0, 0x2E0, 0x200, 0x0];

    // Pointer chain from main to the ChikaMatching network object (ready flags at +0x6C8, local ready at +0xB0, lobby timer at +0x70/+0xBD0).
    // While the lobby UI scene is active on top of ChikaAdventureScene, the parent hop (+0x60) reaches ChikaAdventureScene.
    public static readonly long[] LairLobbyChikaNetPointer = [0x26365B8, 0x68, 0x78, 0x60, 0x10C0, 0x0];

    // Main-relative offsets.
    public const uint LairRouteMap = 0x2977BA8;
    public const uint LairRewards = 0x2977BC0;
    public const uint LairWait = 0x2566790;
    public const uint LairLobbyStationManager = 0x2982A28;
    public const uint LairLobbyNetPlayerManager = 0x2975C70;

    // Pointer chain from main (LairRewards) to each of the 4 reward Pokémon slots on the final selection screen.
    public static long[] GetLairResultPointer(int slot) => [LairRewards, 0x1B0, 0x68, 0x58 + (0x08 * slot), 0x58, 0x0];

    // 0x40 (Shield) or 0x41 (Sword) while actively in a battle or raid (0 or transient transition values otherwise).
    public const uint InBattleRaidOffsetSW = 0x3F128624;
    public const uint InBattleRaidOffsetSH = 0x3F128626;

    // Pokémon encounter offsets.
    public const uint RaidPokemonOffset = 0x886A95B8;

    public const int BoxFormatSlotSize = 0x158;
    public const int TrainerDataLength = 0x110;

    #region ScreenDetection
    // CurrentScreenOffset can be unreliable for Overworld; this one is 1 on Overworld and 0 otherwise.
    // Varies based on console language which is configured in Hub.
    // Default setting works for English, Dutch, Portuguese, and Russian.
    public const uint OverworldOffset = 0x2F770638;
    public const uint OverworldOffsetFrench = 0x2F770828;
    public const uint OverworldOffsetGerman = 0x2F770908;
    public const uint OverworldOffsetSpanish = 0x2F7707F8;
    public const uint OverworldOffsetItalian = 0x2F7705B8;
    public const uint OverworldOffsetJapanese = 0x2F770798;
    public const uint OverworldOffsetChineseT = 0x2F76F7D8;
    public const uint OverworldOffsetChineseS = 0x2F76F838;
    public const uint OverworldOffsetKorean = 0x2F76FC38;

    // Original screen detection offset.
    public const uint CurrentScreenOffset = 0x6B30FA00;

    // Value goes between either of these; not game or area specific.
    public const uint CurrentScreen_Overworld1 = 0xFFFF5127;
    public const uint CurrentScreen_Overworld2 = 0xFFFFFFFF;
    #endregion

    public static uint GetOverworldOffset(ConsoleLanguageParameter value) => value switch
    {
        ConsoleLanguageParameter.French => OverworldOffsetFrench,
        ConsoleLanguageParameter.German => OverworldOffsetGerman,
        ConsoleLanguageParameter.Spanish => OverworldOffsetSpanish,
        ConsoleLanguageParameter.Italian => OverworldOffsetItalian,
        ConsoleLanguageParameter.Japanese => OverworldOffsetJapanese,
        ConsoleLanguageParameter.ChineseTraditional => OverworldOffsetChineseT,
        ConsoleLanguageParameter.ChineseSimplified => OverworldOffsetChineseS,
        ConsoleLanguageParameter.Korean => OverworldOffsetKorean,
        _ => OverworldOffset,
    };
}
