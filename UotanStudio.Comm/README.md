# Device communication boundaries

`UotanStudio.Comm` owns device discovery, transport and protocol sessions. It does
not own UI policy, firmware formats, media presentation, mirroring or delivery plans.
scrcpy and other presentation protocols live in `UotanStudio.Mirroring`; `UotanStudio.Media`
stays free of Comm references.

## Device I/O ownership

Every device read/write — USB, TCP, UDP, serial and the adb/HDC server protocols —
happens inside this project. Hosts must not open sockets, serial ports or USB handles
themselves; they consume `DeviceController`/`DeviceLease`, the `Contracts` façades and the
public protocol client classes. `Transports/Usb/Backend` interop is never a host surface.

### Endpoint, lease and session ownership

There are three distinct ownership levels; confusing them is the usual source of
spurious `DeviceEndpointBusyException`:

1. **Endpoint reservation** — `DeviceController._leased`, one owner per
   `DeviceEndpointId`. `OpenTransportAsync`, `OpenLeaseByKeyAsync`, `AdoptSession` and
   the serial/VCOM paths reserve it under `_gate`; an already-reserved endpoint is
   rejected instead of preempted. A detached lease keeps a short releasing placeholder
   until its transport is actually torn down, so a replacement cannot open while the old
   handle is alive.
2. **Lease** — `DeviceLease` owns the opened transport, the boxed protocol session and
   a per-lease `DeviceCommandDispatcher`. It tears down streams → command pool →
   protocol farewell → session → transport → endpoint reservation exactly once. All
   `new DeviceLease(...)` construction and registration goes through
   `DeviceController.RegisterLease`, which keeps the release handshake identical across
   direct USB, serial and adopted server routes.
3. **Session pool** — host-side consumers may share one multiplexing session over a
   single exclusive lease (ADB streams, HDC channels, parked MTK/EDL connections).
   Borrow a pooled session instead of opening a competing lease; the last borrower
   releases the lease. Streaming work (logcat, scrcpy, syslog) never goes through the
   command pool.

### Waiting for a busy endpoint

`DeviceEndpointBusyException` carries the release generation observed at rejection.
`DeviceController.WaitForRelease(id, generation, timeout)` blocks without holding
controller state and completes as soon as the reservation is actually returned; a
release between the rejected open and the wait is detected through the generation, so
no wake-up is lost. Hosts use this in `AcquireWithBusyRetry` instead of sleeping for a
fixed polling interval; the delay remains a bounded fallback only.

### Command pool status

`DeviceCommandDispatcher` is FIFO and strictly serial **per lease**, and it sits on the
real command path: `DeviceController.Commands` submits every discrete command through
`lease.Commands.EnqueueAsync`, so two concurrent submissions to one settled device run in
submission order rather than against the protocol session at once. Cancellation affects
only the submitting command, and a command that throws never wedges the ones queued behind
it. Cross-operation serialisation still comes from exclusive endpoint leases, and
serialisation inside one connection still comes from the protocol session's own locks;
there is no single global command queue. Streaming work (logcat, shell streaming,
mirroring) bypasses the pool.

## Layers

Dependencies point downward only. `Contracts`, `Routing` and `Knowledge` are
zero-dependency leaves that every upper layer may reference.

| Boundary | Code | Responsibility |
| --- | --- | --- |
| OS adapters | `Transports/Usb/Backend/` | Native enumeration, handles, endpoint I/O and hotplug. The root carries the platform-neutral session base (`UsbDevice`, descriptor parsing, speed inference) that every adapter derives from; subdirectories are **operating-system names only** (`Windows`, `Linux`, `MacOS`, `Android`, `Harmony`). Vendor behaviour never lives here: it belongs to `Protocols/<Vendor>/`. |
| Bearers | `Transports/{Usb,Serial,Tcp,Udp}` | Bounded I/O, timeouts, cancellation and disposal; USB session extensions and `UsbStream` live beside the sessions they wrap. |
| Protocols | `Protocols/{Adb,Hdc,Fastboot,Edl,Bootrom,Mtk,Sunxi,Unisoc,Amlogic,WindowsPhone,SpacemiT,Tegra,Diag,Common}` | Implementation only: framing, authentication, command and session state. Fastboot network transports and framing live under `Protocols/Fastboot/Transport`; flash-time image helpers under `Protocols/Fastboot/Images`; `Protocols/Common` holds the session contract and shared evidence types. A vendor/port knowledge table is **not** a protocol implementation and belongs to `Knowledge/`. Screen mirroring is not a protocol here: scrcpy lives in `UotanStudio.Mirroring`. |
| Contracts | `Contracts/` | Host-facing façade interfaces (`IAdbDeviceSession`, `HdcSession` contracts, endpoints, session kinds) plus the immutable observed-USB value types they expose (`UsbDeviceInfo`, `UsbEndpointDetails`, `UsbApiKind`, `PhysicalDeviceIdentity`). No internal dependencies. |
| Routing | `Routing/` | TCP server liveness probes (`DebugBridgeRoute`), server endpoint facts (`DebugBridgeEndpoints`), the route epoch (`RouteEpoch`) and route-local identity correlation (`PhysicalObservationCorrelation`). Routed session opening stays in `Devices/Services/DebugBridgeSessionOpener`, which consumes this leaf. |
| Knowledge | `Knowledge/` | Vendor, port and stage facts that upper layers read: the boot-port table (`BootPortTable`), its range rules (`RockchipBootromRule`, `NvidiaRcmRule`), the descriptor classifier (`UsbProtocolClassifier`) and the driver-binding observation (`DriverBindingObservation`). Data lives here once and consumers delegate to it. |
| Inventory | `Devices/Discovery` | Separate USB and server discovery sources; exact endpoint identity and reported state. |
| Controller | `Devices/Services` | Snapshot generation, exact route opening, key-based leases (`OpenLeaseByKeyAsync`), adopted server-session leases (`AdoptSession`), and exclusive endpoint leases. |

## Device discovery lifecycle

Discovery is one lifecycle with five stages, and none of them holds a vendor table.

