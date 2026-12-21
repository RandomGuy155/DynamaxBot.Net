using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PKHeX.Core;
using SysBot.Base;
using static SysBot.Base.SwitchButton;
using static SysBot.Base.SwitchStick;
using static SysBot.Pokemon.PokeDataOffsets;

namespace SysBot.Pokemon;

public sealed class DynamaxAdventureBot(PokeBotState cfg, PokeRaidHub<PK8> hub) : PokeRoutineExecutor8(cfg)
{
    private static readonly LairSpecies[] RandomBosses = [.. Enum.GetValues<LairSpecies>().Where(x => x != LairSpecies.None)];
    private static readonly byte[] ZeroByte = [0];
    private static readonly uint[] PartnerPartyOffsets = [LairPartyP2Offset, LairPartyP3Offset, LairPartyP4Offset];

    // 64-bit FNV-1a EventFlag keys for each Max Lair boss's caught flag (from SW/SH 1.3.2).
    private static readonly IReadOnlyDictionary<LairSpecies, ulong> LairCaughtFlagKeys = new Dictionary<LairSpecies, ulong>
    {
        [LairSpecies.Zapdos] = 0xDCA344BDF75E5635UL,
        [LairSpecies.Moltres] = 0xDCA341BDF75E511CUL,
        [LairSpecies.Articuno] = 0xDCA342BDF75E52CFUL,
        [LairSpecies.Mewtwo] = 0xDCA33FBDF75E4DB6UL,
        [LairSpecies.Suicune] = 0xDCA340BDF75E4F69UL,
        [LairSpecies.Entei] = 0xDCA33DBDF75E4A50UL,
        [LairSpecies.Raikou] = 0xDCA33EBDF75E4C03UL,
        [LairSpecies.Lugia] = 0xDCA34BBDF75E621AUL,
        [LairSpecies.HoOh] = 0xDCA34CBDF75E63CDUL,
        [LairSpecies.Latias] = 0xDCA649BDF760948BUL,
        [LairSpecies.Latios] = 0xDCA648BDF76092D8UL,
        [LairSpecies.Groudon] = 0xDCA64BBDF76097F1UL,
        [LairSpecies.Kyogre] = 0xDCA64ABDF760963EUL,
        [LairSpecies.Rayquaza] = 0xDCA64DBDF7609B57UL,
        [LairSpecies.Uxie] = 0xDCA64CBDF76099A4UL,
        [LairSpecies.Azelf] = 0xDCA64FBDF7609EBDUL,
        [LairSpecies.Mesprit] = 0xDCA64EBDF7609D0AUL,
        [LairSpecies.Dialga] = 0xDCA641BDF76086F3UL,
        [LairSpecies.Palkia] = 0xDCA640BDF7608540UL,
        [LairSpecies.Giratina] = 0xDC9C37BDF7582170UL,
        [LairSpecies.Heatran] = 0xDC9C38BDF7582323UL,
        [LairSpecies.Cresselia] = 0xDC9C39BDF75824D6UL,
        [LairSpecies.Tornadus] = 0xDC9C3ABDF7582689UL,
        [LairSpecies.Thundurus] = 0xDC9C3BBDF758283CUL,
        [LairSpecies.Landorus] = 0xDC9C3CBDF75829EFUL,
        [LairSpecies.Reshiram] = 0xDC9C3DBDF7582BA2UL,
        [LairSpecies.Zekrom] = 0xDC9C3EBDF7582D55UL,
        [LairSpecies.Kyurem] = 0xDC9C3FBDF7582F08UL,
        [LairSpecies.Xerneas] = 0xDC9C40BDF75830BBUL,
        [LairSpecies.Yveltal] = 0xDC9FBDBDF75B3AF9UL,
        [LairSpecies.Zygarde] = 0xDC9FBCBDF75B3946UL,
        [LairSpecies.TapuKoko] = 0xDC9FBBBDF75B3793UL,
        [LairSpecies.TapuLele] = 0xDC9FBABDF75B35E0UL,
        [LairSpecies.TapuBulu] = 0xDC9FC1BDF75B41C5UL,
        [LairSpecies.TapuFini] = 0xDC9FC0BDF75B4012UL,
        [LairSpecies.Solgaleo] = 0xDC9FBFBDF75B3E5FUL,
        [LairSpecies.Lunala] = 0xDC9FBEBDF75B3CACUL,
        [LairSpecies.Necrozma] = 0xDC9FC5BDF75B4891UL,
        [LairSpecies.Nihilego] = 0xDC9FC4BDF75B46DEUL,
        [LairSpecies.Buzzwole] = 0xDCB0BBBDF769AAC6UL,
        [LairSpecies.Pheromosa] = 0xDCB0BCBDF769AC79UL,
        [LairSpecies.Xurkitree] = 0xDCB0B9BDF769A760UL,
        [LairSpecies.Kartana] = 0xDCB0BABDF769A913UL,
        [LairSpecies.Celesteela] = 0xDCB0BFBDF769B192UL,
        [LairSpecies.Guzzlord] = 0xDCB0C0BDF769B345UL,
        [LairSpecies.Blacephalon] = 0xDCB0BEBDF769AFDFUL,
        [LairSpecies.Stakataka] = 0xDCB0C3BDF769B85EUL,
    };

    private readonly PokeRaidHub<PK8> Hub = hub;
    private readonly LairMoveData lairMoves = new();

    private string BotKey => string.IsNullOrWhiteSpace(Connection.Label) ? Connection.Name : Connection.Label;

    private string hostName = string.Empty;
    private string raidCode = string.Empty;
    private ulong speciesSelectorAddress;
    private readonly Dictionary<LairSpecies, ulong> caughtFlagAddresses = [];

    // Cursor position in the move menu, remaining Dynamax turns, the move that could not be used
    // last turn and the lead's encryption constant, all tracked per battle.
    private int moveCursor;
    private int dmaxTurnsLeft;
    private int stuckMove = -1;
    private uint lastPlayerEc;
    private PK8? lairBoss;
    private LairSpecies currentIdleBoss = LairSpecies.None;
    private LairSpecies lastConfiguredStartingBoss = LairSpecies.None;
    private bool usedConfiguredStartingBoss;

