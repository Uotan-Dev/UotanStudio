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
| OS adapters | `Transports/Usb/Backend/` | Native enumeration, handles, endpoint I/O and hotplug. The root carries the platform-neutral session base (`UsbDevice`, descriptor parsing, speed inference) that every adapter derives from; subdirectories are **operating-system names only** (`Windows`, `Linux`, `MacOS`, `Android`, `Harmony`). Vendor behaviour never lives here: it belongs to `Protocols/<Vendor>/`, and `UsbBackendLayoutGuardTests` enforces both rules. |
| Bearers | `Transports/{Usb,Serial,Tcp,Udp}` | Bounded I/O, timeouts, cancellation and disposal; USB session extensions and `UsbStream` live beside the sessions they wrap. |
| Protocols | `Protocols/{Adb,Hdc,Fastboot,Edl,Bootrom,Mtk,Sunxi,Unisoc,Amlogic,SpacemiT,Tegra,Diag,Common}` | Implementation only: framing, authentication, command and session state. Fastboot network transports and framing live under `Protocols/Fastboot/Transport`; flash-time image helpers under `Protocols/Fastboot/Images`; `Protocols/Common` holds the session contract and shared evidence types. A vendor/port knowledge table is **not** a protocol implementation and belongs to `Knowledge/`. Screen mirroring is not a protocol here: scrcpy lives in `UotanStudio.Mirroring`. |
| Contracts | `Contracts/` | Host-facing façade interfaces (`IAdbDeviceSession`, `HdcSession` contracts, endpoints, session kinds) plus the immutable observed-USB value types they expose (`UsbDeviceInfo`, `UsbEndpointDetails`, `UsbApiKind`, `PhysicalDeviceIdentity`). No internal dependencies. |
| Routing | `Routing/` | TCP server liveness probes (`DebugBridgeRoute`), server endpoint facts (`DebugBridgeEndpoints`), the route epoch (`RouteEpoch`) and route-local identity correlation (`PhysicalObservationCorrelation`). Routed session opening stays in `Devices/Services/DebugBridgeSessionOpener`, which consumes this leaf. |
| Knowledge | `Knowledge/` | Vendor, port and stage facts that upper layers read: the boot-port table (`BootPortTable`), its range rules (`RockchipBootromRule`, `NvidiaRcmRule`), the descriptor classifier (`UsbProtocolClassifier`) and the driver-binding observation (`DriverBindingObservation`). Data lives here once and consumers delegate to it; `KnowledgeLayerGuardTests` keeps the layer a leaf. |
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
(`EdlBringUpPolicy`, `MtkBringUpPolicy`, `SunxiBringUpPolicy`, `UnisocBringUpPolicy`, `AmlogicBringUpPolicy`); the registry composes them as an explicit array, so
trimming and NativeAOT never depend on discovery through reflection. A protocol that must write bytes the instant its
serial pipe opens (UNISOC's single effective CHECK_BAUD inside a two-second window) implements the internal
`ISerialArrivalPolicy` instead of teaching the controller about those bytes.

Vendor specifics live in each protocol's policy: the UNISOC CHECK_BAUD header and its arrival budgets are in
`UnisocBringUpPolicy`, and the MTK boot handshake completion is in `MtkBringUpPolicy`. Every arrival path calls
`BringUpAsync`; the public surface carries no vendor-named entry point, which `DiscoveryLifecycleSurfaceTests`
enforces.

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

## Host signing identity

A server route performs no host-side signing: the running `adb`/`hdc` server owns
the identity and the serial is authoritative. Only the direct USB/TCP routes sign
the peer challenge, and both use the same upstream host identity the official
clients use, so authorizing one authorizes all of them:

| Protocol | Private key | Public sidecar | Signing |
| --- | --- | --- | --- |
| ADB | `~/.android/adbkey`, RSA-2048, PKCS#8 PEM | `adbkey.pub`: base64 `RSAPublicKey` + `" "` + `login@host`, no trailing newline | RSA PKCS#1 + SHA-1 over the 20-byte token |
| HDC | `~/.harmony/hdckey`, RSA-3072, PKCS#8 PEM | `hdckey.pub`: PEM `SubjectPublicKeyInfo` with one trailing newline | RSA-PSS + SHA-512 over the daemon token, or the legacy private-key encryption |

Paths and widths follow upstream, per platform. Generation follows the same split as
upstream: only the **user identity** is created when its file is absent
(`LoadOrCreate()`, mirroring `load_userkey()`/`LoadHostUserKey()`), while an
`ADB_VENDOR_KEYS` entry is read-only (`Load()`, mirroring `load_keys()`) and a key
file that exists but cannot be parsed fails instead of being replaced. The one
deliberate addition is sidecar repair: a missing or stale `.pub` is rewritten from
the private key, because the HDC handshake reads `hdckey.pub` and upstream aborts
with `E000005` when it is unusable.

Upstream `adb_get_homedir_path()`
resolves `SHGetFolderPathW(CSIDL_PROFILE)` on Windows and `$HOME`, then the passwd
entry, on Linux and macOS; `uv_os_homedir()` in HDC's `GetUserKeyPath` follows the
same shape. Both key directories are created with mode `0750` and key files with
mode `0600` on Unix; on Windows the files inherit the parent directory ACL. The
ADB public-key label reads `USERNAME`/`COMPUTERNAME` first on Windows and
`LOGNAME`/`HOSTNAME` first on the other platforms, matching
`sysdeps::GetLoginNameUTF8()`/`GetHostNameUTF8()`; adbd compares only the base64
material before the first space, so the label is informational. HDC's handshake
`buf` is `hostname` + `0x0C` + PEM, exactly as upstream `GetPublicKeyinfo` builds
it, because `GetHostPubkeyInfo` splits on the first `0x0C` and stores the remainder
verbatim as the daemon's known-hosts record.

ADB offers more than one identity, like upstream: `AdbAuthentication.LoadIdentityChain()`
loads the user identity first and then every identity named by `ADB_VENDOR_KEYS`,
split on `;` on Windows and `:` elsewhere, where a directory entry contributes only
files named `*.adb_key` and duplicates collapse by the SHA-256 fingerprint of the
DER `SubjectPublicKeyInfo`. Each AUTH token is answered with the next identity, and
once the chain is exhausted the `RSAPUBLICKEY` announcement carries the public half
of the **user** identity, the same key upstream `adb_auth_get_userkey()` reads.

There is no separate host certificate identity. The TLS client certificate that
secure (Android 11+) sessions present is regenerated for each handshake by
`AdbHostCertificate` from the same RSA key that signs AUTH tokens, in the shape
upstream `GenerateX509Certificate()` emits: subject and issuer
`C=US, O=Android, CN=Adb`, ten-year validity, critical `basicConstraints CA:TRUE`,
critical `keyCertSign, cRLSign, digitalSignature`, a subject key identifier, and a
SHA-256 self-signature. adbd authenticates the SHA-256 fingerprint of the public key
inside that certificate (`adbd_tls_verify_cert`), never its subject, serial or
storage location, so nothing certificate-shaped is persisted.

The device side of that handshake has no pinnable identity: adbd creates a random
RSA key per process (`adbd_auth_tls_handshake`) and calls `GenerateX509Certificate()`
for every handshake with the current time as `notBefore`, so its self-signed server
certificate changes on each connection. The host therefore accepts any server
certificate, matching upstream's `SetCertVerifyCallback([](X509_STORE_CTX*) { return 1; })`,
and never records a fingerprint.

Legacy HDC `RsaEncrypt` uses `Protocols/Hdc/RsaTypeOneSignature` (PKCS#1 v1.5
type-1 over an unframed payload). That helper is deliberately not a digesting
signer: the daemon recovers `00 01 FF..FF 00 || payload` with the host public
exponent, so inserting a DigestInfo prefix would break the exchange. It is
HDC-only; MTK SLA/DAA authentication is unrelated and uses
`IMtkBootResourceProvider` (implemented by `MtkFileBootResourceProvider` and
`MtkDirectoryKeyStore`).

Not surfaced from upstream, and deliberately not implemented here:

- HDC `AuthVerifyType.PskTlsAes128GcmSha256` (`AUTH_SSL_TLS_PSK`, where the daemon
  RSA-OAEP-encrypts a session PSK to the host public key). It is negotiated only in
  builds with `HDC_SUPPORT_ENCRYPT_TCP`, and `SignToken` fails closed on it. Such a
  daemon also rejects a plaintext `AUTH_SIGNATURE`, which this client cannot answer.
- ADB's client-certificate selection against the device's `AdbKey-0` CA-issuer list
  (`adb_tls_set_certificate`), which matters only when a device authorizes several
  host keys and the TLS session must pick the matching one.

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
discovered endpoints carry, so an open rejects an endpoint whose epoch no longer
matches. Only a refused connection marks a server absent and inconclusive probes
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
profile (mtkclient). V6 all-in-one DA containers are accepted (Firmware-side parsing is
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

The WorldCup burning gadget enumerates as `1B8E:C003` and the newer ADNL gadget as `1B8E:C004`
(`reference/protocol/amlogic/README.md:11-13`, `protocol/amlogic/amlogic-update/AmlUsbScanX3.h:7-8`).
`Protocols/Amlogic` implements the WorldCup vendor request set: an ADNL endpoint speaks a bulk text command
protocol instead (`OKAY`/`FAIL`/`INFO`/`DATA` frames, `protocol/amlogic/pyamlboot/ADNL.md:3-7`), so the session
refuses it by name before any exchange rather than sending WorldCup requests to a device this build cannot drive.

`AmlogicSession` performs vendor control transfers (`bmRequestType` `0x40` OUT / `0xC0` IN) and bulk transfers on
`0x02`/`0x81`. `IDENTIFY_HOST` `0x20` decides the stage: boot ROM `0-7-0-16`, SPL `2-4-0-0`, `v2_burning` u-boot
`2-x-x-x` (`x96-revival/docs/PROTOCOL.md:96-105`); byte 4 of the answer marks a password-protected chip and byte 5
reports whether the password check passed (`amlogic-update/update.cpp:1017-1019`). `WR_LARGE_MEM` `0x11` sends a
16-byte header (`addr`, `size`,
per-piece 16-bit one's-complement checksum, sequence) and then streams `0x1000` bulk blocks, checksumming each
`<= 64 KiB` piece (`AmlLibusb.cpp:148-176`, `checksum.h:5-23`). `RUN_IN_ADDR` `0x05` ORs `KEEP_POWER_ON` into the
jump address (`AmlLibusb.cpp:132-145`). `TPL_CMD` `0x30` sends a 64-byte text command whose `wValue`/`wIndex` live in
the last four bytes of a 68-byte buffer, `TPL_STAT` `0x31` answers `success` or `failed:…`, and `BULK_CMD` `0x34`
reads its reply from bulk IN while polling `Continue:34` (`AmlLibusb.cpp:199-243,299-319`, `UsbRomDrv.cpp:701-751`).
`DOWNLOAD` `0x32` carries the 32-byte `CmdData_WriteMedia` packet: retry counter, chunk length, media sequence
`16 * chunkIndex` at offset 8, the 32-bit word-sum checksum at offset 12, algorithm `0x00EF` and acknowledgement
length `0x0200`, followed by the chunk and a `Continue:32`/`OK!!` poll (`UsbRomDrv.cpp:59-73,566-649`;
`x96-revival/docs/PROTOCOL.md:190-203` writes offsets 8 and 12 the other way round, the implementations do not).
The AMLC handshake (`0x50`/`0x60`) streams the DDR+U-Boot FIP through an 18-byte CBW, 64 KiB `0x60` chunks and a
512-byte `AMLS` trailer (`AmlLibusb.cpp:679-790`).

The measured stage matrix is enforced before every request. The SPL runs `aml_tiny_usbtool`: it answers identify,
large-memory writes, jumps and the textual command, but wedges on raw reads, the media channel, the password
request and AMLC, recovering only by a power cycle (`x96-revival/docs/GOTCHAS.md:62-81`). Those requests therefore
fail closed, and the PTY-style guard lives in `AmlogicStagePolicy` so a wrong stage costs an exception rather than
a dead device. `AmlogicFlasher` follows the stage: the boot ROM runs the AMLC handoff and then raises
`AmlogicStageTransitionException` because the handoff re-enumerates the USB device; the SPL only allows a single
boot-image memory load with an explicit load address; and a `v2_burning` u-boot runs `disk_initial`, one
`download <media> <name> <type> <size>` per partition with the media channel behind it, `download get_status`, the
`verify` records, `save_setting`, and finally `burn_complete` plus the stage exit (`update.cpp:482-562`,
`x96-revival/docs/PROTOCOL.md:228-255`).

`AmlogicFlashPlan` classifies an ampack image by main type: `USB` entries are the boot and memory stages,
`PARTITION` entries are storage partitions, `VERIFY` entries are 48-byte `sha1sum …` records that belong to one
partition and are never written on their own, and the SD-card helper entries (`UBOOT`/`ini`/`dtb`/`conf`) are
reported as ignored instead of being guessed at. A record flagged as a backup is a real target: it is written like
any other partition over the range it reuses, so a partition and its backup each receive their `download` command
(`format/amlogic/android_hardware_amlogic_tools_imagepacker/amlImage.cpp:1150-1171`,
`format/amlogic/ampack/src/image.rs:786-795`). Payload reads are bounded by the entry range and the plan keeps no
open handle (`reference/protocol/amlogic/README.md:177,192-199`); alignment accepts any non-zero multiple of four,
and before a run touches the device the whole-image CRC-32 is verified through
`AmlogicImageReader.VerifyAsync`, so a corrupted image is refused with no write at all. Sparse payloads are written
as-is because the device command declares the `sparse` type. Writing storage is destructive: a plan must be armed
with `AmlogicFlashPlan.ConfirmWrites("FLASH")`, or the options overload must carry the same phrase, before a single
byte reaches the wire. The FIP the AMLC handshake loads is one blob when the boot entries share a byte range (a
U-Boot record that reuses the DDR range), and otherwise the distinct DDR and U-Boot blobs concatenated with the DDR
stage first; either way the blobs are told apart by their content (`@AML` inside the DDR blob, `AMLC` at the start
of the U-Boot blob), never by a file name.

No real Amlogic device has been exercised. The wire facts come from the reference sources cited above and the
implementation is covered by scripted-transport tests; hardware behaviour, timing and the SPL one-shot
large-memory limit remain unverified here.

## GPT observation options

`FirehoseProtocol.ReadGptWithPartitionEntryOverridesAsync` is the read-side counterpart of the reference
downloader's `--gpt-part-entry-start-lba`, `--gpt-num-part-entries` and `--gpt-part-entry-size` switches
(`edlclient/Library/firehose_client.py:483-485`, consumed at `edlclient/Library/gpt.py:360-362`). The LBA value
replaces only the location that names the *primary* partition-entry array; every other primary header field still
has to validate, and the array read there must still match the header-declared entry-array CRC and be
byte-identical to the backup copy read from the backup header's own location. A number that points inside the
reported capacity but at the wrong place therefore ends in `InvalidDataException`, while a number that cannot
describe the array at all — an LBA below 2 or one leaving the array past the reported capacity, or dimensions
exceeding the supported entry-array limit — is refused earlier with `ArgumentOutOfRangeException` naming the
offending override. Neither path can yield a partially trusted table. The entry count and entry size are
array-wide dimensions, so they apply to both copies and the declared CRC keeps gating the result. The backup
header is always parsed without an LBA override, and all three values are recorded on the returned snapshot so
named partition operations revalidate the observation with the same dimensions. Upstream hands the same LBA to
`get_backup_gpt` as well (`firehose.py:852-860`); this implementation deliberately keeps the backup anchored to
its own header so the primary-vs-backup byte identity stays a real cross-check rather than a self-comparison.
The read method itself issues no write
command. A snapshot taken through an override is consumable by the flash page's name-based program, erase and
readback paths, which matches the reference tool feeding one parsed GPT to both its read and write lists; the
multi-LUN erase-all preview and the GPT repair path deliberately keep reading the header's own value, because a
single operator-typed LBA cannot describe eight storage units.

## Manifest wipe requests

`Protocols/Edl/FlashBundle/WipeManifestParser.cs` accepts a `<wipe>` element in a rawprogram document and
`FirehoseXmlBuilder.BuildWipe` sends it as a `<program>` of zeros over the requested range, which is what the
Qualcomm loader tool means by `--wipefirst` (`fh_loader/fh_loader.cpp:2814`: "erasefirst and wipefirst are
flags that affect the `<program>` tag by adding erase/wipe prior to programming"). The *element name* is this
repository's own: no upstream tool parses a `<wipe>` tag, so a document written for another downloader will not
carry one, and nothing here should be changed to make `<wipe>` look like upstream syntax. Because a wipe
overwrites data with zeros and cannot be undone, `FlashBundleOptions.WipeConfirmation` must carry exactly the
phrase `WIPE` (public on `WipeConfirmation.RequiredPhrase`, which the host reads) before any wipe byte is
prepared, and a request spanning the whole reported storage additionally needs
`FlashBundleOptions.AllowEntireStorageWipe`; both gates are refused with no command document built, so the
device sees nothing. `SkipWipe` drops the manifest's `<wipe>` entries before they are parsed
(`FlashBundleOrchestrator.Package.cs:134`), so a skipped run carries no wipe preview, no evidence item and no
`WipeEntriesProcessed` count; only `WipeFirstSectors`, which is a separate request, is still honoured in that run.

## NAND geometry on the wire

`FirehoseConfiguration.NandPagesPerBlock` is the operator-supplied pages-per-block count. The `<program>`, `<read>`
and `<erase>` frames take it through `FirehoseProtocol.NandPagesPerBlockHint`, and `<configure>` applies the same
two conditions on its own inside `FirehoseXmlBuilder.BuildConfigure` — all four emit `PAGES_PER_BLOCK` only for a
NAND storage type with a positive count. The reference client gates the same attribute on
`MemoryName == "nand"` and a non-zero count (`edlclient/Library/firehose.py:468-470`) and appends it from
`cmd_program` (`:496`), `cmd_program_buffer` (`:552`), `cmd_erase` (`:606`, `:621`), `cmd_read` (`:671`),
`cmd_read_buffer` (`:732`) and the connect command (`:906-907`). A non-NAND storage type or a
value of zero emits no attribute at all, so an eMMC or UFS target never sees a NAND-only field, and a value above
the 32-bit range is written out verbatim instead of truncated. The attribute is a hint about the target's own
geometry: it is never derived from a probe, and it authorizes no write.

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
rows, and the host now drives it: `UotanStudio/Services/Flash/EdlProgrammerDirectoryService.cs` scans the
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
manifest directory with the vendor tool's as-given fallback.

`EdlSession.InitializeFromImageSetAsync` / `EnsureInitializedFromImageSetAsync` open every image of a set, run
one `SaharaProtocol.HandshakeAsync(IReadOnlyDictionary<uint, Stream>)` exchange that answers whichever id the
target requests, and dispose the streams again. The single-image overload of `InitializeOwnedAsync` delegates
through the same dictionary path keyed by the `Firehose` identifier, so one image traverses one code path.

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

Use the solution build and xUnit v3 tests with a nonzero test guard:

```text
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter "FullyQualifiedName~UotanStudio.Tests.Comm" --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter "FullyQualifiedName~UotanStudio.Tests.Devices|FullyQualifiedName~HeadlessControllerGatewayTests" --minimum-expected-tests 1
```

Real-input tests are opt-in through an environment variable each, and skip with that variable named in the
reason when it is unset: `UOTAN_SELINUX_POLICY_SAMPLE`, `UOTAN_ELF_FIREHOSE_SAMPLE`,
`UOTAN_SAMSUNG_DAT_MERGE_ORACLE`, `UOTAN_SAMSUNG_PAYLOAD_MERGE_ORACLE`, `UOTAN_HOS_UPDATE_APP_SAMPLE`,
`UOTAN_MAGISKBOOT_ORACLE` (the upstream reference binary), `UOTAN_EROFS_CORPUS` and
`UOTAN_SAHARA_MANIFEST_SAMPLE` (a vendor `qsahara_device_programmer.xml`) — the index and the oracle
resolver live in `UotanStudio.Tests/TestInfrastructure/`. There is no environment switch that selects a live
ADB or HDC target: a device test that finds no target skips, and hardware-side behaviour is therefore not part of
the solution gate. Do not stop a server, claim its USB interface, deploy scrcpy, flash, install or reboot a
connected device as part of routine validation.

Windows-only builds do not prove Linux/macOS backend behavior or
NativeAOT runtime behavior. Tests skipped for absent equipment remain skipped,
not passed.