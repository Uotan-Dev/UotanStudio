namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Resolved superblock feature words for one build.
/// <para>一次构建解析出的超级块特性字。</para></summary>
internal readonly record struct Ext4PlannerFeatureWords(uint Compat, uint Incompat, uint RoCompat)
{
    internal bool HasCompat(uint bit) => (Compat & bit) != 0;

    internal bool HasIncompat(uint bit) => (Incompat & bit) != 0;

    internal bool HasRoCompat(uint bit) => (RoCompat & bit) != 0;

    internal bool HasJournal => HasCompat(Ext4PlannerConstants.CompatHasJournal);

    internal bool HasExtAttr => HasCompat(Ext4PlannerConstants.CompatExtAttr);

    internal bool HasResizeInode => HasCompat(Ext4PlannerConstants.CompatResizeInode);

    internal bool HasOrphanFile => HasCompat(Ext4PlannerConstants.CompatOrphanFile);

    internal bool HasSparseSuper2 => HasCompat(Ext4PlannerConstants.CompatSparseSuper2);

    internal bool HasExtents => HasIncompat(Ext4PlannerConstants.IncompatExtents);

    internal bool HasFiletype => HasIncompat(Ext4PlannerConstants.IncompatFiletype);

    internal bool Has64Bit => HasIncompat(Ext4PlannerConstants.Incompat64Bit);

    internal bool HasFlexBg => HasIncompat(Ext4PlannerConstants.IncompatFlexBg);

    internal bool HasCsumSeed => HasIncompat(Ext4PlannerConstants.IncompatCsumSeed);

    internal bool HasGdtCsum => HasRoCompat(Ext4PlannerConstants.RoCompatGdtCsum);

    internal bool HasMetadataCsum => HasRoCompat(Ext4PlannerConstants.RoCompatMetadataCsum);

    internal bool HasExtraIsize => HasRoCompat(Ext4PlannerConstants.RoCompatExtraIsize);

    internal bool HasHugeFile => HasRoCompat(Ext4PlannerConstants.RoCompatHugeFile);

    internal bool HasDirNlink => HasRoCompat(Ext4PlannerConstants.RoCompatDirNlink);

    internal bool HasSparseSuper => HasRoCompat(Ext4PlannerConstants.RoCompatSparseSuper);

    internal bool HasGroupDescCsum => HasGdtCsum || HasMetadataCsum;
}

/// <summary>Resolves user feature edits into the three on-disk feature words and validates build support.
/// <para>把用户特性编辑解析为三个磁盘特性字并校验构建支持范围。</para></summary>
internal static class Ext4PlannerFeatures
{
    private enum FeatureWord
    {
        Compat,
        Incompat,
        RoCompat,
    }

    private readonly record struct FeatureDefinition(string Name, FeatureWord Word, uint Bit);

    private static readonly FeatureDefinition[] Catalog =
    [
        new("dir_prealloc", FeatureWord.Compat, Ext4PlannerConstants.CompatDirPrealloc),
        new("imagic_inodes", FeatureWord.Compat, Ext4PlannerConstants.CompatImagicInodes),
        new("has_journal", FeatureWord.Compat, Ext4PlannerConstants.CompatHasJournal),
        new("ext_attr", FeatureWord.Compat, Ext4PlannerConstants.CompatExtAttr),
        new("resize_inode", FeatureWord.Compat, Ext4PlannerConstants.CompatResizeInode),
        new("dir_index", FeatureWord.Compat, Ext4PlannerConstants.CompatDirIndex),
        new("lazy_bg", FeatureWord.Compat, Ext4PlannerConstants.CompatLazyBg),
        new("snapshot_bitmap", FeatureWord.Compat, Ext4PlannerConstants.CompatExcludeBitmap),
        new("sparse_super2", FeatureWord.Compat, Ext4PlannerConstants.CompatSparseSuper2),
        new("fast_commit", FeatureWord.Compat, Ext4PlannerConstants.CompatFastCommit),
        new("stable_inodes", FeatureWord.Compat, Ext4PlannerConstants.CompatStableInodes),
        new("orphan_file", FeatureWord.Compat, Ext4PlannerConstants.CompatOrphanFile),
        new("sparse_super", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatSparseSuper),
        new("large_file", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatLargeFile),
        new("huge_file", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatHugeFile),
        new("uninit_bg", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatGdtCsum),
        new("uninit_groups", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatGdtCsum),
        new("dir_nlink", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatDirNlink),
        new("extra_isize", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatExtraIsize),
        new("quota", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatQuota),
        new("bigalloc", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatBigalloc),
        new("metadata_csum", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatMetadataCsum),
        new("replica", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatReplica),
        new("read-only", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatReadOnly),
        new("project", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatProject),
        new("shared_blocks", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatSharedBlocks),
        new("verity", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatVerity),
        new("orphan_present", FeatureWord.RoCompat, Ext4PlannerConstants.RoCompatOrphanPresent),
        new("compression", FeatureWord.Incompat, Ext4PlannerConstants.IncompatCompression),
        new("filetype", FeatureWord.Incompat, Ext4PlannerConstants.IncompatFiletype),
        new("needs_recovery", FeatureWord.Incompat, Ext4PlannerConstants.IncompatRecover),
        new("journal_dev", FeatureWord.Incompat, Ext4PlannerConstants.IncompatJournalDev),
        new("extent", FeatureWord.Incompat, Ext4PlannerConstants.IncompatExtents),
        new("extents", FeatureWord.Incompat, Ext4PlannerConstants.IncompatExtents),
        new("meta_bg", FeatureWord.Incompat, Ext4PlannerConstants.IncompatMetaBg),
        new("64bit", FeatureWord.Incompat, Ext4PlannerConstants.Incompat64Bit),
        new("mmp", FeatureWord.Incompat, Ext4PlannerConstants.IncompatMmp),
        new("flex_bg", FeatureWord.Incompat, Ext4PlannerConstants.IncompatFlexBg),
        new("ea_inode", FeatureWord.Incompat, Ext4PlannerConstants.IncompatEaInode),
        new("dirdata", FeatureWord.Incompat, Ext4PlannerConstants.IncompatDirdata),
        new("metadata_csum_seed", FeatureWord.Incompat, Ext4PlannerConstants.IncompatCsumSeed),
        new("large_dir", FeatureWord.Incompat, Ext4PlannerConstants.IncompatLargedir),
        new("inline_data", FeatureWord.Incompat, Ext4PlannerConstants.IncompatInlineData),
        new("encrypt", FeatureWord.Incompat, Ext4PlannerConstants.IncompatEncrypt),
        new("casefold", FeatureWord.Incompat, Ext4PlannerConstants.IncompatCasefold),
        new("fname_encoding", FeatureWord.Incompat, Ext4PlannerConstants.IncompatCasefold),
    ];

