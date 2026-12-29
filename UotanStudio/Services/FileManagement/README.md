# Image browsing

`ImageBrowserSession` owns an opened filesystem parser or `ArchiveBrowser`, its flat
entry index, and any additional raw or sparse source stream. It returns
`ImageBrowserEntry` data and extracts selected relative paths. It has no ViewModel,
UI framework, document navigation, message-bus or localization-service dependency.
The caller may supply the existing localized unrecognized-image message to `Open`.

The implementation is grouped by responsibility:

- `ImageBrowserSession.cs`: ownership, extraction serialization and disposal.
- `ImageBrowserSession.Loading.cs`: `Open` registers the firmware handlers, routes
  supported archive paths through `ArchiveBrowser`, and probes filesystem images.
  EXT4, EROFS and F2FS support raw and Android sparse input. FAT and exFAT use
  their file-based loaders. Unknown formats fail with the supplied message.
- `ImageBrowserSession.Extraction.cs`: `ExtractEntryCore` routes EXT4, F2FS, FAT
  and exFAT through the shared entry writer. EROFS and archives use their own
  extraction handlers.

`FileManagerEditorViewModel` owns a single session and the UI state. It builds
the display tree on the worker thread via `FileManagerTreeBuilder`; navigation,
selection, counters and notifications remain in the presentation layer. Opening as
text or hex is decided by the workspace/open-mode layer, not by this service.

## Resource lifecycle

Raw streams are opened before parser construction. A parser-construction or indexing
failure releases the parser when available and always releases the owned source.
Sparse logical streams retain the sparse file and its underlying physical handle.
Archive loading keeps temporary-file ownership and expansion limits in
`ArchiveBrowser`.

An accepted extraction holds a session lease. Closing the session rejects new leases
without waiting on the UI thread; the last accepted operation releases the resources
when it finishes. Parser access is serialized because filesystem parsers share stream
positions. Extraction remains non-cancellable, and the lease prevents disposal during
an active read. A queued operation which has not acquired
a lease can be rejected after closing.

The document releases a newly loaded session if tree construction or publication is
cancelled or fails. A superseded load cannot clear the newer load's busy state or
publish its error. A directory-picker continuation checks that it still refers to
the same session before starting extraction.
