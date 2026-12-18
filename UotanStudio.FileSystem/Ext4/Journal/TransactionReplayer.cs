namespace UotanStudio.FileSystem.Ext4.Journal;

internal static class TransactionReplayer
{
    /// <summary>
    /// Replays committed transactions into a JournalOverlay.
    /// <para>将已提交事务重放为 JournalOverlay。</para>
    /// </summary>
    /// <param name="transactions">Committed transactions in any order; the list is sorted by sequence in place. Each transaction contributes its dirty blocks and revoked block numbers; a block revoked by a transaction is not replayed by that transaction or any earlier one, while a later transaction may write it again. An empty list yields the shared empty overlay.
    /// <para>顺序任意的已提交事务列表；会按序列号原地排序。每个事务贡献其脏块与被撤销块号；被某事务撤销的块不会被该事务或更早事务重放，而更晚的事务仍可再次写入。空列表返回共享的空覆盖层。</para></param>
    /// <returns>Overlay mapping each filesystem block number to the bytes of the highest sequence that rewrote it without being revoked, with blocks carrying no surviving write absent from the map.
    /// <para>覆盖层把每个文件系统块号映射到未被撤销的最大序列号写出的字节；没有存活写入的块不会出现在映射中。</para></returns>
    public static JournalOverlay Replay(List<Jbd2Parser.CommittedTransaction> transactions)
    {
        ArgumentNullException.ThrowIfNull(transactions);

        if (transactions.Count == 0)
        {
            return JournalOverlay.Empty;
        }

        transactions.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));

        var latestRevoke = new Dictionary<long, uint>();
        foreach (var transaction in transactions)
        {
            foreach (var block in transaction.RevokedBlocks)
            {
                if (!latestRevoke.TryGetValue(block, out var sequence) || IsSequenceGreater(transaction.Sequence, sequence))
                {
                    latestRevoke[block] = transaction.Sequence;
                }
            }
        }

        var overlay = new Dictionary<long, byte[]>();
        var ordered = new Dictionary<long, (uint Sequence, byte[] Data)>();
        foreach (var transaction in transactions)
        {
            foreach (var (blockNumber, data) in transaction.BlockMap)
            {
                if (latestRevoke.TryGetValue(blockNumber, out var revokedAt)
                    && !IsSequenceGreater(transaction.Sequence, revokedAt))
                {
                    continue;
                }

                if (!ordered.TryGetValue(blockNumber, out var existing)
                    || IsSequenceGreater(transaction.Sequence, existing.Sequence))
                {
                    ordered[blockNumber] = (transaction.Sequence, data);
                }
            }
        }

        foreach (var (blockNumber, entry) in ordered)
        {
            overlay[blockNumber] = entry.Data;
        }

        return new JournalOverlay(overlay);
    }

    private static bool IsSequenceGreater(uint left, uint right)
        => unchecked((int)(left - right)) > 0;
}