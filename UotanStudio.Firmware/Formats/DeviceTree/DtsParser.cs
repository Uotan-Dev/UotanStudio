using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using DtTree = UotanStudio.Firmware.Formats.DeviceTree.DeviceTree;

namespace UotanStudio.Firmware.Formats.DeviceTree;

internal sealed class DtsParser
{
    private sealed class RefMarker
    {
        public RefMarker(string reference, int offset, bool isPath)
        {
            Reference = reference;
            Offset = offset;
            IsPath = isPath;
        }

        public string Reference { get; }

        public int Offset { get; set; }

        public bool IsPath { get; }
    }

    private sealed class PatchState
    {
        public List<(int Index, string Name)> DeletedProperties { get; } = [];

        public List<(int Index, string Name)> DeletedChildren { get; } = [];
    }

    private readonly string _text;
    private int _pos;
    private int _line = 1;
    private int _column = 1;

    private readonly List<MemoryReservation> _memReserves = [];
    private readonly Dictionary<string, DeviceTreeNode> _labelToNode = new(StringComparer.Ordinal);
    private readonly Dictionary<DeviceTreeNode, List<string>> _nodeLabels = [];
    private readonly Dictionary<DeviceTreeNode, PatchState> _patchStates = [];
    private readonly Dictionary<DeviceTreeProperty, List<RefMarker>> _markers = [];
    private readonly HashSet<DeviceTreeNode> _omitIfUnused = [];
    private readonly HashSet<DeviceTreeNode> _referencedNodes = [];
    private readonly List<(DeviceTreeNode Node, string Label)> _pendingBodyLabelDeletes = [];
    private readonly List<string> _pendingRootDeletes = [];
    private readonly List<string> _pendingRootDeleteProperties = [];
    private readonly List<string> _pendingRootLabelDeletes = [];
    private readonly List<(string Reference, DeviceTreeNode Patch)> _deferredMerges = [];
    private readonly List<DtsParseError> _parseErrors = [];
    private DtTree? _tree;
    private List<RefMarker>? _currentMarkers;
    private bool _isPlugin;
    private bool _errorRecovery;
    private int _nextFragment;
    private uint _nextPhandle = 1;

    public DtsParser(string text) { _text = text ?? throw new ArgumentNullException(nameof(text)); }

    public void SetIncludePaths(IEnumerable<string>? includePaths) { _ = includePaths; }

    private string GetPositionInfo() => $"line {_line}, column {_column}";

    private void ThrowParseError(string message)
    {
        if (_errorRecovery)
        {
            _parseErrors.Add(new DtsParseError(message, _line, _column, DtsParseErrorSeverity.Error));
            throw new DtsRecoveryException(message);
        }
        throw new InvalidOperationException($"{message} at {GetPositionInfo()}");
    }

    private void AddParseWarning(string message)
    {
        _parseErrors.Add(new DtsParseError(message, _line, _column, DtsParseErrorSeverity.Warning));
    }

    public DtsParseResult ParseWithErrorCapture(bool useRecovery)
    {
        if (useRecovery)
        {
            _errorRecovery = true;
        }
        _parseErrors.Clear();
        DtTree? tree = null;
        try
        {
            tree = Parse();
        }
        catch (DtsRecoveryException) { }
        catch (Exception ex)
        {
            _parseErrors.Add(new DtsParseError(ex.Message, _line, _column, DtsParseErrorSeverity.Fatal));
        }
        return new DtsParseResult(tree, new List<DtsParseError>(_parseErrors));
    }

    private bool TryRecoverToNextStatement()
    {
        var depth = 0;
        while (_pos < _text.Length)
        {
            var ch = _text[_pos];
            if (ch == '{')
            {
                depth++;
            }
            else if (ch == '}')
            {
                if (depth == 0)
                {
                    Advance();
                    return true;
                }
                depth--;
            }
            else if (ch == ';' && depth == 0)
            {
                Advance();
                return true;
            }
            Advance();
        }
        return false;
    }

    private sealed class DtsRecoveryException : Exception
    {
        public DtsRecoveryException(string message) : base(message) { }
    }

    private DtTree Parse()
    {
        SkipWhitespaceAndComments();

        while (_pos < _text.Length)
        {
            SkipWhitespaceAndComments();
            if (_pos >= _text.Length)
            {
                break;
            }

            if (Match("/dts-v1/"))
            {
                Expect(";");
                continue;
            }
            if (Match("/plugin/"))
            {
                _isPlugin = true;
                Expect(";");
                continue;
            }
            if (Match("/memreserve/"))
            {
                ParseMemReserve();
                continue;
            }
            if (Match("/delete-node/"))
            {
                ParseTopLevelDeleteNode();
                continue;
            }
            if (Match("/delete-property/"))
            {
                ParseTopLevelDeleteProperty();
                continue;
            }
            if (Match("/omit-if-no-ref/"))
            {
                ParseTopLevelOmit();
                continue;
            }
            if (Match("/include/"))
            {
                SkipUntilSemicolon();
                AddParseWarning("/include/ directives should be resolved by preprocessing before parsing");
                continue;
            }

            var ch = CurrentChar();
            if (ch == '/')
            {
                if (_tree is null)
                {
                    _tree = new DtTree { Version = FdtConstants.FdtVersion };
                    Expect("/");
                    SkipWhitespaceAndComments();
                    Expect("{");
                    ParseNodeBody(_tree.Root, recordDeletes: false);
                }
                else
                {
                    var block = new DeviceTreeNode("");
                    Expect("/");
                    SkipWhitespaceAndComments();
                    Expect("{");
                    ParseNodeBody(block, recordDeletes: true);
                    MergePatch(_tree.Root, block);
                }
                continue;
            }

            if (ch == '&')
            {
                ParseTopLevelReference(null);
                continue;
            }

            var labels = new List<string>();
            while (TryConsumeLabel(labels))
            {
            }
            if (labels.Count > 0 && CurrentChar() == '&')
            {
                ParseTopLevelReference(labels);
                continue;
            }
            break;
        }

        if (_tree is null)
        {
            if (_isPlugin)
            {
                _tree = new DtTree { Version = FdtConstants.FdtVersion };
            }
            else
            {
                ThrowParseError("No root node found in DTS source");
                return null!;
            }
        }

        _tree.Version = FdtConstants.FdtVersion;

        foreach (var name in _pendingRootDeletes)
        {
            RemoveChildByName(_tree.Root, name);
        }
        foreach (var name in _pendingRootDeleteProperties)
        {
            _tree.Root.RemoveProperty(name);
        }
        foreach (var (reference, patch) in _deferredMerges)
        {
            var target = ResolveReference(reference);
            if (target is null)
            {
                AddParseWarning($"Cannot resolve label or path reference '&{reference}'; merge fragment skipped");
                continue;
            }
            MergePatch(target, patch);
        }
        foreach (var reference in _pendingRootLabelDeletes)
        {
            var target = ResolveReference(reference);
            if (target is null)
            {
                AddParseWarning($"/delete-node/ references unknown label or path '&{reference}'");
                continue;
            }
            DeleteSubtree(target);
        }
        foreach (var (node, label) in _pendingBodyLabelDeletes)
        {
            if (!_labelToNode.TryGetValue(label, out var target))
            {
                AddParseWarning($"/delete-node/ references unknown label '&{label}' in '{node.GetPath()}'");
                continue;
            }
            DeleteSubtree(target);
        }

        foreach (var reservation in _memReserves)
        {
            _tree.MemoryReservations.Add(reservation);
        }

        _tree.BootCpuId = GuessBootCpuId(_tree.Root);
        ResolveReferences(_tree);
        ApplyOmitIfUnused(_tree.Root);
        RemoveRedundantNameProperties(_tree.Root);
        if (_isPlugin)
        {
            GenerateSymbolsAndFixups(_tree);
        }
        PopulateLabelPaths(_tree.Root);
        return _tree;
    }

