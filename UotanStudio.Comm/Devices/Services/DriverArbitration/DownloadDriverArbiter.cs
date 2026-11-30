using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using UotanStudio.Comm.Transports.Usb.Backend.MacOS;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;

namespace UotanStudio.Comm.Devices.Services.DriverArbitration;

/// <summary>
/// The default arbiter. It reads the exact instance binding on the running platform, then allows native USB
/// only when no USB-serial driver occupies that instance; any ambiguity is a fail-closed error.
/// <para>默认仲裁器。它读取当前平台上精确实例的驱动绑定，只有在该实例没有被 USB 转串口驱动占用时才允许原生
/// USB；任何多义情况都按 fail-closed 处理。</para>
/// </summary>
internal sealed class DownloadDriverArbiter : IDownloadDriverArbiter
{
    /// <summary>Shared stateless instance used by the transport opener.
    /// <para>传输开启器使用的共享无状态实例。</para></summary>
    internal static DownloadDriverArbiter Instance { get; } = new();

    /// <summary>Protocols whose boot protocol is known to run unchanged over a vendor serial pipe.
    /// <para>已知启动协议可在厂商串口管道上原样运行的协议。</para></summary>
    private static readonly HashSet<string> SerialCapableProtocols = new(StringComparer.Ordinal)
    {
        "edl", "mtk", "unisoc"
    };

    /// <inheritdoc/>
    public DownloadDriverEvidence Arbitrate(string? protocol, UsbEndpointDetails usb,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(usb);
        cancellationToken.ThrowIfCancellationRequested();

        var tag = string.IsNullOrWhiteSpace(protocol) ? null : protocol.Trim().ToLowerInvariant();
        var classified = UsbProtocolClassifier.Classify(usb.VendorId, usb.ProductId, usb.InterfaceClass,
            usb.InterfaceSubClass, usb.InterfaceProtocol);
        var evidence = new DownloadDriverEvidence
        {
            Protocol = tag,
            ClassifiedProtocol = classified,
            VendorId = usb.VendorId,
            ProductId = usb.ProductId
        };

        if (!SerialCapableProtocols.Contains(tag ?? classified ?? string.Empty))
        {
            return evidence with
            {
                Decision = DownloadDriverRoute.Usb,
                EvidenceLevel = DownloadDriverEvidenceLevel.None,
                FailureReason = "The protocol does not have a serial transport path; the native USB route is authoritative."
            };
        }

        DriverBindingObservation observation;
        try
        {
            observation = OperatingSystem.IsWindows()
                ? WindowsDriverBindingProbe.Probe(usb.Path)
                : OperatingSystem.IsLinux()
                    ? LinuxDriverBindingProbe.Probe(usb.Path)
                    : OperatingSystem.IsOSPlatform("OSX")
                        ? MacDriverBindingProbe.Probe(usb.Path)
                        : DriverBindingObservation.Unavailable(
                            "The running platform has no read-only USB driver-occupancy probe.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            observation = DriverBindingObservation.Unavailable(
                $"The driver-occupancy probe failed: {error.GetType().Name}: {error.Message}");
        }

        var attached = evidence with
        {
            InstanceIdentity = observation.InstanceIdentity,
            IdentityTail = observation.IdentityTail,
            BindingService = observation.BindingService,
            BindingInf = observation.BindingInf,
            BindingProvider = observation.BindingProvider,
            BindingClassGuid = observation.BindingClassGuid,
            CandidatePorts = observation.CandidatePorts
        };

        if (!observation.ProbeSucceeded)
        {
            return attached with
            {
                Decision = DownloadDriverRoute.FailClosed,
                EvidenceLevel = DownloadDriverEvidenceLevel.None,
                FailureReason = observation.FailureReason ?? "Driver occupancy could not be determined."
            };
        }

        if (!observation.Occupied)
        {
            return attached with
            {
                Decision = DownloadDriverRoute.Usb,
                EvidenceLevel = DownloadDriverEvidenceLevel.BindingObserved
            };
        }

        if (observation.CandidatePorts.Count == 0)
        {
            return attached with
            {
                Decision = DownloadDriverRoute.FailClosed,
                EvidenceLevel = DownloadDriverEvidenceLevel.BindingObserved,
                FailureReason = observation.FailureReason ??
                    $"A serial driver owns the download endpoint at '{usb.Path}' but no exact port can be resolved; refusing native USB."
            };
        }

        if (observation.CandidatePorts.Count > 1)
        {
            return attached with
            {
                Decision = DownloadDriverRoute.FailClosed,
                EvidenceLevel = DownloadDriverEvidenceLevel.Ambiguous,
                FailureReason = $"The download endpoint at '{usb.Path}' matches multiple serial ports " +
                    $"({string.Join(", ", observation.CandidatePorts)}); refusing to guess."
            };
        }

        UsbTrace.LogFormatted($"Download arbitration: '{usb.Path}' ({tag ?? classified ?? "unknown"}) is serial-bound at '{observation.CandidatePorts[0]}' (identity '{observation.InstanceIdentity}', tail '{observation.IdentityTail}', service '{observation.BindingService}').");
        return attached with
        {
            Decision = DownloadDriverRoute.Serial,
            EvidenceLevel = DownloadDriverEvidenceLevel.PortResolved,
            PortName = observation.CandidatePorts[0]
        };
    }
}