| Stage | Contract | Who owns the protocol knowledge |
| --- | --- | --- |
| Inventory | `IDeviceDiscoverySource` projects `DeviceEndpoint` values; read-only, no bytes on the wire. | Nobody: every source is protocol-agnostic. |
| Arrival | An OS hotplug path or a classified boot port becomes a `DeviceBringUpSignal` naming the protocol token, the address shape and the intent. | Nobody: the signal carries observed facts only. |
| Route | `DownloadDriverArbiter` probes driver occupancy read-only and answers `Serial(port)`, `Usb` or `FailClosed`. | Nobody: occupancy is platform evidence, and each protocol's policy declares its own serial capability. |
| Bring-up | `DeviceController.BringUpAsync` opens the resolved transport, runs the protocol handshake and registers one lease. | The registered `IDeviceBringUpPolicy` for the token: session kind, whether a serial transport is legal, and the wire preparation that must precede the handshake. |
| Settled | The lease is held under the endpoint reservation until an explicit release event. | The policy again, through its session factory. |

A protocol plugs in by shipping one `IDeviceBringUpPolicy` beside its wire code
 (`EdlBringUpPolicy`, `MtkBringUpPolicy`, `DiagBringUpPolicy`, `SunxiBringUpPolicy`, `UnisocBringUpPolicy`, `AmlogicBringUpPolicy`, `WindowsPhoneBringUpPolicy`, `IpOverUsbBringUpPolicy`); the registry composes them as an explicit array, so
