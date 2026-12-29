using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Knowledge.Drivers;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using UotanStudio.Comm.Transports.Usb.Backend.MacOS;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;

namespace UotanStudio.Comm.Devices.Services.DriverArbitration;

internal sealed class DownloadDriverArbiter : IDownloadDriverArbiter
{
    internal static DownloadDriverArbiter Instance { get; } = new(DeviceBringUpPolicyRegistry.Default);

    private readonly IDeviceBringUpPolicyRegistry _policies;

    /// <summary>Builds an arbiter over an explicit policy registry, so no protocol list lives here.
    /// <para>在显式策略注册表之上构建仲裁器，因此这里不保存任何协议清单。</para></summary>
    /// <param name="policies">Registry answering whether a protocol accepts a serial transport.
    /// <para>回答某协议是否接受串口传输的注册表。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="policies"/> is <see langword="null"/>.
    /// <para><paramref name="policies"/> 为 <see langword="null"/>。</para></exception>
    internal DownloadDriverArbiter(IDeviceBringUpPolicyRegistry policies)
    {
        ArgumentNullException.ThrowIfNull(policies);
        _policies = policies;
    }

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

        if (!_policies.SupportsSerialTransport(tag ?? classified))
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