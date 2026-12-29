namespace UotanStudio.Firmware.Formats.Hap;

internal static class HapSignatureConstants
{
    internal const uint BlockIdSignature = 0x20000000;

    internal const uint BlockIdProofOfRotation = 0x20000001;

    internal const uint BlockIdProfile = 0x20000002;

    internal const uint BlockIdProperty = 0x20000003;

    internal const uint BlockIdCodeSign = 0x30000001;

    internal static readonly byte[] MagicV2 = "HAP Sig Block 42"u8.ToArray();

    internal static readonly byte[] MagicV3 = "<hap sign block>"u8.ToArray();

    internal const uint SchemeVersionV2 = 2;

    internal const uint SchemeVersionV3 = 3;

    internal const uint SchemeVersionBoundary = 8;

    internal const uint AlgorithmEcdsaSha256 = 0x201;

    internal const uint AlgorithmEcdsaSha384 = 0x202;

    internal const uint AlgorithmEcdsaSha512 = 0x203;

    internal const uint AlgorithmRsaPssSha256 = 0x101;

    internal const uint AlgorithmRsaPssSha384 = 0x102;

    internal const uint AlgorithmRsaPssSha512 = 0x103;

    internal const int DigestChunkSize = 1 << 20;

    internal const byte DigestTopPrefix = 0x5a;

    internal const byte DigestChunkPrefix = 0xa5;

    internal const uint DigestMessageVersion = 2;

    internal const int AlignmentPage = 4096;

    internal const int AlignmentNormal = 4;
}