    private const uint SupportedCompat = Ext4PlannerConstants.CompatDirPrealloc
        | Ext4PlannerConstants.CompatImagicInodes
        | Ext4PlannerConstants.CompatHasJournal
        | Ext4PlannerConstants.CompatExtAttr
        | Ext4PlannerConstants.CompatResizeInode
        | Ext4PlannerConstants.CompatDirIndex
        | Ext4PlannerConstants.CompatSparseSuper2
        | Ext4PlannerConstants.CompatStableInodes
        | Ext4PlannerConstants.CompatOrphanFile;

    private const uint SupportedIncompat = Ext4PlannerConstants.IncompatFiletype
        | Ext4PlannerConstants.IncompatExtents
        | Ext4PlannerConstants.Incompat64Bit
        | Ext4PlannerConstants.IncompatFlexBg
        | Ext4PlannerConstants.IncompatEaInode
        | Ext4PlannerConstants.IncompatCsumSeed
        | Ext4PlannerConstants.IncompatLargedir;

    private const uint SupportedRoCompat = Ext4PlannerConstants.RoCompatSparseSuper
        | Ext4PlannerConstants.RoCompatLargeFile
        | Ext4PlannerConstants.RoCompatHugeFile
        | Ext4PlannerConstants.RoCompatGdtCsum
        | Ext4PlannerConstants.RoCompatDirNlink
        | Ext4PlannerConstants.RoCompatExtraIsize
        | Ext4PlannerConstants.RoCompatMetadataCsum
        | Ext4PlannerConstants.RoCompatReadOnly
        | Ext4PlannerConstants.RoCompatProject
        | Ext4PlannerConstants.RoCompatOrphanPresent;

    internal static Ext4PlannerFeatureWords ForProfile(Ext4Profile profile) => profile switch
    {
        Ext4Profile.System => new Ext4PlannerFeatureWords(
            Ext4PlannerConstants.FixedCompatFeatures,
            Ext4PlannerConstants.FixedIncompatFeatures,
            Ext4PlannerConstants.FixedRoCompatFeatures),
        Ext4Profile.Modern => new Ext4PlannerFeatureWords(
            Ext4PlannerConstants.CompatHasJournal
                | Ext4PlannerConstants.CompatExtAttr
                | Ext4PlannerConstants.CompatResizeInode
                | Ext4PlannerConstants.CompatDirIndex
                | Ext4PlannerConstants.CompatOrphanFile,
            Ext4PlannerConstants.IncompatFiletype
                | Ext4PlannerConstants.IncompatExtents
                | Ext4PlannerConstants.Incompat64Bit
                | Ext4PlannerConstants.IncompatFlexBg
                | Ext4PlannerConstants.IncompatCsumSeed,
            Ext4PlannerConstants.RoCompatSparseSuper
                | Ext4PlannerConstants.RoCompatLargeFile
                | Ext4PlannerConstants.RoCompatHugeFile
                | Ext4PlannerConstants.RoCompatDirNlink
                | Ext4PlannerConstants.RoCompatExtraIsize
                | Ext4PlannerConstants.RoCompatMetadataCsum),
        _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unknown EXT4 profile."),
    };

