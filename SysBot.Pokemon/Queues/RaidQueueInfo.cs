using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SysBot.Base;

namespace SysBot.Pokemon;

public enum MaxLairBotPhase
{
    Idle,
    LobbyIdle,
    LobbyRequested,
    Starting,
    Battle1,
    Battle2,
    Battle3,
    Battle4,
    Rewards,
}

public enum QueueResultAdd
{
    AlreadyInQueue,
    QueueFull,
    QueueClosed,
    UserOnCooldown,
    Success,
}

public enum QueueResultRemove
{
    NotInQueue,
    CurrentlyProcessing,
    Removed,
}

public readonly record struct QueueCheckResult<TDetail>(bool InQueue, int Position, int QueueCount, TDetail? Detail);
public readonly record struct QueuedRaidEntry(MaxLairRaidRequest Request, uint Priority, long Sequence);
public readonly record struct BotQueueSnapshot(string BotKey, bool IsOnline, MaxLairBotPhase Phase, MaxLairRaidRequest? ActiveRaid);

/// <summary>
/// Hub-owned multi-bot queue and Discord logging coordinator modeled on SysBot.NET's base queue design.
/// </summary>
public sealed class RaidQueueInfo(PokeBotHubConfig config)
{
    private readonly QueueSettings settings = config.Queues;
    private readonly DynamaxAdventureConfig raidConfig = config.DynamaxAdventure;

    private sealed class BotRuntimeState
    {
        public bool IsOnline { get; set; }
        public MaxLairBotPhase Phase { get; set; } = MaxLairBotPhase.Idle;
        public DateTimeOffset PhaseStartedUtc { get; set; } = DateTimeOffset.UtcNow;
        public MaxLairRaidRequest? ActiveRaid { get; set; }
    }

    private readonly Lock _queueLock = new();
    private readonly Lock _botLock = new();
    private readonly List<QueuedRaidEntry> _entries = [];
    private readonly Dictionary<ulong, DateTimeOffset> _lastRaidStartByUser = [];
    private readonly Dictionary<string, BotRuntimeState> _bots = new(StringComparer.Ordinal);

    private long _nextSequence;
    private DateTimeOffset _lastToggleUtc = DateTimeOffset.UtcNow;

    // Discord logger callbacks with screenshot support
    private Func<string, string, string, byte[]?, string?, string?, Task>? _discordLogAction;
    private Func<string, int, IReadOnlyList<string>, byte[]?, string?, Task>? _lobbyUpdateLogAction;
    private Func<string, string, byte[]?, string?, string?, Task>? _adventureStartLogAction;
    private Func<int, string, byte[]?, Task>? _battleLogAction;
    private Func<string, string, byte[]?, byte[], string, Task>? _shinyLogAction;
    private Func<ulong, string, Task>? _userNotifyAction;

    public QueueSettings Settings => settings;

    public bool CanQueue
    {
        get
        {
            lock (_queueLock)
            {
                RefreshIntervalToggleLocked();
                return settings.CanQueue;
            }
        }
    }

    public int QueueCount
    {
        get
        {
            lock (_queueLock)
                return _entries.Count;
        }
    }

    public bool IsOnline
    {
        get
        {
            lock (_botLock)
                return _bots.Values.Any(b => b.IsOnline);
        }
    }

    public int ActiveBotCount
    {
        get
        {
            lock (_botLock)
                return _bots.Values.Count(b => b.IsOnline);
        }
    }

    public bool HasDiscordLogger => _discordLogAction != null;

    public void RefreshToggleState()
    {
        lock (_queueLock)
            RefreshIntervalToggleLocked();
    }

    public bool ToggleQueue()
    {
        lock (_queueLock)
        {
            settings.CanQueue = !settings.CanQueue;
            _lastToggleUtc = DateTimeOffset.UtcNow;
            return settings.CanQueue;
        }
    }

    public void SetQueueOpen(bool open)
    {
        lock (_queueLock)
        {
            settings.CanQueue = open;
            _lastToggleUtc = DateTimeOffset.UtcNow;
        }
    }

