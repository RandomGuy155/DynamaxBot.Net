using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static System.Buffers.Binary.BinaryPrimitives;
using static SysBot.Base.SwitchOffsetTypeUtil;

namespace SysBot.Base;

/// <summary>
/// Connection to a Nintendo Switch hosting the sys-module via a socket (Wi-Fi).
/// </summary>
/// <remarks>
/// Interactions are performed asynchronously.
/// </remarks>
public sealed class SwitchSocketAsync : SwitchSocket, ISwitchConnectionAsync
{
    private SwitchSocketAsync(IWirelessConnectionConfig cfg) : base(cfg) { }

    public static SwitchSocketAsync CreateInstance(IWirelessConnectionConfig cfg)
    {
        return new SwitchSocketAsync(cfg);
    }

    public override void Connect()
    {
        if (Connected)
        {
            Log("Already connected prior, skipping initial connection.");
            return;
        }

        Log("Connecting to device...");
        var result = Connection.BeginConnect(Info.IP, Info.Port, null, null);
        var success = result.AsyncWaitHandle.WaitOne(5000, true);
        if (!success || !Connection.Connected)
        {
            InitializeSocket();
            throw new Exception("Failed to connect to device.");
        }
        Connection.EndConnect(result);
        Log("Connected!");
        Label = Name;
    }

    public override void Reset()
    {
        if (Connected)
            Disconnect();
        else
            InitializeSocket();
        Connect();
    }

    public override void Disconnect()
    {
        Log("Disconnecting from device...");
        var result = Connection.BeginDisconnect(false, null, null);
        var success = result.AsyncWaitHandle.WaitOne(5000, true);
        if (!success || Connection.Connected)
        {
            InitializeSocket();
            throw new Exception("Failed to disconnect from device.");
        }
        Connection.EndDisconnect(result);
        Log("Disconnected! Resetting Socket.");
        InitializeSocket();
    }

    /// <summary> Only call this if you are sending small commands. </summary>
    public ValueTask<int> SendAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        => Connection.SendAsync(buffer, token);

