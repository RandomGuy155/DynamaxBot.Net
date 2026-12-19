using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SysBot.Pokemon;

/// <summary>
/// Manager for Max Lair online raid requests from Discord.
/// </summary>
public sealed class MaxLairRaidManager
{
    private readonly Lock _queueLock = new();
    private readonly Queue<MaxLairRaidRequest> _raidQueue = new();
    private volatile bool _isOnline;

    // Discord logger callbacks with screenshot support
    private Func<string, string, byte[]?, string?, Task>? _discordLogAction;
    private Func<int, IReadOnlyList<string>, byte[]?, string?, Task>? _lobbyUpdateLogAction;
    private Func<string, byte[]?, string?, Task>? _adventureStartLogAction;
    private Func<int, string, byte[]?, Task>? _battleLogAction;
    private Func<string, string, byte[]?, byte[], string, Task>? _shinyLogAction;

    // Sends a direct message to a Discord user. Set by the Discord layer, which owns the client.
    private Func<ulong, string, Task>? _userNotifyAction;

    public int QueueCount
    {
        get
        {
            lock (_queueLock)
                return _raidQueue.Count;
        }
    }

    public bool IsOnline => _isOnline;
    public MaxLairRaidRequest? CurrentRaid { get; private set; }
    public bool HasDiscordLogger => _discordLogAction != null;

    public void SetAdventureStartLogger(Func<string, byte[]?, string?, Task> action) => _adventureStartLogAction = action;
    public void SetBattleLogger(Func<int, string, byte[]?, Task> action) => _battleLogAction = action;
    public void SetShinyLogger(Func<string, string, byte[]?, byte[], string, Task> action) => _shinyLogAction = action;
    public void SetUserNotifier(Func<ulong, string, Task> action) => _userNotifyAction = action;

    public void SetDiscordLogger(Func<string, string, byte[]?, string?, Task> logAction) => _discordLogAction = logAction;
    public void SetLobbyUpdateLogger(Func<int, IReadOnlyList<string>, byte[]?, string?, Task> action) => _lobbyUpdateLogAction = action;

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
            Debug.WriteLine($"User notify error: {ex.Message}");
            return false;
        }
    }

    public async Task LogAdventureStartToDiscordAsync(string bossName, byte[]? screenshot = null, string? hostName = null)
    {
        if (_adventureStartLogAction == null)
            return;

        try
        {
            await _adventureStartLogAction(bossName, screenshot, hostName).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Adventure start logging error: {ex.Message}");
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
            Debug.WriteLine($"Battle logging error: {ex.Message}");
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
            Debug.WriteLine($"Shiny logging error: {ex.Message}");
        }
    }

    public async Task LogRaidToDiscordAsync(string bossName, string raidCode, byte[]? screenshot = null, string? hostName = null)
    {
        if (_discordLogAction == null)
            return;

        try
        {
            await _discordLogAction(bossName, raidCode, screenshot, hostName).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Discord logging error: {ex.Message}");
        }
    }

    public async Task UpdateRaidLobbyOnDiscordAsync(int playerCount, IReadOnlyList<string> playerNames, byte[]? screenshot = null, string? hostNameOverride = null)
    {
        if (_lobbyUpdateLogAction == null)
            return;

        try
        {
            await _lobbyUpdateLogAction(playerCount, playerNames, screenshot, hostNameOverride).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Lobby embed update error: {ex.Message}");
        }
    }

    /// <summary>
    /// Gets the 1-based position of the user's oldest waiting request, or 0 if they have none queued.
    /// </summary>
    public int GetQueuePosition(ulong userId)
    {
        lock (_queueLock)
        {
            var index = 0;
            foreach (var request in _raidQueue)
            {
                index++;
                if (request.UserId == userId)
                    return index;
            }
            return 0;
        }
    }

    /// <summary>
    /// Gets the user's oldest waiting request, or null if they have none queued.
    /// </summary>
    public MaxLairRaidRequest? GetQueuedRequest(ulong userId)
    {
        lock (_queueLock)
        {
            foreach (var request in _raidQueue)
            {
                if (request.UserId == userId)
                    return request;
            }
            return null;
        }
    }

    /// <summary>
    /// Add a raid request to the queue.
    /// </summary>
    public void EnqueueRaid(MaxLairRaidRequest request)
    {
        lock (_queueLock)
            _raidQueue.Enqueue(request);
    }

    /// <summary>
    /// Get the next raid request.
    /// </summary>
    public MaxLairRaidRequest? GetNextRaid()
    {
        lock (_queueLock)
        {
            if (!_raidQueue.TryDequeue(out var raid))
                return null;

            CurrentRaid = raid;
            return raid;
        }
    }

    public void ClearCurrentRaid() => CurrentRaid = null;

    /// <summary>
    /// Set online status.
    /// </summary>
    public void SetOnlineStatus(bool online) => _isOnline = online;

    /// <summary>
    /// Clear all queued raids.
    /// </summary>
    public void ClearQueue()
    {
        lock (_queueLock)
            _raidQueue.Clear();
        CurrentRaid = null;
    }

    /// <summary>
    /// Removes all queued requests belonging to the specified Discord user. Returns how many were removed.
    /// </summary>
    public int CancelUserRequests(ulong userId)
    {
        lock (_queueLock)
        {
            if (_raidQueue.Count == 0)
                return 0;

            List<MaxLairRaidRequest> kept = new(_raidQueue.Count);
            var removed = 0;
            while (_raidQueue.TryDequeue(out var item))
            {
                if (item.UserId == userId)
                    removed++;
                else
                    kept.Add(item);
            }
            foreach (var item in kept)
                _raidQueue.Enqueue(item);
            return removed;
        }
    }
}
