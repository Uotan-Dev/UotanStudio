# UotanStudio.Core

`UotanStudio.Core` is the shared managed foundation for the repository.

## Scope

- Use the `UotanStudio.Core.*` namespaces.
- Own bounded streams, atomic publication, safe extraction paths, progress contracts, format-handler contracts, repack metadata, and sparse bridge contracts.
- Keep the project independent from Firmware, FileSystem, WindowsImage, Comm, UI, and native tools.
- Keep stable error codes in `UotanStudio.Diagnostics`.

## Dependency direction

`UotanStudio.Core` references `UotanStudio.Paths`, `UotanStudio.Diagnostics`, `UotanStudio.Hash`, and the managed `UotanStudio.Assets` magic-data source. It does not reference `UotanStudio.Firmware`.

## Validation

```text
dotnet build UotanStudio.Core/UotanStudio.Core.csproj --nologo -c Debug
```
