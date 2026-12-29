using UotanStudio.Comm.Protocols.HisiSeboot;
using UotanStudio.Diagnostics;

namespace UotanStudio.Comm.Protocols.HisiComDfu;

internal static class HisiDfuValidation
{
    internal const string UnconfirmedErrorCode = "comm.hisicomdfu.unconfirmed";
    internal const string ImageInvalidErrorCode = "comm.hisicomdfu.image_invalid";
    internal const string TransferFailedErrorCode = "comm.hisicomdfu.transfer_failed";

    internal static void RequireConfirmed(bool confirmed)
    {
        if (!confirmed)
        {
            throw ErrorCodeTag.Tag(
                new InvalidOperationException("HiSilicon DFU writes and erases require explicit confirmation."),
                new ErrorCode(UnconfirmedErrorCode));
        }
    }

    internal static void ValidateImageMetadata(HisiSebootImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(image), image.Length,
                "A HiSilicon image length must be positive.");
        }

        if ((ulong)image.Address + image.Length > 0x1_0000_0000UL)
        {
            throw new ArgumentOutOfRangeException(nameof(image), image.Length,
                "The image range overflows the 32-bit flash address space.");
        }
    }

    internal static void ValidateImageForTransfer(HisiSebootImage image, int transferSize, int maxImageBytes)
    {
        ValidateImageMetadata(image);
        ValidateImageLengthForTransfer(image.Length, transferSize, maxImageBytes);
    }

    internal static void ValidateImageLengthForTransfer(long length, int transferSize, int maxImageBytes)
    {
        if (length <= 0 || length > maxImageBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length,
                $"The image length must be between 1 and {maxImageBytes} bytes.");
        }

        if (transferSize is < 1 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(transferSize), transferSize,
                "The DFU transfer size must be between 1 and 65535 bytes.");
        }

        var dataBlocks = (length + transferSize - 1) / transferSize;
        if (dataBlocks > ushort.MaxValue - 1)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length,
                "The image needs more DFU block numbers than the 16-bit transaction space allows.");
        }
    }

    internal static HisiSebootFrame ValidateDownloadFrame(ReadOnlySpan<byte> encodedFrame)
    {
        if (encodedFrame.IsEmpty || !HisiSebootFrameCodec.TryDecode(encodedFrame, out var frame, out var consumed) ||
            frame is null || consumed != encodedFrame.Length)
        {
            throw new ArgumentException("The bytes are not a complete valid HiSilicon SEBOOT frame.", nameof(encodedFrame));
        }

        if (!IsDownloadFrameType(frame.Type))
        {
            throw new ArgumentException(
                $"The SEBOOT frame type 0x{(byte)frame.Type:X2} does not carry an image payload.", nameof(encodedFrame));
        }

        return frame;
    }

    internal static bool IsDownloadFrameType(HisiSebootFrameType type) => type is
        HisiSebootFrameType.FlashDownload or HisiSebootFrameType.OtpDownload or HisiSebootFrameType.FactoryDownload or
        HisiSebootFrameType.VersionDownload or HisiSebootFrameType.NvDownload;

    internal static void TagTransferFailure(IOException error)
    {
        if (ErrorCodeTag.Resolve(error) is null)
        {
            ErrorCodeTag.Tag(error, new ErrorCode(TransferFailedErrorCode));
        }
    }
}