# MCP Modify & Repack SOP

## When to use
- User wants to unpack firmware, modify allowed contents, repack, and verify.

## Inputs
- `sourcePath`, `workDir`, `outputPath`, modification request.

## Steps
Check the available actions with `search_actions`. Call `execute_action` with `action` and a `params` object.

1. Pass `sourcePath` as `path` to `detect_format` and `read_metadata`. Confirm the format supports repacking.
2. Call `unpack_firmware` with `inputPath` set to `sourcePath` and `outputDirectory` set to an isolated `workDir`. The default `maximumOutputBytes` is 64 GiB per file for formats without a trusted output size.
3. Apply requested modifications with appropriate internal actions (not direct destructive flash actions).
4. Call `pack_firmware` with the modified directory or file as `inputPath` and a separate `outputPath`. Do not overwrite the source.
5. Pass `outputPath` as `path` to `detect_format` and `read_metadata`. Report only observed sizes and checksums; format recognition alone does not verify payload equivalence.

## Output
- Artifact refs for large logs; summary of changed files and output path.

## Safety
- All paths sandbox-confined. No flash execution in this SOP.
