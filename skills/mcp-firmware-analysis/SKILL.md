# MCP Firmware Analysis SOP

## When to use
- User wants firmware format detection, metadata, partition/GPT, or container inspection.

## Inputs
- `path`: firmware or image path relative to the sandbox, or an absolute path inside it.

## Steps (via `execute_action`)
Use `search_actions` to check each schema. Pass the action name in `action` and its inputs in `params`.

1. `detect_format` with `{ "path": "image.img" }` (substitute the requested path).
2. For a recognized container or image, call `read_metadata` with the same `path`.
3. For a GPT disk image, use `read_gpt` with `path` and the logical `blockSize` (default 512 bytes).
4. Only on an explicit extraction request, call `extract_container_entries` with `containerPath`, `entries` and `outputDirectory`. Set `fromPayloadOnly` for partitions inside a ZIP payload. This writes files.
5. For an `ArtifactRef`, pass its ID as `artifactId` to `artifact_read`. Request `full: true` for text; large results may still return an artifact envelope.

## Output
- Summary: detected format, key metadata, partitions/entries count, warnings.
- Never claim destructive actions performed.

## Safety
- Read-only by default. No device writes. No paths outside sandbox.
