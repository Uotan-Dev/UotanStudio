# Vendored magic corpus

Source: `file/file` (chrstos/testdisk), branch `master`, fetched 2026-09-19.
This is build-time input for the `UotanStudio.Firmware.MagicGen` generator; it is
NOT embedded or parsed at runtime by `UotanStudio.Firmware`.

- `Magdir/*` — magic(5) text fragments.
- `Header`, `Localstuff` — non-Magdir fragments compiled first.
- `LOAD_ORDER.txt` — canonical fragment order (`MAGIC_FRAGMENTS`), reproduced so
  generated tie-breaking stays deterministic.

The corpus is distributed under the BSD-2-Clause license, reproduced in the
`file` repository `COPYING`. Fragments that carry their own notice keep it, for
example `Magdir/os9` (BSD-2-Clause, Ignatios Souvatzis).
