using System.Buffers.Binary;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Identifies one of the extended inode timestamps.</summary>
internal enum Ext4PlannerTimeKind
{
    Atime,
    Ctime,
    Mtime,
    Crtime,
}

/// <summary>Mutable in-memory model of an ext4 inode including the large-inode fields and tail bytes.
/// <para>ext4 inode 的可变内存模型，包含大 inode 字段与尾部字节。</para></summary>
internal sealed class Ext4PlannerInode
{
    private ushort uidLow;
    private ushort uidHigh;
    private ushort gidLow;
    private ushort gidHigh;
    private uint sizeLow;
    private uint sizeHigh;
    private uint blocksLow;
    private ushort blocksHigh;

    public ushort Mode { get; set; }
    public uint Uid
    {
        get => ((uint)uidHigh << 16) | uidLow;
        set
        {
            uidLow = (ushort)value;
            uidHigh = (ushort)(value >> 16);
        }
    }
    public uint Gid
    {
        get => ((uint)gidHigh << 16) | gidLow;
        set
        {
            gidLow = (ushort)value;
            gidHigh = (ushort)(value >> 16);
        }
    }
    public ushort UidLow { get => uidLow; set => uidLow = value; }
    public ushort UidHigh { get => uidHigh; set => uidHigh = value; }
    public ushort GidLow { get => gidLow; set => gidLow = value; }
    public ushort GidHigh { get => gidHigh; set => gidHigh = value; }
    public long Size
    {
        get => ((long)sizeHigh << 32) | sizeLow;
        set
        {
            sizeLow = (uint)value;
            sizeHigh = (uint)(value >> 32);
        }
    }
    public uint SizeLow { get => sizeLow; set => sizeLow = value; }
    public uint SizeHigh { get => sizeHigh; set => sizeHigh = value; }
    public uint Atime { get; set; }
    public uint Ctime { get; set; }
    public uint Mtime { get; set; }
    public uint Dtime { get; set; }
    public ushort LinksCount { get; set; }
    public uint Blocks { get => blocksLow; set => blocksLow = value; }
    public ushort BlocksHigh { get => blocksHigh; set => blocksHigh = value; }
    public long Blocks512
    {
        get => ((long)blocksHigh << 32) | blocksLow;
        set
        {
            blocksLow = (uint)value;
            blocksHigh = (ushort)(value >> 32);
        }
    }
    public uint Flags { get; set; }
    public uint Osd1 { get; set; }
    public byte[] IBlock { get; set; } = new byte[60];
    public uint Generation { get; set; }
    public uint FileAcl { get; set; }
    public ushort FileAclHigh { get; set; }
    public uint Faddr { get; set; }
    public ushort ChecksumLo { get; set; }
    public ushort Reserved { get; set; }
    public ushort ExtraIsize { get; set; }
    public ushort ChecksumHi { get; set; }
    public uint CtimeExtra { get; set; }
    public uint MtimeExtra { get; set; }
    public uint AtimeExtra { get; set; }
    public uint Crtime { get; set; }
    public uint CrtimeExtra { get; set; }
    public uint VersionHi { get; set; }
    public uint Projid { get; set; }
    public byte[] Tail { get; set; } = new byte[96];

    public Ext4PlannerInode Clone()
    {
        var copy = new Ext4PlannerInode();
        copy.CopyFrom(this);
        return copy;
    }

