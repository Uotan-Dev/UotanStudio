using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Transports.Abstractions;

namespace UotanStudio.Comm.Protocols.Diag;

public sealed partial class DiagSession
{
    private const int MaximumDirectoryEntries = 65536;
    private const int DirectoryHeaderBytes = 9 * sizeof(uint);
    private const uint WriteCreateTruncate = 0x241;
    private const uint RegularFileOwnerReadWrite = 0x8180;
    private readonly ushort _efsSubsystemId = DiagConstants.Efs2SubsystemId;

    /// <summary>
    /// Selects the EFS2 subsystem for this session without retrying operations on another subsystem.
    /// <para>选择本会话使用的 EFS2 子系统，不向其他子系统重试操作。</para>
    /// </summary>
    /// <param name="transport">Caller-owned transport. <para>调用方持有的传输。</para></param>
    /// <param name="timeoutMs">Exchange timeout in milliseconds. <para>单次交换超时毫秒数。</para></param>
    /// <param name="efsSubsystemId">Standard (0x13) or alternate (0x3E). <para>标准 (0x13) 或备用 (0x3E)。</para></param>
    public DiagSession(ICommTransport transport, int? timeoutMs, ushort efsSubsystemId) : this(transport, timeoutMs)
    {
        if (efsSubsystemId is not (DiagConstants.Efs2SubsystemId or DiagConstants.Efs2AlternateSubsystemId))
        {
            throw new ArgumentOutOfRangeException(nameof(efsSubsystemId));
        }

        _efsSubsystemId = efsSubsystemId;
    }

