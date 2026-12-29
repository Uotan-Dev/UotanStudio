# Comparison services

`ComparisonService.CreateDefault` wires the binary, text and folder algorithms,
firmware detection, the registered format catalog and warning logging. The
`IComparisonService` contract accepts paths and cancellation tokens and returns
directory entries, lines, differences or `ComparisonMetadata`. Document selection,
editable buffers and presentation state belong to the caller.

`MultiColumnBrowserViewModel` (the compare document) owns paths, selection, cancellation,
editable byte buffers and lazy hex rows through its `CompareColumnViewModel` columns.
`ComparisonRowBuilder` belongs to the presentation layer and translates data into aligned
display rows without file I/O. Folder commands and filtering are in
`MultiColumnBrowserViewModel.Folders.cs`; that partial file shares the document's existing
state and is not a separate business module.

The document is laid out as a list of `CompareColumnViewModel` file columns, so the
same page works as a plain file browser: a column browses a directory tree (lazily
loaded on the first expansion, collapsed right after import) or a single file's
content, and columns can be added without an upper limit. `CompareTreeNodeViewModel`
reuses `ExplorerIconCatalog` for its glyphs, which is also where `ExplorerNode`
resolves its icons. Starting a comparison (`ToggleCompareCommand`) requires exactly
two columns with content, assigns them the `Left`/`Right` side and shares one row
list with both; ending the comparison releases the result and returns both columns
to browsing. Only the two compared columns share scrolling and selection.

Difference navigation moves between contiguous changed ranges without wrapping. Editable
hex comparisons locate the exact first byte of each range, including separate ranges
within one row; text and read-only hex comparisons navigate changed row ranges.
Navigation follows the current editor caret and reports first/last/no-difference states
through a view-scoped toast. Selection updates only the previous and new row, or the
bounded hex row cache, without materializing the entire lazy collection. Read-only hex
navigation reads the existing difference bitmap without loading file rows.

Binary browsing columns use the same hex editor with independent byte buffers,
without comparison data or synchronized scrolling. Each column edits up to 256 MiB;
larger files retain lazy read-only rows. Saves target the loaded file even when the
path input has been changed but not loaded. Browsing and comparison share bounded
reads and atomic snapshot writes through `HexFileEditService`.

A folder comparison keeps the browsing look instead of flattening the tree: both
columns show the same collapsed, lazily expanded trees with the explorer glyphs. The
comparison itself is one aligned row list shared by both columns
(`ComparisonRowBuilder.ForTree` flattens `CompareTreeNodeViewModel` by expansion
state): same-name entries share a row, single-side entries stay blank on the other
side, "different" rows are coloured as a whole, single-side entries tint their own
side, and both sides share one node — so expanding either side expands both, and the
shared list is what keeps the panes aligned while they scroll together. Directory
statuses are aggregated bottom-up, so the initial folder is coloured when anything
below differs. Double-clicking a file sends `OpenFileCompareInNewTabRequestMessage`,
which the host turns into an additional compare document (the current folder
comparison is left untouched), and the missing side stays empty when the file has no
counterpart. `CompareStatusBrushes`, `ComparisonRowBuilder.ForTextSingleSide` and the
left/right tint brushes are the row-level pieces a single-side file comparison needs;
browsing a folder uses the same tree rows without any status colour.

## Text editing and file operations

`CompareTextSlotModel` aligns both editors. A slot can contain an empty line or be
absent on either side. `ApplyEditorLines` updates the slots; `CopySlots` transfers
lines between sides. The document projects slots into rows for navigation, summaries
and properties. Saving omits filler slots. Undo snapshots include both editors and
their caret slots. The document trims the oldest snapshots above 100 entries or an
estimated 24 MiB, retaining at least the newest entry.

`IComparisonService.SaveTextAsync` stages output next to the destination. It detects
encoding from the BOM (UTF-8 by default), checks the first 64 KiB for LF or CRLF,
and checks the last byte for LF. These byte checks do not guarantee preservation of
mixed line endings or multibyte newline sequences.

Local folder actions support copying, moving, renaming and deleting entries and
creating folders. Dragging a row carries its full path. Device and remote columns
route browsing through `CompareColumnViewModel.Device` and `.Remote`. File and
folder comparison validates local paths with `File.Exists` and `Directory.Exists`.

`CanExportPatch` requires an idle, two-sided file comparison with both files on disk.
The save picker supplies the output path to `MultiColumnBrowserViewModel.ExportPatchAsync`.
`DeltaEngine.GenerateDeltaAsync` reads the left file as the source and the right file
as the target. Save edits first: unsaved editor buffers are not included in the patch.
Folder and single-side comparisons cannot export. Failures are displayed and logged.

## Behavior boundaries

- A known firmware extension takes priority over a successful text probe.
- Single-side text reading preserves BOM detection, line order and empty lines,
  with limits of 2,000,000 lines and 256 MiB of file bytes. These are input limits,
  not a promise about total managed memory consumption.
- Single-side directories retain ordinal relative-path sorting. Two-side directory
  comparison uses `FolderCompareService`'s ordering and traversal.
- Metadata reads await handlers asynchronously and never unpack files. Unknown
  formats and handler-declared failures yield the unrecognized placeholder; declared
  failures are logged. Exceptions and cancellation propagate to the document.
- The backend does not retain paths or a current cancellation source. Each call uses
  explicit inputs. The document still checks cancellation before publishing results.
- Single-side row projection remains on background tasks. Display state and
  notifications remain on the document's existing continuation context.
- Binary comparisons open directly in the shared hex editor within the 256 MiB
  combined input limit; larger inputs use streamed scanning and lazy read-only rows.
- Copy and delete use the safe relative-path resolver. Their
  document commands keep the current cancellation policy; changing a read request
  does not cancel an already requested file mutation.