trimming and NativeAOT never depend on discovery through reflection. A protocol that must write bytes the instant its
serial pipe opens (UNISOC's single effective CHECK_BAUD inside a two-second window) implements the internal
`ISerialArrivalPolicy` instead of teaching the controller about those bytes.

On Qualcomm 05C6:90DB, only MI_00 (DIAG) and MI_05 (ADB) are communication endpoints. DIAG uses the
exact bound serial port when present, otherwise its own native USB interface. Other functions are topology only.

Vendor specifics live in each protocol's policy: the UNISOC CHECK_BAUD header and its arrival budgets are in
`UnisocBringUpPolicy`, and the MTK boot handshake completion is in `MtkBringUpPolicy`. Every arrival path calls
`BringUpAsync`; the public surface carries no vendor-named entry point.

### Custody: settled devices, commands and streams

Bring-up does not hand the lease back. `DeviceController.SettleAsync` (or `SettleByKeyAsync` for an already known key)
puts the handshaken session under Comm's custody: `SettledDevices` lists what Comm holds, `SettleLease` adopts a lease
Comm already created, and `ReleaseSettledDeviceAsync` is the only explicit way out. A settled device keeps its endpoint
reservation, so it is never re-opened behind the caller's back. `DeviceLease.DisposeAsync` on a settled lease means
"return my claim", not "tear the device down"; only the registry's own release path calls the internal
`DisposeOwnedAsync`. The idle sweep releases a device that sits unclaimed past ten minutes, and a removal or mode
change releases it immediately.

Protocol orchestration lives here rather than in the host: `DeviceController` exposes
`FlashUnisocAsync`/`EraseUnisocPartitionsAsync`/`ReadUnisocPartitionsAsync` and the whole Allwinner set
(`QuerySunxiStatusAsync`, `ReadSunxiMbrAsync`, `ReadSunxiPartitionsAsync`, `ReadSunxiMemoryAsync`,
`WriteSunxiMemoryAsync`, `ExecuteSunxiAsync`, `RebootSunxiServiceAsync`, `FlashSunxiAsync`), so a host states what
it wants done and never sees a session or a lease.

The host never needs the lease. `DeviceController.Commands` submits one `DeviceCommandRequest` and returns a
`DeviceCommandResult`; `DeviceController.Operations` lends the device for one multi-step operation and takes it back
through `IDeviceLoan`; `DeviceController.Streams` is the only long-lived exception, handing out an
`IDeviceStreamSession` for shell, logcat, file transfer or a mirroring handoff and arbitrating concurrent channels per
`DeviceStreamCapability` so two streams never race on one session. ADB declares four stream kinds with eight concurrent
channels; HDC declares two (`Shell`, `Logcat`) with the same limit of eight.


USB discovery, session opening and hot-plug registration go through registered providers
(`Transports/Usb/Providers/`); hosts pick a backend with `UsbApiKind` (`UsbCommunicationLayer.RegisterProvider`
for custom ones):

| Provider | `UsbApiKind` | Backends | Platform gate | Notes |
| --- | --- | --- | --- | --- |
| `NativeUsbApiProvider` | `Native` | winusb, linux-usbfs, macos-iokit (classic + IOUSBHost), android-usbhost, harmony-usbmanager | Windows/Linux/macOS; Android when the host published a context; HarmonyOS in whichever form the process runs as | Default on Windows/Linux/macOS (`Auto`). |

### USB host forms: desktop and mobile

Native backends fall into two interface shapes, and the split cuts across operating systems rather than
following them. A **desktop** backend owns the device: the process opens a driver handle or device node and runs
transfers itself over a stable user-space API. A **mobile** backend borrows it: a platform service enumerates the
device, the user authorizes it, and only then does the service hand out something the process can drive.

| Form | Systems | Who owns the device | How transfers run |
| --- | --- | --- | --- |
| `Desktop` | Windows, Linux, macOS | This process, through WinUSB / usbfs / IOKit | Directly, on the handle or node |
| `Mobile` | HarmonyOS, Android | A platform service (USB Manager) until the user grants access | Through what the service hands out, after authorization |

`UsbHostForm` names the two shapes and `UsbHostForms.For(UsbDeviceType)` maps each backend to one, so a
protocol layer can ask what a session may do without testing operating-system names.
`UsbApiCapabilities.HostForm` reports the form in force, and each entry in `Backends` carries its own. The
practical consequence is that a mobile-form session never owns its device node: switching configurations and
forcing an interface claim past a bound kernel driver are desktop-only, which is what
`SupportsInterfaceConfigSwitching` states.

### HarmonyOS USB host

HarmonyOS is a Linux kernel, so `OperatingSystem.IsLinux` is true there and the kernel release string is what
identifies the system. It presents the mobile form only: an application never owns a USB device node, so every
call goes through the USB Manager service declared by `BasicServicesKit/ohusb_manager.h`
(`libohusb_manager.so`). That surface deliberately declares no transfer function — it enumerates devices,
obtains permission through `OH_UsbManager_RequestPermission` (which raises the system dialog) and returns a
kernel descriptor, which the adapter then drives with the documented `USBDEVFS_BULK`/`USBDEVFS_CONTROL`
ioctls. `HarmonyUsbHost.DeclareHarmonyOs` covers a distribution whose release string omits the marker.

```text
UotanStudio.Comm/Transports/Usb/Backend/Harmony/
  HarmonyUsbHost.cs            HarmonyOS detection and host declaration
  HarmonyUsbModel.cs           device/interface/endpoint model and the surface contract
  HarmonyUsbSurfaceRegistry.cs the single surface and the form it reports
  HarmonyUsbSurface.cs         enumeration, permission and descriptor acquisition
  HarmonyUsbSession.cs         usbfs ioctl claims and transfers over that descriptor
  HarmonyUsbFinder.cs          enumeration and filtering, projected into backend devices
  HarmonyUsbDevice.cs          the shared UsbDevice adapter
  HarmonyUsbManagerApi.cs      libohusb_manager.so declarations
  HarmonyUsbManagerStructs.cs  the C header's device/interface/config/endpoint layouts
  HarmonyUsbFsIoctl.cs         USBDEVFS_* request codes and ioctl entry points
```

### Android USB host

The Android adapter targets plain `net11.0` and reaches the platform's USB Host API over JNI, so a desktop
build carries it without an Android target framework and it stays dormant unless the process has both a Java VM
and a published context. A host process publishes what only it can supply, once, during its own start-up:

| Seam | What the host supplies | Effect when absent |
| --- | --- | --- |
| `AndroidUsbHost.PublishContext(IntPtr)` | The `android.content.Context` as a global JNI reference, which the adapter resolves `UsbManager` from. | The adapter reports itself unsupported and every enumeration returns nothing. |
| `AndroidUsbHost.RegisterPermissionRequester(...)` | The activity-owned prompt that turns `UsbManager.requestPermission` into an answer. | Devices stay enumerated but never open: no standing permission can never become a transfer. |
| `AndroidUsbHost.RegisterHotplugSink(...)` | The host's `BroadcastReceiver` for `USB_DEVICE_ATTACHED`/`USB_DEVICE_DETACHED`. | Monitoring falls back to polling, like the other backends without native events. |

The adapter classifies devices through `UsbProtocolClassifier` and `BootPortTable`, so Android needs no
product-id list of its own: a port that table already knows is classified by the same row every other backend
reads. The platform exposes no serial string and no device reset on a connection, so a session reports the
serial as absent and recovers from a stalled pipe by reopening the device.

`DeviceEndpointId` includes the discovery source, transport and address. A
physical USB association requires unique, verified identity evidence; matching
VID/PID or enumeration order is not sufficient. ADB and HDC server
serial/connect keys are authoritative. An offline or unauthorized server target
must not silently become a direct USB target.

## Wire-level completion and compatibility

- Fastboot `download` requires `DATA` with the exact eight-digit requested size, the complete payload and a
  terminal `OKAY`. An early `OKAY` does not authorize `flash`, `boot` or `update-super`. UDP uses a short
  initial Query and a one-minute default retransmission budget thereafter; explicit deadlines still apply.
- Direct ADB acknowledges a `WRTE` when the reader takes its chunk. A rejected chunk closes that stream,
  not the entire connection. Sync paths are bounded by their UTF-8 size (including the v1 SEND mode suffix).
- Use `DeviceController.OpenNetworkHdcSession(host, port, requireEncryption: true)` to require encrypted HDC
  TCP. A failed negotiation does not retry in plaintext. The two-argument overload retains ordinary direct
  TCP. Server routing leaves daemon authentication to the running HDC server. File transfer selects the large
  buffer only when supported; an empty `FILE_BEGIN` selects the stable transfer size.
- Rockchip default reset tolerates a confirmed disconnect before the first reply. A short, stale or malformed
  status that cannot be recovered is not proof of reset. Explicit reset subcodes require a matching status.
- DIAG EFS2 uses `4B`, a one-byte subsystem (`0x13` by default; select `0x3E` explicitly), then a little-endian
  16-bit operation. Use the typed file and directory methods for handle management. `SendEfs2Async` only
  permits supported non-mutating commands and returns the entire operation body including its errno field.
  The parameterless status query is unsupported: `GET_SYNC_STATUS` requires a prior `SYNC_NO_WAIT` token.
- Unisoc repartitioning requires `ApplyRepartition`, both confirmations and an explicit `RepartitionFormat`.
  `DirectMiB` encodes the PAC partitions as 76-byte records in `REPARTITION`; `VendorExtTable` stages the
  validated grouped table first. Neither format is tried as a fallback. Call `RepartitionAsync(plan, options,
  cancellationToken)` rather than the unconfirmed byte-array overload.

## Host signing identity

A server route performs no host-side signing: the running `adb`/`hdc` server owns
the identity and the serial is authoritative. Only the direct USB/TCP routes sign
the peer challenge, and both use the same host signing identity, so authorizing
one authorizes all of them:

| Protocol | Private key | Public sidecar | Signing |
| --- | --- | --- | --- |
| ADB | `~/.android/adbkey`, RSA-2048, PKCS#8 PEM | `adbkey.pub`: base64 `RSAPublicKey` + `" "` + `login@host`, no trailing newline | RSA PKCS#1 + SHA-1 over the 20-byte token |
| HDC | `~/.harmony/hdckey`, RSA-3072, PKCS#8 PEM | `hdckey.pub`: PEM `SubjectPublicKeyInfo` with one trailing newline | RSA-PSS + SHA-512 over the daemon token, or the legacy private-key encryption |

Key paths and widths are platform-specific. Only the **user identity** is created
when its file is absent (`LoadOrCreate()`); an `ADB_VENDOR_KEYS` entry is read-only
(`Load()`) and a key file that exists but cannot be parsed fails instead of being
replaced. The only write path is sidecar repair: a missing or stale `.pub` is
rewritten from the private key, because the HDC handshake reads `hdckey.pub` and
the daemon rejects the handshake with `E000005` when it is unusable.

The home directory resolves to `SHGetFolderPathW(CSIDL_PROFILE)` on Windows and to
`$HOME`, then the passwd entry, on Linux and macOS. Both key directories are
created with mode `0750` and key files with mode `0600` on Unix; on Windows the
files inherit the parent directory ACL. The ADB public-key label reads
`USERNAME`/`COMPUTERNAME` first on Windows and `LOGNAME`/`HOSTNAME` first on the
other platforms; adbd compares only the base64 material before the first space, so
the label is informational. HDC's handshake `buf` is `hostname` + `0x0C` + PEM,
because the daemon splits the payload on the first `0x0C` and stores the remainder
verbatim as its known-hosts record.

ADB offers more than one identity: `AdbAuthentication.LoadIdentityChain()` loads
the user identity first and then every identity named by `ADB_VENDOR_KEYS`, split
on `;` on Windows and `:` elsewhere, where a directory entry contributes only files
named `*.adb_key` and duplicates collapse by the SHA-256 fingerprint of the DER
`SubjectPublicKeyInfo`. Each AUTH token is answered with the next identity, and
once the chain is exhausted the `RSAPUBLICKEY` announcement carries the public half
of the **user** identity.

There is no separate host certificate identity. The TLS client certificate that
secure (Android 11+) sessions present is regenerated for each handshake by
`AdbHostCertificate` from the same RSA key that signs AUTH tokens, with the fields
the device expects: subject and issuer `C=US, O=Android, CN=Adb`, ten-year validity,
critical `basicConstraints CA:TRUE`, critical `keyCertSign, cRLSign,
digitalSignature`, a subject key identifier, and a SHA-256 self-signature. adbd
authenticates the SHA-256 fingerprint of the public key inside that certificate,
never its subject, serial or storage location, so nothing certificate-shaped is
persisted.

The device side of that handshake has no pinnable identity: adbd creates a random
RSA key per process and self-signs a server certificate for every handshake with
the current time as `notBefore`, so that certificate changes on each connection.
The host therefore accepts any server certificate and never records a fingerprint.

Legacy HDC `RsaEncrypt` uses `Protocols/Hdc/RsaTypeOneSignature` (PKCS#1 v1.5
type-1 over an unframed payload). That helper is deliberately not a digesting
signer: the daemon recovers `00 01 FF..FF 00 || payload` with the host public
exponent, so inserting a DigestInfo prefix would break the exchange. It is
HDC-only; MTK SLA/DAA authentication is unrelated and uses
`IMtkBootResourceProvider` (implemented by `MtkFileBootResourceProvider` and
`MtkDirectoryKeyStore`).

Encrypted HDC TCP (`encrypt_tcp`, requested through
`DeviceController.OpenNetworkHdcSession(host, port, requireEncryption: true)`) does not go through
`SignToken`: the daemon's state-3 handshake must confirm `encrypttcp=1` and `authtype=1`, its state-6
handshake carries a Base64 envelope holding a 32-byte PSK RSA-OAEP-encrypted (SHA-1) to the host public key,
`HdcAuthentication.DecryptTcpPsk` unwraps it with the host private key, and `HdcTcpTransport.UpgradeAsync`
runs a TLS 1.3 handshake (`TLS_AES_128_GCM_SHA256`, external PSK identity `Client_identity`, no resumption)
whose flights are grouped into `AUTH_SSL_TLS_PSK` handshake envelopes by `HdcTlsHandshakeStream`; the final
authorization response must arrive over the encrypted channel with `daemonauthstatus=SUCCESS`, otherwise the
connection fails and is disposed without a plaintext retry. `SignToken` itself implements only
`Rsa3072Sha512` and `RsaEncrypt`.

Deliberately not implemented:

- ADB's client-certificate selection against the device's `AdbKey-0` CA-issuer list,
  which matters only when a device authorizes several host keys and the TLS session
  must pick the matching one.

## Automatic server routing

Server liveness is probed over plain TCP only — the library never starts, stops
or shells out to `adb`/`hdc` executables. The controller fixes a route mode
(`Auto`, `ServerOnly`, `DirectOnly`, `StartupFrozen`) from
`DeviceCommunicationConfiguration.RouteMode` before its first probe, then probes
the default adb and HDC endpoints once and applies both conclusive outcomes as
one immutable `DebugBridgeRouteSnapshot`. The server-lifecycle watch refreshes
that snapshot on every pass except in `StartupFrozen` mode, where the startup
pair is retained; explicit server shutdown re-syncs the snapshot in the other
modes. Every discovery source, opener and host decision reads that one snapshot
instead of probing on its own, and each snapshot change advances an epoch that
discovered endpoints carry, so an open rejects an endpoint whose epoch does not
match. Only a refused connection marks a server absent and inconclusive probes
keep the last state, so an inconclusive first watch pass cannot demote a
conclusive startup probe. Non-default endpoints keep per-operation probes:
positive results are cached for a short TTL, a refused connection is never
cached, and `BeginProbeScope` merges repeated probes within one scan pass.

`ServerOnly` refuses direct debug access entirely, `DirectOnly` never selects a
server and refuses direct access while a server is listening, and
`StartupFrozen` keeps the startup pair and refuses direct access when that pair
marks the server present or a server appears later; none of them switch routes
at runtime. `Auto` keeps serving server targets even when they are offline or
unauthorized, and only an unlisted target falls back to direct USB. The USB
access policy is registered when the `CommKit` facade is constructed; without
it, debug interfaces fail closed.

Direct HDC server shutdown uses the host-channel `kill` command when the greeting advertises
`CMD_SERVER_KILL` (`HdcServerClient.KillAsync`). A server that does not advertise it falls back
to the pid file, where the process name and executable path are checked before terminating that
single process; no adb/hdc executable is ever started.

The USB OS adapters call `UsbAccessPolicy` before opening a debug interface;
the communication composition root supplies the existing server-ownership
check. Without a configured policy, ADB/HDC debug interfaces fail closed.

## USB backend defaults and hotplug matrix

`UsbApiKind.Auto` resolves to the platform-native backend everywhere: Windows → WinUSB,
Linux → usbfs, macOS → IOKit/IOUSBHost.

| Platform (native backend) | Change-event source | Fallback |
| --- | --- | --- |
| Windows (WinUSB) | `WM_DEVICECHANGE` message-only window | polling |
| Linux (usbfs) | uevent netlink socket (`NETLINK_KOBJECT_UEVENT`) | polling |
| macOS (IOKit/IOUSBHost) | IOKit `IOServiceAddMatchingNotification` (matched + terminated) | polling |

## Lifecycle services

- **Removal watch** (`DeviceController.StartRemovalWatch`): on a USB removal every open
  lease bound to that physical path is disposed — queued commands are cancelled first, the
  running one settles, then session → transport → reservation release — the cached
  properties are dropped and `DeviceRemoved` fires. A metadata change (mode switch)
  releases the old interface's leases, keeps the cache and fires `DeviceChanged`.
- **Server watch** (`DeviceController.StartServerStateWatch`): periodic adb/HDC probes
  publish one availability snapshot, flip `DebugBridgeAvailabilityChanged` only on a
  conclusive change, and release adopted server-session leases whose server is gone or
  whose serial vanished from a still-live server list. Only a refused connection means
  "server absent"; the retained state seeds each pass so an inconclusive probe cannot
  demote a conclusive startup result.
- **Command pool** (`DeviceLease.Commands` → `DeviceCommandDispatcher`): per-device FIFO,
  strictly serial; results and exceptions return through the submitted `Task`. Streaming
  work (logcat, shell streaming, mirroring) must not go through the pool.
- **Property cache** (`DeviceController.Properties`): per-identity cache for parameters
  that cannot change while a physical device exists; keyed by the normalized device
  identity, invalidated on removal and retained across mode switches. An explicit refresh
  does not clear it; callers that want a clean slate use `DeviceController.Properties.Clear()`.
- **Serial consistency**: when the USB descriptor carries no serial, the protocol readback
  (fastboot `getvar serialno`) is authoritative; server serial ↔ USB node matching in
  `UsbPhysicalIdentity` uses exact, instance-id-tail, or case-only comparison with a
  strict single-candidate guard — enumeration order, VID/PID and list position never map.

## MTK notes

BROM/preloader USB (VID 0x0E8D; the classifier accepts product ids 0x0003, 0x2000, 0x2001, 0x20FF and 0x3000) is
classified as `mtk` and has a
controller session factory; the byte protocol over USB bulk endpoints matches the serial
profile. V6 all-in-one DA containers are accepted (Firmware-side parsing is
DA-version independent). Device-initiated XML file operations are
not served: the session faults on such requests and stays fail-closed.
SLA/DAA key material is injected through `IMtkBootResourceProvider`
(`MtkFileBootResourceProvider` or `MtkDirectoryKeyStore` over a user-supplied
directory); `MtkDirectoryKeyStore` also implements the narrower
`IMtkDaaResourceProvider` view. Nothing is bundled.

## Sunxi notes

FEL and FES (eFEX) share VID 0x1F3A / PID 0xEFE8. `Protocols/Sunxi` implements the wire protocol and the
mode transition: `SunxiEfexFrames` builds the 32-byte `AWUC` request header, the 16-byte inner FEL request, the
20-byte FES transfer header and parses the 13-byte `AWUS` response and the 32-byte `AWUSBFEX` identity;
`SunxiFelSession` covers identity, chunked memory read/write and execute at 64 KiB per stage; `SunxiFesSession`
covers storage, storage-list, secure and flash-size queries, storage switching, tagged downloads and uploads
(byte addressing for data tags, 512-byte sectors for the flash tag), direct raw NAND, SPI NAND and SPI NOR
readback with the boot-partition and size-query tags, erase with the none/partition/full flag, CRC verification
including the U-Boot block check, and the tool mode. A non-zero `AWUS` status raises `SunxiEfexException`.

`SunxiFesHandoff` drives the cold-device transition: it clears the DRAM parameter area, uploads and executes the
`eGON.BT0` first-stage loader, polls the parameter area until the loader reports a completed initialisation
(0 pending, 1 failed, above 1 completed), uploads the device tree, compiled system configuration and board
configuration into the slots that follow the 2 MiB U-Boot area, uploads the `u-boot` service payload with its work
mode forced to the USB product path, and waits for the re-enumerated device to answer the FES handshake.
`SunxiDeviceSession` resolves FEL or FES from that handshake because both modes enumerate with the same ids;
`SunxiEfexUsbTransport` adapts a leased USB session, and `DefaultDeviceSessionFactories` registers the
`DeviceSessionKind.Sunxi` factory. Discovery classifies 0x1F3A:0xEFE8 as `sunxi`.

`SunxiFlashPlan` turns an IMAGEWTY package into a download plan: the MBR, the partitions resolved through the
vendor `sys_partition.fex` file list, Android sparse partition payloads expanded through `SparseReader`, and every
boot variant the package carries (preboot, TOC, normal/package boot1 and NAND/SD/SPI NOR/UFS boot0).
`SunxiFlasher` selects the boot variant from the service security and storage answers, applies the selected erase
mode, switches flash access around the partition writes, writes partitions under the flash tag, verifies table,
partition and boot writes, and requests the completion tool mode. The page exposes the package picker, erase mode,
partition scope and post-flash action behind a typed confirmation. No real device has been exercised.

## Amlogic notes

The WorldCup burning gadget enumerates as `1B8E:C003` and the newer ADNL gadget as `1B8E:C004`.
`Protocols/Amlogic` implements the WorldCup vendor request set: an ADNL endpoint speaks a bulk text command
protocol instead (`OKAY`/`FAIL`/`INFO`/`DATA` frames), so the session refuses it by name before any exchange
rather than sending WorldCup requests to a device this build cannot drive.

`AmlogicSession` performs vendor control transfers (`bmRequestType` `0x40` OUT / `0xC0` IN) and bulk transfers on
`0x02`/`0x81`. `IDENTIFY_HOST` `0x20` decides the stage: boot ROM `0-7-0-16`, SPL `2-4-0-0`, `v2_burning` u-boot
`2-x-x-x`; byte 4 of the answer marks a password-protected chip and byte 5 reports whether the password check
passed. `WR_LARGE_MEM` `0x11` sends a 16-byte header (`addr`, `size`, per-piece 16-bit one's-complement
checksum, sequence) and then streams `0x1000` bulk blocks, checksumming each `<= 64 KiB` piece.
`RUN_IN_ADDR` `0x05` ORs `KEEP_POWER_ON` into the jump address. `TPL_CMD` `0x30` sends a 64-byte text command
whose `wValue`/`wIndex` live in the last four bytes of a 68-byte buffer, `TPL_STAT` `0x31` answers `success` or
`failed:…`, and `BULK_CMD` `0x34` reads its reply from bulk IN while polling `Continue:34`. `DOWNLOAD` `0x32`
carries the 32-byte `CmdData_WriteMedia` packet: retry counter, chunk length, media sequence `16 * chunkIndex` at
offset 8, the 32-bit word-sum checksum at offset 12, algorithm `0x00EF` and acknowledgement length `0x0200`,
followed by the chunk and a `Continue:32`/`OK!!` poll. The AMLC handshake (`0x50`/`0x60`) streams the DDR+U-Boot
FIP through an `AMLC` CBW (18-byte header or 512-byte full packet), 64 KiB `0x60` chunks and a 512-byte
`AMLS` trailer. A malformed request is a protocol failure, not a successful device handoff.

The stage matrix is enforced before every request. The SPL runs `aml_tiny_usbtool`: it answers identify,
large-memory writes, jumps and the textual command, but wedges on raw reads, the media channel, the password
request and AMLC, recovering only by a power cycle. Those requests therefore fail closed, and the PTY-style guard
lives in `AmlogicStagePolicy` so a wrong stage costs an exception rather than a dead device. `AmlogicFlasher`
follows the stage: the boot ROM runs the AMLC handoff and then raises `AmlogicStageTransitionException` because
the handoff re-enumerates the USB device; the SPL only allows a single boot-image memory load with an explicit
load address; and a `v2_burning` u-boot runs `disk_initial`, one
`download <media> <name> <type> <size>` per partition with the media channel behind it, `download get_status`, the
`verify` records, `save_setting`, and finally `burn_complete` plus the stage exit.

`AmlogicFlashPlan` classifies an ampack image by main type: `USB` entries are the boot and memory stages,
`PARTITION` entries are storage partitions, `VERIFY` entries are 48-byte `sha1sum …` records that belong to one
partition and are never written on their own, and the SD-card helper entries (`UBOOT`/`ini`/`dtb`/`conf`) are
reported as ignored instead of being guessed at. A record flagged as a backup is a real target: it is written like
any other partition over the range it reuses, so a partition and its backup each receive their `download` command.
Payload reads are bounded by the entry range and the plan keeps no open handle; alignment accepts any non-zero
multiple of four,
and before a run touches the device the whole-image CRC-32 is verified through
`AmlogicImageReader.VerifyAsync`, so a corrupted image is refused with no write at all. Sparse payloads are written
as-is because the device command declares the `sparse` type. Writing storage is destructive: a plan must be armed
with `AmlogicFlashPlan.ConfirmWrites("FLASH")`, or the options overload must carry the same phrase, before a single
byte reaches the wire. The FIP the AMLC handshake loads is one blob when the boot entries share a byte range (a
U-Boot record that reuses the DDR range), and otherwise the distinct DDR and U-Boot blobs concatenated with the DDR
stage first; either way the blobs are told apart by their content (`@AML` inside the DDR blob, `AMLC` at the start
of the U-Boot blob), never by a file name.

No real Amlogic device has been exercised. The implementation is covered by scripted-transport tests; hardware
behaviour, timing and the SPL one-shot large-memory limit remain unverified here.

## Windows Phone (Nokia Care Suite) notes

A Lumia in normal mode exposes a composite device whose WPD/MTP function is MI_00, IpOverUsb is MI_01 and
the Nokia Care Suite JSON-RPC (NewCombi) function is MI_03, or MI_04 on older combinations. Only the NewCombi
function classifies as `windowsphone`, and only the MI_01 function of the verified pairs (0x0421:0x0661,
0x0421:0x06FC and 0x045E:0x0A00) classifies as `ipoverusb`; MI_02 never classifies as either. The known VID/PID
pairs and their interface numbers live once in `Knowledge/Ports/WindowsPhoneNormalModeTable.cs` (NewCombi at MI_03
for 0x0421:0x0661, 0x0421:0x06FC and 0x045E:0x0A00 and at MI_04 for 0x0421:0x0660, 0x0421:0x0713 and
0x045E:0x0A01; IpOverUsb at MI_01 only for the three MI_03 pairs, because the older MI_04 combinations have no
verified IpOverUsb observation). Windows enumerates each WinUSB function as its own device entry, and the
metadata-only path hardcodes `Interfaces[0].InterfaceNumber` to 0, so the classifier reads the MI number from
`DevicePath`/`DeviceInstanceId` (and only falls back to the observed interface list when the path carries no MI
number) before consulting that table. The Lumia 925 MI_01 evidence is the Windows Device Recovery Tool interface
GUID `{26fedc4e-6ac3-4241-9e4d-e3d4b2c5c534}` and bulk OUT 0x05 / IN 0x84, the vendor interface 1 of the reference
IpOverUsb client.

`Protocols/WindowsPhone` builds every request as one ASCII JSON-RPC 2.0 object with `Utf8JsonWriter`
(`jsonrpc`, `id`, `method`, then `params` with optional `SubscriptionId` before `MessageVersion: 0`), sends it
on the leased bulk OUT pipe and reads the JSON response in bounded bulk IN reads (64 KiB per read, 16 reads and
1 MiB in total). An `error` member, a missing object `result` or malformed JSON fails only that method:
`WindowsPhoneDeviceSession.ReadInfoAsync` leaves that field at its default and continues with the others, while
transport failures and cancellation propagate. The read-only methods are `ReadOperatorName`,
`ReadManufacturerModelName`, `ReadProductCode`, `ReadSwVersion`, `ReadHwVersion`,
`ReadSerialNumber` (SubscriptionId 0 and 1), `ReadPublicId`, `ReadBtId`, `ReadWlanMacAddress` (1 through 4),
`ReadProductionDoneState`, `GetSecurityMode`, `ReadSimlockActive` and `GetUefiCertificateStatus`
(`BootPolicy`, `Db`, `Dbx`, `Kek`, `Pk`). No write-side method is implemented.

`DeviceSessionKind.WindowsPhone`, `ProtocolId.WindowsPhone` (`windowsphone`), the session factory and
`WindowsPhoneBringUpPolicy` (USB only, no serial transport) are registered in the default sets.
`DeviceController.QueryWindowsPhoneInfoAsync` borrows or brings up the settled endpoint for the read and returns
it afterwards through the operation loan. A read-only probe on a Lumia 925 (0x0421:0x0661, MI_03 at bulk OUT
0x09 / IN 0x88) returned every listed field; `SubscriptionId: 1` answers a JSON-RPC error on a single-SIM device,
which leaves `SecondarySerialNumber` empty.

### IpOverUsb, Sirep and CoreCon notes

`Protocols/WindowsPhone` also implements the IpOverUsb tunnel on MI_01 (`ProtocolId.IpOverUsb`, token
`ipoverusb`): 9-byte transfer and command headers, zlib CRC-32 over the declared transfer length, reliable
sequences 1 through 255 acknowledged by `CMD_ACK`, host-opened stream ids with bit 31 set, the 36-byte partner
handshake and SOCKS4 CONNECT on each tunnel stream. The phone pads a received transfer beyond its declared length
(the Lumia 925 handshake capture is 55 bulk bytes declaring length 54 with a trailing zero byte, CRC valid over the
first 54 bytes), so `IpOverUsbTransfer.UnpackReceivedTransfer` takes the declared length, checks the CRC and wraps
commands from those bytes only, accepting a declared length that is a multiple of 512 with or without the pad;
the strict `UnpackTransfer` stays the host-send framing. `IpOverUsbSession` stores the phone's handshake partner
GUID (`PartnerGuid`) and negotiated `ConnectionBufferSize` separately from the GUID the host advertises in its reply.

`IpOverUsbDeviceSession.ReadInfoAsync` reports the phone's partner GUID and negotiated connection buffer size, then
probes Sirep on port 29817 (`Eci0` connect through `SirepClient`) and CoreCon on port 6791 (transport byte echo plus
u32 zero, `0x01`/`0x01` client handshake, command 1 system information parsed through `CoreConProtocol`). Each
optional probe has its own 4-second wait and a fresh tunnel stream: a refused, timed-out or malformed probe leaves
only its own fields at their defaults and records an English diagnostic in `SirepStatus`/`CoreConStatus`, while
caller cancellation propagates and no probe launches a process or writes a file on the phone. `DeviceSessionKind.IpOverUsb`,
its factory and `IpOverUsbBringUpPolicy` (USB only, no serial transport) are registered in the default sets, and
`DeviceController.QueryIpOverUsbInfoAsync` borrows or brings up the settled endpoint for the read like the Windows
Phone query.

Read-only hardware probe note: on a Lumia 925 (0x0421:0x0661, MI_01 at bulk OUT 0x05 / IN 0x84) the phone sends
its handshake repeatedly; whether Sirep or CoreCon answers without first launching the client is recorded in the
session verification notes.

## GPT observation options

`FirehoseProtocol.ReadGptWithPartitionEntryOverridesAsync` reads the GPT with explicit primary partition-entry
array overrides for start LBA, entry count and entry size. The LBA value replaces only the location that names the
*primary* partition-entry array; every other primary header field still
has to validate, and the array read there must still match the header-declared entry-array CRC and be
byte-identical to the backup copy read from the backup header's own location. A number that points inside the
reported capacity but at the wrong place therefore ends in `InvalidDataException`, while a number that cannot
describe the array at all — an LBA below 2 or one leaving the array past the reported capacity, or dimensions
exceeding the supported entry-array limit — is refused earlier with `ArgumentOutOfRangeException` naming the
offending override. Neither path can yield a partially trusted table. The entry count and entry size are
array-wide dimensions, so they apply to both copies and the declared CRC keeps gating the result. The backup
header is always parsed without an LBA override, and all three values are recorded on the returned snapshot so
named partition operations revalidate the observation with the same dimensions. The backup anchor stays at the
location its own header names, so the primary-vs-backup byte identity stays a real cross-check rather than a
self-comparison. The read method itself issues no write command. A snapshot taken through an override is
consumable by the flash page's name-based program, erase and readback paths; the multi-LUN erase-all preview and
the GPT repair path deliberately keep reading the header's own value, because a single operator-typed LBA cannot
describe eight storage units.

## Manifest wipe requests

`Protocols/Edl/FlashBundle/WipeManifestParser.cs` accepts a `<wipe>` element in a rawprogram document and
`FirehoseXmlBuilder.BuildWipe` sends it as a `<program>` of zeros over the requested range. A `<wipe>` element
is a repository extension to rawprogram documents; documents without the element are processed without wipe
entries. Because a wipe overwrites data with zeros and cannot be undone,
`FlashBundleOptions.WipeConfirmation` must carry exactly the
phrase `WIPE` (public on `WipeConfirmation.RequiredPhrase`, which the host reads) before any wipe byte is
prepared, and a request spanning the whole reported storage additionally needs
`FlashBundleOptions.AllowEntireStorageWipe`; both gates are refused with no command document built, so the
device sees nothing. `SkipWipe` drops the manifest's `<wipe>` entries before they are parsed
(`FlashBundleOrchestrator.Package.cs`), so a skipped run carries no wipe preview, no evidence item and no
`WipeEntriesProcessed` count; only `WipeFirstSectors`, which is a separate request, is still honoured in that run.

## NAND geometry on the wire

`FirehoseConfiguration.NandPagesPerBlock` is the operator-supplied pages-per-block count. The `<program>`, `<read>`
and `<erase>` frames take it through `FirehoseProtocol.NandPagesPerBlockHint`, and `<configure>` applies the same
two conditions on its own inside `FirehoseXmlBuilder.BuildConfigure` — all four emit `PAGES_PER_BLOCK` only for a
NAND storage type with a positive count. A non-NAND storage type or a value of zero emits no attribute at all, so
an eMMC or UFS target never sees a NAND-only field, and a value above the 32-bit range is written out verbatim
instead of truncated. The attribute is a hint about the target's own geometry: it is never derived from a probe,
and it authorizes no write.

## Session ownership

Discovery and ADB/Fastboot/EDL/RKDL transaction paths use the controller.
Sessions are obtained as `DeviceLease` values — `OpenAsync` for snapshot
endpoints, `OpenLeaseByKeyAsync` for exact stable USB keys, and `AdoptSession`
for server sessions that have no ownable USB endpoint. `OpenServerAdbSession`
remains the explicit non-leased server path. Callers dispose the lease; the
lease disposes the session and transport and releases the endpoint reservation.

Headless MCP uses the same discovery sources and exact opener. Direct HDC
session pooling and platform-specific runtime behavior sit outside the in-process
lease contract, which covers only the operations routed through the controller
and cannot prevent another process from owning a USB interface.

## Resource registration and provenance

Programmers, DAs, EMI images and authentication resources are external inputs. What a selection flow may
consume is described by `Protocols/Common/Evidence/ResourceProvenance.cs`: a required `Origin`, an optional
`LicenseTag`, an optional `Source` and a required `Sha256Hex`. `EdlProgrammerDescriptor.Validate` refuses a
descriptor whose provenance hash contradicts its own `Sha256Hex`, so a row cannot claim one blob and name
another. Selection decisions carry the registered SHA-256, never a filename or model-name guess.

`LicenseTag` is descriptive: no production code reads it, so nothing here automatically keeps an
unknown-license resource out of a package, and the licensing obligation for anything a user supplies stays with
the user.

`Protocols/Edl/Programmer/EdlProgrammerFolderScanner.cs` turns a user-selected loader folder into catalog
rows, and the host drives it: `UotanStudio/Services/Flash/EdlProgrammerDirectoryService.cs` scans the
folder, builds an `EdlProgrammerCatalog` and asks `EdlRuleProgrammerSelector` for a verdict against the Sahara
identity discovery already recorded. It is `internal` and reachable only through `InternalsVisibleTo`, so the
naming parse and the hashing stay the single producer; the host neither re-parses a file name nor recomputes a
hash. Only `EdlProgrammerMatchDecision.Matched` returns a descriptor, and `EdlSession.InitializeAsync` still
re-measures the image hash before a single programmer byte reaches the transport, so a verdict alone never
authorizes an upload.

### Multi-image programmer manifests

A single-image programmer answers the `Firehose` Sahara image id. Newer targets instead ask for several ids, so
the same input can be a `qsahara_device_programmer.xml` manifest that names one file per `image_id`.
`Protocols/Edl/Programmer/SaharaProgrammerManifest.cs` reads it into bounded `SaharaProgrammerImage` records and
`EdlProgrammerImageSet.Open` normalizes a manifest or a plain programmer file into that one type. The reader
bounds the document (512 KiB), depth (4), element count (4096), attributes (16), image count (64), per-image
size (256 MiB) and total size (512 MiB), rejects duplicate ids, and resolves a relative `image_path` against the
manifest directory, falling back to the path as given.

`EdlSession.InitializeFromImageSetAsync` / `EnsureInitializedFromImageSetAsync` open every image of a set, run
one `SaharaProtocol.HandshakeAsync(IReadOnlyDictionary<uint, Stream>)` exchange that answers whichever id the
target requests, and dispose the streams again. The single-image overload of `InitializeOwnedAsync` delegates
through the same dictionary path keyed by the `Firehose` identifier, so one image traverses one code path.
After `DONE`, silence is not completion. An explicit `PENDING` can complete the exchange only for the
opted-in single Firehose image; a multi-image exchange requires the next `HELLO` or a final `COMPLETE`.

## Implemented but deliberately not surfaced in the host

A protocol method with no production caller is not automatically a gap. The following MTK entry points are
implemented and covered by tests, but the host deliberately exposes no control for them:

- `MtkSession.GetBootLoaderVersionAsync` and `GetBromVersionAsync` — these require the preloader command stage and
  fault the session on a refused exchange. The non-fatal `QueryBootIdentityOwnedAsync` path already collects the
  same two bytes during initialization, so no separate control surfaces them.

Vendor exploit operations (VIP table operations, OnePlus/Xiaomi/Nothing auth bypass, MediaTek DA crash,
preloader public write and XML security resource upload) are absent from this library, including as unsurfaced
methods. The bounded memory and security primitives the host does use are present: download-agent reads through
`FirehoseProtocol.PeekAsync`, target-memory reads and writes through `StreamingProtocol.MemPeekAsync`,
`MemPokeAsync` and `MemWriteAsync`, crash dumps through `Edl/Crash/CrashDumpCollector`, partition patches through
`FirehoseProtocol.PatchAsync`, and `seccfg` inspection and rewriting through `MtkSecCfg`.

Exposing any of them requires device evidence for the specific operation plus a dedicated dangerous-operation
confirmation, not just a button.

## Validation

Use the solution build and the test suite with a nonzero test guard:

```text
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Protocols --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Devices --minimum-expected-tests 1
```

The suite contains no environment-variable gating and no skipped cases: real vendor samples, native tools and
hardware verification run outside the repository and are not part of the solution gate. Do not stop a server,
claim its USB interface, deploy scrcpy, flash, install or reboot a connected device as part of routine
validation.

Windows-only builds do not prove Linux/macOS backend behavior or NativeAOT runtime behavior.