    /// <summary>
    /// Lists one EFS directory.
    /// <para>列出一个 EFS 目录。</para>
    /// </summary>
    /// <param name="path">The directory path. <para>目录路径。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>Entry names with their type flags. <para>条目名与类型标志。</para></returns>
    public async Task<IReadOnlyList<(string Name, bool IsDirectory)>> ListEfsDirectoryAsync(string path,
        CancellationToken cancellationToken = default)
    {
        var open = EncodePath(path);
        return await WithHandleAsync<IReadOnlyList<(string Name, bool IsDirectory)>>(
            DiagConstants.Efs2OpenDirectory, open, async handle =>
            {
                var entries = new List<(string, bool)>();
                for (var sequence = 1u; ; sequence++)
                {
                    var reply = await ExchangeEfs2Async(DiagConstants.Efs2ReadDirectory, Words(handle, sequence),
                        cancellationToken).ConfigureAwait(false);
                    var type = Word(reply, 12);
                    var name = DecodeEntryName(reply, type);
                    if (name.Length == 0)
                    {
                        return entries;
                    }

                    if (entries.Count == MaximumDirectoryEntries)
                    {
                        throw new DiagException("EFS2 directory exceeds the entry limit.");
                    }

                    entries.Add((name, type == 1));
                }
            }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads one EFS file. Large files are walked in chunks until the device reports EOF.
    /// <para>读取一个 EFS 文件。大文件按块循环读取，直到设备报告文件结束。</para>
    /// </summary>
    /// <param name="path">The file path. <para>文件路径。</para></param>
    /// <param name="maximumBytes">The accepted file size upper bound.
    /// <para>接受的文件大小上限。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The file content. <para>文件内容。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The file exceeds <paramref name="maximumBytes"/>.
    /// <para>文件超过 <paramref name="maximumBytes"/>。</para></exception>
    public async Task<byte[]> ReadEfsFileAsync(string path, long maximumBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        var limit = Math.Min(maximumBytes, Array.MaxLength);
        var open = OpenBody(path, false);
        return await WithHandleAsync(DiagConstants.Efs2Open, open, async handle =>
        {
            using var data = new MemoryStream();
            while (true)
            {
                var requested = (uint)Math.Min(DiagConstants.MaxEfsChunkBytes, limit - data.Length + 1);
                var reply = await ExchangeEfs2Async(DiagConstants.Efs2Read,
                    Words(handle, requested, (uint)data.Length), cancellationToken).ConfigureAwait(false);
                var count = Word(reply, 8);
                if (count == 0)
                {
                    return data.ToArray();
                }

                if (count > limit - data.Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(maximumBytes),
                        $"The EFS file exceeds the accepted {limit} bytes.");
                }

                data.Write(reply.AsSpan(16));
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates or truncates one EFS file with the given content. Writing device EFS state is a
    /// configuration change; callers must gate it themselves.
    /// <para>用给定内容创建或截断一个 EFS 文件。写入设备 EFS 状态属于配置变更；调用方必须自行把关。</para>
    /// </summary>
    /// <param name="path">The file path. <para>文件路径。</para></param>
    /// <param name="content">The file content. <para>文件内容。</para></param>
    /// <param name="confirm">Pass <see langword="true"/> to confirm the write.
    /// <para>传 <see langword="true"/> 确认写入。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <exception cref="ArgumentException">The confirmation was not given.
    /// <para>未给出确认。</para></exception>
    public async Task WriteEfsFileAsync(string path, ReadOnlyMemory<byte> content, bool confirm,
        CancellationToken cancellationToken = default)
    {
        if (!confirm)
        {
            throw new ArgumentException("Writing an EFS file requires explicit confirmation.", nameof(confirm));
        }

        var open = OpenBody(path, true);
        await WithHandleAsync(DiagConstants.Efs2Open, open, async handle =>
        {
            var offset = 0;
            while (offset < content.Length)
            {
                var count = Math.Min(DiagConstants.MaxEfsChunkBytes, content.Length - offset);
                var body = new byte[8 + count];
                BinaryPrimitives.WriteUInt32LittleEndian(body, handle);
                BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(4), offset);
                content.Span.Slice(offset, count).CopyTo(body.AsSpan(8));
                var reply = await ExchangeEfs2Async(DiagConstants.Efs2Write, body, cancellationToken)
                    .ConfigureAwait(false);
                offset += (int)Word(reply, 8);
            }

            return offset;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes one EFS file.
    /// <para>删除一个 EFS 文件。</para>
    /// </summary>
    /// <param name="path">The file path. <para>文件路径。</para></param>
    /// <param name="confirm">Pass <see langword="true"/> to confirm the deletion.
    /// <para>传 <see langword="true"/> 确认删除。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <exception cref="ArgumentException">The confirmation was not given.
    /// <para>未给出确认。</para></exception>
    public async Task DeleteEfsFileAsync(string path, bool confirm, CancellationToken cancellationToken = default)
    {
        if (!confirm)
        {
            throw new ArgumentException("Deleting an EFS file requires explicit confirmation.", nameof(confirm));
        }

        await ExchangeEfs2Async(DiagConstants.Efs2DeleteFile, EncodePath(path), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Rejects status queries without a preceding SYNC_NO_WAIT token.
    /// <para>拒绝不含先前 SYNC_NO_WAIT 令牌的状态查询。</para>
    /// </summary>
    /// <exception cref="NotSupportedException">No sync token is available. <para>无可用同步令牌。</para></exception>
    public Task<ushort> ReadEfsSyncStatusAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        throw new NotSupportedException("EFS2 GET_SYNC_STATUS requires a prior SYNC_NO_WAIT token.");
    }

    /// <summary>
    /// Sends a supported non-mutating EFS2 request. The caller owns any returned handle.
    /// <para>发送支持的非修改型 EFS2 请求。返回的句柄由调用方负责关闭。</para>
    /// </summary>
    /// <param name="opcode">EFS2 command. <para>EFS2 命令。</para></param>
    /// <param name="body">Command arguments. <para>命令参数。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>Complete command body including errno. <para>含错误码字段的完整命令应答体。</para></returns>
    /// <exception cref="NotSupportedException">Unknown or mutating command. <para>未知或修改型命令。</para></exception>
    public Task<byte[]> SendEfs2Async(ushort opcode, ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(body.Length, DiagConstants.MaxEfsChunkBytes + 8);
        var request = body.ToArray();
        switch (opcode)
        {
            case DiagConstants.Efs2Open when request.Length >= 8 && Word(request, 0) == 0:
                ValidatePathBytes(request.AsSpan(8));
                break;
            case DiagConstants.Efs2OpenDirectory:
            case DiagConstants.Efs2StatFile:
                ValidatePathBytes(request);
                break;
            case DiagConstants.Efs2Read when request.Length == 12
                && Word(request, 4) is > 0 and <= DiagConstants.MaxEfsChunkBytes:
            case DiagConstants.Efs2ReadDirectory when request.Length == 8 && Word(request, 4) > 0:
            case DiagConstants.Efs2Close or DiagConstants.Efs2CloseDirectory when request.Length == 4:
                break;
            default:
                throw new NotSupportedException(
                    $"Unsupported or unsafe EFS2 request {opcode}. Use confirmed operations for mutations.");
        }

        return ExchangeEfs2Async(opcode, request, cancellationToken);
    }

    private async Task<T> WithHandleAsync<T>(ushort opcode, byte[] open, Func<uint, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        var reply = await ExchangeEfs2Async(opcode, open, cancellationToken).ConfigureAwait(false);
        var handle = Word(reply, 0);
        var close = opcode == DiagConstants.Efs2Open ? DiagConstants.Efs2Close : DiagConstants.Efs2CloseDirectory;
        Exception? failure = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await operation(handle).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            try
            {
                await ExchangeEfs2Async(close, Words(handle), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception closeError) when (failure is not null)
            {
                failure.Data["Efs2CloseError"] = closeError;
            }
        }
    }

    private async Task<byte[]> ExchangeEfs2Async(ushort opcode, byte[] body, CancellationToken cancellationToken)
    {
        var request = DiagSubsysPacket.EncodeRequest(_efsSubsystemId, opcode, body);
        var reply = await ExchangeAsync(request, cancellationToken).ConfigureAwait(false);
        if (reply.Length < 4 || !reply.AsSpan(0, 4).SequenceEqual(request.AsSpan(0, 4)))
        {
            throw new DiagException($"Mismatched EFS2 dispatch header for operation {opcode}.");
        }

        var response = reply[4..];
        var errorOffset = opcode switch
        {
            DiagConstants.Efs2Open or DiagConstants.Efs2OpenDirectory => 4,
            DiagConstants.Efs2ReadDirectory => 8,
            DiagConstants.Efs2Read or DiagConstants.Efs2Write => 12,
            DiagConstants.Efs2Close or DiagConstants.Efs2CloseDirectory or DiagConstants.Efs2DeleteFile
                or DiagConstants.Efs2StatFile => 0,
            _ => throw new NotSupportedException($"Unsupported EFS2 operation {opcode}.")
        };
        if (response.Length < errorOffset + 4)
        {
            throw new DiagException($"Truncated EFS2 response for operation {opcode}.");
        }

        var status = Efs2ResultHeader.Decode(response.AsSpan(errorOffset));
        if (!status.Succeeded)
        {
            throw new DiagException($"EFS2 operation {opcode} failed with error {status.Error}.");
        }

        var valid = opcode switch
        {
            DiagConstants.Efs2Open => response.Length == 8 && Word(response, 0) <= int.MaxValue,
            DiagConstants.Efs2OpenDirectory => response.Length == 8 && Word(response, 0) != uint.MaxValue,
            DiagConstants.Efs2ReadDirectory => response.Length >= DirectoryHeaderBytes
                && response.AsSpan(0, 8).SequenceEqual(body),
            DiagConstants.Efs2Read => Word(response, 0) == Word(body, 0) && Word(response, 4) == Word(body, 8)
                && Word(response, 8) <= Word(body, 4) && Word(response, 8) == response.Length - 16,
            DiagConstants.Efs2Write => response.Length == 16 && response.AsSpan(0, 8).SequenceEqual(body.AsSpan(0, 8))
                && Word(response, 8) > 0 && Word(response, 8) <= body.Length - 8,
            DiagConstants.Efs2StatFile => response.Length == 28,
            _ => response.Length == 4
        };
        if (!valid)
        {
            throw new DiagException($"Invalid EFS2 response length, count or echo for operation {opcode}.");
        }

        return response;
    }

    private static uint Word(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));

    private static byte[] Words(params ReadOnlySpan<uint> values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), values[i]);
        }

        return bytes;
    }

    private static byte[] OpenBody(string path, bool write)
    {
        var options = write ? Words(WriteCreateTruncate, RegularFileOwnerReadWrite) : Words(0, 0);
        return [.. options, .. EncodePath(path)];
    }

    private static byte[] EncodePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!path.StartsWith('/'))
        {
            throw new ArgumentException("The EFS path must be absolute.", nameof(path));
        }

        return DiagSubsysPacket.EncodeEfsString(path);
    }

    private static void ValidatePathBytes(ReadOnlySpan<byte> path)
    {
        if (path.Length is < 2 or > DiagConstants.MaxEfsPathBytes
            || path[0] != '/' || path.IndexOf((byte)0) != path.Length - 1)
        {
            throw new ArgumentException("Invalid EFS2 path.", nameof(path));
        }

        _ = DiagSubsysPacket.StrictUtf8.GetCharCount(path);
    }

    private static string DecodeEntryName(byte[] reply, uint type)
    {
        var bytes = reply.AsSpan(DirectoryHeaderBytes);
        if (bytes.Length > DiagConstants.MaxEfsPathBytes)
        {
            throw new DiagException("EFS2 directory entry name exceeds the path limit.");
        }

        if (type == 0 && !bytes.ContainsAnyExcept((byte)0))
        {
            return string.Empty;
        }

        var end = bytes.IndexOf((byte)0);
        if (end <= 0 || bytes[end..].ContainsAnyExcept((byte)0) || bytes[..end].Contains((byte)'/'))
        {
            throw new DiagException("Invalid EFS2 directory entry name.");
        }

        try
        {
            return DiagSubsysPacket.StrictUtf8.GetString(bytes[..end]);
        }
        catch (DecoderFallbackException)
        {
            throw new DiagException("Invalid UTF-8 in EFS2 directory entry.");
        }
    }
}