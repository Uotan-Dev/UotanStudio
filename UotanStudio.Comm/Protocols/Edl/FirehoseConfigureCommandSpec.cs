namespace UotanStudio.Comm.Protocols.Edl;

internal sealed record FirehoseConfigureCommandSpec(
    string MemoryName = "ufs",
    int Verbose = 0,
    int AlwaysValidate = 0,
    long MaxDigestTableSizeInBytes = 8192,
    long MaxPayloadSizeToTarget = 1048576,
    bool ZlpAwareHost = true,
    int SkipStorageInit = 0,
    int SkipWrite = 0,
    int SkipSettingMinClocks = 0,
    int SkipSettingMaxClocks = 0,
    string? TargetName = null,
    int Slot = 0,
    int StorageSlot = 0,
    long NandPagesPerBlock = 0);