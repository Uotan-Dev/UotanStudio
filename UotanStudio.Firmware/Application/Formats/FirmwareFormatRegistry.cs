using UotanStudio.Core;
namespace UotanStudio.Firmware.Application.Formats;

/// <summary>
/// Single registration point publishing every built-in read-only format handler to <see cref="FormatDetector"/>. Detection probes extension-claiming handlers first and selects one only after its <c>CanHandle</c> check passes; otherwise every handler gets the same check in registration order.
/// <para>把全部内置只读格式处理器发布到 <see cref="FormatDetector"/> 的唯一注册入口。检测先探测声明该扩展名的处理器，且仅当其 <c>CanHandle</c> 校验通过才选中；否则按注册顺序对每个处理器执行同样校验。</para>
/// </summary>
public static class FirmwareFormatRegistry
{
    private static readonly Lock Sync = new();

    /// <summary>
    /// Registers all built-in format handlers. The call is thread-safe and idempotent; when
    /// <see cref="IsRegistered"/> is set it returns without touching the handler list, so the
    /// registration order below fixes each handler's detection priority.
    /// <para>注册全部内置格式处理器。调用线程安全且可重复执行；<see cref="IsRegistered"/> 已置位时
    /// 直接返回而不改动处理器列表，因此下述注册顺序即确定各处理器的检测优先级。</para>
    /// </summary>
    public static void RegisterAll()
    {
        lock (Sync)
        {
            if (IsRegistered)
            {
                return;
            }

            Register(new global::UotanStudio.Firmware.Formats.Cpio.CpioFormatHandler());
            Register(new CompressFormatHandler());

            Register(new global::UotanStudio.Firmware.Formats.Payload.PayloadFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Dat.DatFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Diff.DiffFormatHandler());

            Register(new UotanStudio.Firmware.Formats.Lp.LpFormatHandler());

            var sparseHandler = new UotanStudio.Firmware.Formats.Sparse.SparseFormatHandler();
            Register(sparseHandler);
            Core.Bridges.SparseContainerBridgeAccess.Register(sparseHandler);
            Register(new global::UotanStudio.Firmware.Formats.AllwinnerCardImage.SunxiCardImageFormatHandler());
            Register(new UotanStudio.Firmware.Formats.Gpt.GptFormatHandler());
            Core.Bridges.SparsePreservationAccess.Register(FileSystem.Rebuilding.FileSystemSparsePreservation.Instance);
            Register(new FileSystem.Ext4.Ext4FormatHandler());
            Register(new FileSystem.Erofs.ErofsFormatHandler());
            Register(new FileSystem.F2fs.F2fsFormatHandler());
            Register(new FileSystem.Romfs.RomfsFormatHandler());
            Register(new FileSystem.Squashfs.SquashfsFormatHandler());
            Register(new FileSystem.Fat.FatFormatHandler());
            Register(new FileSystem.Fat.ExFatFormatHandler());

            Register(new global::UotanStudio.Firmware.Formats.Avb.AvbFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.LogoPartition.LogoPartitionFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.BootImage.BootImageFormatHandler());

            Register(new UotanStudio.Firmware.Formats.Dex.DexFormatHandler());
            Register(new UotanStudio.Firmware.Formats.AXml.AXmlFormatHandler());
            Register(new UotanStudio.Firmware.Formats.Arsc.ArscFormatHandler());
            Register(new UotanStudio.Firmware.Formats.Apk.ApkFormatHandler());
            Register(new UotanStudio.Firmware.Formats.Xapk.XapkFormatHandler());
            Register(new UotanStudio.Firmware.Formats.Apks.ApksFormatHandler());
            Register(new UotanStudio.Firmware.Formats.Aab.AabFormatHandler());

            Register(new global::UotanStudio.Firmware.Formats.DeviceTree.DtFormatHandler());

            Register(new global::UotanStudio.Firmware.Formats.NTPi.NtpiFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Nb0.Nb0FormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.OnePlusOps.OnePlusOpsFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Oppo.OppoFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Pac.PacFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Dz.DzFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.HarmonyUpdateBin.HarmonyUpdateBinFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.UpdateApp.UpdateAppFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Rockchip.RockchipFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Rockchip.RockchipLoaderFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Amlogic.AmlogicFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.SonyFtf.SonyFtfFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.SonySin.SonySinFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Mpk.MpkFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Qsb.QsbFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Cpb.CpbFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.HisiFwpkg.HisiFwpkgFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.AllwinnerImageWty.AllwinnerImageWtyFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Mtk.MtkFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Oppo.OppoSplashFormatHandler());
            Register(new global::UotanStudio.Firmware.Formats.Ruu.RuuFormatHandler());

            IsRegistered = true;
        }
    }

    private static void Register(IReadonlyFormatHandler handler) => FormatDetector.Register(handler);

    /// <summary>
    /// Reports whether <see cref="RegisterAll"/> has finished publishing the built-in handlers.
    /// <para>指示 <see cref="RegisterAll"/> 是否已完成内置处理器的发布。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> once the built-in handlers are registered; while <see langword="false"/>,
    /// detection can only see handlers registered through other paths.
    /// <para>内置处理器注册完成后为 <see langword="true"/>；为 <see langword="false"/> 时，
    /// 检测只能看到经其他路径注册的处理器。</para>
    /// </value>
    public static bool IsRegistered { get; private set; }

    /// <summary>
    /// Every file extension claimed by a registered handler, de-duplicated, lower-cased and sorted, so a caller
    /// can recognise a member that is itself a supported firmware format without copying the registry's
    /// extension lists. <see cref="RegisterAll"/> is applied first, making the value available even when the
    /// caller never registered the built-in handlers.
    /// <para>已注册处理器声明的全部文件扩展名，去重、小写并排序，使调用方无需复制注册表的扩展名清单即可
    /// 识别某个成员本身是否为受支持的固件格式。读取前会先执行 <see cref="RegisterAll"/>，
    /// 因此即使调用方从未注册内置处理器该值也可用。</para>
    /// </summary>
    /// <value>
    /// The sorted ordinal sequence of dot-less extensions; empty only when no handler is registered.
    /// <para>不带点号的扩展名按序数排序的序列；仅在没有任何处理器注册时为空。</para>
    /// </value>
    public static IReadOnlyList<string> ClaimedExtensions
    {
        get
        {
            RegisterAll();
            var claimed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var handler in FormatDetector.RegisteredHandlers)
            {
                foreach (var extension in handler.FileExtensions)
                {
                    if (!string.IsNullOrWhiteSpace(extension))
                    {
                        claimed.Add(extension.ToLowerInvariant());
                    }
                }
            }

            var sorted = new List<string>(claimed);
            sorted.Sort(StringComparer.Ordinal);
            return sorted;
        }
    }
}