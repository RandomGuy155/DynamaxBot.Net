using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PKHeX.Core;
using SysBot.Base;
using static SysBot.Base.SwitchButton;
using static SysBot.Pokemon.PokeDataOffsets;

namespace SysBot.Pokemon;

/// <summary>
/// Executor for SW/SH games.
/// </summary>
public abstract class PokeRoutineExecutor8(PokeBotState cfg) : PokeRoutineExecutor<PK8>(cfg)
{
    public override Task<PK8> ReadPokemon(ulong offset, CancellationToken token) => ReadPokemon(offset, BoxFormatSlotSize, token);

    public override async Task<PK8> ReadPokemon(ulong offset, int size, CancellationToken token)
    {
        var data = await Connection.ReadBytesAsync((uint)offset, size, token).ConfigureAwait(false);
        return new PK8(data);
    }

    public override async Task<PK8> ReadPokemonPointer(IEnumerable<long> jumps, int size, CancellationToken token)
    {
        var (valid, offset) = await ValidatePointerAll(jumps, token).ConfigureAwait(false);
        if (!valid)
            return new PK8();
        var data = await SwitchConnection.ReadBytesAbsoluteAsync(offset, size, token).ConfigureAwait(false);
        return new PK8(data);
    }

    public async Task<SAV8SWSH> IdentifyTrainer(CancellationToken token)
    {
        await VerifyBotbaseVersion(token).ConfigureAwait(false);

        string title = await SwitchConnection.GetTitleID(token).ConfigureAwait(false);
        if (title is not (SwordID or ShieldID))
            throw new Exception($"{title} is not a valid SWSH title. Is your mode correct?");

        var gameVersion = await SwitchConnection.GetGameInfo("version", token).ConfigureAwait(false);
        if (!gameVersion.Equals(SWSHGameVersion, StringComparison.Ordinal))
            throw new Exception($"Game version is not supported. Expected version {SWSHGameVersion}, and current game version is {gameVersion}.");

        Log("Grabbing trainer data of host console...");
        var sav = await GetFakeTrainerSAV(token).ConfigureAwait(false);
        InitSaveData(sav);

        if (!IsValidTrainerData())
        {
            await CheckForRAMShiftingApps(token).ConfigureAwait(false);
            throw new Exception("Refer to the SysBot.NET wiki (https://github.com/RandomGuy155/DynamaxBot.Net/wiki/Troubleshooting) for more information.");
        }

        var options = await GetGameOptions(token).ConfigureAwait(false);
        if ((TextSpeedOption)(options & 3) < TextSpeedOption.Fast)
            throw new Exception("Text speed should be set to FAST. Fix this for correct operation.");
        if ((options & OptionSendToBoxesAutoMask) == 0)
            throw new Exception("Send to Boxes should be set to AUTOMATIC. Fix this for correct operation.");
        if ((options & OptionGiveNicknamesOffMask) == 0)
            throw new Exception("Give Nicknames should be set to DON'T GIVE. Fix this for correct operation.");

        return sav;
    }

    public async Task InitializeHardware(IBotStateSettings settings, CancellationToken token)
    {
        Log("Detaching on startup.");
        await DetachController(token).ConfigureAwait(false);
        if (settings.ScreenOff)
        {
            Log("Turning off screen.");
            await SetScreen(ScreenState.Off, token).ConfigureAwait(false);
        }
    }

    public async Task CleanExit(IBotStateSettings settings, CancellationToken token)
    {
        if (settings.ScreenOff)
        {
            Log("Turning on screen.");
            await SetScreen(ScreenState.On, token).ConfigureAwait(false);
        }
        Log("Detaching controllers on routine exit.");
        await DetachController(token).ConfigureAwait(false);
    }

    /// <summary>
    /// Identifies the trainer information and loads the current runtime language.
    /// </summary>
    private async Task<SAV8SWSH> GetFakeTrainerSAV(CancellationToken token)
    {
        var sav = new SAV8SWSH();
        var info = sav.MyStatus;
        var read = await Connection.ReadBytesAsync(TrainerDataOffset, TrainerDataLength, token).ConfigureAwait(false);
        read.CopyTo(info.Data);
        return sav;
    }

