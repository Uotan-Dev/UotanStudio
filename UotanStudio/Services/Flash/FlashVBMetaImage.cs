using UotanStudio.Firmware.Formats.Avb.Signing;
using UotanStudio.Paths;

namespace UotanStudio.Services.Flash;

/// <summary>Stages a VBMeta image with the selected verification flags disabled without changing the source.
/// <para>在不改动源文件的前提下按所选校验标志暂存禁用后的 VBMeta 镜像。</para></summary>
public static class FlashVBMetaImage
{
    private const AvbVBMetaFlag BothFlags =
        AvbVBMetaFlag.HashtreeDisabled | AvbVBMetaFlag.VerificationDisabled;

    /// <summary>Maps a disable command to the VBMeta flags it disables.
    /// <para>把禁用命令映射为它将禁用的 VBMeta 标志位。</para></summary>
    /// <param name="command">The selected command text; a blank value selects both flags.
    /// <para>所选命令文本；空白值选择两个标志位。</para></param>
    /// <returns>The flags selected by the command; a command without a disable switch selects none.
    /// <para>命令选择的标志位；不含禁用开关的命令不选择任何标志位。</para></returns>
    public static AvbVBMetaFlag ResolveDisableFlags(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return BothFlags;
        }

        var flags = AvbVBMetaFlag.None;
        if (command.Contains("--disable-verity", StringComparison.Ordinal))
        {
            flags |= AvbVBMetaFlag.HashtreeDisabled;
        }

        if (command.Contains("--disable-verification", StringComparison.Ordinal))
        {
            flags |= AvbVBMetaFlag.VerificationDisabled;
        }

        return flags;
    }

    /// <summary>Returns a new temporary image owned by the caller.
    /// <para>返回一份全新的临时镜像，由接收方负责管理。</para></summary>
    /// <param name="source">The source VBMeta image path. <para>源 VBMeta 镜像路径。</para></param>
    /// <param name="flags">The verification flags to disable; unselected flags are cleared in the staged image.
    /// <para>要禁用的校验标志；暂存镜像中未选中的标志会被清除。</para></param>
    /// <param name="ct">Cancellation for staging. <para>暂存过程的取消令牌。</para></param>
    /// <returns>Path of the new temporary image file. <para>新临时镜像文件的路径。</para></returns>
    public static async Task<string> PrepareAsync(string source, AvbVBMetaFlag flags, CancellationToken ct)
    {
        var output = Path.Combine(PathRoots.TempRoot, "uotan-vbmeta-" + Guid.NewGuid().ToString("N") + ".img");
        try
        {
            if (flags == BothFlags)
            {
                var result = await AvbSigner.DisableVBMetaVerificationAsync(source, output, ct).ConfigureAwait(false);
                if (!result.Success)
                {
                    throw new InvalidDataException(result.ErrorMessage ?? "Failed to disable VBMeta verification.");
                }
            }
            else
            {
                File.Copy(source, output, overwrite: true);
                var verity = await AvbSigner.SetVBMetaFlagAsync(
                    output, AvbVBMetaFlag.HashtreeDisabled, (flags & AvbVBMetaFlag.HashtreeDisabled) != 0, ct)
                    .ConfigureAwait(false);
                if (!verity.Success)
                {
                    throw new InvalidDataException(verity.ErrorMessage ?? "Failed to patch VBMeta flags.");
                }

                var verification = await AvbSigner.SetVBMetaFlagAsync(
                    output, AvbVBMetaFlag.VerificationDisabled, (flags & AvbVBMetaFlag.VerificationDisabled) != 0, ct)
                    .ConfigureAwait(false);
                if (!verification.Success)
                {
                    throw new InvalidDataException(verification.ErrorMessage ?? "Failed to patch VBMeta flags.");
                }
            }

            ct.ThrowIfCancellationRequested();
            return output;
        }
        catch
        {
            if (File.Exists(output)) File.Delete(output);
            throw;
        }
    }
}