    private void ParseMemReserve()
    {
        SkipWhitespaceAndComments();
        var address = ParseNumber();
        SkipWhitespaceAndComments();
        var size = ParseNumber();
        SkipWhitespaceAndComments();
        Expect(";");
        _memReserves.Add(new MemoryReservation { Address = address, Size = size });
    }

    private void ParseTopLevelDeleteNode()
    {
        SkipWhitespaceAndComments();
        if (CurrentChar() == '&')
        {
            Advance();
            var reference = ParseReferenceText();
            SkipWhitespaceAndComments();
            Expect(";");
            var target = ResolveReference(reference);
            if (target is null)
            {
                _pendingRootLabelDeletes.Add(reference);
                return;
            }
            DeleteSubtree(target);
            return;
        }
        var name = ParseIdentifier();
        SkipWhitespaceAndComments();
        Expect(";");
        _pendingRootDeletes.Add(name);
    }

    private void ParseTopLevelDeleteProperty()
    {
        SkipWhitespaceAndComments();
        if (CurrentChar() == '&')
        {
            Advance();
            SkipUntilSemicolon();
            ThrowParseError("/delete-property/ by label reference is not a valid dtc directive");
            return;
        }
        var name = ParseIdentifier();
        SkipWhitespaceAndComments();
        Expect(";");
        _pendingRootDeleteProperties.Add(name);
    }

    private void ParseTopLevelOmit()
    {
        SkipWhitespaceAndComments();
        if (CurrentChar() == '&')
        {
            Advance();
            var reference = ParseReferenceText();
            SkipWhitespaceAndComments();
            Expect(";");
            var target = ResolveReference(reference);
            if (target is null)
            {
                AddParseWarning($"/omit-if-no-ref/ references unknown label or path '&{reference}'");
                return;
            }
            _omitIfUnused.Add(target);
            return;
        }
        AddParseWarning("/omit-if-no-ref/ expects a label or path reference");
        SkipUntilSemicolon();
    }

    private void ParseTopLevelReference(List<string>? labels)
    {
        Expect("&");
        var reference = ParseReferenceText();
        SkipWhitespaceAndComments();

        if (CurrentChar() == ';')
        {
            Advance();
            return;
        }

        var patch = new DeviceTreeNode("");
        var target = ResolveReference(reference);
        var isPath = reference.Length > 0 && reference[0] == '/';
        var isFragment = false;
        var isMerge = target is not null;
        var isDeferred = false;

        if (_isPlugin)
        {
            if (isPath)
            {
                isMerge = false;
                isFragment = true;
            }
            else if (target is null)
            {
                isMerge = false;
                isFragment = true;
            }
        }
        else if (target is null)
        {
            isDeferred = true;
        }

        Expect("{");
        try
        {
            ParseNodeBody(patch, recordDeletes: isMerge || isDeferred);
        }
        catch (DtsRecoveryException)
        {
            TryRecoverToNextStatement();
        }

        if (isMerge && target is not null)
        {
            if (labels is not null && labels.Count > 0)
            {
                AddLabels(target, labels);
            }
            MergePatch(target, patch);
            return;
        }

        if (isDeferred)
        {
            _deferredMerges.Add((reference, patch));
            return;
        }

        if (isFragment)
        {
            if (_tree is null)
            {
                _tree = new DtTree { Version = FdtConstants.FdtVersion };
            }
            AddOrphanFragment(_tree, reference, patch);
        }
    }

    private void AddOrphanFragment(DtTree tree, string reference, DeviceTreeNode patch)
    {
        var fragment = tree.Root.AddChild("fragment@" + _nextFragment++);
        if (reference.Length > 0 && reference[0] == '/')
        {
            fragment.AddPropertyString("target-path", reference + '\0');
        }
        else
        {
            var target = fragment.AddPropertyCells("target", uint.MaxValue);
            _markers[target] = [new RefMarker(reference, 0, isPath: false)];
        }
        patch.Name = "__overlay__";
        fragment.AddChildNode(patch);
    }

    private void ParseNodeBody(DeviceTreeNode node, bool recordDeletes)
    {
        SkipWhitespaceAndComments();

        while (_pos < _text.Length)
        {
            SkipWhitespaceAndComments();
            if (_pos >= _text.Length)
            {
                break;
            }

            var ch = CurrentChar();
            if (ch == '}')
            {
                Advance();
                SkipWhitespaceAndComments();
                if (_pos < _text.Length && CurrentChar() == ';')
                {
                    Advance();
                }
                return;
            }

            if (Match("/delete-property/"))
            {
                ParseDeleteProperty(node, recordDeletes);
                continue;
            }
            if (Match("/delete-node/"))
            {
                ParseDeleteNode(node, recordDeletes);
                continue;
            }
            if (Match("/omit-if-no-ref/"))
            {
                ParseOmitChild(node, recordDeletes);
                continue;
            }

            var labels = new List<string>();
            while (TryConsumeLabel(labels))
            {
            }

            if (PeekIdentifier() is null)
            {
                break;
            }

            var name = ParseIdentifier();
            SkipWhitespaceAndComments();

            if (CurrentChar() == '{')
            {
                try
                {
                    var child = node.AddChild(name);
                    if (labels.Count > 0)
                    {
                        AddLabels(child, labels);
                    }
                    Advance();
                    ParseNodeBody(child, recordDeletes);
                }
                catch (DtsRecoveryException)
                {
                    TryRecoverToNextStatement();
                }
                continue;
            }

            try
            {
                var property = ParsePropertyInto(node, name);
                SkipWhitespaceAndComments();
                Expect(";");
                _ = property;
            }
            catch (DtsRecoveryException)
            {
                TryRecoverToNextStatement();
            }
        }
    }

