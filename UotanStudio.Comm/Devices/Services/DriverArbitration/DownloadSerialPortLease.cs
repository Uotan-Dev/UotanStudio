using System.IO.Ports;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Serial;

namespace UotanStudio.Comm.Devices.Services.DriverArbitration;

internal static class DownloadSerialPortLease
{
    internal const int DefaultBaudRate = 115200;

    private const int OpenAttempts = 4;
    private const int RetryDelayMs = 150;

    internal static async Task<(DownloadDriverEvidence Evidence, SerialTransport? Serial)> ResolveAsync(
        IDownloadDriverArbiter arbiter, string? protocol, UsbEndpointDetails usb, int baudRate,
        CancellationToken token, Action<SerialTransport>? connect = null, string? expectedInstance = null)
    {
        token.ThrowIfCancellationRequested();
        var evidence = arbiter.Arbitrate(protocol, usb, token);
        token.ThrowIfCancellationRequested();
        UsbTrace.LogFormatted($"Download arbitration: protocol='{protocol ?? evidence.ClassifiedProtocol}' vid/pid={usb.VendorId:X4}:{usb.ProductId:X4} decision={evidence.Decision} evidence={evidence.EvidenceLevel} binding='{evidence.BindingService}'.");
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (expectedInstance is not null && !string.Equals(expectedInstance, evidence.InstanceIdentity, comparison))
        {
            throw new IOException("The device instance changed during open; rediscover the endpoint.");
        }
        if (evidence.Decision == DownloadDriverRoute.Usb)
        {
            return (evidence, null);
        }

        var policy = DeviceBringUpPolicyRegistry.Default.Find(protocol ?? evidence.ClassifiedProtocol);
        if (policy is not { SupportsSerialTransport: true })
        {
            return (evidence with { Decision = DownloadDriverRoute.FailClosed, FailureReason = "Serial transport is not supported." }, null);
        }

        var linePolicy = policy as ISerialLinePolicy;

        var owner = evidence.InstanceIdentity;
        for (var attempt = 1; attempt < OpenAttempts && evidence.Decision == DownloadDriverRoute.FailClosed
            && evidence.EvidenceLevel == DownloadDriverEvidenceLevel.BindingObserved && evidence.CandidatePorts.Count == 0; attempt++)
        {
            await Task.Delay(RetryDelayMs, token).ConfigureAwait(false);
            evidence = arbiter.Arbitrate(protocol, usb, token);
            token.ThrowIfCancellationRequested();
            if (evidence.Decision == DownloadDriverRoute.Usb || !string.Equals(owner, evidence.InstanceIdentity, comparison))
            {
                throw new IOException("The serial driver binding changed while waiting for a port; rediscover the endpoint.");
            }
        }
        if (evidence.Decision != DownloadDriverRoute.Serial || string.IsNullOrWhiteSpace(evidence.PortName))
        {
            return (evidence with { Decision = DownloadDriverRoute.FailClosed }, null);
        }

        bool StillBound()
        {
            var current = arbiter.Arbitrate(protocol, usb, token);
            token.ThrowIfCancellationRequested();
            return current.Decision == DownloadDriverRoute.Serial
                && string.Equals(owner, current.InstanceIdentity, comparison)
                && string.Equals(evidence.PortName, current.PortName, comparison);
        }

        var effectiveBaudRate = baudRate > 0 ? baudRate : linePolicy?.BaudRate ?? DefaultBaudRate;
        var serial = await TryOpenAsync(evidence.PortName, token, effectiveBaudRate, linePolicy, usb,
            StillBound, connect).ConfigureAwait(false);
        return (evidence, serial);
    }

    internal static async Task<SerialTransport?> TryOpenAsync(string portName, CancellationToken cancellationToken,
        int baudRate = 0, ISerialLinePolicy? policy = null, UsbEndpointDetails? usb = null,
        Func<bool>? stillBound = null, Action<SerialTransport>? connect = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var effectiveBaudRate = baudRate > 0 ? baudRate : policy?.BaudRate ?? DefaultBaudRate;
        policy?.ValidateArrival(usb, effectiveBaudRate);
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (attempt > 1 && stillBound?.Invoke() == false)
            {
                throw new IOException($"The binding of serial port '{portName}' changed before retry.");
            }
            Exception? failure = null;
            var transport = new SerialTransport(portName, effectiveBaudRate, Parity.None, 8, StopBits.One,
                policy?.FlowControl ?? Handshake.None)
            {
                DtrEnable = policy?.DtrEnable ?? false
            };
            var acquired = false;
            try
            {
                if (connect is null)
                {
                    await transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    connect(transport);
                }
                acquired = true;
            }
            catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException
                or InvalidOperationException { InnerException: UnauthorizedAccessException })
            {
                failure = error.GetBaseException();
            }
            finally
            {
                if (!acquired)
                {
                    transport.Dispose();
                }
            }
            if (failure is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (attempt >= OpenAttempts)
                {
                    UsbTrace.LogFormatted($"Download arbitration: opening '{portName}' failed after {attempt} attempts: {failure.GetType().Name} (0x{failure.HResult:X8}): {failure.Message}");
                    if (usb is not null)
                    {
                        throw new SerialPortUnavailableException(portName, failure);
                    }
                    return null;
                }
                await Task.Delay(RetryDelayMs, cancellationToken).ConfigureAwait(false);
                continue;
            }
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (stillBound?.Invoke() == false)
                {
                    throw new IOException($"The binding of serial port '{portName}' changed during open.");
                }
                UsbTrace.LogFormatted($"Download arbitration: leased '{portName}' exclusively at {effectiveBaudRate} baud (attempt {attempt}).");
                cancellationToken.ThrowIfCancellationRequested();
                return transport;
            }
            catch
            {
                transport.Dispose();
                throw;
            }
        }
    }
}