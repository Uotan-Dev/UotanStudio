# Magic corpus

Build-time input for the `UotanStudio.Firmware.MagicGen` generator; it is
not parsed at runtime. `UotanStudio.Core` reads the compiled table through the asset store.

- `Magdir/*` — magic(5) text fragments.
- `Header`, `Localstuff` — non-Magdir fragments compiled first.
- `LOAD_ORDER.txt` — fragment order used by the generator. Blank lines and lines starting
  with `#` are ignored; missing files are counted and skipped.
- `Magdir/uotan-firmware` — local firmware signatures. Source line numbers are part of
  the serialized table.

The corpus is distributed under the BSD-2-Clause license. Individual fragments
keep their own notice text where present.