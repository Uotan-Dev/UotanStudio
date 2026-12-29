using UotanStudio.Core.Magic;

namespace UotanStudio.Firmware.MagicGen;

internal sealed class RuleAst
{
    public int Indent;
    public MagicKind Kind;
    public MagicNumberType NumberType;
    public MagicFlags Flags;
    public MagicStringFlags StringFlags;
    public MagicRegexFlags RegexFlags;
    public MagicRelation Relation = MagicRelation.Equal;

    public long Offset;
    public long Value;

    public bool HasMask;
    public MagicMaskOp MaskOp;
    public long Mask;
    public bool MaskInvert;

    public int SearchRange;
    public int PStringLengthBytes = 1;
    public bool PStringBigEndian;

    public bool HasIndirectMask;
    public MagicMaskOp IndirectMaskOp = MagicMaskOp.And;
    public long IndirectMask;
    public bool IndirectMaskInvert;
    public int IndirectAddend;
    public MagicNumberType IndirectType = MagicNumberType.Lelong;
    public long IndirectBaseOffset;

    public byte[]? Pattern;
    public string? RegexPattern;
    public string Description = string.Empty;
    public string MimeType = string.Empty;
    public string Extensions = string.Empty;
    public string Encoding = string.Empty;
    public string? Name;
    public string? UseName;
    public string Source = string.Empty;

    public readonly List<RuleAst> Children = new();

    public int Strength = 50;

    internal string TempBaseType = string.Empty;

    internal SkipKind _skip;
}

internal enum SkipKind
{
    None = 0,
    Range = 1,
}