using System.Buffers.Binary;
using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Ext4.Journal;

internal sealed class Jbd2Parser
{
    private const uint BlockTypeDescriptor = 1;

    private const uint BlockTypeCommit = 2;

    private const uint BlockTypeSuperblockV1 = 3;

    private const uint BlockTypeSuperblockV2 = 4;

    private const uint BlockTypeRevoke = 5;

    private const uint FlagEscape = 0x1;

    private const uint FlagSameUuid = 0x2;

    private const uint FlagDeleted = 0x4;

    private const uint FlagLastTag = 0x8;

    private const uint KnownTagFlags = FlagEscape | FlagSameUuid | FlagDeleted | FlagLastTag;

    private const int MaxBlocksPerTransaction = 1 << 20;

    private const uint MaximumJournalBlocks = 16_000_000;

    public sealed record CommittedTransaction(uint Sequence, Dictionary<long, byte[]> BlockMap, HashSet<long> RevokedBlocks);

    /// <summary>
    /// Validates the journal superblock feature flags and geometry before any log block is read.
    /// <para>在读取任何日志块之前校验日志超级块特性标志与几何。</para>
    /// </summary>
    /// <param name="journalSb">Parsed journal superblock.
    /// <para>已解析的日志超级块。</para></param>
    /// <exception cref="FileSystemUnsupportedFeatureException">Fast commit, checksum v1, unknown incompatible features or read-only compatible features are set.
    /// <para>设置了快速提交、v1 校验和、未知不兼容特性或只读兼容特性。</para></exception>
    /// <exception cref="FileSystemCorruptedException">Checksum features conflict, or the block size, journal length, first block or start block is invalid.
    /// <para>校验和特性冲突，或块大小、日志长度、首块、起始块非法。</para></exception>
    internal static void ValidateSuperblock(JournalSuperblock journalSb)
    {
        ArgumentNullException.ThrowIfNull(journalSb);
        if (journalSb.HasFastCommit)
        {
            throw new FileSystemUnsupportedFeatureException("JBD2 fast commit replay is not supported.");
        }

        if (journalSb.HasChecksumCompat)
        {
            throw new FileSystemUnsupportedFeatureException("JBD2 checksum v1 replay is not supported.");
        }

        const uint knownIncompat = JournalSuperblock.FeatureIncompatRevoke
            | JournalSuperblock.FeatureIncompat64Bit
            | JournalSuperblock.FeatureIncompatAsyncCommit
            | JournalSuperblock.FeatureIncompatCsumV2
            | JournalSuperblock.FeatureIncompatCsumV3
            | JournalSuperblock.FeatureIncompatFastCommit;
        var unknownIncompat = journalSb.FeatureIncompat & ~knownIncompat;
        if (unknownIncompat != 0)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"JBD2 journal has unsupported incompatible features: 0x{unknownIncompat:X8}.");
        }

        if (journalSb.FeatureRoCompat != 0)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"JBD2 journal has unsupported read-only compatible features: 0x{journalSb.FeatureRoCompat:X8}.");
        }

        if (journalSb.HasCsumV2 && journalSb.HasCsumV3)
        {
            throw new FileSystemCorruptedException("JBD2 journal declares both checksum v2 and v3.");
        }

        var blockSize = journalSb.BlockSize;
        if (blockSize < 1024 || blockSize > 65536 || (blockSize & (blockSize - 1)) != 0)
        {
            throw new FileSystemCorruptedException($"Invalid JBD2 journal block size {blockSize}.");
        }

        var maxLen = journalSb.MaxLen;
        if (maxLen < 2 || maxLen > MaximumJournalBlocks)
        {
            throw new FileSystemCorruptedException($"Invalid JBD2 journal length {maxLen}.");
        }

        if (journalSb.First < 1 || journalSb.First >= maxLen)
        {
            throw new FileSystemCorruptedException($"Invalid JBD2 journal first block {journalSb.First}.");
        }

        if (journalSb.Start != 0 && (journalSb.Start < journalSb.First || journalSb.Start >= maxLen))
        {
            throw new FileSystemCorruptedException($"Invalid JBD2 journal start block {journalSb.Start}.");
        }
    }

    /// <summary>
    /// Scans the journal log and returns all committed transactions.
    /// <para>扫描 journal 日志并返回所有已提交事务。</para>
    /// </summary>
    /// <param name="journalSb">Parsed journal superblock supplying the start block, first sequence number, block count, block size and feature flags; a superblock without journal contents ends the scan immediately.
    /// <para>已解析的日志超级块，提供起始块号、首个事务序列号、块数、块大小与特性标志；没有日志内容时扫描立即结束。</para></param>
    /// <param name="readBlock">Reads one journal block by its 1-based block number and returns its bytes; a block shorter than the journal block size is rejected as corruption once a transaction is being read.
    /// <para>按从 1 开始的块号读取单个日志块并返回其字节；开始读取事务后，短于日志块大小的块按损坏拒绝。</para></param>
    /// <returns>Transactions holding both descriptor data and a matching commit block, in ascending sequence order; the walk covers only the consecutive blocks from the start block that keep the recorded sequence.
    /// <para>同时具备描述符数据与匹配提交块的事务，按序列号升序排列；扫描只覆盖从起始块开始且序列号连续的相邻块。</para></returns>
    /// <exception cref="FileSystemUnsupportedFeatureException">The journal declares fast commit, checksum v1, or an unknown incompatible or read-only compatible feature.
    /// <para>日志声明了快速提交、v1 校验和，或未知的不兼容/只读兼容特性。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The journal geometry, block tail checksum, tag checksum, commit checksum, revoke block or tag layout is invalid.
    /// <para>日志几何、块尾部校验和、标签校验和、提交校验和、撤销块或标签布局非法。</para></exception>
    public static List<CommittedTransaction> ScanTransactions(
        JournalSuperblock journalSb,
        Func<uint, byte[]> readBlock)
    {
        ArgumentNullException.ThrowIfNull(journalSb);
        ArgumentNullException.ThrowIfNull(readBlock);

        ValidateSuperblock(journalSb);

        if (journalSb.IsEmpty)
        {
            return [];
        }

        var blockSize = checked((int)journalSb.BlockSize);
        var maxLen = journalSb.MaxLen;
        var first = journalSb.First;

        var has64Bit = journalSb.Has64Bit;
        var hasCsumV2 = journalSb.HasCsumV2;
        var hasCsumV3 = journalSb.HasCsumV3;
        var hasCsum = hasCsumV2 || hasCsumV3;
        var csumSeed = hasCsum ? Crc32c.Compute(journalSb.Uuid, Crc32c.InitialSeed) : 0u;
        var csumSize = hasCsum ? 4 : 0;
        var transactions = new List<CommittedTransaction>();
        var expectedSequence = journalSb.Sequence;
        var nextLogBlock = journalSb.Start;
        var currentBlockMap = new Dictionary<long, byte[]>();
        var currentRevoked = new HashSet<long>();
        var currentBlockCount = 0;
        var hasDescriptor = false;
        var maxScan = checked((long)maxLen * 2);
        var finished = false;

        for (long scanned = 0; scanned < maxScan && !finished; scanned++)
        {
            var data = ReadJournalBlock(readBlock, nextLogBlock);
            nextLogBlock = NextBlock(nextLogBlock, maxLen, first);
            if (data.Length < JournalSuperblock.HeaderSize)
            {
                break;
            }

            if (BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(0, 4)) != JournalSuperblock.Magic)
            {
                break;
            }

            var blockType = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4, 4));
            var sequence = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8, 12));
            if (sequence != expectedSequence)
            {
                break;
            }

            switch (blockType)
            {
                case BlockTypeDescriptor:
                    if (data.Length < blockSize)
                    {
                        throw new FileSystemCorruptedException("JBD2 descriptor block is truncated.");
                    }

                    if (hasCsum)
                    {
                        VerifyBlockTailChecksum(data, blockSize, csumSeed, "descriptor");
                    }

                    hasDescriptor = true;
                    var tags = ParseDescriptorBlock(data, blockSize, has64Bit, hasCsumV2, hasCsumV3);
                    foreach (var tag in tags)
                    {
                        var dataJournalBlock = nextLogBlock;
                        nextLogBlock = NextBlock(nextLogBlock, maxLen, first);
                        if ((tag.Flags & FlagDeleted) != 0)
                        {
                            continue;
                        }

                        var blockData = ReadJournalBlock(readBlock, dataJournalBlock);
                        if (blockData.Length < blockSize)
                        {
                            throw new FileSystemCorruptedException("JBD2 data block is truncated.");
                        }

                        if (hasCsum)
                        {
                            VerifyTagChecksum(tag, blockData, sequence, csumSeed, blockSize, hasCsumV3);
                        }

                        if ((tag.Flags & FlagEscape) != 0)
                        {
                            blockData = (byte[])blockData.Clone();
                            BinaryPrimitives.WriteUInt32BigEndian(blockData.AsSpan(0, 4), JournalSuperblock.Magic);
                        }

                        currentBlockMap[tag.BlockNumber] = blockData;
                        currentBlockCount++;
                        if (currentBlockCount > MaxBlocksPerTransaction)
                        {
                            throw new FileSystemCorruptedException("JBD2 transaction exceeds the supported block count.");
                        }
                    }

                    break;

                case BlockTypeRevoke:
                    if (data.Length < blockSize)
                    {
                        throw new FileSystemCorruptedException("JBD2 revoke block is truncated.");
                    }

                    if (hasCsum)
                    {
                        VerifyBlockTailChecksum(data, blockSize, csumSeed, "revoke");
                    }

                    ParseRevokeBlock(data, blockSize, has64Bit, csumSize, currentRevoked);
                    break;

                case BlockTypeCommit:
                    if (data.Length < blockSize)
                    {
                        throw new FileSystemCorruptedException("JBD2 commit block is truncated.");
                    }

                    if (hasCsum)
                    {
                        VerifyCommitChecksum(data, blockSize, csumSeed);
                    }

                    if (hasDescriptor)
                    {
                        transactions.Add(new CommittedTransaction(expectedSequence, currentBlockMap, currentRevoked));
                    }

                    expectedSequence++;
                    currentBlockMap = new Dictionary<long, byte[]>();
                    currentRevoked = new HashSet<long>();
                    currentBlockCount = 0;
                    hasDescriptor = false;
                    break;

                case BlockTypeSuperblockV1:
                case BlockTypeSuperblockV2:
                    break;

                default:
                    finished = true;
                    break;
            }
        }

        return transactions;
    }

    private static byte[] ReadJournalBlock(Func<uint, byte[]> readBlock, uint blockNumber)
    {
        var data = readBlock(blockNumber);
        return data ?? throw new FileSystemCorruptedException("JBD2 journal block reader returned no data.");
    }

    private static uint NextBlock(uint current, uint maxLen, uint first) => current + 1 >= maxLen ? first : current + 1;

    private static void VerifyBlockTailChecksum(byte[] data, int blockSize, uint seed, string kind)
    {
        if (blockSize < JournalSuperblock.HeaderSize + 4)
        {
            throw new FileSystemCorruptedException($"JBD2 {kind} block is too small for a checksum tail.");
        }

        var stored = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(blockSize - 4, 4));
        var crc = Crc32c.Compute(data.AsSpan(0, blockSize - 4), seed);
        Span<byte> zeros = stackalloc byte[4];
        crc = Crc32c.Compute(zeros, crc);
        if (stored != crc)
        {
            throw new FileSystemCorruptedException($"JBD2 {kind} block checksum mismatch.");
        }
    }

    private static void VerifyCommitChecksum(byte[] data, int blockSize, uint seed)
    {
        if (blockSize < 20)
        {
            throw new FileSystemCorruptedException("JBD2 commit block is too small for a checksum.");
        }

        var stored = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(16, 4));
        var crc = Crc32c.Compute(data.AsSpan(0, 16), seed);
        Span<byte> zeros = stackalloc byte[4];
        crc = Crc32c.Compute(zeros, crc);
        crc = Crc32c.Compute(data.AsSpan(20, blockSize - 20), crc);
        if (stored != crc)
        {
            throw new FileSystemCorruptedException("JBD2 commit block checksum mismatch.");
        }
    }

    private static void VerifyTagChecksum(DescriptorTag tag, byte[] blockData, uint sequence, uint seed,
        int blockSize, bool hasCsumV3)
    {
        Span<byte> sequenceBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(sequenceBytes, sequence);
        var crc = Crc32c.Compute(sequenceBytes, seed);
        crc = Crc32c.Compute(blockData.AsSpan(0, blockSize), crc);
        if (hasCsumV3)
        {
            if (tag.Checksum != crc)
            {
                throw new FileSystemCorruptedException($"JBD2 data block tag checksum mismatch for block {tag.BlockNumber}.");
            }
        }
        else if ((tag.Checksum & 0xFFFF) != (crc & 0xFFFF))
        {
            throw new FileSystemCorruptedException($"JBD2 data block tag checksum mismatch for block {tag.BlockNumber}.");
        }
    }

    private static List<DescriptorTag> ParseDescriptorBlock(
        byte[] data, int blockSize, bool has64Bit, bool hasCsumV2, bool hasCsumV3)
    {
        var tags = new List<DescriptorTag>();
        var limit = blockSize - ((hasCsumV2 || hasCsumV3) ? 4 : 0);
        var offset = JournalSuperblock.HeaderSize;
        var tagSize = hasCsumV3 ? 16 : 8 + (has64Bit ? 4 : 0) + (hasCsumV2 ? 2 : 0);
        while (offset + tagSize <= limit)
        {
            var span = data.AsSpan(offset, tagSize);
            long blockNumber = BinaryPrimitives.ReadUInt32BigEndian(span[0..4]);
            uint flags;
            uint checksum;
            if (hasCsumV3)
            {
                flags = BinaryPrimitives.ReadUInt32BigEndian(span[4..8]);
                if (has64Bit)
                {
                    blockNumber |= (long)BinaryPrimitives.ReadUInt32BigEndian(span[8..12]) << 32;
                }

                checksum = BinaryPrimitives.ReadUInt32BigEndian(span[12..16]);
            }
            else
            {
                checksum = BinaryPrimitives.ReadUInt16BigEndian(span[4..6]);
                flags = BinaryPrimitives.ReadUInt16BigEndian(span[6..8]);
                if (has64Bit)
                {
                    blockNumber |= (long)BinaryPrimitives.ReadUInt32BigEndian(span[8..12]) << 32;
                }
            }

            if ((flags & ~KnownTagFlags) != 0)
            {
                throw new FileSystemCorruptedException($"JBD2 descriptor tag carries unknown flags 0x{flags:X8}.");
            }

            if (blockNumber < 0)
            {
                throw new FileSystemCorruptedException("JBD2 descriptor tag names a negative block number.");
            }

            tags.Add(new DescriptorTag(blockNumber, flags, checksum));
            offset += tagSize;
            if ((flags & FlagSameUuid) == 0)
            {
                if (offset + 16 > limit)
                {
                    throw new FileSystemCorruptedException("JBD2 descriptor tag UUID exceeds the descriptor block.");
                }

                offset += 16;
            }

            if ((flags & FlagLastTag) != 0)
            {
                break;
            }

            if (tags.Count > blockSize)
            {
                throw new FileSystemCorruptedException("JBD2 descriptor block carries too many tags.");
            }
        }

        if (tags.Count == 0)
        {
            throw new FileSystemCorruptedException("JBD2 descriptor block carries no tags.");
        }

        return tags;
    }

    private static void ParseRevokeBlock(
        byte[] data, int blockSize, bool has64Bit, int csumSize, HashSet<long> revoked)
    {
        var entrySize = has64Bit ? 8 : 4;
        var rCount = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(JournalSuperblock.HeaderSize, 4));
        var limit = blockSize - csumSize;
        if (rCount < JournalSuperblock.HeaderSize + 4 || rCount > (uint)limit
            || (rCount - (JournalSuperblock.HeaderSize + 4)) % entrySize != 0)
        {
            throw new FileSystemCorruptedException("JBD2 revoke block has an invalid record count.");
        }

        var position = JournalSuperblock.HeaderSize + 4;
        var end = (int)rCount;
        while (position < end)
        {
            long blockNumber = has64Bit
                ? BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(position, 8))
                : BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position, 4));
            if (blockNumber < 0)
            {
                throw new FileSystemCorruptedException("JBD2 revoke record names a negative block number.");
            }

            revoked.Add(blockNumber);
            position += entrySize;
        }
    }

    private readonly record struct DescriptorTag(long BlockNumber, uint Flags, uint Checksum);
}