using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem.F2fs.Models;

namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal sealed partial class F2fsMaintenanceScanner
{
    private static readonly Dictionary<byte, string> XattrPrefixes = new()
    {
        [1] = "user.",
        [2] = "system.posix_acl_access",
        [3] = "system.posix_acl_default",
        [4] = "trusted.",
        [6] = "security.",
        [9] = "encryption.",
    };

    private void ReadAndValidateXattrs(F2fsLiveInode live, byte[] inodePage, Models.F2fsInode inode, string path)
    {
        var inlineAddrs = inode.InlineXattrAddrs;
        var inlineBytes = 0;
        var inlineOffset = inode.InlineXattrOffset;
        if (inlineAddrs > 0)
        {
            if (inlineOffset < 0 || inlineOffset > F2fsNode.InodeEndOffset
                || inlineAddrs > (F2fsNode.InodeEndOffset - inlineOffset) / 4)
            {
                Report(F2fsMaintenanceArea.Xattr, "InlineXattrBoundsInvalid", F2fsMaintenanceSeverity.Error,
                    $"Inode {live.Ino} inline xattr region exceeds the inode page bounds.", path, live.Ino,
                    live.BlockAddress, repairable: _repair, repairAction: "cleared inline xattr flag");
                if (_repair)
                {
                    var patch = PatchFor(live.Ino);
                    patch.WriteByte(3, (byte)(inode.Inline & ~Models.F2fsInode.InlineXattrFlag));
                    patch.WriteUInt16(362, 0);
                }
            }
            else
            {
                inlineBytes = inlineAddrs * 4;
            }
        }

        NodeHandle? xattrNode = null;
        var externalBytes = 0;
        if (inode.XattrNid != 0)
        {
            xattrNode = LoadNode(inode.XattrNid, F2fsNodeRole.Xattr, live, path);
            if (xattrNode is null)
            {
                Report(F2fsMaintenanceArea.Xattr, "XattrNodeInvalid", F2fsMaintenanceSeverity.Error,
                    $"Inode {live.Ino} references invalid xattr node {inode.XattrNid}.", path, live.Ino,
                    live.BlockAddress, repairable: _repair, repairAction: "cleared xattr node reference");
                if (_repair)
                {
                    PatchFor(live.Ino).WriteUInt32(76, 0);
                }
            }
            else
            {
                externalBytes = F2fsNode.NodeSize - 24;
            }
        }

        if (inlineBytes == 0 && xattrNode is null)
        {
            return;
        }

        var combined = new byte[inlineBytes + externalBytes];
        if (inlineBytes > 0)
        {
            inodePage.AsSpan(inlineOffset, inlineBytes).CopyTo(combined);
        }

        if (xattrNode is not null)
        {
            xattrNode.Page.AsSpan(0, externalBytes).CopyTo(combined.AsSpan(inlineBytes));
        }

        if (combined.Length == 0 || combined.AsSpan(0, Math.Min(4, combined.Length)).IndexOfAnyExcept((byte)0) < 0)
        {
            WriteNodeIfDirty(xattrNode);
            return;
        }

        var dirty = false;
        if (combined.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(combined) != F2fsMaintenanceConstants.XattrMagic)
        {
            Report(F2fsMaintenanceArea.Xattr, "XattrHeaderInvalid", F2fsMaintenanceSeverity.Error,
                $"Inode {live.Ino} xattr header is missing or malformed.", path, live.Ino, live.BlockAddress,
                repairable: _repair, repairAction: "repaired xattr header");
            if (_repair)
            {
                if (combined.Length >= 24)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(combined, F2fsMaintenanceConstants.XattrMagic);
                    BinaryPrimitives.WriteUInt32LittleEndian(combined.AsSpan(4), 1);
                    dirty = true;
                }
                else
                {
                    Array.Clear(combined);
                    dirty = true;
                }
            }
        }

        if (combined.Length >= 24 && BinaryPrimitives.ReadUInt32LittleEndian(combined) == F2fsMaintenanceConstants.XattrMagic
            || !_repair && combined.Length >= 24 && BinaryPrimitives.ReadUInt32LittleEndian(combined) != F2fsMaintenanceConstants.XattrMagic)
        {
            ParseXattrs(live, combined, path, ref dirty);
        }

        if (_repair && dirty)
        {
            if (inlineBytes > 0)
            {
                PatchFor(live.Ino).WriteBytes(inlineOffset, combined.AsSpan(0, inlineBytes).ToArray());
            }

            if (xattrNode is not null)
            {
                combined.AsSpan(inlineBytes, externalBytes).CopyTo(xattrNode.Page.AsSpan(0));
                xattrNode.Dirty = true;
            }
        }

        WriteNodeIfDirty(xattrNode);
    }

    private void ParseXattrs(F2fsLiveInode live, byte[] combined, string path, ref bool dirty)
    {
        var offset = 24;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (offset + 4 <= combined.Length)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(combined.AsSpan(offset)) == 0)
            {
                break;
            }

            var index = combined[offset];
            var nameLength = combined[offset + 1];
            var valueLength = BinaryPrimitives.ReadUInt16LittleEndian(combined.AsSpan(offset + 2));
            var total = 4 + nameLength + valueLength;
            if (total < 4 || offset + total > combined.Length)
            {
                Report(F2fsMaintenanceArea.Xattr, "XattrEntryTruncated", F2fsMaintenanceSeverity.Error,
                    $"Inode {live.Ino} xattr entry at offset {offset} exceeds the xattr area.", path, live.Ino,
                    live.BlockAddress, repairable: _repair, repairAction: "truncated xattr entry list");
                if (_repair)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(combined.AsSpan(offset), 0);
                    dirty = true;
                }

                break;
            }

            var prefix = XattrPrefixes.GetValueOrDefault(index, $"f2fs.index{index}.");
            var name = prefix + Encoding.UTF8.GetString(combined.AsSpan(offset + 4, nameLength));
            var value = combined.AsSpan(offset + 4 + nameLength, valueLength).ToArray();
            if (!seen.Add(name))
            {
                Report(F2fsMaintenanceArea.Xattr, "XattrDuplicateName", F2fsMaintenanceSeverity.Warning,
                    $"Inode {live.Ino} carries duplicate xattr '{name}'.", path, live.Ino, live.BlockAddress);
            }
            else
            {
                live.Xattrs[name] = value;
            }

            offset += (total + 3) & ~3;
        }
    }
}