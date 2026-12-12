using System.Security.Cryptography;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Block-wise cipher transforms shared by the encrypt and decrypt nodes. Each transform reads its input in
/// <see cref="NodeDataUtil.StreamingBlockBytes"/> blocks and writes the result to the staging stream, so a payload
/// larger than <see cref="NodeDataUtil.MaxInMemoryBytes"/> never has to be materialized.
/// <para>加密与解密节点共用的分块密码变换。每个变换按 <see cref="NodeDataUtil.StreamingBlockBytes"/> 分块读取输入并把结果写入暂存流，
/// 因此大于 <see cref="NodeDataUtil.MaxInMemoryBytes"/> 的载荷无需整体物化。</para>
/// </summary>
/// <remarks>
/// AES runs in CBC mode with PKCS7 padding. Block alignment is maintained by <see cref="CryptoStream"/>, which buffers
/// at most one block, so no algorithm offered by the cipher node needs a whole-payload buffer. The
/// <c>IV || ciphertext</c> layout matches the in-memory implementation, so the two paths are interchangeable.
/// <para>AES 使用 CBC 模式与 PKCS7 填充。块对齐由 <see cref="CryptoStream"/> 维护，它最多缓冲一个块，因此加密节点提供的
/// 任何算法都不需要整载荷缓冲。<c>IV || 密文</c> 的布局与内存实现一致，两条路径可以互换。</para>
/// </remarks>
internal static class DataCipherStream
{
    /// <summary>
    /// Encrypts a stream into another one with AES-256-CBC and writes the random IV ahead of the ciphertext.
    /// <para>用 AES-256-CBC 把流加密到另一个流，并在密文前写出随机 IV。</para>
    /// </summary>
    /// <param name="source">The readable plaintext stream. <para>可读明文流。</para></param>
    /// <param name="target">The writable stream receiving the IV and ciphertext. <para>接收 IV 与密文的可写流。</para></param>
    /// <param name="keyMaterial">The key material hashed into the AES key. <para>经哈希得到 AES 密钥的密钥材料。</para></param>
    /// <param name="cancellationToken">Cancels the copy between blocks. <para>在块之间取消复制。</para></param>
    internal static void AesEncrypt(Stream source, Stream target, byte[] keyMaterial, CancellationToken cancellationToken)
    {
        using var aes = Aes.Create();
        aes.Key = Hash.Digests.Sha256.ComputeHash(keyMaterial);
        aes.IV = RandomNumberGenerator.GetBytes(aes.BlockSize / 8);
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        target.Write(aes.IV, 0, aes.IV.Length);
        using var encryptor = aes.CreateEncryptor();
        using var cipher = new CryptoStream(target, encryptor, CryptoStreamMode.Write, leaveOpen: true);
        NodeDataUtil.CopyChunked(source, cipher, cancellationToken);
    }

    /// <summary>
    /// Decrypts a stream whose first block is the IV, symmetrically with <see cref="AesEncrypt"/>.
    /// <para>解密首个块为 IV 的流，与 <see cref="AesEncrypt"/> 对称。</para>
    /// </summary>
    /// <param name="source">The readable ciphertext stream. <para>可读密文流。</para></param>
    /// <param name="target">The writable plaintext stream. <para>接收明文的可写流。</para></param>
    /// <param name="keyMaterial">The key material hashed into the AES key. <para>经哈希得到 AES 密钥的密钥材料。</para></param>
    /// <param name="algorithm">Declared algorithm name used in the failure message.
    /// <para>失败消息中使用的已声明算法名。</para></param>
    /// <param name="cancellationToken">Cancels the copy between blocks. <para>在块之间取消复制。</para></param>
    /// <exception cref="InvalidDataException">The payload is shorter than one IV block.
    /// <para>载荷短于一个 IV 块。</para></exception>
    internal static void AesDecrypt(Stream source, Stream target, byte[] keyMaterial, string algorithm,
        CancellationToken cancellationToken)
    {
        using var aes = Aes.Create();
        aes.Key = Hash.Digests.Sha256.ComputeHash(keyMaterial);
        var iv = new byte[aes.BlockSize / 8];
        if (NodeDataUtil.ReadBlock(source, iv, cancellationToken) != iv.Length)
        {
            throw new InvalidDataException($"Invalid {algorithm} ciphertext.");
        }

        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var decryptor = aes.CreateDecryptor();
        using var plain = new CryptoStream(source, decryptor, CryptoStreamMode.Read, leaveOpen: true);
        NodeDataUtil.CopyChunked(plain, target, cancellationToken);
    }

    /// <summary>
    /// Applies the symmetric XOR key stream derived from SHA256 of the key material, carrying the key offset across
    /// block boundaries so the result is identical to the in-memory path.
    /// <para>施加由密钥材料 SHA256 派生的对称 XOR 密钥流，并跨块携带密钥偏移，使结果与内存路径一致。</para>
    /// </summary>
    /// <param name="source">The readable stream. <para>可读流。</para></param>
    /// <param name="target">The writable stream. <para>可写流。</para></param>
    /// <param name="keyMaterial">The key material hashed into the key stream. <para>经哈希得到密钥流的密钥材料。</para></param>
    /// <param name="cancellationToken">Cancels the copy between blocks. <para>在块之间取消复制。</para></param>
    internal static void Xor(Stream source, Stream target, byte[] keyMaterial, CancellationToken cancellationToken)
    {
        var key = Hash.Digests.Sha256.ComputeHash(keyMaterial);
        var buffer = new byte[NodeDataUtil.StreamingBlockBytes];
        long index = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < read; i++)
            {
                buffer[i] ^= key[(int)((index + i) % key.Length)];
            }
            target.Write(buffer, 0, read);
            index += read;
        }
    }
}