    public override async Task MainLoop(CancellationToken token)
    {
        var trainer = await IdentifyTrainer(token).ConfigureAwait(false);
        hostName = trainer.OT;

        try
        {
            await InitializeHardware(Hub.Config.DynamaxAdventure, token).ConfigureAwait(false);
            Log("Starting main Max Lair Online loop.");
            Config.IterateNextRoutine();

            await ResetStick(token).ConfigureAwait(false);
            await OnlineLairLoop(token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Log($"Error in {nameof(DynamaxAdventureBot)}: {e.Message}");
        }

        Log($"Ending {nameof(DynamaxAdventureBot)} loop.");
        await HardStop().ConfigureAwait(false);
    }

    private Task ResetStick(CancellationToken token) => SetStick(LEFT, 0, 0, 0_500, token);

    private async Task<ulong> ResolveLairBossSlotAddressAsync(CancellationToken token)
    {
        if (speciesSelectorAddress >= 0x100000)
        {
            var keyBytes = await SwitchConnection.ReadBytesAbsoluteAsync(speciesSelectorAddress - 0x08, 8, token).ConfigureAwait(false);
            if (keyBytes.Length >= 8 && BitConverter.ToUInt64(keyBytes, 0) == LairNotedBossSlot1Key)
                return speciesSelectorAddress;

            speciesSelectorAddress = 0;
        }

        var addr = await FindEventWorkAddressAsync(LairNotedBossSlot1Key, token).ConfigureAwait(false);
        if (addr >= 0x100000)
        {
            var raw = await SwitchConnection.ReadBytesAbsoluteAsync(addr, 4, token).ConfigureAwait(false);
            var current = raw.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(raw) : 0;
            Log($"Resolved Max Lair Slot 1 boss address at 0x{addr:X} (current: {(LairSpecies)current}).");
            speciesSelectorAddress = addr;
            return addr;
        }

        return 0;
    }

    private async Task OnlineLairLoop(CancellationToken token)
    {
        var queues = Hub.Queues;
        queues.SetBotOnline(BotKey, true);
        queues.SetBotPhase(BotKey, MaxLairBotPhase.Idle);
        currentIdleBoss = LairSpecies.None;
        lastConfiguredStartingBoss = LairSpecies.None;
        usedConfiguredStartingBoss = false;

        try
        {
            await ResolveLairBossSlotAddressAsync(token).ConfigureAwait(false);

            var loggedIdle = false;
            while (!token.IsCancellationRequested)
            {
                if (Config.NextRoutineType == PokeRoutineType.Idle)
                {
                    Config.IterateNextRoutine();
                    queues.SetBotOnline(BotKey, false);
                    Log("Bot is idle. Waiting to resume...");
                    while (!token.IsCancellationRequested && Config.NextRoutineType == PokeRoutineType.Idle)
                        await Task.Delay(1_000, token).ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                        break;
                    Config.IterateNextRoutine();
                    queues.SetBotOnline(BotKey, true);
                    Log("Bot resumed.");
                    continue;
                }

                // A raid may already be running (for example we got pulled into another lobby). Finish it instead of hosting on top of it.
                if (await IsRaidRunning(token).ConfigureAwait(false))
                {
                    Log("A raid is already running. Playing it out before hosting another lobby.");
                    await PlayOnlineRaid(LairSpecies.None, isRandomRaid: true, canReopenOpen: false, null, token).ConfigureAwait(false);
                    continue;
                }

                if (queues.TryDequeue(BotKey, out var nextRaid) && nextRaid != null)
                {
                    loggedIdle = false;
                    Log($"Processing raid request from {nextRaid.UserName}: {nextRaid.RequestedSpecies}.");
                    try
                    {
                        await ExecuteOnlineRaid(nextRaid.RequestedSpecies, useCode: true, isRandomRaid: false, canReopenOpen: false, nextRaid, token).ConfigureAwait(false);
                    }
                    finally
                    {
                        queues.ClearActiveRaid(BotKey);
                    }
                }
                else
                {
                    var settings = Hub.Config.DynamaxAdventure;
                    var idleBoss = SelectIdleBoss(out var isConfiguredStartingBoss);
                    if (!loggedIdle)
                    {
                        Log(settings.KeepHostingBoss
                            ? $"No requests queued. Keep-hosting {idleBoss} lobbies until a request comes in..."
                            : "No requests queued. Running idle boss lobbies until a request comes in...");
                        loggedIdle = true;
                    }

                    var mode = settings.LobbyMode;
                    var useCode = mode is LairLobbyMode.RaidAlwaysCoded or LairLobbyMode.RemakeOpen;
                    var canReopenOpen = mode == LairLobbyMode.RemakeOpen;
                    var bossType = isConfiguredStartingBoss
                        ? "starting boss"
                        : settings.KeepHostingBoss ? "hosted boss" : "random boss";
                    Log(useCode
                        ? $"Starting coded lobby with {bossType}: {idleBoss}."
                        : $"Starting open lobby (no code) with {bossType}: {idleBoss}.");
                    await ExecuteOnlineRaid(idleBoss, useCode, isRandomRaid: true, canReopenOpen, null, token).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            queues.SetBotOnline(BotKey, false);
        }
    }

    private LairSpecies SelectIdleBoss(out bool isConfiguredStartingBoss)
    {
        var settings = Hub.Config.DynamaxAdventure;
        var configured = Enum.IsDefined(settings.StartingBoss) ? settings.StartingBoss : LairSpecies.None;
        if (configured != lastConfiguredStartingBoss)
        {
            lastConfiguredStartingBoss = configured;
            usedConfiguredStartingBoss = false;
            currentIdleBoss = LairSpecies.None;
        }

        if (settings.KeepHostingBoss)
        {
            if (configured != LairSpecies.None)
            {
                currentIdleBoss = configured;
                isConfiguredStartingBoss = true;
                return currentIdleBoss;
            }

            if (currentIdleBoss == LairSpecies.None)
                currentIdleBoss = RandomBosses[Random.Shared.Next(RandomBosses.Length)];

            isConfiguredStartingBoss = false;
            return currentIdleBoss;
        }

        currentIdleBoss = LairSpecies.None;
        if (configured != LairSpecies.None && !usedConfiguredStartingBoss)
        {
            usedConfiguredStartingBoss = true;
            isConfiguredStartingBoss = true;
            return configured;
        }

        isConfiguredStartingBoss = false;
        return RandomBosses[Random.Shared.Next(RandomBosses.Length)];
    }

    private async Task<ulong> ResolveCaughtFlagAddressAsync(LairSpecies species, ulong key, CancellationToken token)
    {
        if (caughtFlagAddresses.TryGetValue(species, out var cached) && cached >= 0x100000)
        {
            var keyBytes = await SwitchConnection.ReadBytesAbsoluteAsync(cached - 0x08, 8, token).ConfigureAwait(false);
            if (keyBytes.Length >= 8 && BitConverter.ToUInt64(keyBytes, 0) == key)
                return cached;

            caughtFlagAddresses.Remove(species);
        }

        var addr = await FindEventFlagAddressAsync(key, token).ConfigureAwait(false);
        if (addr >= 0x100000)
        {
            caughtFlagAddresses[species] = addr;
            return addr;
        }

        return 0;
    }

    // Clears the caught flag of the boss being hunted. With no specific boss (None), every set flag is cleared.
    private async Task ResetLegendaryCaughtFlags(LairSpecies boss, CancellationToken token)
    {
        try
        {
            var reset = 0;
            if (boss != LairSpecies.None)
            {
                if (LairCaughtFlagKeys.TryGetValue(boss, out var singleKey))
                {
                    var addr = await ResolveCaughtFlagAddressAsync(boss, singleKey, token).ConfigureAwait(false);
                    if (addr != 0)
                    {
                        var flag = await SwitchConnection.ReadBytesAbsoluteAsync(addr, 1, token).ConfigureAwait(false);
                        if (flag.Length > 0 && flag[0] != 0)
                        {
                            await SwitchConnection.WriteBytesAbsoluteAsync(ZeroByte, addr, token).ConfigureAwait(false);
                            reset++;
                        }
                    }
                }
            }
            else
            {
                foreach (var (species, key) in LairCaughtFlagKeys)
                {
                    var addr = await ResolveCaughtFlagAddressAsync(species, key, token).ConfigureAwait(false);
                    if (addr == 0)
                        continue;

                    var flag = await SwitchConnection.ReadBytesAbsoluteAsync(addr, 1, token).ConfigureAwait(false);
                    if (flag.Length == 0 || flag[0] == 0)
                        continue;

                    await SwitchConnection.WriteBytesAbsoluteAsync(ZeroByte, addr, token).ConfigureAwait(false);
                    reset++;
                }
            }

            if (reset > 0)
                Log(boss == LairSpecies.None ? $"Reset {reset} Legendary caught flag(s)." : $"Reset caught flag for {boss}.");
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Log($"Error resetting Legendary caught flags: {ex.Message}");
        }
    }

    private async Task RestartGameAfterTimeout(CancellationToken token)
    {
        await CloseGame(Hub.Config, token).ConfigureAwait(false);
        await StartGame(Hub.Config, token).ConfigureAwait(false);
        speciesSelectorAddress = 0;
        caughtFlagAddresses.Clear();
        Log("Game restarted. Going back to hosting raids.");
    }

    // Reads the first rental slot once. Returns null when it doesn't hold a valid Pokémon.
    private async Task<PK8?> ReadRentalOnce(CancellationToken token)
    {
        var data = await Connection.ReadBytesAsync(RentalMon1, BoxFormatSlotSize, token).ConfigureAwait(false);
        var pk = new PK8(data);
        return pk.Species != 0 && pk.ChecksumValid ? pk : null;
    }

    // True when the game is clearly past the lobby: in a battle, on the reward screen, or at a catch prompt.
    private async Task<bool> IsRaidRunning(CancellationToken token)
    {
        if (await IsInBattle(token).ConfigureAwait(false))
            return true;
        if (await IsInLairEndList(token).ConfigureAwait(false))
            return true;

        return await IsLairMiscScreen(LairCatchScreen, token).ConfigureAwait(false);
    }

    private async Task<bool> WaitForOverworld(int timeoutMs, CancellationToken token)
    {
        for (var waited = 0; waited < timeoutMs; waited += 500)
        {
            if (await IsOnOverworld(Hub.Config, token).ConfigureAwait(false))
                return true;
            await Task.Delay(500, token).ConfigureAwait(false);
        }
        return false;
    }

    private async Task NotifyRequester(MaxLairRaidRequest? request, string message)
    {
        if (request == null || request.UserId == 0)
            return;

        var sent = await Hub.Queues.NotifyUserAsync(request.UserId, message).ConfigureAwait(false);
        if (!sent)
            Log($"Could not DM {request.UserName} (DMs closed or Discord not connected).");
    }

    private async Task ExecuteOnlineRaid(LairSpecies requestedSpecies, bool useCode, bool isRandomRaid, bool canReopenOpen, MaxLairRaidRequest? request, CancellationToken token)
    {
        try
        {
            await ExecuteOnlineRaidCore(requestedSpecies, useCode, isRandomRaid, canReopenOpen, request, token).ConfigureAwait(false);
        }
        finally
        {
            Hub.Queues.SetBotPhase(BotKey, MaxLairBotPhase.Idle);
        }
    }

    private async Task ExecuteOnlineRaidCore(LairSpecies requestedSpecies, bool useCode, bool isRandomRaid, bool canReopenOpen, MaxLairRaidRequest? request, CancellationToken token)
    {
        var bossDisplay = requestedSpecies == LairSpecies.None ? "Any" : requestedSpecies.ToString();
        if (request != null)
        {
            if (!TryCleanRaidCode(request.RequestedCode, out var assignedCode))
            {
                assignedCode = Hub.Queues.GetRandomRaidCodeString();
                request.RequestedCode = assignedCode;
            }
            await NotifyRequester(request, $"Initializing Adventure (**{bossDisplay}**). Please be ready. Your code is **{RaidQueueInfo.FormatRaidCode(assignedCode)}**.").ConfigureAwait(false);
        }

        await ConnectToInternet(token).ConfigureAwait(false);
        await InjectRaidItems(token).ConfigureAwait(false);

        if (Hub.Config.DynamaxAdventure.ResetLegendaryCaughtFlag)
            await ResetLegendaryCaughtFlags(requestedSpecies, token).ConfigureAwait(false);

        await ReturnToOverworld(token).ConfigureAwait(false);

        if (requestedSpecies != LairSpecies.None)
        {
            try
            {
                var slotAddr = await ResolveLairBossSlotAddressAsync(token).ConfigureAwait(false);
                if (slotAddr != 0)
                {
                    var wantedPath = BitConverter.GetBytes((uint)requestedSpecies);
                    await SwitchConnection.WriteBytesAbsoluteAsync(wantedPath, slotAddr, token).ConfigureAwait(false);
                    Log($"Set raid boss to {requestedSpecies}.");
                    await Task.Delay(1_000, token).ConfigureAwait(false);
                }
                else
                {
                    Log($"Could not resolve Max Lair Slot 1 boss address; skipping boss override for {requestedSpecies}.");
                }
            }
            catch (Exception ex)
            {
                Log($"Error setting boss {requestedSpecies}: {ex.Message}");
            }
        }

        Log("Entering Max Lair lobby...");
        var reachedLobby = false;
        for (var i = 0; i < 40 && !token.IsCancellationRequested; i++)
        {
            if (await IsInLairWait(token).ConfigureAwait(false))
            {
                reachedLobby = true;
                break;
            }
            await Click(A, 0_500, token).ConfigureAwait(false);
        }

        if (!reachedLobby)
        {
            Log("Could not reach the Max Lair lobby menu; returning to overworld.");
            if (!isRandomRaid && request != null)
                await NotifyRequester(request, $"Oops! Something happened. Adventure canceled: Could not open the lobby for **{bossDisplay}**.").ConfigureAwait(false);
            await ReturnToOverworld(token).ConfigureAwait(false);
            return;
        }

        Hub.Queues.SetBotPhase(BotKey, isRandomRaid ? MaxLairBotPhase.LobbyIdle : MaxLairBotPhase.LobbyRequested);
        await Task.Delay(2_000, token).ConfigureAwait(false);

        // At this point, we're at the Invite Others menu (Invite Others / Don't Invite Others / Quit).
        // "Invite Others" is already highlighted; for coded raids we press + before confirming.
        if (!useCode)
        {
            raidCode = string.Empty;
            Log("Opening lobby with no code...");
            await Click(A, 1_000, token).ConfigureAwait(false);
            await Task.Delay(3_000, token).ConfigureAwait(false);
        }
        else
        {
            raidCode = GetRaidCode(request);
            Log($"Opening lobby with code {raidCode}...");

            await Click(PLUS, 1_500, token).ConfigureAwait(false);
            await Task.Delay(2_000, token).ConfigureAwait(false);

            foreach (var digit in raidCode)
                await TypeDigit(digit - '0', token).ConfigureAwait(false);

            await Task.Delay(800, token).ConfigureAwait(false);
            await Click(PLUS, 1_000, token).ConfigureAwait(false);
            await Task.Delay(1_000, token).ConfigureAwait(false);

            await Click(A, 1_000, token).ConfigureAwait(false);
            await Task.Delay(1_000, token).ConfigureAwait(false);

            await Click(A, 1_000, token).ConfigureAwait(false);
            await Task.Delay(3_000, token).ConfigureAwait(false);
        }

        var lobbyScreenshot = await CaptureScreenshotAsync(token).ConfigureAwait(false);

        await Hub.Queues.LogRaidToDiscordAsync(BotKey, requestedSpecies.ToString(), raidCode, lobbyScreenshot, hostName, request?.UserName).ConfigureAwait(false);

        if (!isRandomRaid)
        {
            var trainer = string.IsNullOrEmpty(request?.UserName) ? string.Empty : $", {request.UserName}";
            var ign = string.IsNullOrEmpty(hostName) ? string.Empty : $" My IGN is **{hostName}**.";
            await NotifyRequester(request, $"I'm waiting for you{trainer}! Your code is **{RaidQueueInfo.FormatRaidCode(raidCode)}**.{ign}").ConfigureAwait(false);
        }

        // Wait in the lobby using the live in-game countdown timer (with stopwatch fallback if ChikaNet is unavailable),
        // tracking joins/leaves/ready states, updating the Discord embed, and handling guest mode or host early-leave/early-start.
        Log(isRandomRaid
            ? (useCode ? $"Waiting in coded lobby ({raidCode})..." : "Waiting in open lobby for players...")
            : $"Waiting for {request?.UserName ?? "player"} to join lobby ({raidCode})...");
        var baselineRental = await ReadRentalOnce(token).ConfigureAwait(false);
        var raidStarted = false;
        var lobbyWaitSeconds = Hub.Config.DynamaxAdventure.LobbyWaitSeconds;
        var lobbyStopwatch = Stopwatch.StartNew();
        var knownGuests = new Dictionary<ulong, string>();
        var readyGuests = new HashSet<ulong>();
        var consecutiveEmptyChecks = 0;
        var consecutiveAllReadyChecks = 0;
        var loggedGuestMode = false;
        var lastSelfReady = false;
        var lastEffectiveHost = hostName;
        var hostStartAttempts = 0;
        var sawPositiveTimer = false;
        int? lastKnownTimer = null;
        DateTimeOffset lastTimerSeenUtc = default;
        DateTimeOffset? lastEarlyStartAttempt = null;
        while (lobbyStopwatch.Elapsed.TotalSeconds < 210 && !token.IsCancellationRequested)
        {
            var rentalNow = await ReadRentalOnce(token).ConfigureAwait(false);
            var newRental = rentalNow != null && (baselineRental == null || rentalNow.EncryptionConstant != baselineRental.EncryptionConstant);
            if (newRental || await IsRaidRunning(token).ConfigureAwait(false))
            {
                raidStarted = true;
                break;
            }

            if (isRandomRaid && Hub.Queues.QueueCount > 0)
            {
                Log("Raid request received. Closing random lobby.");
                if (await ExitLobbyToOverworld(baselineRental, token).ConfigureAwait(false))
                    return;

                raidStarted = true;
                break;
            }

            var lobbyState = await ReadLairLobbyState(token).ConfigureAwait(false);
            if (lobbyState.HasValidTimer)
            {
                if (lobbyState.TimeRemaining > 3)
                    sawPositiveTimer = true;
                lastKnownTimer = lobbyState.TimeRemaining;
                lastTimerSeenUtc = DateTimeOffset.UtcNow;
            }
            var lobbyDisplayChanged = false;

            // Track player joins, leaves, and ready-up changes for logging and live lobby embed updates.
            foreach (var (sid, name) in lobbyState.RemotePlayers)
            {
                if (!knownGuests.ContainsKey(sid))
                {
                    knownGuests[sid] = name;
                    lobbyDisplayChanged = true;
                    if (lobbyState.IsHost || sid != lobbyState.HostStationId)
                        Log($"Player joined lobby: {name} ({lobbyState.PlayerCount}/4).");
                }
            }

            foreach (var sid in knownGuests.Keys.ToList())
            {
                if (!lobbyState.StationIds.Contains(sid))
                {
                    var leftName = knownGuests[sid];
                    knownGuests.Remove(sid);
                    readyGuests.Remove(sid);
                    lobbyDisplayChanged = true;
                    Log($"Player left lobby: {leftName} ({lobbyState.PlayerCount}/4).");
                }
            }

            if (lobbyState.ChikaNetValid && knownGuests.Count > 0)
            {
                var totalGuests = Math.Max(knownGuests.Count, lobbyState.PlayerCount - 1);
                var currentReadyCount = knownGuests.Keys.Count(sid => lobbyState.ReadyByStation.TryGetValue(sid, out var r) && r);
                foreach (var (sid, name) in knownGuests)
                {
                    var isReady = lobbyState.ReadyByStation.TryGetValue(sid, out var r) && r;
                    if (isReady && readyGuests.Add(sid))
                    {
                        lobbyDisplayChanged = true;
                        Log($"{name} is ready ({currentReadyCount}/{totalGuests}).");
                    }
                    else if (!isReady && readyGuests.Remove(sid))
                    {
                        lobbyDisplayChanged = true;
                        Log($"{name} is no longer ready ({currentReadyCount}/{totalGuests}).");
                    }
                }
            }

            var isHost = lobbyState.IsHost;
            var effectiveHost = !isHost && lobbyState.HostStationId != 0 && knownGuests.TryGetValue(lobbyState.HostStationId, out var actualHost)
                ? actualHost
                : hostName;

            if (isRandomRaid && !isHost && Hub.Config.DynamaxAdventure.LeaveGuestLobbies)
            {
                var guestTarget = !string.Equals(effectiveHost, hostName, StringComparison.Ordinal) ? $"{effectiveHost}'s" : "another player's";
                Log($"Joined {guestTarget} lobby as a guest ({lobbyState.PlayerCount}/4). Leaving lobby (LeaveGuestLobbies enabled).");
                if (await ExitLobbyToOverworld(baselineRental, token).ConfigureAwait(false))
                    return;

                raidStarted = true;
                break;
            }

            if (!isHost && !loggedGuestMode && !string.Equals(effectiveHost, hostName, StringComparison.Ordinal))
            {
                loggedGuestMode = true;
                Log($"Joined {effectiveHost}'s lobby as a guest ({lobbyState.PlayerCount}/4).");
            }

            if (!string.Equals(effectiveHost, lastEffectiveHost, StringComparison.Ordinal))
            {
                lastEffectiveHost = effectiveHost;
                lobbyDisplayChanged = true;
            }

            if (!isHost && lobbyState.ChikaNetValid && lobbyState.SelfReady != lastSelfReady)
            {
                lastSelfReady = lobbyState.SelfReady;
                lobbyDisplayChanged = true;
            }

            if (lobbyDisplayChanged)
            {
                var orderedStations = new List<ulong>(lobbyState.StationIds);
                foreach (var sid in knownGuests.Keys)
                {
                    if (!orderedStations.Contains(sid))
                        orderedStations.Add(sid);
                }

                var isGuestDisplay = !isHost && !string.Equals(effectiveHost, hostName, StringComparison.Ordinal);
                var excludedStation = isGuestDisplay ? lobbyState.HostStationId : lobbyState.LocalStationId;
                var joinedDisplay = new List<string>();
                var addedSelf = false;
                var checkMark = string.IsNullOrEmpty(Hub.Config.DynamaxAdventure.CustomCheckMark) ? "✅" : Hub.Config.DynamaxAdventure.CustomCheckMark;
                foreach (var sid in orderedStations)
                {
                    if (sid != 0 && sid == excludedStation)
                        continue;

                    if (isGuestDisplay && lobbyState.LocalStationId != 0 && sid == lobbyState.LocalStationId)
                    {
                        joinedDisplay.Add(lobbyState.SelfReady ? $"{checkMark} {hostName}" : hostName);
                        addedSelf = true;
                    }
                    else if (knownGuests.TryGetValue(sid, out var guestName))
                    {
                        joinedDisplay.Add(readyGuests.Contains(sid) ? $"{checkMark} {guestName}" : guestName);
                    }
                }

                if (isGuestDisplay && !addedSelf)
                    joinedDisplay.Add(lobbyState.SelfReady ? $"{checkMark} {hostName}" : hostName);

                var joinedCount = Math.Max(lobbyState.PlayerCount - 1, joinedDisplay.Count);
                var updatedShot = await CaptureScreenshotAsync(token).ConfigureAwait(false);
                await Hub.Queues.UpdateRaidLobbyOnDiscordAsync(BotKey, joinedCount, joinedDisplay, updatedShot, effectiveHost).ConfigureAwait(false);
            }

            if (!isHost)
            {
                consecutiveEmptyChecks = 0;
                if (lobbyState.ChikaNetValid && !lobbyState.SelfReady)
                {
                    consecutiveAllReadyChecks++;
                    var canAttempt = lastEarlyStartAttempt == null || (DateTimeOffset.UtcNow - lastEarlyStartAttempt.Value).TotalSeconds >= 5;
                    if (consecutiveAllReadyChecks >= 2 && canAttempt)
                    {
                        Log("In another player's lobby. Readying up...");
                        lastEarlyStartAttempt = DateTimeOffset.UtcNow;
                        await Click(A, 1_500, token).ConfigureAwait(false);
                    }
                }
                else
                {
                    consecutiveAllReadyChecks = 0;
                }
            }
            else
            {
                var fullAndAllReady = lobbyState.PlayerCount >= 4 && lobbyState.AllGuestsReady;
                var elapsedLobbySeconds = lobbyState.HasValidTimer && (sawPositiveTimer || lobbyState.TimeRemaining > 3)
                    ? lobbyState.ElapsedSeconds
                    : lobbyStopwatch.Elapsed.TotalSeconds;
                var waitElapsed = lobbyWaitSeconds > 0 && elapsedLobbySeconds >= lobbyWaitSeconds;
                var shouldLeaveEmpty = waitElapsed && isRandomRaid && lobbyState.PlayerCount <= 1;
                var shouldStart = fullAndAllReady || (waitElapsed && lobbyState.AllGuestsReady);

                if (shouldLeaveEmpty)
                {
                    consecutiveAllReadyChecks = 0;
                    consecutiveEmptyChecks++;
                    if (consecutiveEmptyChecks >= 2)
                    {
                        Log($"No other players joined after {lobbyWaitSeconds}s. Leaving lobby.");
                        if (await ExitLobbyToOverworld(baselineRental, token).ConfigureAwait(false))
                        {
                            await HandleUnjoinedLobbyAsync(requestedSpecies, isRandomRaid, canReopenOpen, request, token).ConfigureAwait(false);
                            return;
                        }

                        raidStarted = true;
                        break;
                    }
                }
                else if (shouldStart)
                {
                    consecutiveEmptyChecks = 0;
                    consecutiveAllReadyChecks++;
                    var canAttempt = lastEarlyStartAttempt == null || (DateTimeOffset.UtcNow - lastEarlyStartAttempt.Value).TotalSeconds >= 5;
                    if (consecutiveAllReadyChecks >= 2 && canAttempt && hostStartAttempts < 5)
                    {
                        hostStartAttempts++;
                        lastEarlyStartAttempt = DateTimeOffset.UtcNow;

                        async Task<bool> IsAdventureStartedAsync()
                        {
                            var rentalCheck = await ReadRentalOnce(token).ConfigureAwait(false);
                            var hasNewRental = rentalCheck != null && (baselineRental == null || rentalCheck.EncryptionConstant != baselineRental.EncryptionConstant);
                            return hasNewRental || await IsRaidRunning(token).ConfigureAwait(false);
                        }

                        var playerNames = string.Join(", ", lobbyState.RemotePlayers.Values);
                        if (!lobbyState.SelfReady)
                        {
                            Log(fullAndAllReady
                                ? $"Lobby is full and all players are ready ({playerNames}). Readying up to start..."
                                : $"All joined players are ready ({playerNames}). Readying up to start early...");
                            await Click(A, 1_500, token).ConfigureAwait(false);

                            for (var w = 0; w < 6 && !token.IsCancellationRequested; w++)
                            {
                                if (await IsAdventureStartedAsync().ConfigureAwait(false))
                                {
                                    raidStarted = true;
                                    break;
                                }

                                lobbyState = await ReadLairLobbyState(token).ConfigureAwait(false);
                                if (lobbyState.SelfReady)
                                    break;

                                await Task.Delay(500, token).ConfigureAwait(false);
                            }

                            if (raidStarted)
                                break;
                        }

                        if (lobbyState.SelfReady)
                        {
                            if (await IsAdventureStartedAsync().ConfigureAwait(false))
                            {
                                raidStarted = true;
                                break;
                            }

                            var playersAtStart = lobbyState.PlayerCount;
                            Log(playersAtStart >= 4
                                ? $"Host is ready ({playersAtStart}/4). Pressing A to start the adventure..."
                                : $"Host is ready ({playersAtStart}/4). Pressing A to start and confirm embark...");
                            await Click(A, 2_000, token).ConfigureAwait(false);

                            if (playersAtStart < 4 && !await IsAdventureStartedAsync().ConfigureAwait(false))
                            {
                                // Fewer than 4 trainers shows a Yes/No dialog (Yes highlighted).
                                Log("Confirming embark with fewer than 4 trainers...");
                                await Click(A, 2_000, token).ConfigureAwait(false);
                            }
                        }
                    }
                }
                else
                {
                    consecutiveEmptyChecks = 0;
                    consecutiveAllReadyChecks = 0;
                }
            }

            if (lobbyState.HasValidTimer)
            {
                if ((sawPositiveTimer || lobbyStopwatch.Elapsed.TotalSeconds >= 15) &&
                    (lobbyState.TimeRemaining == 0 || (isHost && lobbyState.PlayerCount <= 1 && lobbyState.TimeRemaining <= 3)))
                    break;
            }
            else if (lastKnownTimer.HasValue)
            {
                if (sawPositiveTimer && (lastKnownTimer.Value - (DateTimeOffset.UtcNow - lastTimerSeenUtc).TotalSeconds) <= 0)
                    break;
            }
            else if (lobbyStopwatch.Elapsed.TotalSeconds >= 170)
            {
                break;
            }

            await Task.Delay(1_000, token).ConfigureAwait(false);
        }

        if (!raidStarted)
        {
            var finalLobby = await ReadLairLobbyState(token).ConfigureAwait(false);
            if (finalLobby.IsHost && finalLobby.PlayerCount <= 1)
            {
                Log("No other players in lobby at timeout. Leaving lobby.");
                if (await ExitLobbyToOverworld(baselineRental, token).ConfigureAwait(false))
                {
                    await HandleUnjoinedLobbyAsync(requestedSpecies, isRandomRaid, canReopenOpen, request, token).ConfigureAwait(false);
                    return;
                }

                raidStarted = true;
            }
        }

        // Wait up to 15s for a new rental Pokémon (compared against baselineRental), route map, or active raid;
        // stale RentalMon1 data from the previous adventure must not be treated as a started raid.
        if (!raidStarted)
        {
            for (var i = 0; i < 30 && !token.IsCancellationRequested; i++)
            {
                var rentalNow = await ReadRentalOnce(token).ConfigureAwait(false);
                var newRental = rentalNow != null && (baselineRental == null || rentalNow.EncryptionConstant != baselineRental.EncryptionConstant);
                if (newRental || await IsOnLairRouteMap(token).ConfigureAwait(false) || await IsRaidRunning(token).ConfigureAwait(false))
                {
                    raidStarted = true;
                    break;
                }

                await Task.Delay(500, token).ConfigureAwait(false);
            }
        }

        if (!raidStarted)
        {
            // At 0:00 with nobody inside, a single A press dismisses the prompt back to the overworld;
            // fall back to ExitLobbyToOverworld if we are still sitting in the lobby.
            await Click(A, 1_000, token).ConfigureAwait(false);

            if (await WaitForOverworld(4_000, token).ConfigureAwait(false) || await ExitLobbyToOverworld(baselineRental, token).ConfigureAwait(false))
            {
                await HandleUnjoinedLobbyAsync(requestedSpecies, isRandomRaid, canReopenOpen, request, token).ConfigureAwait(false);
                return;
            }
        }

        await PlayOnlineRaid(requestedSpecies, isRandomRaid, canReopenOpen, request, token).ConfigureAwait(false);
    }

    private async Task<bool> ExitLobbyToOverworld(PK8? baselineRental, CancellationToken token)
    {
        for (int b = 0; b < 30; b++)
        {
            if (await IsOnOverworld(Hub.Config, token).ConfigureAwait(false))
                return true;

            var rentalNow = await ReadRentalOnce(token).ConfigureAwait(false);
            var newRental = rentalNow != null && (baselineRental == null || rentalNow.EncryptionConstant != baselineRental.EncryptionConstant);
            if (newRental || await IsOnLairRouteMap(token).ConfigureAwait(false) || await IsRaidRunning(token).ConfigureAwait(false))
                return false;

            await Click(B, 1_000, token).ConfigureAwait(false);
            if (b % 5 == 4)
                await Click(A, 1_000, token).ConfigureAwait(false);
        }

        return await IsOnOverworld(Hub.Config, token).ConfigureAwait(false);
    }

    private async Task HandleUnjoinedLobbyAsync(LairSpecies requestedSpecies, bool isRandomRaid, bool canReopenOpen, MaxLairRaidRequest? request, CancellationToken token)
    {
        Log("Nobody joined the lobby.");
        if (!isRandomRaid && request != null)
        {
            var bossDisplay = requestedSpecies == LairSpecies.None ? "Any" : requestedSpecies.ToString();
            await NotifyRequester(request, $"Adventure canceled: No trainer joined the lobby for **{bossDisplay}** in time.").ConfigureAwait(false);
            return;
        }

        if (isRandomRaid && canReopenOpen)
        {
            Log($"Reopening {requestedSpecies} with no code...");
            await ExecuteOnlineRaid(requestedSpecies, useCode: false, isRandomRaid: true, canReopenOpen: false, null, token).ConfigureAwait(false);
        }
    }

    private async Task PlayOnlineRaid(LairSpecies requestedSpecies, bool isRandomRaid, bool canReopenOpen, MaxLairRaidRequest? request, CancellationToken token)
    {
        try
        {
            Hub.Queues.SetBotPhase(BotKey, MaxLairBotPhase.Starting);
            await PlayOnlineRaidCore(requestedSpecies, isRandomRaid, canReopenOpen, request, token).ConfigureAwait(false);
        }
        finally
        {
            Hub.Queues.SetBotPhase(BotKey, MaxLairBotPhase.Idle);
        }
    }

    private async Task PlayOnlineRaidCore(LairSpecies requestedSpecies, bool isRandomRaid, bool canReopenOpen, MaxLairRaidRequest? request, CancellationToken token)
    {
        var raidCount = 1;
        var inBattle = false;
        var lost = false;
        var battleStopwatch = Stopwatch.StartNew();
        PK8? currentEncounter = null;
        var dynamaxUsed = false;
        var moveChosen = false;
        var adventureStartLogged = false;
        var adventureAttemptRecorded = false;
        var bossDefeated = false;
        ushort lastMiscScreen = 0;

        Log("Adventure started.");

        // Failsafe: this timer starts when the raid starts. If the raid is still going after the limit, restart the game so we can't stay stuck.
        var raidStopwatch = Stopwatch.StartNew();
        var raidLimitMs = Hub.Config.DynamaxAdventure.RaidTimeLimitMinutes * 60_000L;

        while (!lost && !token.IsCancellationRequested)
        {
            var (inEndList, miscScreen, onRouteMap) = await ReadLairMainState(token).ConfigureAwait(false);
            if (inEndList)
                break;

            if (!adventureStartLogged && raidCount == 1 && onRouteMap)
            {
                adventureStartLogged = true;
                if (!adventureAttemptRecorded)
                {
                    adventureAttemptRecorded = true;
                    Hub.Config.DynamaxAdventure.AddAttempt();
                }
                // Wait for the route map to finish panning up to the boss silhouette at the top.
                var screenshotDelay = Math.Max(0, 6_000 + Hub.Config.Timings.ExtraTimeAdventureScreenshot);
                await Task.Delay(screenshotDelay, token).ConfigureAwait(false);
                var adventureShot = await CaptureScreenshotAsync(token).ConfigureAwait(false);
                var bossName = await ReadLairBoss(token).ConfigureAwait(false) is { Species: not 0 } boss
                    ? ((Species)boss.Species).ToString()
                    : (requestedSpecies != LairSpecies.None ? requestedSpecies.ToString() : "Random");
                await Hub.Queues.LogAdventureStartToDiscordAsync(BotKey, bossName, adventureShot, hostName, request?.UserName).ConfigureAwait(false);
                battleStopwatch.Restart();
                continue;
            }

            if (miscScreen != lastMiscScreen)
            {
                lastMiscScreen = miscScreen;
                battleStopwatch.Restart();
            }

            if (raidLimitMs > 0 && raidStopwatch.ElapsedMilliseconds > raidLimitMs)
            {
                Log($"The raid has been running for over {Hub.Config.DynamaxAdventure.RaidTimeLimitMinutes} minutes. Restarting the game to avoid getting stuck.");
                if (adventureAttemptRecorded)
                    Hub.Config.DynamaxAdventure.AddLoss();
                await RestartGameAfterTimeout(token).ConfigureAwait(false);
                return;
            }

            if (inBattle && miscScreen == LairSummaryScreen)
            {
                // A player left, so the forced move timer is gone and the game can stay on the summary.
                // Press B until the main battle menu (Fight / Pokémon / Bag / Run) is showing, then open Fight.
                Log("In the Pokémon summary, backing out to the battle menu.");
                var backedOut = false;
                for (var b = 0; b < 15 && !token.IsCancellationRequested; b++)
                {
                    await Click(B, 0_700, token).ConfigureAwait(false);
                    if (await IsLairMiscScreen(LairBattleMenuScreen, token).ConfigureAwait(false))
                    {
                        backedOut = true;
                        break;
                    }
                }

                if (!backedOut)
                {
                    Log("Did not reach the battle menu after backing out of the summary, trying again.");
                    battleStopwatch.Restart();
                    continue;
                }

                // The cursor is on the entry under Fight, so Up goes to Fight and A opens the moves.
                await Click(DUP, 0_500, token).ConfigureAwait(false);
                await Click(A, 1_000, token).ConfigureAwait(false);

                // The move menu keeps the cursor on the last move used, so moveCursor is left as it was.
                moveChosen = false;
                battleStopwatch.Restart();
                continue;
            }

            if (miscScreen == LairCatchScreen)
            {
                if (raidCount == 5)
                    bossDefeated = true;
                await HandleOnlineCatch(raidCount, currentEncounter, token).ConfigureAwait(false);
                battleStopwatch.Restart();
                continue;
            }

            // Check for Dynamax before the A presses below can skip past the prompt.
            if (inBattle && Hub.Config.DynamaxAdventure.UseDynamax && !dynamaxUsed && miscScreen == LairDmaxScreen && await TryDynamax(token).ConfigureAwait(false))
            {
                dynamaxUsed = true;
                battleStopwatch.Restart();
                continue;
            }

            if (Hub.Config.DynamaxAdventure.SmartMoveSelection)
            {
                if (miscScreen == LairMovesMenuScreen)
                {
                    if (!moveChosen)
                    {
                        var committed = await ChooseMove(currentEncounter, token).ConfigureAwait(false);
                        moveChosen = committed;
                        battleStopwatch.Restart();

                        // The move could not be used, the menu was reopened so choose again.
                        if (!committed)
                            continue;
                    }
                }
                else
                {
                    moveChosen = false;
                }
            }

            await Click(A, 0_200, token).ConfigureAwait(false);
            if (await IsOnOverworld(Hub.Config, token).ConfigureAwait(false))
            {
                lost = true;
                continue;
            }

            var nowInBattle = await IsInBattle(token).ConfigureAwait(false);
            if (!nowInBattle && inBattle)
            {
                inBattle = false;
            }
            else if (nowInBattle && !inBattle)
            {
                if (!adventureAttemptRecorded)
                {
                    adventureAttemptRecorded = true;
                    Hub.Config.DynamaxAdventure.AddAttempt();
                }
                var pk = await ReadUntilPresent(RaidPokemonOffset, 2_000, 0_200, BoxFormatSlotSize, token).ConfigureAwait(false);
                var battleName = pk != null ? $"{(Species)pk.Species}" : "Unknown";
                Log($"Battle {raidCount}: {battleName}.");

                await Task.Delay(8_500, token).ConfigureAwait(false);
                var battleShot = await CaptureScreenshotAsync(token).ConfigureAwait(false);
                await Hub.Queues.LogBattleToDiscordAsync(raidCount, battleName, battleShot).ConfigureAwait(false);

                inBattle = true;
                currentEncounter = pk;
                dynamaxUsed = false;
                moveChosen = false;
                moveCursor = 0;
                dmaxTurnsLeft = 0;
                stuckMove = -1;
                lastPlayerEc = 0;
                lairMoves.TerrainDur = -1;
                if (raidCount == 1)
                    lairBoss = null;
                var battlePhase = raidCount switch
                {
                    1 => MaxLairBotPhase.Battle1,
                    2 => MaxLairBotPhase.Battle2,
                    3 => MaxLairBotPhase.Battle3,
                    _ => MaxLairBotPhase.Battle4,
                };
                Hub.Queues.SetBotPhase(BotKey, battlePhase);
                raidCount++;
                battleStopwatch.Restart();
            }
            else if (nowInBattle && inBattle
                && miscScreen is not (LairDmaxAnimScreen or LairCatchAnimScreen or LairBattleIntroScreen or LairDmaxEndAnimScreen or LairWaitingForOthersScreen)
                && battleStopwatch.ElapsedMilliseconds > 25_000)
            {
                Log($"Stuck in battle (screen 0x{miscScreen:X4}), trying to change move.");
                for (int j = 0; j < 50; j++)
                    await Click(B, 0_100, token).ConfigureAwait(false);
                // B backs out of the move selection: A reopens the move menu, Down changes the move, A picks it.
                await Click(A, 1_000, token).ConfigureAwait(false);
                // Only press Down when the move menu is open. On the battle menu it would move to the Pokémon entry and open the summary.
                if (await IsLairMiscScreen(LairMovesMenuScreen, token).ConfigureAwait(false))
                {
                    await Click(DDOWN, 0_500, token).ConfigureAwait(false);
                    moveCursor = (moveCursor + 1) % 4;
                }
                await Click(A, 0_800, token).ConfigureAwait(false);
                battleStopwatch.Restart();
            }
        }

        // Nobody joined: we ended up back outside before any battle started.
        if (lost && raidCount == 1)
        {
            await HandleUnjoinedLobbyAsync(requestedSpecies, isRandomRaid, canReopenOpen, request, token).ConfigureAwait(false);
            return;
        }

        if (lost && raidCount > 1 && adventureAttemptRecorded)
        {
            var totalLosses = Hub.Config.DynamaxAdventure.AddLoss();
            Log($"Adventure lost (total losses: {totalLosses}).");
        }

        if (!lost)
        {
            Hub.Queues.SetBotPhase(BotKey, MaxLairBotPhase.Rewards);
            var selection = 0;
            PK8? shinyReward = null;
            var shinyIsLegendary = false;
            for (int i = 0; i < 4; i++)
            {
                var result = await ReadLairResult(i, token).ConfigureAwait(false);
                if (result == null)
                    continue;

                var isLegendary = result.Species != 0 && Enum.IsDefined((LairSpecies)result.Species);
                if (isLegendary)
                    bossDefeated = true;

                if (!result.IsShiny)
                    continue;

                if (shinyReward == null || (isLegendary && !shinyIsLegendary))
                {
                    selection = i + 1;
                    shinyReward = result;
                    shinyIsLegendary = isLegendary;
                }
            }
            if (bossDefeated)
            {
                var totalWins = Hub.Config.DynamaxAdventure.AddWin();
                Log($"Adventure won! (Total wins: {totalWins})");
            }
            else if (adventureAttemptRecorded)
            {
                var totalLosses = Hub.Config.DynamaxAdventure.AddLoss();
                Log($"Adventure ended before defeating the boss (total losses: {totalLosses}).");
            }

            if (selection > 0)
            {
                await Task.Delay(1_500, token).ConfigureAwait(false);
                for (int i = 1; i < selection; i++)
                    await Click(DDOWN, 1_000, token).ConfigureAwait(false);
                await Click(A, 0_900, token).ConfigureAwait(false);
                await Click(DDOWN, 0_800, token).ConfigureAwait(false);
                await Click(A, 2_300, token).ConfigureAwait(false);

                if (shinyReward != null)
                {
                    Log($"Shiny reward taken: {(Species)shinyReward.Species}.");
                    var shinyShot = await CaptureScreenshotAsync(token).ConfigureAwait(false);
                    var stats = ShowdownParsing.GetShowdownText(shinyReward);
                    var title = $"Shiny {(Species)shinyReward.Species} found!";
                    var pkData = new byte[shinyReward.SIZE_PARTY];
                    shinyReward.WriteDecryptedDataParty(pkData);
                    await Hub.Queues.LogShinyToDiscordAsync(title, $"```{stats}```", shinyShot, pkData, $"{shinyReward.Species} - {shinyReward.EncryptionConstant:X8}.pk8").ConfigureAwait(false);
                }

                await ReturnToOverworldAfterRewardAsync(token).ConfigureAwait(false);
            }
            else
            {
                Log("No shiny found, not taking a Pokémon.");
                await ReturnToOverworldAfterRewardAsync(token).ConfigureAwait(false);
            }
        }

        Log("Adventure finished. Returning to wait state...");
    }

    private async Task ReturnToOverworldAfterRewardAsync(CancellationToken token)
    {
        await Task.Delay(2_500, token).ConfigureAwait(false);
        await Click(B, 1_000, token).ConfigureAwait(false);
        for (var i = 0; i < 30 && !token.IsCancellationRequested && !await IsOnOverworld(Hub.Config, token).ConfigureAwait(false); i++)
            await Click(A, 1_000, token).ConfigureAwait(false);
    }

    private async Task ConnectToInternet(CancellationToken token)
    {
        try
        {
            if (await IsGameConnectedToYComm(token).ConfigureAwait(false))
                return;

            Log("Connecting to the internet...");
            for (int attempts = 0; attempts < 10 && !await IsOnOverworld(Hub.Config, token).ConfigureAwait(false); attempts++)
                await Click(B, 0_500, token).ConfigureAwait(false);

            await Click(Y, 1_000, token).ConfigureAwait(false);
            await Task.Delay(2_000, token).ConfigureAwait(false);
            await Click(PLUS, 1_000, token).ConfigureAwait(false);

            var waitMs = 10_000 + Hub.Config.Timings.ExtraTimeConnectOnline;
            for (var waited = 0; waited < waitMs; waited += 500)
            {
                if (await IsGameConnectedToYComm(token).ConfigureAwait(false))
                {
                    Log("Connected to the internet.");
                    return;
                }
                await Task.Delay(500, token).ConfigureAwait(false);
            }

            Log(await IsGameConnectedToYComm(token).ConfigureAwait(false)
                ? "Connected to the internet."
                : "Could not confirm internet connection, continuing anyway.");
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Log($"Error connecting to internet: {ex.Message}");
        }
    }

    // The Dynamax band animation only shows up on the battle menu when Dynamax can be used.
    private async Task<bool> TryDynamax(CancellationToken token)
    {
        // Wait for the Dynamax band animation to finish and return to the battle menu.
        var ready = false;
        for (var waited = 0; waited < 6_000 && !token.IsCancellationRequested; waited += 250)
        {
            if (await IsLairMiscScreen(LairBattleMenuScreen, token).ConfigureAwait(false))
            {
                ready = true;
                break;
            }
            await Task.Delay(250, token).ConfigureAwait(false);
        }

        if (!ready)
            return false;

        Log("Dynamax available. Dynamaxing...");
        await Click(A, 0_500, token).ConfigureAwait(false);

        var movesOpen = false;
        for (var waited = 0; waited < 2_500 && !token.IsCancellationRequested; waited += 250)
        {
            if (await IsLairMiscScreen(LairMovesMenuScreen, token).ConfigureAwait(false))
            {
                movesOpen = true;
                break;
            }
            await Task.Delay(250, token).ConfigureAwait(false);
        }

        if (!movesOpen)
        {
            Log("Move menu did not open, skipping Dynamax this turn.");
            return false;
        }

        await Click(DLEFT, 0_400, token).ConfigureAwait(false);
        await Click(A, 1_000, token).ConfigureAwait(false);

        // Move back to the moves. The move itself is chosen by ChooseMove.
        await Click(DRIGHT, 0_400, token).ConfigureAwait(false);
        dmaxTurnsLeft = 3;
        return true;
    }

    private async Task<int> GetPPCount(int move, CancellationToken token)
        => BinaryPrimitives.ReadInt32LittleEndian(await Connection.ReadBytesAsync((uint)(LairMove1Offset + (move * 0xC)), 4, token).ConfigureAwait(false));

    private async Task<PK8[]> ReadLairParty(CancellationToken token)
    {
        List<PK8> party = new(PartnerPartyOffsets.Length);
        foreach (var offset in PartnerPartyOffsets)
        {
            var pk = await ReadUntilPresent(offset, 0_500, 0_200, BoxFormatSlotSize, token).ConfigureAwait(false);
            if (pk != null)
                party.Add(pk);
        }
        return [.. party];
    }

    private async Task<PK8?> ReadLairBoss(CancellationToken token)
    {
        if (lairBoss != null && lairBoss.Species != 0)
            return lairBoss;

        var boss = await ReadUntilPresentPointer(LairBossPointer, 0_500, 0_200, BoxFormatSlotSize, token).ConfigureAwait(false);
        if (boss != null && boss.Species != 0)
            lairBoss = boss;
        return lairBoss;
    }

    private static int BestMoveIndex(double[] weights) => Array.IndexOf(weights, weights.Max());

    // Returns false when the chosen move could not be used and the menu was reopened for another choice.
    private async Task<bool> ChooseMove(PK8? enemy, CancellationToken token)
    {
        var player = await ReadUntilPresent(LairPartyP1Offset, 1_000, 0_200, BoxFormatSlotSize, token).ConfigureAwait(false);
        enemy = await ReadUntilPresent(RaidPokemonOffset, 1_000, 0_200, BoxFormatSlotSize, token).ConfigureAwait(false) ?? enemy;
        if (player == null || enemy == null || player.Species == 0 || enemy.Species == 0)
            return true;

        // A different lead means ours fainted and was replaced: Dynamax is over and the menu cursor is back on top.
        if (lastPlayerEc != 0 && player.EncryptionConstant != lastPlayerEc)
        {
            Log("Our Pokémon was replaced, Dynamax is over.");
            dmaxTurnsLeft = 0;
            moveCursor = 0;
            stuckMove = -1;
        }
        lastPlayerEc = player.EncryptionConstant;

        // The two slots swap when our lead is a Ditto, since it copies the opponent.
        if (player.Species == (int)Species.Ditto)
        {
            (player, enemy) = (enemy, player);
            player.Move1_PP = await GetPPCount(0, token).ConfigureAwait(false);
            player.Move2_PP = await GetPPCount(1, token).ConfigureAwait(false);
            player.Move3_PP = await GetPPCount(2, token).ConfigureAwait(false);
            player.Move4_PP = await GetPPCount(3, token).ConfigureAwait(false);
        }

        var party = await ReadLairParty(token).ConfigureAwait(false);
        var dynamax = dmaxTurnsLeft > 0;
        var weight = lairMoves.WeightedDamage(party, player, enemy, dynamax);

        // Belch can't be used unless a berry was eaten, and stuckMove failed last turn.
        // Assign -100 so neither can beat valid negative-scored moves.
        if (stuckMove >= 0)
            weight[stuckMove] = -100.0;

        for (var m = 0; m < player.Moves.Length; m++)
        {
            if (player.Moves[m] == (int)Move.Belch)
                weight[m] = -100.0;
        }

        var best = BestMoveIndex(weight);

        // Only press anything while the move menu is really open. On the battle menu a Down press moves to the Pokémon entry, which leads into the summary.
        if (!await IsLairMiscScreen(LairMovesMenuScreen, token).ConfigureAwait(false))
        {
            Log("The move menu is not open, not pressing anything.");
            return false;
        }

        // Move straight to the wanted move with Up or Down so the number of presses never depends on the menu wrapping around.
        var steps = best - moveCursor;
        Log($"Selecting {LairMoveData.GetMoveName(player.Moves[best])}{(dynamax ? " (Dynamax)" : string.Empty)}.");

        for (var i = 0; i < Math.Abs(steps); i++)
            await Click(steps > 0 ? DDOWN : DUP, 0_300, token).ConfigureAwait(false);

        moveCursor = best;
        await Click(A, 1_500, token).ConfigureAwait(false);

        // If the move menu is still open the move was rejected.
        if (await IsLairMiscScreen(LairMovesMenuScreen, token).ConfigureAwait(false))
        {
            Log($"{LairMoveData.GetMoveName(player.Moves[best])} cannot be executed, trying to select a different move.");
            stuckMove = best;
            for (var i = 0; i < 2; i++)
                await Click(B, 1_000, token).ConfigureAwait(false);
            await Click(A, 1_000, token).ConfigureAwait(false);
            return false;
        }

        // The turn went through. Only now does a Dynamax turn count, and the cursor resets once it ends.
        stuckMove = -1;
        if (dynamax && --dmaxTurnsLeft == 0)
        {
            Log("Dynamax ended.");
            moveCursor = 0;
        }
        return true;
    }

    private static bool IsApricornBall(LairBall ball) => ball is LairBall.Fast or LairBall.Level or LairBall.Lure or LairBall.Heavy
        or LairBall.Love or LairBall.Friend or LairBall.Moon or LairBall.Sport;

    private async Task HandleOnlineCatch(int raidCount, PK8? encounter, CancellationToken token)
    {
        var settings = Hub.Config.DynamaxAdventure;

        // raidCount is incremented when a battle starts, so the Legendary is the fifth value.
        var isBoss = raidCount == 5;
        var name = encounter != null ? ((Species)encounter.Species).ToString() : "Pokémon";

        var upgrade = false;
        if (settings.UpgradePokemon && !isBoss && encounter != null)
            upgrade = await IsUpgrade(encounter, token).ConfigureAwait(false);

        await Task.Delay(6_000, token).ConfigureAwait(false);
        if (isBoss || settings.CatchLairPokemon || upgrade)
        {
            var ball = isBoss ? settings.BossBall : settings.LairBall;
            await SelectLairBall(ball, token).ConfigureAwait(false);
            Log($"Catching {(isBoss ? "Legendary" : "encounter")} {name} with a {ball} Ball...");

            // Wait for the catch animation and battle exit to finish.
            await Task.Delay(3_000, token).ConfigureAwait(false);
            for (var waited = 0; waited < 60_000 && !token.IsCancellationRequested; waited += 500)
            {
                if (!await IsInBattle(token).ConfigureAwait(false) || await IsInLairEndList(token).ConfigureAwait(false))
                    break;
                await Task.Delay(500, token).ConfigureAwait(false);
            }

            if (!isBoss)
            {
                // Wait for the post-catch swap prompt to become interactive after battle exit.
                await Task.Delay(4_500, token).ConfigureAwait(false);
                if (!upgrade)
                    await Click(DDOWN, 1_000, token).ConfigureAwait(false);
                await Click(A, 1_000, token).ConfigureAwait(false);
            }
            Log($"Caught {name}.");
        }
        else
        {
            await Click(DDOWN, 1_000, token).ConfigureAwait(false);
            await Click(A, 1_000, token).ConfigureAwait(false);
            for (var waited = 0; waited < 15_000 && !token.IsCancellationRequested; waited += 500)
            {
                if (!await IsInBattle(token).ConfigureAwait(false))
                    break;
                await Task.Delay(500, token).ConfigureAwait(false);
            }
            Log($"Defeated {name}.");
        }
    }

    private async Task<bool> IsUpgrade(PK8 encounter, CancellationToken token)
    {
        var current = await ReadUntilPresent(LairPartyP1Offset, 1_000, 0_200, BoxFormatSlotSize, token).ConfigureAwait(false);
        var boss = await ReadLairBoss(token).ConfigureAwait(false);
        if (current == null || boss == null)
            return false;

        var party = await ReadLairParty(token).ConfigureAwait(false);
        if (!lairMoves.IsUpgrade(party, current, encounter, boss))
            return false;

        Log($"{(Species)encounter.Species} is better than {(Species)current.Species} against {(Species)boss.Species}. Catching it to swap it in.");
        return true;
    }

    private async Task SelectLairBall(LairBall ball, CancellationToken token)
    {
        await Click(A, 0_500, token).ConfigureAwait(false);

        var valid = false;
        ulong address = 0;
        for (var attempt = 0; attempt < 12 && !token.IsCancellationRequested; attempt++)
        {
            (valid, address) = await ValidatePointerAll(LairBallSelectionPointer, token).ConfigureAwait(false);
            if (valid)
                break;
            await Task.Delay(0_200, token).ConfigureAwait(false);
        }

        if (!valid)
        {
            Log("Could not read the selected ball, using the ball that is currently highlighted.");
            await Click(A, 0_500, token).ConfigureAwait(false);
            return;
        }

        var button = IsApricornBall(ball) ? DLEFT : DRIGHT;
        for (var i = 0; i < 50; i++)
        {
            var current = BinaryPrimitives.ReadInt32LittleEndian(await SwitchConnection.ReadBytesAbsoluteAsync(address, 4, token).ConfigureAwait(false));
            if (current == (int)ball)
                break;

            if (i == 49)
                Log($"Could not find the {ball} Ball in the menu, using the ball that is currently highlighted.");
            else
                await Click(button, 0_050, token).ConfigureAwait(false);
        }
        await Click(A, 0_500, token).ConfigureAwait(false);
    }

    private async Task InjectRaidItems(CancellationToken token)
    {
        try
        {
            // Item block layout (PKHeX MyItem8): Treasures start at +3800, Balls at +240, Items at +760.
            const uint blockStart = ItemTreasureAddress - 3800;
            const int amount = 900;

            var settings = Hub.Config.DynamaxAdventure;
            if (!await SetPouchItemAsync(blockStart + 240, InventoryType.Balls, 30, (ushort)settings.LairBall, amount, token).ConfigureAwait(false))
                Log($"Could not inject {settings.LairBall} Ball.");

            if (settings.BossBall != settings.LairBall && !await SetPouchItemAsync(blockStart + 240, InventoryType.Balls, 30, (ushort)settings.BossBall, amount, token).ConfigureAwait(false))
                Log($"Could not inject {settings.BossBall} Ball.");

            if (!await SetPouchItemAsync(blockStart + 760, InventoryType.Items, 550, 1604, amount, token).ConfigureAwait(false))
                Log("Could not inject Dynite Ore.");
        }
        catch (Exception ex)
        {
            Log($"Error injecting raid items: {ex.Message}");
        }
    }

    private async Task<bool> SetPouchItemAsync(uint offset, InventoryType type, int slots, ushort itemId, int count, CancellationToken token)
    {
        var data = await Connection.ReadBytesAsync(offset, slots * 4, token).ConfigureAwait(false);
        var pouch = new InventoryPouch8(0, slots, 999, ItemStorage8SWSH.Instance, type);
        pouch.GetPouch(data);

        var item = pouch.Items.FirstOrDefault(z => z.Index == itemId) ?? pouch.Items.FirstOrDefault(z => z.Index == 0);
        if (item == null)
            return false;

        item.Index = itemId;
        item.Count = count;
        pouch.SetPouch(data);

        await Connection.WriteBytesAsync(data, offset, token).ConfigureAwait(false);

        var verify = await Connection.ReadBytesAsync(offset, slots * 4, token).ConfigureAwait(false);
        var check = new InventoryPouch8(0, slots, 999, ItemStorage8SWSH.Instance, type);
        check.GetPouch(verify);
        return Array.Exists(check.Items, z => z.Index == itemId && z.Count == count);
    }

    private string GetRaidCode(MaxLairRaidRequest? request)
    {
        if (request != null)
        {
            if (TryCleanRaidCode(request.RequestedCode, out var userCode))
                return userCode;

            return Hub.Queues.GetRandomRaidCodeString();
        }

        var raw = Hub.Config.DynamaxAdventure.RaidCode;
        if (string.IsNullOrWhiteSpace(raw))
            return Hub.Queues.GetRandomRaidCodeString();

        if (TryCleanRaidCode(raw, out var configuredCode))
            return configuredCode;

        Log($"Configured RaidCode '{raw}' is not between 0 and 99999999; generating a random code.");
        return Hub.Queues.GetRandomRaidCodeString();
    }

    private static bool TryCleanRaidCode(string? raw, out string cleaned)
    {
        cleaned = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var candidate = raw.Replace(" ", string.Empty).Replace("-", string.Empty).Trim();
        if (!uint.TryParse(candidate, out var parsed) || parsed > 99_999_999)
            return false;

        cleaned = parsed.ToString("00000000");
        return true;
    }

    private async Task TypeDigit(int digit, CancellationToken token)
    {
        var key = digit switch
        {
            0 => HidKeyboardKey.D0,
            1 => HidKeyboardKey.D1,
            2 => HidKeyboardKey.D2,
            3 => HidKeyboardKey.D3,
            4 => HidKeyboardKey.D4,
            5 => HidKeyboardKey.D5,
            6 => HidKeyboardKey.D6,
            7 => HidKeyboardKey.D7,
            8 => HidKeyboardKey.D8,
            9 => HidKeyboardKey.D9,
            _ => HidKeyboardKey.D0,
        };

        await Connection.SendAsync(SwitchCommand.TypeKey(key, UseCRLF), token).ConfigureAwait(false);
        await Task.Delay(250, token).ConfigureAwait(false);
    }

    private async Task<byte[]?> CaptureScreenshotAsync(CancellationToken token)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(20_000);
            var data = await SwitchConnection.PixelPeek(timeout.Token).ConfigureAwait(false);
            return data is { Length: > 100 } ? data : null;
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Log($"Screenshot failed: {ex.Message}");
            return null;
        }
    }

    private async Task ReturnToOverworld(CancellationToken token)
    {
        try
        {
            if (await IsOnOverworld(Hub.Config, token).ConfigureAwait(false))
                return;

            Log("Returning to overworld...");
            for (int i = 0; i < 5; i++)
                await Click(B, 0_500, token).ConfigureAwait(false);

            await Task.Delay(2_000, token).ConfigureAwait(false);

            for (int attempts = 0; attempts < 10 && !await IsOnOverworld(Hub.Config, token).ConfigureAwait(false); attempts++)
                await Click(B, 0_500, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Log($"Error returning to overworld: {ex.Message}");
        }
    }

    private async Task<PK8?> ReadLairResult(int slot, CancellationToken token)
    {
        var pkm = await ReadUntilPresentPointer(GetLairResultPointer(slot), 2_000, 0_200, BoxFormatSlotSize, token).ConfigureAwait(false);
        return pkm is { Species: not 0 } ? pkm : null;
    }

    public override async Task HardStop()
    {
        await ResetStick(CancellationToken.None).ConfigureAwait(false);
        await CleanExit(Hub.Config.DynamaxAdventure, CancellationToken.None).ConfigureAwait(false);
    }
}