    public QueueResultAdd TryEnqueue(MaxLairRaidRequest request, bool bypassLimits, out int position, uint priority = 100)
    {
        position = 0;
        lock (_queueLock)
        {
            RefreshIntervalToggleLocked();

            if (!settings.CanQueue && !bypassLimits)
                return QueueResultAdd.QueueClosed;

            if (!bypassLimits && (_entries.Any(e => e.Request.UserId == request.UserId) || IsUserCurrentlyRaiding(request.UserId)))
                return QueueResultAdd.AlreadyInQueue;

            if (settings.MaxQueueCount > 0 && _entries.Count >= settings.MaxQueueCount && !bypassLimits)
                return QueueResultAdd.QueueFull;

            if (settings.UserCooldownSeconds > 0 && !bypassLimits && GetCooldownRemainingLocked(request.UserId) > TimeSpan.Zero)
                return QueueResultAdd.UserOnCooldown;

            var entry = new QueuedRaidEntry(request, priority, ++_nextSequence);
            var insertIndex = _entries.Count;
            for (var i = 0; i < _entries.Count; i++)
            {
                var existing = _entries[i];
                if (entry.Priority < existing.Priority || (entry.Priority == existing.Priority && entry.Sequence < existing.Sequence))
                {
                    insertIndex = i;
                    break;
                }
            }

            _entries.Insert(insertIndex, entry);
            position = insertIndex + 1;

            if (settings.QueueToggleMode == QueueOpening.Threshold && settings.ThresholdLock > 0 && _entries.Count >= settings.ThresholdLock)
            {
                settings.CanQueue = false;
                _lastToggleUtc = DateTimeOffset.UtcNow;
            }

            return QueueResultAdd.Success;
        }
    }

    public bool TryDequeue(string botKey, out MaxLairRaidRequest? request)
    {
        lock (_queueLock)
        {
            RefreshIntervalToggleLocked();
            if (_entries.Count == 0)
            {
                request = null;
                return false;
            }

            request = _entries[0].Request;
            _entries.RemoveAt(0);
            _lastRaidStartByUser[request.UserId] = DateTimeOffset.UtcNow;

            CheckThresholdUnlockLocked();
        }

        lock (_botLock)
            GetOrCreateBotLocked(botKey).ActiveRaid = request;

        return true;
    }

    public void ClearActiveRaid(string botKey)
    {
        lock (_botLock)
        {
            if (_bots.TryGetValue(botKey, out var state))
                state.ActiveRaid = null;
        }
    }

    public void SetBotOnline(string botKey, bool online)
    {
        lock (_botLock)
        {
            var state = GetOrCreateBotLocked(botKey);
            state.IsOnline = online;
            if (!online)
            {
                state.Phase = MaxLairBotPhase.Idle;
                state.PhaseStartedUtc = DateTimeOffset.UtcNow;
                state.ActiveRaid = null;
            }
        }
    }

    public void SetBotPhase(string botKey, MaxLairBotPhase phase)
    {
        lock (_botLock)
        {
            var state = GetOrCreateBotLocked(botKey);
            if (state.Phase == phase)
                return;

            state.Phase = phase;
            state.PhaseStartedUtc = DateTimeOffset.UtcNow;
        }
    }

    public int GetRandomRaidCode() => raidConfig.GetRandomRaidCode();
    public string GetRandomRaidCodeString() => GetRandomRaidCode().ToString("00000000");

    public static string FormatRaidCode(string code)
    {
        if (code.Length == 8 && code.All(char.IsAsciiDigit))
            return $"{code[..4]} {code[4..]}";
        var cleaned = code.Replace(" ", string.Empty).Replace("-", string.Empty).Trim();
        return uint.TryParse(cleaned, out var parsed) && parsed <= 99_999_999
            ? $"{parsed:0000 0000}"
            : code;
    }

    public string GetPositionString(ulong userId)
    {
        var check = CheckPosition(userId);
        if (check.InQueue)
        {
            var boss = check.Detail == null || check.Detail.RequestedSpecies == LairSpecies.None ? "Any" : check.Detail.RequestedSpecies.ToString();
            return $"You are in the Max Lair queue! Position: {check.Position}/{check.QueueCount}, Boss: {boss}.";
        }

        if (GetActiveRaidForUser(userId) is { } active)
        {
            var boss = active.Request.RequestedSpecies == LairSpecies.None ? "Any" : active.Request.RequestedSpecies.ToString();
            return $"You are currently being processed! Boss: {boss}.";
        }

        return "You are not in the queue.";
    }