    private void ParseOmitChild(DeviceTreeNode node, bool recordDeletes)
    {
        SkipWhitespaceAndComments();
        var labels = new List<string>();
        while (TryConsumeLabel(labels))
        {
        }
        if (PeekIdentifier() is null)
        {
            AddParseWarning("/omit-if-no-ref/ expects a child node");
            SkipUntilSemicolon();
            return;
        }
        var name = ParseIdentifier();
        SkipWhitespaceAndComments();
        if (CurrentChar() != '{')
        {
            AddParseWarning("/omit-if-no-ref/ expects a child node");
            SkipUntilSemicolon();
            return;
        }
        var child = node.AddChild(name);
        if (labels.Count > 0)
        {
            AddLabels(child, labels);
        }
        _omitIfUnused.Add(child);
        Advance();
        try
        {
            ParseNodeBody(child, recordDeletes);
        }
        catch (DtsRecoveryException)
        {
            TryRecoverToNextStatement();
        }
    }

    private void ParseDeleteNode(DeviceTreeNode node, bool recordDeletes)
    {
        SkipWhitespaceAndComments();
        if (CurrentChar() == '&')
        {
            Advance();
            var reference = ParseReferenceText();
            SkipWhitespaceAndComments();
            Expect(";");
            _pendingBodyLabelDeletes.Add((node, reference));
            return;
        }
        var name = ParseIdentifier();
        SkipWhitespaceAndComments();
        Expect(";");
        if (recordDeletes)
        {
            GetPatchState(node).DeletedChildren.Add((node.Children.Count, name));
            return;
        }
        RemoveChildByName(node, name);
    }

    private void ParseDeleteProperty(DeviceTreeNode node, bool recordDeletes)
    {
        SkipWhitespaceAndComments();
        if (CurrentChar() == '&')
        {
            Advance();
            SkipUntilSemicolon();
            ThrowParseError($"/delete-property/ by label reference in '{node.GetPath()}' is not a valid dtc directive");
            return;
        }
        var name = ParseIdentifier();
        SkipWhitespaceAndComments();
        Expect(";");
        if (recordDeletes)
        {
            GetPatchState(node).DeletedProperties.Add((node.Properties.Count, name));
        }
    }

    private PatchState GetPatchState(DeviceTreeNode node)
    {
        if (!_patchStates.TryGetValue(node, out var state))
        {
            state = new PatchState();
            _patchStates[node] = state;
        }
        return state;
    }

    private DeviceTreeProperty ParsePropertyInto(DeviceTreeNode node, string name)
    {
        var markers = new List<RefMarker>();
        _currentMarkers = markers;
        try
        {
            SkipWhitespaceAndComments();
            byte[] value;
            if (CurrentChar() == ';')
            {
                value = [];
            }
            else
            {
                Expect("=");
                SkipWhitespaceAndComments();
                value = ParsePropertyValue();
            }
            var property = node.AddProperty(name, value);
            if (markers.Count > 0)
            {
                _markers[property] = markers;
            }
            return property;
        }
        finally
        {
            _currentMarkers = null;
        }
    }

    private byte[] ParsePropertyValue()
    {
        var markers = _currentMarkers ?? throw new InvalidOperationException("Property value parsed outside a property.");
        var parts = new List<byte[]>();
        var total = 0;

        while (true)
        {
            SkipWhitespaceAndComments();
            var ignoredLabels = new List<string>();
            while (TryConsumeLabel(ignoredLabels))
            {
            }
            var ch = CurrentChar();
            byte[] part;
            if (ch == '<')
            {
                part = ParseCellList(total, markers);
            }
            else if (ch == '"')
            {
                part = ParseStringLiteral();
            }
            else if (ch == '[')
            {
                part = ParseByteString();
            }
            else if (ch == '&')
            {
                Advance();
                var reference = ParseReferenceText();
                markers.Add(new RefMarker(reference, total, isPath: true));
                part = [];
            }
            else if (Match("/incbin/"))
            {
                part = ParseIncBin();
            }
            else if (Match("/bits/"))
            {
                SkipWhitespaceAndComments();
                var bitWidth = (int)ParseNumber();
                SkipWhitespaceAndComments();
                Expect("<");
                part = ParseBitsValue(bitWidth, total, markers);
            }
            else
            {
                break;
            }

            parts.Add(part);
            total += part.Length;
            SkipWhitespaceAndComments();
            if (CurrentChar() != ',')
            {
                break;
            }
            Advance();
        }

        var result = new byte[total];
        var offset = 0;
        foreach (var part in parts)
        {
            Array.Copy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }
        return result;
    }

    private byte[] ParseCellList(int baseOffset, List<RefMarker> markers)
    {
        Expect("<");
        var cells = new List<byte>();
        var offset = 0;

        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '>')
            {
                break;
            }

            var ignoredLabels = new List<string>();
            if (TryConsumeLabel(ignoredLabels))
            {
                continue;
            }

            if (CurrentChar() == '&')
            {
                Advance();
                var reference = ParseReferenceText();
                markers.Add(new RefMarker(reference, baseOffset + offset, isPath: false));
                cells.AddRange(new byte[4]);
                offset += 4;
                continue;
            }