    public async Task CloseGame(PokeBotHubConfig config, CancellationToken token)
    {
        var timing = config.Timings;
        await Click(HOME, 2_000 + timing.ExtraTimeReturnHome, token).ConfigureAwait(false);
        await Click(X, 1_000, token).ConfigureAwait(false);
        await Click(A, 5_000 + timing.ExtraTimeCloseGame, token).ConfigureAwait(false);
        Log("Closed out of the game!");
    }

    public async Task StartGame(PokeBotHubConfig config, CancellationToken token)
    {
        var timing = config.Timings;
        await Click(A, 1_000 + timing.ExtraTimeLoadProfile, token).ConfigureAwait(false);
        // Menus here can go in the order: Update Prompt -> Profile -> DLC check -> Unable to use DLC.
        // The user can optionally turn on the setting if they know of a breaking system update incoming.
        if (timing.AvoidSystemUpdate)
        {
            await Click(DUP, 0_600, token).ConfigureAwait(false);
            await Click(A, 1_000 + timing.ExtraTimeLoadProfile, token).ConfigureAwait(false);
        }

        await Click(A, 1_000 + timing.ExtraTimeCheckDLC, token).ConfigureAwait(false);
        // If they have DLC on the system and can't use it, requires an UP + A to start the game.
        // Should be harmless otherwise since they'll be in loading screen.
        await Click(DUP, 0_600, token).ConfigureAwait(false);
        await Click(A, 0_600, token).ConfigureAwait(false);

        Log("Restarting the game!");

        // Switch Logo lag, skip cutscene, game load screen
        await Task.Delay(10_000 + timing.ExtraTimeLoadGame, token).ConfigureAwait(false);

        for (int i = 0; i < 4; i++)
            await Click(A, 1_000, token).ConfigureAwait(false);

        var timer = 60_000;
        while (!await IsOnOverworld(config, token).ConfigureAwait(false) && !await IsInBattle(token).ConfigureAwait(false))
        {
            await Task.Delay(0_200, token).ConfigureAwait(false);
            timer -= 0_250;
            // We haven't made it back to overworld after a minute, so press A every 6 seconds hoping to restart the game.
            // Don't risk it if hub is set to avoid updates.
            if (timer <= 0 && !timing.AvoidSystemUpdate)
            {
                Log("Still not in the game, initiating rescue protocol!");
                while (!await IsOnOverworld(config, token).ConfigureAwait(false) && !await IsInBattle(token).ConfigureAwait(false))
                    await Click(A, 6_000, token).ConfigureAwait(false);
                break;
            }
        }

        Log("Back in the overworld!");
    }

    public async Task<bool> IsInBattle(CancellationToken token)
    {
        var data = await Connection.ReadBytesAsync(Version == GameVersion.SH ? InBattleRaidOffsetSH : InBattleRaidOffsetSW, 1, token).ConfigureAwait(false);
        return data[0] == (Version == GameVersion.SH ? 0x40 : 0x41);
    }

    public async Task<bool> IsOnOverworld(PokeBotHubConfig config, CancellationToken token) => config.ScreenDetection switch
    {
        // Uses CurrentScreenOffset and compares the value to CurrentScreen_Overworld.
        ScreenDetectionMode.Original => BitConverter.ToUInt32(await Connection.ReadBytesAsync(CurrentScreenOffset, 4, token).ConfigureAwait(false), 0) is CurrentScreen_Overworld1 or CurrentScreen_Overworld2,
        // Uses an appropriate OverworldOffset for the console language.
        ScreenDetectionMode.ConsoleLanguageSpecific => (await Connection.ReadBytesAsync(GetOverworldOffset(config.ConsoleLanguage), 1, token).ConfigureAwait(false))[0] == 1,
        _ => false,
    };

    public async Task<uint> GetGameOptions(CancellationToken token)
    {
        var data = await Connection.ReadBytesAsync(TextSpeedOffset, 4, token).ConfigureAwait(false);
        return BitConverter.ToUInt32(data, 0);
    }

    public async Task<TextSpeedOption> GetTextSpeed(CancellationToken token)
    {
        var data = await Connection.ReadBytesAsync(TextSpeedOffset, 1, token).ConfigureAwait(false);
        return (TextSpeedOption)(data[0] & 3);
    }

    public Task<ulong> FindEventWorkAddressAsync(ulong key, CancellationToken token)
        => FindEventMapAddressAsync(EventWorkMapPointer, key, token);

    public Task<ulong> FindEventFlagAddressAsync(ulong key, CancellationToken token)
        => FindEventMapAddressAsync(EventFlagMapPointer, key, token);