    private async Task<byte[]> ReadBytesFromCmdAsync(ReadOnlyMemory<byte> cmd, int length, CancellationToken token)
    {
        try
        {
            await SendAsync(cmd, token).ConfigureAwait(false);
            var size = (length * 2) + 1;
            var buffer = ArrayPool<byte>.Shared.Rent(size);
            try
            {
                var mem = buffer.AsMemory()[..size];
                await Connection.ReceiveAsync(mem, token).ConfigureAwait(false);
                return DecodeResult(mem, length);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer, true);
            }
        }
        catch (Exception ex)
        {
            Log($"{nameof(ReadBytesFromCmdAsync)} failed: {ex.Message}");
            return [];
        }
    }

    private static byte[] DecodeResult(ReadOnlyMemory<byte> buffer, int length)
    {
        try
        {
            var result = new byte[length];
            if (buffer.Length < 1)
                return [];
            var span = buffer.Span[..^1]; // Last byte is always a terminator
            Decoder.LoadHexBytesTo(span, result);
            return result;
        }
        catch (Exception)
        {
            return [];
        }
    }

    public Task<byte[]> ReadBytesAsync(uint offset, int length, CancellationToken token) => Read(Heap, offset, length, token);
    public Task<byte[]> ReadBytesMainAsync(ulong offset, int length, CancellationToken token) => Read(Main, offset, length, token);
    public Task<byte[]> ReadBytesAbsoluteAsync(ulong offset, int length, CancellationToken token) => Read(Absolute, offset, length, token);

    public Task<byte[]> ReadBytesMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token) => ReadMulti(Heap, offsetSizes, token);
    public Task<byte[]> ReadBytesMainMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token) => ReadMulti(Main, offsetSizes, token);
    public Task<byte[]> ReadBytesAbsoluteMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token) => ReadMulti(Absolute, offsetSizes, token);

    public Task WriteBytesAsync(ReadOnlyMemory<byte> data, uint offset, CancellationToken token) => Write(Heap, data, offset, token);
    public Task WriteBytesMainAsync(ReadOnlyMemory<byte> data, ulong offset, CancellationToken token) => Write(Main, data, offset, token);
    public Task WriteBytesAbsoluteAsync(ReadOnlyMemory<byte> data, ulong offset, CancellationToken token) => Write(Absolute, data, offset, token);

    public async Task<ulong> GetMainNsoBaseAsync(CancellationToken token)
    {
        try
        {
            byte[] baseBytes = await ReadBytesFromCmdAsync(SwitchCommand.GetMainNsoBase(), sizeof(ulong), token).ConfigureAwait(false);
            if (baseBytes.Length < sizeof(ulong))
            {
                Log($"{nameof(GetMainNsoBaseAsync)}: Invalid response length");
                return 0;
            }
            return ReadUInt64BigEndian(baseBytes);
        }
        catch (Exception ex)
        {
            Log($"{nameof(GetMainNsoBaseAsync)} failed: {ex.Message}");
            return 0;
        }
    }

    public async Task<ulong> GetHeapBaseAsync(CancellationToken token)
    {
        try
        {
            var baseBytes = await ReadBytesFromCmdAsync(SwitchCommand.GetHeapBase(), sizeof(ulong), token).ConfigureAwait(false);
            if (baseBytes.Length < sizeof(ulong))
            {
                Log($"{nameof(GetHeapBaseAsync)}: Invalid response length");
                return 0;
            }
            return ReadUInt64BigEndian(baseBytes);
        }
        catch (Exception ex)
        {
            Log($"{nameof(GetHeapBaseAsync)} failed: {ex.Message}");
            return 0;
        }
    }

    public async Task<string> GetTitleID(CancellationToken token)
    {
        try
        {
            var bytes = await ReadRaw(SwitchCommand.GetTitleID(), 17, token).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                Log($"{nameof(GetTitleID)}: Invalid response");
                return string.Empty;
            }
            return Encoding.ASCII.GetString(bytes).Trim();
        }
        catch (Exception ex)
        {
            Log($"{nameof(GetTitleID)} failed: {ex.Message}");
            return string.Empty;
        }
    }

    public async Task<string> GetBotbaseVersion(CancellationToken token)
    {
        try
        {
            // Allows up to 9 characters for version, and trims extra '\0' if unused.
            var bytes = await ReadRaw(SwitchCommand.GetBotbaseVersion(), 10, token).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                Log($"{nameof(GetBotbaseVersion)}: Invalid response");
                return string.Empty;
            }
            return Encoding.ASCII.GetString(bytes).Trim('\0');
        }
        catch (Exception ex)
        {
            Log($"{nameof(GetBotbaseVersion)} failed: {ex.Message}");
            return string.Empty;
        }
    }

    public async Task<string> GetGameInfo(string info, CancellationToken token)
    {
        try
        {
            var bytes = await ReadRaw(SwitchCommand.GetGameInfo(info), 17, token).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                Log($"{nameof(GetGameInfo)}: Invalid response");
                return string.Empty;
            }
            return Encoding.ASCII.GetString(bytes).Trim('\0', '\n');
        }
        catch (Exception ex)
        {
            Log($"{nameof(GetGameInfo)} failed: {ex.Message}");
            return string.Empty;
        }
    }

    public async Task<bool> IsProgramRunning(ulong pid, CancellationToken token)
    {
        try
        {
            var bytes = await ReadRaw(SwitchCommand.IsProgramRunning(pid), 17, token).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                Log($"{nameof(IsProgramRunning)}: Invalid response");
                return false;
            }
            return ulong.TryParse(Encoding.ASCII.GetString(bytes).Trim(), out var value) && value == 1;
        }
        catch (Exception ex)
        {
            Log($"{nameof(IsProgramRunning)} failed: {ex.Message}");
            return false;
        }
    }

    private async Task<byte[]> Read(ICommandBuilder b, ulong offset, int length, CancellationToken token)
    {
        if (length <= MaximumTransferSize)
        {
            var cmd = b.Peek(offset, length);
            return await ReadBytesFromCmdAsync(cmd, length, token).ConfigureAwait(false);
        }

        byte[] result = new byte[length];
        for (int i = 0; i < length; i += MaximumTransferSize)
        {
            int len = MaximumTransferSize;
            int delta = length - i;
            if (delta < MaximumTransferSize)
                len = delta;

            var cmd = b.Peek(offset + (uint)i, len);
            var bytes = await ReadBytesFromCmdAsync(cmd, len, token).ConfigureAwait(false);
            bytes.CopyTo(result, i);
            await Task.Delay((MaximumTransferSize / DelayFactor) + BaseDelay, token).ConfigureAwait(false);
        }
        return result;
    }

    private Task<byte[]> ReadMulti(ICommandBuilder b, IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token)
    {
        var totalSize = offsetSizes.Values.Sum();
        var cmd = b.PeekMulti(offsetSizes);
        return ReadBytesFromCmdAsync(cmd, totalSize, token);
    }

    private async Task Write(ICommandBuilder b, ReadOnlyMemory<byte> data, ulong offset, CancellationToken token)
    {
        if (data.Length <= MaximumTransferSize)
        {
            var cmd = b.Poke(offset, data.Span);
            await SendAsync(cmd, token).ConfigureAwait(false);
            return;
        }
        int byteCount = data.Length;
        for (int i = 0; i < byteCount; i += MaximumTransferSize)
        {
            var length = byteCount - i;
            if (length > MaximumTransferSize)
                length = MaximumTransferSize;
            var cmd = GetPoke(b, data.Span, offset, i, length);
            await SendAsync(cmd, token).ConfigureAwait(false);
            await Task.Delay((MaximumTransferSize / DelayFactor) + BaseDelay, token).ConfigureAwait(false);
        }
    }

    private static byte[] GetPoke(ICommandBuilder b, ReadOnlySpan<byte> data, ulong offset, int i, int length)
    {
        var slice = data.Slice(i, length);
        return b.Poke(offset + (uint)i, slice);
    }

    public async Task<byte[]> ReadRaw(ReadOnlyMemory<byte> command, int length, CancellationToken token)
    {
        try
        {
            await SendAsync(command, token).ConfigureAwait(false);
            var buffer = new byte[length];
            await Connection.ReceiveAsync(buffer, token).ConfigureAwait(false);
            return buffer;
        }
        catch (Exception ex)
        {
            Log($"{nameof(ReadRaw)} failed: {ex.Message}");
            return [];
        }
    }

    public async Task SendRaw(ReadOnlyMemory<byte> command, CancellationToken token)
    {
        try
        {
            await SendAsync(command, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log($"{nameof(SendRaw)} failed: {ex.Message}");
        }
    }

    public async Task<byte[]> PixelPeek(CancellationToken token)
    {
        if (!Connection.Connected)
            return [];

        Connection.ReceiveTimeout = 1_000;
        try
        {
            DrainAvailableBytes();

            await SendAsync(SwitchCommand.PixelPeek(), token).ConfigureAwait(false);
            await Task.Delay((Connection.ReceiveBufferSize / DelayFactor) + BaseDelay, token).ConfigureAwait(false);

            List<byte> buffer = [];
            var sw = Stopwatch.StartNew();
            while ((buffer.Count == 0 || buffer[^1] != (byte)'\n') && sw.ElapsedMilliseconds < 15_000)
            {
                if (token.IsCancellationRequested)
                    break;

                int available = Connection.Available;
                if (available > 0)
                {
                    var chunk = new byte[available];
                    int read = Connection.Receive(chunk, 0, available, SocketFlags.None);
                    if (read == 0)
                        break;
                    buffer.AddRange(chunk.AsSpan(0, read));
                }
                else
                {
                    await Task.Delay(50, token).ConfigureAwait(false);
                }
            }

            if (buffer.Count == 0 || buffer[^1] != (byte)'\n')
            {
                Log($"{nameof(PixelPeek)} timed out waiting for screenshot data.");
                if (buffer.Count > 0)
                    await DrainToNewlineAsync().ConfigureAwait(false);
                return [];
            }

            var hex = CollectionsMarshal.AsSpan(buffer);
            while (hex.Length > 0 && hex[^1] is (byte)'\n' or (byte)'\r')
                hex = hex[..^1];

            if (hex.Length < 2 || (hex.Length & 1) != 0)
            {
                Log($"{nameof(PixelPeek)} received malformed screenshot data ({hex.Length} chars).");
                return [];
            }

            return Decoder.ConvertHexByteStringToBytes(hex);
        }
        catch (OperationCanceledException)
        {
            Log($"{nameof(PixelPeek)} timed out or was cancelled.");
            await DrainToNewlineAsync().ConfigureAwait(false);
            return [];
        }
        catch (Exception ex)
        {
            Log($"{nameof(PixelPeek)} failed: {ex.Message}");
            DrainAvailableBytes();
            return [];
        }
        finally
        {
            Connection.ReceiveTimeout = 0;
        }
    }

    private void DrainAvailableBytes()
    {
        if (!Connection.Connected)
            return;

        byte[] scratch = new byte[4096];
        while (Connection.Available > 0)
        {
            int toRead = Math.Min(Connection.Available, scratch.Length);
            int read = Connection.Receive(scratch, 0, toRead, SocketFlags.None);
            if (read <= 0)
                break;
        }
    }

    private async Task DrainToNewlineAsync()
    {
        if (!Connection.Connected)
            return;

        byte[] scratch = new byte[4096];
        var idleRounds = 0;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 2_000 && idleRounds < 6)
        {
            int available = Connection.Available;
            if (available > 0)
            {
                idleRounds = 0;
                int toRead = Math.Min(available, scratch.Length);
                int read = Connection.Receive(scratch, 0, toRead, SocketFlags.None);
                if (read <= 0 || scratch.AsSpan(0, read).Contains((byte)'\n'))
                    break;
            }
            else
            {
                idleRounds++;
                await Task.Delay(50).ConfigureAwait(false);
            }
        }
    }

    public Task<byte[]> PointerPeek(int size, IEnumerable<long> jumps, CancellationToken token)
    {
        return ReadBytesFromCmdAsync(SwitchCommand.PointerPeek(jumps, size), size, token);
    }

    public async Task PointerPoke(ReadOnlyMemory<byte> data, IEnumerable<long> jumps, CancellationToken token)
    {
        await SendAsync(SwitchCommand.PointerPoke(jumps, data.Span), token).ConfigureAwait(false);
    }

    public async Task<ulong> PointerAll(IEnumerable<long> jumps, CancellationToken token)
    {
        try
        {
            var offsetBytes = await ReadBytesFromCmdAsync(SwitchCommand.PointerAll(jumps), sizeof(ulong), token).ConfigureAwait(false);
            if (offsetBytes.Length < sizeof(ulong))
            {
                Log($"{nameof(PointerAll)}: Invalid response length {offsetBytes.Length}");
                return 0;
            }
            // Sent visually (big-endian, thanks); interpret as such.
            return ReadUInt64BigEndian(offsetBytes);
        }
        catch (Exception ex)
        {
            Log($"{nameof(PointerAll)} failed: {ex.Message}");
            return 0;
        }
    }

    public async Task<ulong> PointerRelative(IEnumerable<long> jumps, CancellationToken token)
    {
        try
        {
            var offsetBytes = await ReadBytesFromCmdAsync(SwitchCommand.PointerRelative(jumps), sizeof(ulong), token).ConfigureAwait(false);
            if (offsetBytes.Length < sizeof(ulong))
            {
                Log($"{nameof(PointerRelative)}: Invalid response length {offsetBytes.Length}");
                return 0;
            }
            // Sent visually (big-endian, thanks); interpret as such.
            return ReadUInt64BigEndian(offsetBytes);
        }
        catch (Exception ex)
        {
            Log($"{nameof(PointerRelative)} failed: {ex.Message}");
            return 0;
        }
    }

    private async Task<(bool, T)> TryReadInternal<T>(Func<ulong, int, CancellationToken, Task<byte[]>> readMethod, ulong offset, CancellationToken token) where T : unmanaged
    {
        try
        {
            int size = Marshal.SizeOf<T>();
            var data = await readMethod(offset, size, token).ConfigureAwait(false);
            if (data.Length < size)
                return (false, default);

            if (!BitConverter.IsLittleEndian)
                Array.Reverse(data, 0, size);

            var value = MemoryMarshal.Read<T>(data);
            return (true, value);
        }
        catch (Exception ex)
        {
            Log($"{nameof(TryReadInternal)}<{typeof(T).Name}> failed: {ex.Message}");
            return (false, default);
        }
    }

    public Task<(bool Success, T Value)> TryReadMain<T>(ulong offset, CancellationToken token) where T : unmanaged
        => TryReadInternal<T>(ReadBytesMainAsync, offset, token);

    public Task<(bool Success, T Value)> TryReadAbsolute<T>(ulong offset, CancellationToken token) where T : unmanaged
        => TryReadInternal<T>(ReadBytesAbsoluteAsync, offset, token);
}