    public QueueCheckResult<MaxLairRaidRequest> CheckPosition(ulong userId)
    {
        lock (_queueLock)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Request.UserId == userId)
                    return new QueueCheckResult<MaxLairRaidRequest>(true, i + 1, _entries.Count, _entries[i].Request);
            }

            return new QueueCheckResult<MaxLairRaidRequest>(false, 0, _entries.Count, null);
        }
    }

    public (string BotKey, MaxLairRaidRequest Request)? GetActiveRaidForUser(ulong userId)
    {
        lock (_botLock)
        {
            foreach (var (key, state) in _bots)
            {
                if (state.ActiveRaid?.UserId == userId)
                    return (key, state.ActiveRaid);
            }

            return null;
        }
    }

    /// <summary>
    /// Removes all queued requests belonging to the specified Discord user.
    /// </summary>
    public (QueueResultRemove Result, int RemovedCount) Remove(ulong userId)
    {
        int removed;
        lock (_queueLock)
        {
            removed = _entries.RemoveAll(e => e.Request.UserId == userId);
            if (removed > 0)
                CheckThresholdUnlockLocked();
        }

        if (removed > 0)
            return (QueueResultRemove.Removed, removed);

        return IsUserCurrentlyRaiding(userId)
            ? (QueueResultRemove.CurrentlyProcessing, 0)
            : (QueueResultRemove.NotInQueue, 0);
    }

    public int ClearQueue()
    {
        lock (_queueLock)
        {
            var count = _entries.Count;
            _entries.Clear();
            CheckThresholdUnlockLocked();
            return count;
        }
    }

    public IReadOnlyList<QueuedRaidEntry> GetQueueSnapshot()
    {
        lock (_queueLock)
            return [.. _entries];
    }

    public IReadOnlyList<BotQueueSnapshot> GetBotSnapshots()
    {
        lock (_botLock)
            return [.. _bots.Select(kvp => new BotQueueSnapshot(kvp.Key, kvp.Value.IsOnline, kvp.Value.Phase, kvp.Value.ActiveRaid))];
    }

    public TimeSpan GetCooldownRemaining(ulong userId)
    {
        lock (_queueLock)
            return GetCooldownRemainingLocked(userId);
    }

    public string GetActiveActivitySummary()
    {
        List<(string Key, MaxLairBotPhase Phase)> online;
        lock (_botLock)
            online = [.. _bots.Where(kvp => kvp.Value.IsOnline).Select(kvp => (kvp.Key, kvp.Value.Phase))];

        if (online.Count == 0)
            return "Offline";
        if (online.Count == 1)
            return GetPhaseDescription(online[0].Phase);

        return string.Join(", ", online.Select(b => $"{b.Key}: {GetPhaseDescription(b.Phase)}"));
    }

    public static string GetPhaseDescription(MaxLairBotPhase phase) => phase switch
    {
        MaxLairBotPhase.LobbyIdle => "Open/idle lobby",
        MaxLairBotPhase.LobbyRequested => "Waiting in a requested lobby",
        MaxLairBotPhase.Starting => "Starting adventure",
        MaxLairBotPhase.Battle1 => "Battle 1/4",
        MaxLairBotPhase.Battle2 => "Battle 2/4",
        MaxLairBotPhase.Battle3 => "Battle 3/4",
        MaxLairBotPhase.Battle4 => "Battle 4/4 (Boss)",
        MaxLairBotPhase.Rewards => "Finishing rewards",
        _ => "Idle / between lobbies",
    };

    public string GetEstimatedWait(int queuePosition)
    {
        var now = DateTimeOffset.UtcNow;
        List<(MaxLairBotPhase Phase, int Min, int Max)> onlineEstimates = [];
        lock (_botLock)
        {
            foreach (var state in _bots.Values)
            {
                if (!state.IsOnline)
                    continue;

                var elapsedMin = Math.Max(0, (int)(now - state.PhaseStartedUtc).TotalMinutes);
                var (min, max) = ComputePhaseEstimate(state.Phase, elapsedMin);
                onlineEstimates.Add((state.Phase, min, max));
            }
        }

        var pos = Math.Max(1, queuePosition);
        if (onlineEstimates.Count <= 1)
        {
            var (phase, curMin, curMax) = onlineEstimates.Count == 1
                ? onlineEstimates[0]
                : (MaxLairBotPhase.Idle, 1, 3);

            var ahead = pos - 1;
            var totalMin = curMin + (ahead * 15);
            var totalMax = curMax + (ahead * 22);

            if (ahead == 0 && phase is MaxLairBotPhase.Idle or MaxLairBotPhase.LobbyIdle or MaxLairBotPhase.Rewards)
                return "~1-3 minutes";
            if (phase is MaxLairBotPhase.Idle or MaxLairBotPhase.LobbyIdle)
                return $"~{totalMin}-{totalMax} minutes";

            return $"~{totalMin}-{totalMax} minutes ({GetPhaseDescription(phase)})";
        }

        // Simulate assigning queued requests greedily across all online bots.
        var slots = onlineEstimates.Select(e => (e.Phase, e.Min, e.Max)).ToArray();
        (MaxLairBotPhase Phase, int Min, int Max) assigned = slots[0];
        for (var i = 0; i < pos; i++)
        {   
            var bestIdx = 0;
            for (var j = 1; j < slots.Length; j++)
            {
                if (slots[j].Min < slots[bestIdx].Min || (slots[j].Min == slots[bestIdx].Min && slots[j].Max < slots[bestIdx].Max))
                    bestIdx = j;
            }

            assigned = slots[bestIdx];
            slots[bestIdx] = (assigned.Phase, assigned.Min + 15, assigned.Max + 22);
        }

        if (assigned.Min <= 1 && assigned.Max <= 3 && assigned.Phase is MaxLairBotPhase.Idle or MaxLairBotPhase.LobbyIdle or MaxLairBotPhase.Rewards)
            return "~1-3 minutes";

        return $"~{assigned.Min}-{assigned.Max} minutes";
    }

    public void SetAdventureStartLogger(Func<string, string, byte[]?, string?, string?, Task> action) => _adventureStartLogAction = action;
    public void SetBattleLogger(Func<int, string, byte[]?, Task> action) => _battleLogAction = action;
    public void SetShinyLogger(Func<string, string, byte[]?, byte[], string, Task> action) => _shinyLogAction = action;
    public void SetUserNotifier(Func<ulong, string, Task> action) => _userNotifyAction = action;
    public void SetDiscordLogger(Func<string, string, string, byte[]?, string?, string?, Task> logAction) => _discordLogAction = logAction;
    public void SetLobbyUpdateLogger(Func<string, int, IReadOnlyList<string>, byte[]?, string?, Task> action) => _lobbyUpdateLogAction = action;

    /// <summary>
    /// Sends a DM to the user. Returns false when there is no notifier or the message could not be delivered.
    /// </summary>
    public async Task<bool> NotifyUserAsync(ulong userId, string message)
    {
        if (_userNotifyAction == null || userId == 0)
            return false;
        try
        {
            await _userNotifyAction(userId, message).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"User notify error: {ex.Message}", nameof(RaidQueueInfo));
            return false;
        }
    }

    public async Task LogAdventureStartToDiscordAsync(string botKey, string bossName, byte[]? screenshot = null, string? hostName = null, string? requesterName = null)
    {
        if (_adventureStartLogAction == null)
            return;
        try
        {
            await _adventureStartLogAction(botKey, bossName, screenshot, hostName, requesterName).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Adventure start logging error: {ex.Message}", nameof(RaidQueueInfo));
        }
    }

    public async Task LogBattleToDiscordAsync(int battleNumber, string species, byte[]? screenshot)
    {
        if (_battleLogAction == null)
            return;
        try
        {
            await _battleLogAction(battleNumber, species, screenshot).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Battle logging error: {ex.Message}", nameof(RaidQueueInfo));
        }
    }

    public async Task LogShinyToDiscordAsync(string title, string stats, byte[]? screenshot, byte[] pkData, string fileName)
    {
        if (_shinyLogAction == null)
            return;
        try
        {
            await _shinyLogAction(title, stats, screenshot, pkData, fileName).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Shiny logging error: {ex.Message}", nameof(RaidQueueInfo));
        }
    }

    public async Task LogRaidToDiscordAsync(string botKey, string bossName, string raidCode, byte[]? screenshot = null, string? hostName = null, string? requesterName = null)
    {
        if (_discordLogAction == null)
            return;
        try
        {
            await _discordLogAction(botKey, bossName, raidCode, screenshot, hostName, requesterName).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Discord logging error: {ex.Message}", nameof(RaidQueueInfo));
        }
    }

    public async Task UpdateRaidLobbyOnDiscordAsync(string botKey, int playerCount, IReadOnlyList<string> playerNames, byte[]? screenshot = null, string? hostNameOverride = null)
    {
        if (_lobbyUpdateLogAction == null)
            return;
        try
        {
            await _lobbyUpdateLogAction(botKey, playerCount, playerNames, screenshot, hostNameOverride).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogUtil.LogError($"Lobby embed update error: {ex.Message}", nameof(RaidQueueInfo));
        }
    }

    private BotRuntimeState GetOrCreateBotLocked(string botKey)
    {
        if (!_bots.TryGetValue(botKey, out var state))
        {
            state = new BotRuntimeState();
            _bots[botKey] = state;
        }
        return state;
    }

    private bool IsUserCurrentlyRaiding(ulong userId)
    {
        lock (_botLock)
            return _bots.Values.Any(b => b.ActiveRaid?.UserId == userId);
    }

    private TimeSpan GetCooldownRemainingLocked(ulong userId)
    {
        if (settings.UserCooldownSeconds <= 0 || !_lastRaidStartByUser.TryGetValue(userId, out var last))
            return TimeSpan.Zero;

        var remaining = TimeSpan.FromSeconds(settings.UserCooldownSeconds) - (DateTimeOffset.UtcNow - last);
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private void RefreshIntervalToggleLocked()
    {
        if (settings.QueueToggleMode != QueueOpening.Interval)
            return;

        var elapsed = (DateTimeOffset.UtcNow - _lastToggleUtc).TotalSeconds;
        if (settings.CanQueue && settings.IntervalOpenFor > 0 && elapsed >= settings.IntervalOpenFor)
        {
            settings.CanQueue = false;
            _lastToggleUtc = DateTimeOffset.UtcNow;
        }
        else if (!settings.CanQueue && settings.IntervalCloseFor > 0 && elapsed >= settings.IntervalCloseFor)
        {
            settings.CanQueue = true;
            _lastToggleUtc = DateTimeOffset.UtcNow;
        }
    }

    private void CheckThresholdUnlockLocked()
    {
        if (settings.QueueToggleMode == QueueOpening.Threshold && !settings.CanQueue && _entries.Count <= settings.ThresholdUnlock)
        {
            settings.CanQueue = true;
            _lastToggleUtc = DateTimeOffset.UtcNow;
        }
    }

    public static string GetAdventureCompletionEstimate(MaxLairBotPhase phase)
    {
        var (min, max) = ComputePhaseEstimate(phase, 0);
        return $"Est. Completion: ~{min}-{max} minutes";
    }

    private static (int Min, int Max) ComputePhaseEstimate(MaxLairBotPhase phase, int elapsedMin)
    {
        var (curMin, curMax, credit) = phase switch
        {
            MaxLairBotPhase.Idle or MaxLairBotPhase.LobbyIdle => (1, 3, 0),
            MaxLairBotPhase.Rewards => (1, 3, 0),
            MaxLairBotPhase.Battle4 => (2, 5, Math.Min(elapsedMin, 1)),
            MaxLairBotPhase.Battle3 => (5, 9, Math.Min(elapsedMin, 2)),
            MaxLairBotPhase.Battle2 => (8, 13, Math.Min(elapsedMin, 2)),
            MaxLairBotPhase.Battle1 => (11, 18, Math.Min(elapsedMin, 2)),
            MaxLairBotPhase.Starting => (13, 20, Math.Min(elapsedMin, 2)),
            MaxLairBotPhase.LobbyRequested => (15, 22, Math.Min(elapsedMin, 2)),
            _ => (1, 3, 0),
        };

        curMin = Math.Max(1, curMin - credit);
        curMax = Math.Max(curMin + 1, curMax - credit);
        return (curMin, curMax);
    }
}