    private async Task<ulong> FindEventMapAddressAsync(long[] mapPointer, ulong key, CancellationToken token)
    {
        var (valid, mapAddress) = await ValidatePointerAll(mapPointer, token).ConfigureAwait(false);
        if (!valid || mapAddress < 0x100000)
            return 0;

        var hdr = await SwitchConnection.ReadBytesAbsoluteAsync(mapAddress, 16, token).ConfigureAwait(false);
        if (hdr.Length < 16)
            return 0;

        var buckets = BitConverter.ToUInt64(hdr, 0);
        var bucketCount = BitConverter.ToUInt64(hdr, 8);
        if (buckets < 0x100000 || bucketCount == 0)
            return 0;

        var isPow2 = (bucketCount & (bucketCount - 1)) == 0;
        var bucketIdx = isPow2 ? (key & (bucketCount - 1)) : (key % bucketCount);

        var prevBytes = await SwitchConnection.ReadBytesAbsoluteAsync(buckets + (bucketIdx * 8), 8, token).ConfigureAwait(false);
        if (prevBytes.Length < 8)
            return 0;

        var prevNode = BitConverter.ToUInt64(prevBytes, 0);
        if (prevNode < 0x100000)
            return 0;

        // libc++ std::unordered_map buckets store the node preceding the bucket's first element.
        var nodeBytes = await SwitchConnection.ReadBytesAbsoluteAsync(prevNode, 8, token).ConfigureAwait(false);
        if (nodeBytes.Length < 8)
            return 0;

        var node = BitConverter.ToUInt64(nodeBytes, 0);
        for (var steps = 0; steps < 32 && node >= 0x100000; steps++)
        {
            var entry = await SwitchConnection.ReadBytesAbsoluteAsync(node, 24, token).ConfigureAwait(false);
            if (entry.Length < 24)
                return 0;

            var next = BitConverter.ToUInt64(entry, 0);
            var hash = BitConverter.ToUInt64(entry, 8);
            var nodeKey = BitConverter.ToUInt64(entry, 16);
            if (nodeKey == key)
                return node + 0x18;

            var nodeBucket = isPow2 ? (hash & (bucketCount - 1)) : (hash % bucketCount);
            if (nodeBucket != bucketIdx)
                return 0;

            node = next;
        }

        return 0;
    }

    public async Task<bool> IsGameConnectedToYComm(CancellationToken token)
    {
        var data = await Connection.ReadBytesAsync(IsConnectedOffset, 1, token).ConfigureAwait(false);
        return data is [1];
    }

    private static readonly IReadOnlyDictionary<ulong, int> LairMainPollOffsets = new Dictionary<ulong, int>
    {
        [LairRewards] = 8,
        [LairMiscScreenOffset] = 2,
        [LairRouteMap] = 8,
    };

    public async Task<bool> IsInLairWait(CancellationToken token) => (await SwitchConnection.ReadBytesMainAsync(LairWait, 1, token).ConfigureAwait(false))[0] == 0;