    public void CopyFrom(Ext4PlannerInode source)
    {
        Mode = source.Mode;
        uidLow = source.uidLow;
        uidHigh = source.uidHigh;
        gidLow = source.gidLow;
        gidHigh = source.gidHigh;
        sizeLow = source.sizeLow;
        sizeHigh = source.sizeHigh;
        Atime = source.Atime;
        Ctime = source.Ctime;
        Mtime = source.Mtime;
        Dtime = source.Dtime;
        LinksCount = source.LinksCount;
        blocksLow = source.blocksLow;
        blocksHigh = source.blocksHigh;
        Flags = source.Flags;
        Osd1 = source.Osd1;
        IBlock = (byte[])source.IBlock.Clone();
        Generation = source.Generation;
        FileAcl = source.FileAcl;
        FileAclHigh = source.FileAclHigh;
        Faddr = source.Faddr;
        ChecksumLo = source.ChecksumLo;
        Reserved = source.Reserved;
        ExtraIsize = source.ExtraIsize;
        ChecksumHi = source.ChecksumHi;
        CtimeExtra = source.CtimeExtra;
        MtimeExtra = source.MtimeExtra;
        AtimeExtra = source.AtimeExtra;
        Crtime = source.Crtime;
        CrtimeExtra = source.CrtimeExtra;
        VersionHi = source.VersionHi;
        Projid = source.Projid;
        Tail = (byte[])source.Tail.Clone();
    }

    public uint GetBlockPointer(int index) => BinaryPrimitives.ReadUInt32LittleEndian(IBlock.AsSpan(index * 4, 4));

