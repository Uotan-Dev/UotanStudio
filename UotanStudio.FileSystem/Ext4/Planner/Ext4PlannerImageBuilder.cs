namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Planner entry point producing an ext4 image for the selected profile.
/// <para>规划器入口，按所选配置生成 ext4 镜像。</para></summary>
internal static class Ext4PlannerImageBuilder
{
    internal static void Build(string sourceDir, string outputPath, Ext4PlannerOptions options)
        => Build(sourceDir, outputPath, options, CancellationToken.None);

    internal static void Build(string sourceDir, string outputPath, Ext4PlannerOptions options, CancellationToken cancellationToken)
        => Build(sourceDir, outputPath, options, sourceProvider: null, cancellationToken);

    internal static void Build(string sourceDir, string outputPath, Ext4PlannerOptions options, IExt4PlannerSourceProvider? sourceProvider, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceDir);
        ArgumentNullException.ThrowIfNull(outputPath);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        options.Validate();
        var sourceFullPath = Path.GetFullPath(sourceDir);
        if (!Directory.Exists(sourceFullPath))
        {
            throw new DirectoryNotFoundException("The source directory does not exist.");
        }
        var features = options.ResolveFeatures();
        var fs = Ext4PlannerInitializer.Initialize(options, out var journalBlocks);
        cancellationToken.ThrowIfCancellationRequested();
        Ext4PlannerTables.AllocateTables(fs);
        cancellationToken.ThrowIfCancellationRequested();
        var overhead = fs.CountUsedClusters(fs.FirstDataBlock, fs.BlocksCount - 1);
        fs.RecordZapSector(2);
        var rsv = 65536 / fs.BlockSize;
        var zeroStart = fs.BlocksCount & ~(rsv - 1);
        if (zeroStart > rsv)
        {
            zeroStart -= rsv;
        }
        if (zeroStart > 0)
        {
            fs.ZeroBlocks(zeroStart, (int)(fs.BlocksCount - zeroStart));
        }
        Ext4PlannerSpecialInodes.WriteInodeTables(fs);
        cancellationToken.ThrowIfCancellationRequested();
        Ext4PlannerSpecialInodes.CreateRootDir(fs);
        Ext4PlannerSpecialInodes.CreateLostAndFound(fs);
        Ext4PlannerSpecialInodes.ReserveInodes(fs);
        Ext4PlannerSpecialInodes.CreateBadBlockInode(fs);
        if (features.HasResizeInode)
        {
            Ext4PlannerSpecialInodes.CreateResizeInode(fs);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (journalBlocks > 0)
        {
            Ext4PlannerSpecialInodes.CreateJournal(fs, journalBlocks);
        }

        overhead += journalBlocks;
        overhead += fs.FirstDataBlock;
        fs.SuperBlock.OverheadClusters = (uint)overhead;
        if (features.HasOrphanFile)
        {
            Ext4PlannerSpecialInodes.CreateOrphanFile(fs);
        }

        cancellationToken.ThrowIfCancellationRequested();
        fs.Close();
        var hasEntries = false;
        foreach (var entry in Directory.EnumerateFileSystemEntries(sourceFullPath))
        {
            _ = entry;
            hasEntries = true;
            break;
        }
        var androidConfigure = options.FsConfigPath is not null || options.FileContextsPath is not null;
        var runPopulator = hasEntries || androidConfigure;
        if (runPopulator)
        {
            fs.BeginAndroidStage();
            Ext4PlannerPopulator.Run(fs, new Ext4PlannerPopulateRequest
            {
                SourceDirectory = sourceFullPath,
                MountPoint = options.MountPoint,
                FsConfigPath = options.FsConfigPath,
                FileContextsPath = options.FileContextsPath,
                FixedTime = options.FakeTime,
                AndroidConfigure = androidConfigure,
                CopyHostExtendedAttributes = options.CopyHostExtendedAttributes,
                SourceProvider = sourceProvider,
                CancellationToken = cancellationToken,
                ExcludePaths = options.ExcludePaths,
                FileXattrs = options.FileXattrs,
                FileMetadata = options.FileMetadata,
                RenamedHostPaths = options.RenamedHostPaths,
            });
            fs.CloseAndroidStage();
        }
        if (!runPopulator || (!hasEntries && !androidConfigure))
        {
            Ext4PlannerSpecialInodes.ApplyRootConfiguration(fs, options);
        }
        Ext4PlannerImageWriter.WriteImage(fs, outputPath, cancellationToken);
    }
}