    public async Task<LairLobbyState> ReadLairLobbyState(CancellationToken token)
    {
        var stationIds = new List<ulong>();
        var playerCount = 0;
        ulong localStationId = 0;
        ulong hostStationId = 0;

        var smBytes = await SwitchConnection.ReadBytesMainAsync(LairLobbyStationManager, 8, token).ConfigureAwait(false);
        var smPtr = smBytes.Length >= 8 ? BitConverter.ToUInt64(smBytes, 0) : 0;
        if (smPtr >= 0x100000)
        {
            var idBytes = await SwitchConnection.ReadBytesAbsoluteAsync(smPtr + 0xF0, 16, token).ConfigureAwait(false);
            if (idBytes.Length >= 16)
            {
                localStationId = BitConverter.ToUInt64(idBytes, 0);
                hostStationId = BitConverter.ToUInt64(idBytes, 8);
            }

            var hdr = await SwitchConnection.ReadBytesAbsoluteAsync(smPtr + 0x198, 24, token).ConfigureAwait(false);
            if (hdr.Length >= 24)
            {
                var cur = BitConverter.ToUInt64(hdr, 8);
                playerCount = (int)BitConverter.ToUInt64(hdr, 16);
                if (playerCount > 1)
                {
                    var sentinel = smPtr + 0x198;
                    for (int steps = 0; cur >= 0x100000 && cur != sentinel && steps < 8; steps++)
                    {
                        var node = await SwitchConnection.ReadBytesAbsoluteAsync(cur, 24, token).ConfigureAwait(false);
                        if (node.Length < 24)
                            break;
                        stationIds.Add(BitConverter.ToUInt64(node, 16));
                        cur = BitConverter.ToUInt64(node, 8);
                    }
                }
            }
        }

        var (chikaNet, selfReady, timeRemaining, maxTimer) = await ResolveChikaNetAsync(token).ConfigureAwait(false);
        if (playerCount <= 1)
            return new LairLobbyState(playerCount, stationIds, new Dictionary<ulong, string>(), new Dictionary<ulong, bool>(), selfReady, chikaNet != 0, localStationId, hostStationId, timeRemaining, maxTimer);

        var activeStations = new HashSet<ulong>(stationIds);
        var remotePlayers = new Dictionary<ulong, string>();
        var nmBytes = await SwitchConnection.ReadBytesMainAsync(LairLobbyNetPlayerManager, 8, token).ConfigureAwait(false);
        var nmPtr = nmBytes.Length >= 8 ? BitConverter.ToUInt64(nmBytes, 0) : 0;
        if (nmPtr >= 0x100000)
        {
            const int slotSize = 0x38;
            const int maxSlots = 8;
            var block = await SwitchConnection.ReadBytesAbsoluteAsync(nmPtr + 0x140, maxSlots * slotSize, token).ConfigureAwait(false);
            if (block.Length >= maxSlots * slotSize)
            {
                for (int i = 0; i < maxSlots; i++)
                {
                    var off = i * slotSize;
                    if (block[off] == 0)
                        continue;

                    var netPlayerPtr = BitConverter.ToUInt64(block, off + 0x10);
                    var stationId = BitConverter.ToUInt64(block, off + 0x30);
                    if (netPlayerPtr < 0x100000 || (activeStations.Count > 0 && !activeStations.Contains(stationId)))
                        continue;

                    var rawName = await SwitchConnection.ReadBytesAbsoluteAsync(netPlayerPtr + 0x110, 26, token).ConfigureAwait(false);
                    var name = DecodeUtf16Z(rawName);
                    if (!string.IsNullOrWhiteSpace(name))
                        remotePlayers[stationId] = name;
                }
            }
        }

        var readyByStation = new Dictionary<ulong, bool>();
        if (chikaNet != 0)
        {
            var vpBytes = await SwitchConnection.ReadBytesAbsoluteAsync(chikaNet + 0x6C8, 8, token).ConfigureAwait(false);
            var vecPtr = vpBytes.Length >= 8 ? BitConverter.ToUInt64(vpBytes, 0) : 0;
            if (vecPtr >= 0x100000)
            {
                var vecHdr = await SwitchConnection.ReadBytesAbsoluteAsync(vecPtr, 16, token).ConfigureAwait(false);
                if (vecHdr.Length >= 16)
                {
                    var begin = BitConverter.ToUInt64(vecHdr, 0);
                    var end = BitConverter.ToUInt64(vecHdr, 8);
                    var byteLen = end > begin ? end - begin : 0;
                    if (begin >= 0x100000 && byteLen is >= 16 and <= 256)
                    {
                        var buf = await SwitchConnection.ReadBytesAbsoluteAsync(begin, (int)byteLen, token).ConfigureAwait(false);
                        for (int off = 0; off + 16 <= buf.Length; off += 16)
                        {
                            var sid = BitConverter.ToUInt64(buf, off);
                            var rdy = BitConverter.ToUInt32(buf, off + 8);
                            readyByStation[sid] = rdy != 0;
                        }
                    }
                }
            }
        }

        return new LairLobbyState(playerCount, stationIds, remotePlayers, readyByStation, selfReady, chikaNet != 0, localStationId, hostStationId, timeRemaining, maxTimer);
    }

