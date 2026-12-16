using System.Buffers;
using System.Buffers.Binary;

namespace UotanStudio.Compress.Processor.Lz4.Internal;

// Adapted from Zstandard 1.5.6's fastcover.c and cover.c under the BSD license.
// See LICENSE-Zstandard.txt.
internal static class FastCover
{
    /// <summary>Builds raw dictionary content using FastCover.</summary>
    /// <param name="samples">The training samples.</param>
    /// <param name="maxSize">The maximum dictionary size in bytes.</param>
    /// <param name="matchLength">The number of bytes per match, either 6 or 8.</param>
    /// <param name="segmentLength">The maximum segment size in bytes, from the match length to 64 KiB.</param>
    /// <param name="hashBits">The number of bits in a match hash, from 1 to 30.</param>
    /// <param name="maxEmptyEpochs">The number of consecutive empty epochs that stops training.</param>
    internal static LZ4Dictionary Train(IEnumerable<ReadOnlyMemory<byte>> samples, int maxSize,
        int matchLength = 8, int segmentLength = 512, int hashBits = 20, int maxEmptyEpochs = 10)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSize);
        if (matchLength is not (6 or 8))
        {
            throw new ArgumentOutOfRangeException(nameof(matchLength), matchLength, "The match length must be 6 or 8 bytes.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(segmentLength, matchLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(segmentLength, LZ4Dictionary.MaxSize);
        ArgumentOutOfRangeException.ThrowIfLessThan(hashBits, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hashBits, 30);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEmptyEpochs);

        var training = new ArrayBufferWriter<byte>();
        var frequencies = new int[1 << hashBits];
        int hashShift = 64 - hashBits;
        foreach (ReadOnlyMemory<byte> sample in samples)
        {
            ReadOnlySpan<byte> bytes = sample.Span;
            training.Write(bytes);
            // Count only matches within each sample. Segment selection uses the concatenated buffer.
            for (int i = 0; i <= bytes.Length - matchLength; i++)
            {
                frequencies[Hash(bytes.Slice(i), matchLength, hashShift)]++;
            }
        }

        ReadOnlySpan<byte> corpus = training.WrittenSpan;
        int positions = corpus.Length - matchLength + 1;
        if (positions <= 0)
        {
            throw new ArgumentException($"The training samples must contain at least {matchLength} bytes in total.", nameof(samples));
        }

        segmentLength = Math.Min(maxSize, segmentLength);
        int epochCount = maxSize / segmentLength;
        int epochSize = positions / epochCount;
        int minEpochSize = 10 * segmentLength;
        if (epochSize < minEpochSize)
        {
            epochSize = Math.Min(minEpochSize, positions);
            epochCount = positions / epochSize;
        }

        var dictionary = new byte[maxSize];
        var windowCounts = new ushort[frequencies.Length];
        int windowLength = segmentLength - matchLength + 1;
        int tail = maxSize;
        int emptyEpochs = 0;
        for (int epoch = 0; tail >= matchLength && emptyEpochs < maxEmptyEpochs; epoch = (epoch + 1) % epochCount)
        {
            int begin = epoch * epochSize;
            var best = SelectSegment(corpus, begin, begin + epochSize, windowLength, matchLength, hashShift, frequencies, windowCounts);
            if (best.Length == 0)
            {
                emptyEpochs++;
                continue;
            }

            emptyEpochs = 0;
            // Clear matches from the full segment before clipping it to the remaining space.
            int matchEnd = best.Start + best.Length - matchLength + 1;
            for (int i = best.Start; i < matchEnd; i++)
            {
                frequencies[Hash(corpus.Slice(i), matchLength, hashShift)] = 0;
            }

            // Earlier selections sit closest to the start of the input at compression time.
            int length = Math.Min(best.Length, tail);
            tail -= length;
            corpus.Slice(best.Start, length).CopyTo(dictionary.AsSpan(tail));
        }

        return new LZ4Dictionary(dictionary.AsSpan(tail));
    }

    private static (int Start, int Length) SelectSegment(ReadOnlySpan<byte> corpus, int begin, int end,
        int windowLength, int matchLength, int hashShift, int[] frequencies, ushort[] windowCounts)
    {
        int start = begin;
        int bestStart = begin;
        int bestLength = 0;
        int score = 0;
        int bestScore = 0;
        for (int i = begin; i < end; i++)
        {
            int added = Hash(corpus.Slice(i), matchLength, hashShift);
            if (windowCounts[added]++ == 0)
            {
                score += frequencies[added];
            }

            if (i - start >= windowLength)
            {
                int removed = Hash(corpus.Slice(start++), matchLength, hashShift);
                if (--windowCounts[removed] == 0)
                {
                    score -= frequencies[removed];
                }
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestStart = start;
                bestLength = i - start + matchLength;
            }
        }

        for (int i = start; i < end; i++)
        {
            windowCounts[Hash(corpus.Slice(i), matchLength, hashShift)]--;
        }

        return (bestStart, bestLength);
    }

    private static int Hash(ReadOnlySpan<byte> bytes, int matchLength, int hashShift)
    {
        if (matchLength == 8)
        {
            ulong value = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
            return (int)(unchecked(value * 0xCF1BBCDCB7A56463UL) >> hashShift);
        }

        ulong sixBytes = BinaryPrimitives.ReadUInt32LittleEndian(bytes) |
            ((ulong)BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(4)) << 32);
        return (int)(unchecked((sixBytes << 16) * 227718039650203UL) >> hashShift);
    }
}