    internal static Ext4PlannerFeatureWords Resolve(Ext4Profile profile, string? edits, int inodeSize)
    {
        var words = ForProfile(profile);
        if (!string.IsNullOrWhiteSpace(edits))
        {
            foreach (var rawToken in edits.Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var token = rawToken.Trim();
                if (token.Length == 0)
                {
                    continue;
                }

                if (string.Equals(token, "none", StringComparison.OrdinalIgnoreCase))
                {
                    words = new Ext4PlannerFeatureWords(0, 0, 0);
                    continue;
                }

                var clear = token[0] is '^' or '-';
                var name = clear ? token[1..] : token;
                var definition = Find(name);
                if (definition is null)
                {
                    throw new FileSystemUnsupportedFeatureException($"Unknown EXT4 feature name '{name}'.");
                }

                words = definition.Value.Word switch
                {
                    FeatureWord.Compat => words with { Compat = clear ? words.Compat & ~definition.Value.Bit : words.Compat | definition.Value.Bit },
                    FeatureWord.Incompat => words with { Incompat = clear ? words.Incompat & ~definition.Value.Bit : words.Incompat | definition.Value.Bit },
                    _ => words with { RoCompat = clear ? words.RoCompat & ~definition.Value.Bit : words.RoCompat | definition.Value.Bit },
                };
            }
        }

        return Validate(words, inodeSize);
    }

    private static FeatureDefinition? Find(string name)
    {
        foreach (var definition in Catalog)
        {
            if (string.Equals(definition.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return definition;
            }
        }

        return null;
    }

    private static Ext4PlannerFeatureWords Validate(Ext4PlannerFeatureWords words, int inodeSize)
    {
        var unsupportedCompat = words.Compat & ~SupportedCompat;
        var unsupportedIncompat = words.Incompat & ~SupportedIncompat;
        var unsupportedRoCompat = words.RoCompat & ~SupportedRoCompat;
        if (unsupportedCompat != 0 || unsupportedIncompat != 0 || unsupportedRoCompat != 0)
        {
            var names = new List<string>();
            foreach (var definition in Catalog)
            {
                var bitSet = definition.Word switch
                {
                    FeatureWord.Compat => (unsupportedCompat & definition.Bit) != 0,
                    FeatureWord.Incompat => (unsupportedIncompat & definition.Bit) != 0,
                    _ => (unsupportedRoCompat & definition.Bit) != 0,
                };
                if (bitSet && !names.Contains(definition.Name, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(definition.Name);
                }
            }

            throw new FileSystemUnsupportedFeatureException(
                $"The EXT4 feature set enables unsupported features: {string.Join(", ", names)}.");
        }

        if (!words.HasIncompat(Ext4PlannerConstants.IncompatExtents))
        {
            throw new FileSystemUnsupportedFeatureException("The EXT4 extent feature cannot be disabled.");
        }

        if (words.HasIncompat(Ext4PlannerConstants.IncompatEaInode) && !words.HasCompat(Ext4PlannerConstants.CompatExtAttr))
        {
            throw new FileSystemUnsupportedFeatureException("The EXT4 ea_inode feature requires ext_attr.");
        }

        if (words.HasIncompat(Ext4PlannerConstants.IncompatCsumSeed) && !words.HasRoCompat(Ext4PlannerConstants.RoCompatMetadataCsum))
        {
            throw new FileSystemUnsupportedFeatureException("The EXT4 metadata_csum_seed feature requires metadata_csum.");
        }

        if (words.HasCompat(Ext4PlannerConstants.CompatOrphanFile) && !words.HasCompat(Ext4PlannerConstants.CompatHasJournal))
        {
            throw new FileSystemUnsupportedFeatureException("The EXT4 orphan_file feature requires has_journal.");
        }

        if (words.HasRoCompat(Ext4PlannerConstants.RoCompatOrphanPresent) && !words.HasCompat(Ext4PlannerConstants.CompatOrphanFile))
        {
            throw new FileSystemUnsupportedFeatureException("The EXT4 orphan_present feature requires orphan_file.");
        }

        if (words.HasCompat(Ext4PlannerConstants.CompatResizeInode) && !words.HasRoCompat(Ext4PlannerConstants.RoCompatSparseSuper))
        {
            throw new FileSystemUnsupportedFeatureException("The EXT4 resize_inode feature requires sparse_super.");
        }

        if (words.HasRoCompat(Ext4PlannerConstants.RoCompatExtraIsize) && inodeSize < 160)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"The EXT4 extra_isize feature requires an inode size of at least 160 bytes; {inodeSize} is not enough.");
        }

        if (words.HasRoCompat(Ext4PlannerConstants.RoCompatProject) && inodeSize < 160)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"The EXT4 project feature requires an inode size of at least 160 bytes; {inodeSize} is not enough.");
        }

        if (words.HasRoCompat(Ext4PlannerConstants.RoCompatMetadataCsum))
        {
            words = words with { RoCompat = words.RoCompat & ~Ext4PlannerConstants.RoCompatGdtCsum };
        }

        return words;
    }
}