    private async Task<(ulong ChikaNet, bool SelfReady, int TimeRemaining, int MaxTimer)> ResolveChikaNetAsync(CancellationToken token)
    {
        var (valid, addr) = await ValidatePointerAll(LairLobbyChikaNetPointer, token).ConfigureAwait(false);
        if (!valid || addr < 0x100000)
            return (0, false, -1, 0);

        var maxTimerBytes = await SwitchConnection.ReadBytesAbsoluteAsync(addr + 0xBD0, 4, token).ConfigureAwait(false);
        var timerBytes = await SwitchConnection.ReadBytesAbsoluteAsync(addr + 0x70, 4, token).ConfigureAwait(false);
        var selfRdyBytes = await SwitchConnection.ReadBytesAbsoluteAsync(addr + 0xB0, 4, token).ConfigureAwait(false);
        if (maxTimerBytes.Length < 4 || timerBytes.Length < 4 || selfRdyBytes.Length < 4)
            return (0, false, -1, 0);

        var maxTimer = BitConverter.ToUInt32(maxTimerBytes, 0);
        var timer = BitConverter.ToUInt32(timerBytes, 0);
        var selfRdy = BitConverter.ToUInt32(selfRdyBytes, 0);
        return maxTimer is >= 30 and <= 300 && timer <= maxTimer && selfRdy <= 1
            ? (addr, selfRdy != 0, (int)timer, (int)maxTimer)
            : (0, false, -1, 0);
    }

    private static string DecodeUtf16Z(byte[] raw)
    {
        if (raw.Length < 2)
            return string.Empty;
        var decoded = Encoding.Unicode.GetString(raw);
        var nul = decoded.IndexOf('\0');
        return nul >= 0 ? decoded[..nul] : decoded;
    }

    public async Task<bool> IsOnLairRouteMap(CancellationToken token)
    {
        var data = await SwitchConnection.ReadBytesMainAsync(LairRouteMap, 8, token).ConfigureAwait(false);
        return data.Length >= 8 && BitConverter.ToUInt64(data, 0) != 0;
    }

    public async Task<bool> IsInLairEndList(CancellationToken token)
    {
        var data = await SwitchConnection.ReadBytesMainAsync(LairRewards, 8, token).ConfigureAwait(false);
        return data.Length >= 8 && BitConverter.ToUInt64(data, 0) != 0;
    }

    public async Task<ushort> GetLairMiscScreen(CancellationToken token)
    {
        var data = await SwitchConnection.ReadBytesMainAsync(LairMiscScreenOffset, 2, token).ConfigureAwait(false);
        return data.Length >= 2 ? BitConverter.ToUInt16(data, 0) : (ushort)0;
    }

    public async Task<bool> IsLairMiscScreen(ushort value, CancellationToken token) => await GetLairMiscScreen(token).ConfigureAwait(false) == value;

    public async Task<(bool InEndList, ushort MiscScreen, bool OnRouteMap)> ReadLairMainState(CancellationToken token)
    {
        var data = await SwitchConnection.ReadBytesMainMultiAsync(LairMainPollOffsets, token).ConfigureAwait(false);
        if (data.Length >= 18)
            return (BitConverter.ToUInt64(data, 0) != 0, BitConverter.ToUInt16(data, 8), BitConverter.ToUInt64(data, 10) != 0);

        var inEndList = await IsInLairEndList(token).ConfigureAwait(false);
        var miscScreen = await GetLairMiscScreen(token).ConfigureAwait(false);
        var onRouteMap = await IsOnLairRouteMap(token).ConfigureAwait(false);
        return (inEndList, miscScreen, onRouteMap);
    }
}

public readonly record struct LairLobbyState(
    int PlayerCount,
    IReadOnlyList<ulong> StationIds,
    IReadOnlyDictionary<ulong, string> RemotePlayers,
    IReadOnlyDictionary<ulong, bool> ReadyByStation,
    bool SelfReady,
    bool ChikaNetValid,
    ulong LocalStationId = 0,
    ulong HostStationId = 0,
    int TimeRemaining = -1,
    int MaxTimer = 0)
{
    public bool IsHost => LocalStationId == 0 || HostStationId == 0 || LocalStationId == HostStationId;
    public bool HasValidTimer => ChikaNetValid && MaxTimer > 0 && TimeRemaining >= 0;
    public int ElapsedSeconds => HasValidTimer ? Math.Max(0, MaxTimer - TimeRemaining) : -1;

    public bool AllGuestsReady
    {
        get
        {
            if (!ChikaNetValid || PlayerCount < 2 || RemotePlayers.Count != PlayerCount - 1)
                return false;

            foreach (var stationId in RemotePlayers.Keys)
            {
                if (!ReadyByStation.TryGetValue(stationId, out var ready) || !ready)
                    return false;
            }
            return true;
        }
    }
}
