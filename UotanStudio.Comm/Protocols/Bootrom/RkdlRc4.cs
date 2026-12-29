namespace UotanStudio.Comm.Protocols.Bootrom;

internal static class RkdlRc4
{
    private static ReadOnlySpan<byte> Key =>
    [
        124, 78, 3, 4, 85, 5, 9, 7, 45, 44, 123, 56, 23, 13, 23, 17,
    ];

    /// <summary>
    /// Encrypts or decrypts one sector in place with a fresh cipher state.
    /// <para>用全新的密码状态就地加密或解密一个扇区。</para>
    /// </summary>
    /// <param name="sector">The sector bytes to transform in place; the length is the keystream length.
    /// <para>就地变换的扇区字节；其长度即密钥流长度。</para></param>
    public static void Encrypt(Span<byte> sector) => EncryptCore(sector);

    /// <summary>
    /// Encrypts or decrypts every whole 512-byte sector of <paramref name="data"/> in place, each with its own keystream,
    /// and leaves a trailing partial sector untouched.
    /// <para>用各自的密钥流就地加密或解密 <paramref name="data"/> 中每个完整的 512 字节扇区，
    /// 末尾不足一个扇区的部分保持不变。</para>
    /// </summary>
    /// <param name="data">The buffer whose whole sectors are transformed in place. <para>就地变换整扇区的缓冲区。</para></param>
    public static void EncryptSectors(Span<byte> data)
    {
        for (var offset = 0; offset + RkdlConstants.SectorSize <= data.Length; offset += RkdlConstants.SectorSize)
        {
            EncryptCore(data.Slice(offset, RkdlConstants.SectorSize));
        }
    }

    /// <summary>
    /// Runs the cipher key schedule and keystream over one buffer. <para>在一个缓冲区上执行该密码的密钥编排与密钥流。</para>
    /// </summary>
    /// <param name="buffer">The buffer transformed in place. <para>就地变换的缓冲区。</para></param>
    private static void EncryptCore(Span<byte> buffer)
    {
        Span<byte> state = stackalloc byte[256];
        Span<byte> schedule = stackalloc byte[256];
        var key = Key;

        var j = 0;
        for (var i = 0; i < 256; i++)
        {
            state[i] = (byte)i;
            j &= 0x0f;
            schedule[i] = key[j];
            j++;
        }

        j = 0;
        for (var i = 0; i < 256; i++)
        {
            j = (j + state[i] + schedule[i]) & 0xff;
            (state[i], state[j]) = (state[j], state[i]);
        }

        int x = 0, y = 0;
        for (var index = 0; index < buffer.Length; index++)
        {
            x = (x + 1) & 0xff;
            y = (y + state[x]) & 0xff;
            (state[x], state[y]) = (state[y], state[x]);
            buffer[index] ^= state[(state[x] + state[y]) & 0xff];
        }
    }
}