            var value = (uint)ParseCellExpression();
            var bytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            cells.AddRange(bytes);
            offset += 4;
        }

        Expect(">");
        return [.. cells];
    }

    private byte[] ParseBitsValue(int bitWidth, int baseOffset, List<RefMarker> markers)
    {
        var values = new List<byte>();
        var offset = 0;
        Span<byte> cell = stackalloc byte[8];

        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '>')
            {
                break;
            }

            var ignoredLabels = new List<string>();
            if (TryConsumeLabel(ignoredLabels))
            {
                continue;
            }

            var elementSize = bitWidth / 8;
            if (CurrentChar() == '&')
            {
                if (bitWidth != 32)
                {
                    AddParseWarning($"References are only allowed in arrays with 32-bit elements; found /bits/ {bitWidth}");
                }
                Advance();
                var reference = ParseReferenceText();
                if (bitWidth == 32)
                {
                    markers.Add(new RefMarker(reference, baseOffset + offset, isPath: false));
                }
                values.AddRange(new byte[elementSize]);
                offset += elementSize;
                continue;
            }

            var value = ParseCellExpression();
            switch (bitWidth)
            {
                case 8:
                    values.Add((byte)value);
                    break;
                case 16:
                    values.Add((byte)(value >> 8));
                    values.Add((byte)value);
                    break;
                case 32:
                    BinaryPrimitives.WriteUInt32BigEndian(cell, (uint)value);
                    values.AddRange(cell[..4]);
                    break;
                case 64:
                    BinaryPrimitives.WriteUInt64BigEndian(cell, value);
                    values.AddRange(cell);
                    break;
                default:
                    ThrowParseError($"Unsupported bit width: {bitWidth}");
                    break;
            }
            offset += elementSize;
        }

        Expect(">");
        return [.. values];
    }

    private byte[] ParseStringLiteral()
    {
        Expect("\"");
        var bytes = ParseEscapedBytes('"');
        bytes.Add(0);
        return [.. bytes];
    }

    private List<byte> ParseEscapedBytes(char terminator)
    {
        var bytes = new List<byte>();
        var literal = new StringBuilder();

        while (_pos < _text.Length)
        {
            var ch = CurrentChar();
            if (ch == terminator)
            {
                Advance();
                break;
            }
            if (ch == '\\')
            {
                FlushLiteral(bytes, literal);
                Advance();
                ParseEscape(bytes);
                continue;
            }
            literal.Append(ch);
            Advance();
        }

        FlushLiteral(bytes, literal);
        return bytes;
    }

    private static void FlushLiteral(List<byte> bytes, StringBuilder literal)
    {
        if (literal.Length == 0)
        {
            return;
        }
        bytes.AddRange(Encoding.UTF8.GetBytes(literal.ToString()));
        literal.Clear();
    }

    private void ParseEscape(List<byte> bytes)
    {
        var ch = CurrentChar();
        switch (ch)
        {
            case 'a':
                bytes.Add(0x07);
                Advance();
                break;
            case 'b':
                bytes.Add(0x08);
                Advance();
                break;
            case 't':
                bytes.Add(0x09);
                Advance();
                break;
            case 'n':
                bytes.Add(0x0A);
                Advance();
                break;
            case 'v':
                bytes.Add(0x0B);
                Advance();
                break;
            case 'f':
                bytes.Add(0x0C);
                Advance();
                break;
            case 'r':
                bytes.Add(0x0D);
                Advance();
                break;
            case 'x':
                Advance();
                bytes.Add(ParseHexByteValue());
                break;
            case >= '0' and <= '7':
                {
                    var value = 0;
                    var digits = 0;
                    while (digits < 3 && CurrentChar() >= '0' && CurrentChar() <= '7')
                    {
                        value = (value * 8) + (CurrentChar() - '0');
                        Advance();
                        digits++;
                    }
                    bytes.Add((byte)value);
                    break;
                }
            case '\\':
                bytes.Add((byte)'\\');
                Advance();
                break;
            default:
                if (_pos >= _text.Length)
                {
                    break;
                }
                if (ch < 0x80)
                {
                    bytes.Add((byte)ch);
                }
                else
                {
                    bytes.AddRange(Encoding.UTF8.GetBytes(ch.ToString()));
                }
                Advance();
                break;
        }
    }

    private byte ParseHexByteValue()
    {
        byte value = 0;
        var digits = 0;
        while (_pos < _text.Length && IsHexDigit(_text[_pos]) && digits < 2)
        {
            value = (byte)((value * 16) + HexValue(_text[_pos]));
            Advance();
            digits++;
        }
        if (digits == 0)
        {
            ThrowParseError("Expected hexadecimal digit after escape sequence");
        }
        return value;
    }

    private byte[] ParseByteString()
    {
        Expect("[");
        var bytes = new List<byte>();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == ']')
            {
                break;
            }
            bytes.Add(ParseHexByteValue());
        }
        Expect("]");
        return [.. bytes];
    }

    private byte[] ParseIncBin()
    {
        Expect("(");
        SkipWhitespaceAndComments();
        var filePath = ParseStringContent();
        SkipWhitespaceAndComments();

        ulong offset = 0;
        long size = -1;
        if (CurrentChar() == ',')
        {
            Advance();
            SkipWhitespaceAndComments();
            offset = ParseNumber();
            SkipWhitespaceAndComments();
        }
        if (CurrentChar() == ',')
        {
            Advance();
            SkipWhitespaceAndComments();
            size = (long)ParseNumber();
            SkipWhitespaceAndComments();
        }
        Expect(")");

        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var fileLength = stream.Length;
            if (offset > (ulong)fileLength)
            {
                throw new InvalidOperationException($"Offset {offset} is out of range for file '{filePath}' (length {fileLength}).");
            }
            stream.Position = (long)offset;
            var remaining = fileLength - (long)offset;
            var toRead = size >= 0 ? Math.Min(size, remaining) : remaining;
            if (toRead > Array.MaxLength)
            {
                throw new InvalidOperationException($"Requested size {toRead} exceeds maximum array length for file '{filePath}'.");
            }
            var fileData = new byte[(int)toRead];
            stream.ReadExactly(fileData);
            return fileData;
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException($"Failed to include binary file '{filePath}': {ex.Message}");
        }
    }

    private string ParseStringContent()
    {
        Expect("\"");
        var bytes = ParseEscapedBytes('"');
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private string ParseReferenceText()
    {
        if (CurrentChar() == '{')
        {
            Advance();
            var start = _pos;
            while (_pos < _text.Length && CurrentChar() != '}')
            {
                Advance();
            }
            var text = _text[start.._pos];
            Expect("}");
            return text;
        }
        return ParseIdentifier();
    }

    private int _parenDepth;

    private ulong ParseCellExpression() => ParseConditional();

    private ulong ParseConditional()
    {
        var condition = ParseLogicalOr();
        SkipWhitespaceAndComments();
        if (CurrentChar() != '?')
        {
            return condition;
        }
        Advance();
        var whenTrue = ParseConditional();
        SkipWhitespaceAndComments();
        Expect(":");
        var whenFalse = ParseConditional();
        return condition != 0 ? whenTrue : whenFalse;
    }

    private ulong ParseLogicalOr()
    {
        var left = ParseLogicalAnd();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '|' && Peek(1) == '|')
            {
                Advance();
                Advance();
                var right = ParseLogicalAnd();
                left = (left != 0 || right != 0) ? 1U : 0U;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private ulong ParseLogicalAnd()
    {
        var left = ParseBitwiseOr();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '&' && Peek(1) == '&')
            {
                Advance();
                Advance();
                var right = ParseBitwiseOr();
                left = (left != 0 && right != 0) ? 1U : 0U;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private ulong ParseBitwiseOr()
    {
        var left = ParseBitwiseXor();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '|' && Peek(1) != '|')
            {
                Advance();
                var right = ParseBitwiseXor();
                left |= right;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private ulong ParseBitwiseXor()
    {
        var left = ParseBitwiseAnd();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '^')
            {
                Advance();
                var right = ParseBitwiseAnd();
                left ^= right;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private ulong ParseBitwiseAnd()
    {
        var left = ParseEquality();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '&' && Peek(1) != '&' && !IsReferenceTokenStart())
            {
                Advance();
                var right = ParseEquality();
                left &= right;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private bool IsReferenceTokenStart()
    {
        var next = Peek(1);
        return next == '{' || char.IsLetterOrDigit(next) || next == '_';
    }

    private ulong ParseEquality()
    {
        var left = ParseRelational();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '=' && Peek(1) == '=')
            {
                Advance();
                Advance();
                var right = ParseRelational();
                left = left == right ? 1U : 0U;
            }
            else if (CurrentChar() == '!' && Peek(1) == '=')
            {
                Advance();
                Advance();
                var right = ParseRelational();
                left = left != right ? 1U : 0U;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private ulong ParseRelational()
    {
        var left = ParseShift();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '<' && Peek(1) == '=')
            {
                Advance();
                Advance();
                var right = ParseShift();
                left = left <= right ? 1U : 0U;
            }
            else if (CurrentChar() == '>' && Peek(1) == '=')
            {
                Advance();
                Advance();
                var right = ParseShift();
                left = left >= right ? 1U : 0U;
            }
            else if (_parenDepth > 0 && CurrentChar() == '<' && Peek(1) != '<')
            {
                Advance();
                var right = ParseShift();
                left = left < right ? 1U : 0U;
            }
            else if (_parenDepth > 0 && CurrentChar() == '>' && Peek(1) != '>')
            {
                Advance();
                var right = ParseShift();
                left = left > right ? 1U : 0U;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private ulong ParseShift()
    {
        var left = ParseAdditive();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '<' && Peek(1) == '<')
            {
                Advance();
                Advance();
                var right = ParseAdditive();
                left = right < 64 ? left << (int)right : 0U;
            }
            else if (CurrentChar() == '>' && Peek(1) == '>')
            {
                Advance();
                Advance();
                var right = ParseAdditive();
                left = right < 64 ? left >> (int)right : 0U;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private ulong ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '+')
            {
                Advance();
                var right = ParseMultiplicative();
                left += right;
            }
            else if (CurrentChar() == '-')
            {
                Advance();
                var right = ParseMultiplicative();
                left -= right;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private ulong ParseMultiplicative()
    {
        var left = ParseUnary();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (CurrentChar() == '*')
            {
                Advance();
                var right = ParseUnary();
                left *= right;
            }
            else if (CurrentChar() == '/')
            {
                Advance();
                var right = ParseUnary();
                if (right == 0)
                {
                    ThrowParseError("Division by zero in device tree expression");
                }
                left /= right;
            }
            else if (CurrentChar() == '%')
            {
                Advance();
                var right = ParseUnary();
                if (right == 0)
                {
                    ThrowParseError("Division by zero in device tree expression");
                }
                left %= right;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private ulong ParseUnary()
    {
        SkipWhitespaceAndComments();
        if (CurrentChar() == '-')
        {
            Advance();
            return 0UL - ParseUnary();
        }
        if (CurrentChar() == '+')
        {
            Advance();
            return ParseUnary();
        }
        if (CurrentChar() == '~')
        {
            Advance();
            return ~ParseUnary();
        }
        if (CurrentChar() == '!')
        {
            Advance();
            var value = ParseUnary();
            return value == 0 ? 1U : 0U;
        }
        return ParsePrimary();
    }

    private ulong ParsePrimary()
    {
        SkipWhitespaceAndComments();
        var ch = CurrentChar();
        if (ch == '(')
        {
            Advance();
            _parenDepth++;
            var value = ParseConditional();
            _parenDepth--;
            SkipWhitespaceAndComments();
            Expect(")");
            return value;
        }
        if (ch == '\'')
        {
            return ParseCharLiteral();
        }
        if (char.IsAsciiDigit(ch))
        {
            return ParseNumber();
        }
        ThrowParseError($"Expected integer expression but found '{ch}'");
        return 0;
    }

    private ulong ParseCharLiteral()
    {
        Expect("'");
        var bytes = ParseEscapedBytes('\'');
        if (bytes.Count == 0)
        {
            ThrowParseError("Empty character literal");
        }
        return bytes[0];
    }

    private ulong ParseNumber()
    {
        SkipWhitespaceAndComments();
        if (CurrentChar() == '0' && (Peek(1) == 'x' || Peek(1) == 'X'))
        {
            Advance();
            Advance();
            ulong value = 0;
            while (_pos < _text.Length && IsHexDigit(_text[_pos]))
            {
                value = (value * 16) + (ulong)HexValue(_text[_pos]);
                Advance();
            }
            ConsumeIntegerSuffix();
            return value;
        }

        var start = _pos;
        ulong decimalValue = 0;
        while (_pos < _text.Length && char.IsAsciiDigit(_text[_pos]))
        {
            decimalValue = (decimalValue * 10) + (ulong)(_text[_pos] - '0');
            Advance();
        }
        if (_pos == start)
        {
            ThrowParseError("Expected integer literal");
        }

        if (_text[start] == '0' && _pos - start > 1)
        {
            var octal = 0UL;
            var isOctal = true;
            for (var i = start; i < _pos; i++)
            {
                var digit = _text[i];
                if (digit < '0' || digit > '7')
                {
                    isOctal = false;
                    break;
                }
                octal = (octal * 8) + (ulong)(digit - '0');
            }
            if (isOctal)
            {
                decimalValue = octal;
            }
        }

        ConsumeIntegerSuffix();
        return decimalValue;
    }

    private void ConsumeIntegerSuffix()
    {
        while (_pos < _text.Length)
        {
            var ch = _text[_pos];
            if (ch is 'u' or 'U' or 'l' or 'L')
            {
                Advance();
                continue;
            }
            break;
        }
    }

    private string ParseIdentifier()
    {
        if (CurrentChar() == '\\')
        {
            Advance();
        }
        var start = _pos;
        while (_pos < _text.Length && IsIdentifierChar(_text[_pos]))
        {
            Advance();
        }
        if (_pos == start)
        {
            ThrowParseError("Expected identifier");
        }
        return _text[start.._pos];
    }

    private string? PeekIdentifier()
    {
        var pos = _pos;
        if (pos < _text.Length && _text[pos] == '\\')
        {
            pos++;
        }
        if (pos >= _text.Length || !IsIdentifierStart(_text[pos]))
        {
            return null;
        }
        var start = pos;
        pos++;
        while (pos < _text.Length && IsIdentifierChar(_text[pos]))
        {
            pos++;
        }
        return _text[start..pos];
    }

    private bool TryConsumeLabel(List<string> labels)
    {
        if (_pos >= _text.Length)
        {
            return false;
        }
        var ch = _text[_pos];
        if (!IsLabelStart(ch))
        {
            return false;
        }
        var end = _pos + 1;
        while (end < _text.Length && IsLabelChar(_text[end]))
        {
            end++;
        }
        if (end >= _text.Length || _text[end] != ':')
        {
            return false;
        }
        labels.Add(_text[_pos..end]);
        while (_pos <= end)
        {
            Advance();
        }
        SkipWhitespaceAndComments();
        return true;
    }

    private static bool IsLabelStart(char ch) => ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or '_';

    private static bool IsLabelChar(char ch) => IsLabelStart(ch) || ch is >= '0' and <= '9';

    private void SkipWhitespaceAndComments()
    {
        while (_pos < _text.Length)
        {
            var ch = _text[_pos];
            if (char.IsWhiteSpace(ch))
            {
                Advance();
            }
            else if (ch == '/' && _pos + 1 < _text.Length && _text[_pos + 1] == '/')
            {
                Advance();
                Advance();
                while (_pos < _text.Length && _text[_pos] != '\n')
                {
                    Advance();
                }
            }
            else if (ch == '/' && _pos + 1 < _text.Length && _text[_pos + 1] == '*')
            {
                SkipComment();
            }
            else if (ch == '#' && _pos + 1 < _text.Length && char.IsWhiteSpace(_text[_pos + 1]))
            {
                while (_pos < _text.Length && _text[_pos] != '\n')
                {
                    Advance();
                }
            }
            else
            {
                break;
            }
        }
    }

    private void SkipComment()
    {
        Advance();
        Advance();
        while (_pos + 1 < _text.Length)
        {
            if (_text[_pos] == '*' && _text[_pos + 1] == '/')
            {
                Advance();
                Advance();
                return;
            }
            Advance();
        }
        _pos = _text.Length;
    }

    private void SkipUntilSemicolon()
    {
        var depth = 0;
        while (_pos < _text.Length)
        {
            if (_text[_pos] == '{')
            {
                depth++;
            }
            else if (_text[_pos] == '}')
            {
                depth--;
            }
            else if (_text[_pos] == ';' && depth == 0)
            {
                Advance();
                return;
            }
            Advance();
        }
    }

    private bool Match(string s)
    {
        if (_pos + s.Length > _text.Length)
        {
            return false;
        }
        for (var i = 0; i < s.Length; i++)
        {
            if (_text[_pos + i] != s[i])
            {
                return false;
            }
        }
        for (var i = 0; i < s.Length; i++)
        {
            Advance();
        }
        return true;
    }

    private void Expect(string s)
    {
        SkipWhitespaceAndComments();
        if (!Match(s))
        {
            ThrowParseError($"Expected '{s}'");
        }
    }

    private char CurrentChar() => _pos < _text.Length ? _text[_pos] : '\0';

    private char Peek(int offset) => _pos + offset < _text.Length ? _text[_pos + offset] : '\0';

    private void Advance()
    {
        if (_pos >= _text.Length)
        {
            return;
        }
        if (_text[_pos] == '\n')
        {
            _line++;
            _column = 1;
        }
        else if (_text[_pos] != '\r')
        {
            _column++;
        }
        _pos++;
    }

    private static readonly SearchValues<char> IdentifierExtraChars = SearchValues.Create("_.+,#@*?-");
    private static readonly SearchValues<char> IdentifierStartExtraChars = SearchValues.Create("_#");

    private static bool IsIdentifierChar(char ch) => char.IsLetterOrDigit(ch) || IdentifierExtraChars.Contains(ch);

    private static bool IsIdentifierStart(char ch) => char.IsLetterOrDigit(ch) || IdentifierStartExtraChars.Contains(ch);

    private static bool IsHexDigit(char ch) => char.IsAsciiDigit(ch) || ch is (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    private static int HexValue(char ch)
    {
        if (char.IsAsciiDigit(ch))
        {
            return ch - '0';
        }
        if (ch >= 'a' && ch <= 'f')
        {
            return ch - 'a' + 10;
        }
        if (ch >= 'A' && ch <= 'F')
        {
            return ch - 'A' + 10;
        }
        return 0;
    }

    private void AddLabels(DeviceTreeNode node, List<string> labels)
    {
        if (!_nodeLabels.TryGetValue(node, out var list))
        {
            list = [];
            _nodeLabels[node] = list;
        }
        foreach (var label in labels)
        {
            list.Add(label);
            _labelToNode[label] = node;
        }
    }

    private void MergePatch(DeviceTreeNode target, DeviceTreeNode patch)
    {
        if (_nodeLabels.TryGetValue(patch, out var patchLabels) && patchLabels.Count > 0)
        {
            AddLabels(target, patchLabels);
        }

        _patchStates.TryGetValue(patch, out var state);
        var properties = patch.Properties;
        var deletedProperties = state?.DeletedProperties;
        var deleteIndex = 0;
        for (var i = 0; i <= properties.Count; i++)
        {
            if (deletedProperties is not null)
            {
                while (deleteIndex < deletedProperties.Count && deletedProperties[deleteIndex].Index == i)
                {
                    target.RemoveProperty(deletedProperties[deleteIndex].Name);
                    deleteIndex++;
                }
            }

            if (i == properties.Count)
            {
                break;
            }

            var source = properties[i];
            var existing = target.FindProperty(source.Name);
            if (existing is null)
            {
                var added = target.AddProperty(source.Name, source.Value);
                if (_markers.TryGetValue(source, out var markers))
                {
                    _markers[added] = markers;
                }
            }
            else
            {
                existing.ReplaceValue(source.Value);
                if (_markers.TryGetValue(source, out var markers))
                {
                    _markers[existing] = markers;
                }
                else
                {
                    _markers.Remove(existing);
                }
            }
        }

        var children = patch.Children.ToArray();
        var deletedChildren = state?.DeletedChildren;
        var childDeleteIndex = 0;
        for (var i = 0; i <= children.Length; i++)
        {
            if (deletedChildren is not null)
            {
                while (childDeleteIndex < deletedChildren.Count && deletedChildren[childDeleteIndex].Index == i)
                {
                    RemoveChildByName(target, deletedChildren[childDeleteIndex].Name);
                    childDeleteIndex++;
                }
            }

            if (i == children.Length)
            {
                break;
            }

            var child = children[i];
            var existing = target.FindChild(child.Name);
            if (existing is null)
            {
                patch.RemoveChild(child);
                target.AddChildNode(child);
            }
            else
            {
                MergePatch(existing, child);
            }
        }
    }

    private void RemoveChildByName(DeviceTreeNode parent, string name)
    {
        var child = parent.FindChild(name);
        if (child is null)
        {
            return;
        }
        parent.RemoveChild(child);
        RemoveLabels(child);
    }

    private void DeleteSubtree(DeviceTreeNode node)
    {
        node.Parent?.RemoveChild(node);
        RemoveLabels(node);
    }

    private void RemoveLabels(DeviceTreeNode node)
    {
        if (_nodeLabels.TryGetValue(node, out var labels))
        {
            foreach (var label in labels)
            {
                _labelToNode.Remove(label);
            }
        }
        foreach (var child in node.Children.ToArray())
        {
            RemoveLabels(child);
        }
    }

    private DeviceTreeNode? ResolveReference(string reference)
    {
        if (reference.Length > 0 && reference[0] == '/')
        {
            return _tree?.FindNode(reference);
        }
        return _labelToNode.TryGetValue(reference, out var node) ? node : null;
    }

    private void ResolveReferences(DtTree tree)
    {
        ResolvePhandleReferences(tree.Root);
        ResolvePathReferences(tree.Root);
    }

    private void ResolvePhandleReferences(DeviceTreeNode node)
    {
        var propertyCount = node.Properties.Count;
        for (var i = 0; i < propertyCount; i++)
        {
            var property = node.Properties[i];
            if (!_markers.TryGetValue(property, out var markers))
            {
                continue;
            }
            foreach (var marker in markers)
            {
                if (marker.IsPath)
                {
                    continue;
                }
                var target = ResolveReference(marker.Reference);
                if (target is null)
                {
                    if (_isPlugin)
                    {
                        PatchCell(property, marker.Offset, uint.MaxValue);
                    }
                    else
                    {
                        AddParseWarning($"Cannot resolve label or path reference '&{marker.Reference}' in '{node.GetPath()}'");
                    }
                    continue;
                }
                var phandle = GetOrCreatePhandle(target);
                PatchCell(property, marker.Offset, phandle);
                if (_tree is not null)
                {
                    _tree.References[(node.GetPath(), property.Name, marker.Offset)] = target.GetPath();
                }

                _referencedNodes.Add(target);
            }
        }

        var childCount = node.Children.Count;
        for (var i = 0; i < childCount; i++)
        {
            ResolvePhandleReferences(node.Children[i]);
        }
    }

    private void ResolvePathReferences(DeviceTreeNode node)
    {
        var propertyCount = node.Properties.Count;
        for (var i = 0; i < propertyCount; i++)
        {
            var property = node.Properties[i];
            if (!_markers.TryGetValue(property, out var markers))
            {
                continue;
            }
            for (var m = 0; m < markers.Count; m++)
            {
                var marker = markers[m];
                if (!marker.IsPath)
                {
                    continue;
                }
                var target = ResolveReference(marker.Reference);
                if (target is null)
                {
                    AddParseWarning($"Cannot resolve path reference '&{marker.Reference}' in '{node.GetPath()}'");
                    continue;
                }
                InsertPathAt(property, markers, m, DtcPath(target));
                _referencedNodes.Add(target);
            }
        }

        var childCount = node.Children.Count;
        for (var i = 0; i < childCount; i++)
        {
            ResolvePathReferences(node.Children[i]);
        }
    }

    private static void InsertPathAt(DeviceTreeProperty property, List<RefMarker> markers, int index, string path)
    {
        var marker = markers[index];
        var insert = Encoding.UTF8.GetBytes(path + '\0');
        var current = property.ValueBytes;
        if (marker.Offset < 0 || marker.Offset > current.Length)
        {
            return;
        }
        var result = new byte[current.Length + insert.Length];
        Array.Copy(current, 0, result, 0, marker.Offset);
        Array.Copy(insert, 0, result, marker.Offset, insert.Length);
        Array.Copy(current, marker.Offset, result, marker.Offset + insert.Length, current.Length - marker.Offset);
        property.ReplaceValue(result);
        for (var i = index + 1; i < markers.Count; i++)
        {
            markers[i].Offset += insert.Length;
        }
    }

    private static void PatchCell(DeviceTreeProperty property, int offset, uint value)
    {
        if (offset < 0 || offset + 4 > property.Length)
        {
            return;
        }
        var bytes = property.ValueBytes;
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset, 4), value);
        property.ReplaceValue(bytes);
    }

    private uint GetOrCreatePhandle(DeviceTreeNode node)
    {
        var existing = ReadPhandle(node.FindProperty("phandle"));
        if (existing != 0)
        {
            return existing;
        }
        existing = ReadPhandle(node.FindProperty("linux,phandle"));
        if (existing != 0)
        {
            return existing;
        }

        if (_tree is not null)
        {
            while (FindNodeByPhandle(_tree.Root, _nextPhandle) is not null)
            {
                _nextPhandle++;
            }
        }

        var phandle = _nextPhandle;
        if (node.FindProperty("phandle") is null)
        {
            node.AddPropertyCells("phandle", phandle);
        }
        return phandle;
    }

    private static uint ReadPhandle(DeviceTreeProperty? property)
    {
        if (property is null || property.Length != 4)
        {
            return 0;
        }
        var cells = property.GetCells();
        if (cells.Length == 0)
        {
            return 0;
        }
        var value = cells[0];
        return value is 0 or uint.MaxValue ? 0 : value;
    }

    private static DeviceTreeNode? FindNodeByPhandle(DeviceTreeNode node, uint phandle)
    {
        var value = ReadPhandle(node.FindProperty("phandle"));
        if (value == 0)
        {
            value = ReadPhandle(node.FindProperty("linux,phandle"));
        }
        if (value == phandle)
        {
            return node;
        }
        foreach (var child in node.Children)
        {
            var found = FindNodeByPhandle(child, phandle);
            if (found is not null)
            {
                return found;
            }
        }
        return null;
    }

    private void ApplyOmitIfUnused(DeviceTreeNode root)
    {
        if (_omitIfUnused.Count == 0)
        {
            return;
        }
        PruneOmittedNodes(root);
    }

    private void PruneOmittedNodes(DeviceTreeNode parent)
    {
        foreach (var child in parent.Children.ToArray())
        {
            if (_omitIfUnused.Contains(child) && !_referencedNodes.Contains(child) && !(_isPlugin && _nodeLabels.ContainsKey(child)))
            {
                DeleteSubtree(child);
                continue;
            }
            PruneOmittedNodes(child);
        }
    }

    private static void RemoveRedundantNameProperties(DeviceTreeNode node)
    {
        var nameProperty = node.FindProperty("name");
        if (nameProperty is not null)
        {
            var at = node.Name.IndexOf('@');
            var basename = at < 0 ? node.Name : node.Name[..at];
            var expected = Encoding.UTF8.GetBytes(basename);
            var value = nameProperty.ValueBytes;
            if (value.Length == expected.Length + 1 && value[^1] == 0)
            {
                var match = true;
                for (var i = 0; i < expected.Length; i++)
                {
                    if (value[i] != expected[i])
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                {
                    node.RemoveProperty("name");
                }
            }
        }
        foreach (var child in node.Children)
        {
            RemoveRedundantNameProperties(child);
        }
    }

    private void GenerateSymbolsAndFixups(DtTree tree)
    {
        var labelled = new List<(DeviceTreeNode Node, List<string> Labels)>();
        CollectLabelledNodes(tree.Root, labelled);
        if (labelled.Count > 0)
        {
            var symbols = new DeviceTreeNode("__symbols__");
            tree.Root.AddChildNode(symbols);
            foreach (var (node, labels) in labelled)
            {
                foreach (var label in labels)
                {
                    symbols.AddPropertyString(label, DtcPath(node) + '\0');
                }
                GetOrCreatePhandle(node);
            }
        }

        var fixups = new List<(string Symbol, string Entry)>();
        var localFixups = new List<(DeviceTreeNode Node, string PropertyName, int Offset)>();
        CollectFixupEntries(tree.Root, fixups, localFixups);

        if (fixups.Count > 0)
        {
            var fixupsNode = new DeviceTreeNode("__fixups__");
            tree.Root.AddChildNode(fixupsNode);
            var properties = new Dictionary<string, DeviceTreeProperty>(StringComparer.Ordinal);
            foreach (var (symbol, entry) in fixups)
            {
                var entryBytes = Encoding.UTF8.GetBytes(entry + '\0');
                if (properties.TryGetValue(symbol, out var property))
                {
                    AppendPropertyBytes(property, entryBytes);
                }
                else
                {
                    properties[symbol] = fixupsNode.AddProperty(symbol, entryBytes);
                }
            }
        }

        if (localFixups.Count > 0)
        {
            var localNode = new DeviceTreeNode("__local_fixups__");
            tree.Root.AddChildNode(localNode);
            foreach (var (node, propertyName, offset) in localFixups)
            {
                var anchor = localNode;
                var components = new List<string>();
                var current = node;
                while (current.Parent is not null)
                {
                    components.Add(current.Name);
                    current = current.Parent;
                }
                components.Reverse();
                foreach (var component in components)
                {
                    anchor = anchor.FindChild(component) ?? anchor.AddChild(component);
                }

                var offsetBytes = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(offsetBytes, (uint)offset);
                var existing = anchor.FindProperty(propertyName);
                if (existing is null)
                {
                    anchor.AddProperty(propertyName, offsetBytes);
                }
                else
                {
                    AppendPropertyBytes(existing, offsetBytes);
                }
            }
        }
    }

    private static void AppendPropertyBytes(DeviceTreeProperty property, byte[] bytes)
    {
        var current = property.ValueBytes;
        var merged = new byte[current.Length + bytes.Length];
        Array.Copy(current, 0, merged, 0, current.Length);
        Array.Copy(bytes, 0, merged, current.Length, bytes.Length);
        property.ReplaceValue(merged);
    }

    private void CollectLabelledNodes(DeviceTreeNode node, List<(DeviceTreeNode Node, List<string> Labels)> result)
    {
        if (_nodeLabels.TryGetValue(node, out var labels) && labels.Count > 0)
        {
            result.Add((node, labels));
        }
        foreach (var child in node.Children)
        {
            CollectLabelledNodes(child, result);
        }
    }

    private void CollectFixupEntries(
        DeviceTreeNode node,
        List<(string Symbol, string Entry)> fixups,
        List<(DeviceTreeNode Node, string PropertyName, int Offset)> localFixups)
    {
        foreach (var property in node.Properties)
        {
            if (!_markers.TryGetValue(property, out var markers))
            {
                continue;
            }
            foreach (var marker in markers)
            {
                if (marker.IsPath)
                {
                    continue;
                }
                var target = ResolveReference(marker.Reference);
                if (target is null)
                {
                    fixups.Add((marker.Reference, DtcPath(node) + ":" + property.Name + ":" + marker.Offset));
                }
                else
                {
                    localFixups.Add((node, property.Name, marker.Offset));
                }
            }
        }
        foreach (var child in node.Children)
        {
            CollectFixupEntries(child, fixups, localFixups);
        }
    }

    private static string DtcPath(DeviceTreeNode node)
    {
        if (node.Parent is null)
        {
            return string.Empty;
        }
        var parent = DtcPath(node.Parent);
        return parent.Length == 0 ? "/" + node.Name : parent + "/" + node.Name;
    }

    private static uint GuessBootCpuId(DeviceTreeNode root)
    {
        var cpus = root.FindChild("cpus");
        if (cpus is null || cpus.Children.Count == 0)
        {
            return 0;
        }
        var bootCpu = cpus.Children[0];
        var reg = bootCpu.FindProperty("reg");
        if (reg is null || reg.Length != 4)
        {
            return 0;
        }
        var cells = reg.GetCells();
        return cells.Length == 1 ? cells[0] : 0;
    }

    private void PopulateLabelPaths(DeviceTreeNode node)
    {
        if (_tree is not null && _nodeLabels.TryGetValue(node, out var labels))
        {
            foreach (var label in labels)
            {
                _tree.LabelPaths[label] = node.GetPath();
            }
        }
        foreach (var child in node.Children)
        {
            PopulateLabelPaths(child);
        }
    }
}