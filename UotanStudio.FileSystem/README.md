# UotanStudio.FileSystem

Cross-platform managed filesystem readers and writers.

Migration from the existing Firmware FileSystem tree is staged. NTFS support will expose a UotanStudio-owned stream abstraction and use the MIT-licensed LTRData.DiscUtils.Ntfs implementation behind that boundary. No native binaries or P/Invoke are allowed.