    public void SetBlockPointer(int index, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(IBlock.AsSpan(index * 4, 4), value);

    public void SetSize(long size) => Size = size;

    public void SetBlocks(long blocks512) => Blocks512 = blocks512;

    private static long ClampToInt32(long value) => value < int.MinValue ? int.MinValue : value > int.MaxValue ? int.MaxValue : value;

    private static uint EncodeExtraTime(long seconds, uint nsec)
    {
        var low = (int)(seconds & 0xffffffffL);
        var extra = (uint)(((seconds - low) >> 32) & Ext4PlannerConstants.Ext4EpochMask);
        return extra | (nsec << Ext4PlannerConstants.Ext4NsecShift);
    }

    /// <summary>Sets a timestamp with the large-inode macro semantics: encodes epoch/nsec into the extra field only when <see cref="ExtraIsize"/> covers it, otherwise clamps the base field like the 128-byte inode macro.
    /// <para>按大 inode 宏语义设置时间戳：仅当 <see cref="ExtraIsize"/> 覆盖对应 extra 字段时编码 epoch/nsec，否则按 128 字节 inode 宏截断基础字段。</para></summary>
    public void SetXTime(Ext4PlannerTimeKind kind, long seconds, uint nsec = 0)
    {
        var extraIncluded = kind switch
        {
            Ext4PlannerTimeKind.Ctime => ExtraIsize >= 8,
            Ext4PlannerTimeKind.Mtime => ExtraIsize >= 12,
            Ext4PlannerTimeKind.Atime => ExtraIsize >= 16,
            Ext4PlannerTimeKind.Crtime => ExtraIsize >= 24,
            _ => false,
        };
        if (!extraIncluded)
        {
            SetTimeClamped(kind, seconds);
            return;
        }
        var encoded = EncodeExtraTime(seconds, nsec);
        switch (kind)
        {
            case Ext4PlannerTimeKind.Atime:
                Atime = (uint)(seconds & 0xffffffffL);
                AtimeExtra = encoded;
                break;
            case Ext4PlannerTimeKind.Ctime:
                Ctime = (uint)(seconds & 0xffffffffL);
                CtimeExtra = encoded;
                break;
            case Ext4PlannerTimeKind.Mtime:
                Mtime = (uint)(seconds & 0xffffffffL);
                MtimeExtra = encoded;
                break;
            case Ext4PlannerTimeKind.Crtime:
                Crtime = (uint)(seconds & 0xffffffffL);
                CrtimeExtra = encoded;
                break;
        }
    }

    /// <summary>Sets a base timestamp with the 128-byte inode macro semantics (clamped seconds, extra untouched).
    /// <para>按 128 字节 inode 宏语义设置基础时间戳（秒数截断到 int32，extra 不变）。</para></summary>
    public void SetTimeClamped(Ext4PlannerTimeKind kind, long seconds)
    {
        var value = (uint)ClampToInt32(seconds);
        switch (kind)
        {
            case Ext4PlannerTimeKind.Atime:
                Atime = value;
                break;
            case Ext4PlannerTimeKind.Ctime:
                Ctime = value;
                break;
            case Ext4PlannerTimeKind.Mtime:
                Mtime = value;
                break;
            case Ext4PlannerTimeKind.Crtime:
                Crtime = value;
                break;
        }
    }

    /// <summary>Reads a base timestamp with the 128-byte inode macro semantics.</summary>
    public long GetTimeClamped(Ext4PlannerTimeKind kind) => kind switch
    {
        Ext4PlannerTimeKind.Atime => Atime,
        Ext4PlannerTimeKind.Ctime => Ctime,
        Ext4PlannerTimeKind.Mtime => Mtime,
        Ext4PlannerTimeKind.Crtime => Crtime,
        _ => 0,
    };

    /// <summary>Reads a timestamp with the large-inode macro semantics, honoring the extra field when extra_isize covers it.</summary>
    public long GetXTime(Ext4PlannerTimeKind kind)
    {
        var includeExtra = kind switch
        {
            Ext4PlannerTimeKind.Ctime => ExtraIsize >= 8,
            Ext4PlannerTimeKind.Mtime => ExtraIsize >= 12,
            Ext4PlannerTimeKind.Atime => ExtraIsize >= 16,
            Ext4PlannerTimeKind.Crtime => ExtraIsize >= 24,
            _ => false,
        };
        if (!includeExtra)
        {
            return GetTimeClamped(kind);
        }
        var (baseSeconds, extra) = kind switch
        {
            Ext4PlannerTimeKind.Ctime => (Ctime, CtimeExtra),
            Ext4PlannerTimeKind.Mtime => (Mtime, MtimeExtra),
            Ext4PlannerTimeKind.Atime => (Atime, AtimeExtra),
            Ext4PlannerTimeKind.Crtime => (Crtime, CrtimeExtra),
            _ => (0u, 0u),
        };
        var epoch = extra & Ext4PlannerConstants.Ext4EpochMask;
        return baseSeconds + ((long)epoch << 32);
    }

    public void WriteBase128(Span<byte> dest)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x00..], Mode);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x02..], uidLow);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x04..], sizeLow);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x08..], Atime);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x0C..], Ctime);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x10..], Mtime);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x14..], Dtime);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x18..], gidLow);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x1A..], LinksCount);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x1C..], blocksLow);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x20..], Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x24..], Osd1);
        IBlock.AsSpan(0, 60).CopyTo(dest[0x28..]);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x64..], Generation);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x68..], FileAcl);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x6C..], sizeHigh);
        BinaryPrimitives.WriteUInt32LittleEndian(dest[0x70..], Faddr);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x74..], blocksHigh);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x76..], FileAclHigh);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x78..], uidHigh);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x7A..], gidHigh);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x7C..], ChecksumLo);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[0x7E..], Reserved);
    }

    /// <summary>Writes the complete inode into <paramref name="dest"/> (length = inode size), including extra fields and tail bytes.
    /// <para>将完整 inode 写入 <paramref name="dest"/>（长度等于 inode 大小），包含扩展字段与尾部字节。</para></summary>
    public void WriteFull(Span<byte> dest, int inodeSize)
    {
        dest[..inodeSize].Clear();
        WriteBase128(dest);
        if (inodeSize >= 160)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x80..], ExtraIsize);
            BinaryPrimitives.WriteUInt16LittleEndian(dest[0x82..], ChecksumHi);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x84..], CtimeExtra);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x88..], MtimeExtra);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x8C..], AtimeExtra);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x90..], Crtime);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x94..], CrtimeExtra);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x98..], VersionHi);
            BinaryPrimitives.WriteUInt32LittleEndian(dest[0x9C..], Projid);
            if (inodeSize > 160 && Tail is { Length: > 0 })
            {
                var count = Math.Min(Tail.Length, inodeSize - 160);
                Tail.AsSpan(0, count).CopyTo(dest[0xA0..]);
            }
        }
    }

    public static Ext4PlannerInode ReadFrom(ReadOnlySpan<byte> source, int inodeSize)
    {
        var inode = new Ext4PlannerInode
        {
            Mode = BinaryPrimitives.ReadUInt16LittleEndian(source[0x00..]),
            Atime = BinaryPrimitives.ReadUInt32LittleEndian(source[0x08..]),
            Ctime = BinaryPrimitives.ReadUInt32LittleEndian(source[0x0C..]),
            Mtime = BinaryPrimitives.ReadUInt32LittleEndian(source[0x10..]),
            Dtime = BinaryPrimitives.ReadUInt32LittleEndian(source[0x14..]),
            LinksCount = BinaryPrimitives.ReadUInt16LittleEndian(source[0x1A..]),
            Flags = BinaryPrimitives.ReadUInt32LittleEndian(source[0x20..]),
            Osd1 = BinaryPrimitives.ReadUInt32LittleEndian(source[0x24..]),
            Generation = BinaryPrimitives.ReadUInt32LittleEndian(source[0x64..]),
            FileAcl = BinaryPrimitives.ReadUInt32LittleEndian(source[0x68..]),
            Faddr = BinaryPrimitives.ReadUInt32LittleEndian(source[0x70..]),
            FileAclHigh = BinaryPrimitives.ReadUInt16LittleEndian(source[0x76..]),
            Reserved = BinaryPrimitives.ReadUInt16LittleEndian(source[0x7E..]),
        };
        inode.uidLow = BinaryPrimitives.ReadUInt16LittleEndian(source[0x02..]);
        inode.uidHigh = BinaryPrimitives.ReadUInt16LittleEndian(source[0x78..]);
        inode.gidLow = BinaryPrimitives.ReadUInt16LittleEndian(source[0x18..]);
        inode.gidHigh = BinaryPrimitives.ReadUInt16LittleEndian(source[0x7A..]);
        inode.sizeLow = BinaryPrimitives.ReadUInt32LittleEndian(source[0x04..]);
        inode.sizeHigh = BinaryPrimitives.ReadUInt32LittleEndian(source[0x6C..]);
        inode.blocksLow = BinaryPrimitives.ReadUInt32LittleEndian(source[0x1C..]);
        inode.blocksHigh = BinaryPrimitives.ReadUInt16LittleEndian(source[0x74..]);
        source.Slice(0x28, 60).CopyTo(inode.IBlock);
        inode.ChecksumLo = BinaryPrimitives.ReadUInt16LittleEndian(source[0x7C..]);
        if (inodeSize >= 160)
        {
            inode.ExtraIsize = BinaryPrimitives.ReadUInt16LittleEndian(source[0x80..]);
            inode.ChecksumHi = BinaryPrimitives.ReadUInt16LittleEndian(source[0x82..]);
            inode.CtimeExtra = BinaryPrimitives.ReadUInt32LittleEndian(source[0x84..]);
            inode.MtimeExtra = BinaryPrimitives.ReadUInt32LittleEndian(source[0x88..]);
            inode.AtimeExtra = BinaryPrimitives.ReadUInt32LittleEndian(source[0x8C..]);
            inode.Crtime = BinaryPrimitives.ReadUInt32LittleEndian(source[0x90..]);
            inode.CrtimeExtra = BinaryPrimitives.ReadUInt32LittleEndian(source[0x94..]);
            inode.VersionHi = BinaryPrimitives.ReadUInt32LittleEndian(source[0x98..]);
            inode.Projid = BinaryPrimitives.ReadUInt32LittleEndian(source[0x9C..]);
            inode.Tail = inodeSize > 160 ? source.Slice(0xA0, inodeSize - 160).ToArray() : [];
        }
        return inode;
    }
}