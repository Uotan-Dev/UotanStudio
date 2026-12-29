using UotanStudio.Firmware.Formats.BootImage;
using UotanStudio.Firmware.Formats.BootImage.Models;
using UotanStudio.Firmware.Formats.BootImage.Parser;

namespace UotanStudio.Firmware.Formats.BootWorkflow;

internal static class BootHeaderSource
{
    /// <summary>
    /// Reads the header block and component compression signatures without materializing the image.
    /// <para>读取头部块与组件压缩签名，不物化整个镜像。</para>
    /// </summary>
    public static BootImageHeader Read(string bootPath)
    {
        try
        {
            return BootImageParser.ReadHeaderFile(bootPath);
        }
        catch (EndOfStreamException ex)
        {
            throw new ImageParseException(ex.Message, ex);
        }
        catch (InvalidDataException ex)
        {
            throw new ImageParseException(ex.Message, ex);
        }
    }
}