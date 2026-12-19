using UotanStudio.Firmware.Formats.AXml;

namespace UotanStudio.Firmware.Formats.Aab;

/// <summary>Converts aapt2 proto XML documents from an Android App Bundle into binary AXML.</summary>
internal static class AabProtoXmlConverter
{
    private const int MaximumDepth = 256;
    private const int MaximumElements = 500_000;
    private const int MaximumAttributes = 500_000;
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";

    internal static byte[] ConvertToBinaryXml(ReadOnlySpan<byte> protoXml, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (protoXml.Length == 0)
        {
            throw new InvalidDataException("Proto XML document is empty.");
        }

        var budget = new ParseBudget();
        var root = ParseNode(protoXml, 0, ref budget, cancellationToken);
        if (root.Element is null)
        {
            throw new InvalidDataException("Proto XML document has no root element.");
        }

        var document = new AXmlDocument();
        var attributeResourceIds = new Dictionary<AXmlAttribute, uint>(ReferenceEqualityComparer.Instance);
        var namespaces = new HashSet<(string Prefix, string Uri)>();
        var builder = new DocumentBuilder(document, attributeResourceIds, namespaces, cancellationToken);
        document.Root = builder.BuildElement(root.Element, 0);
        builder.CollectNamespaces(root.Element);
        foreach (var (prefix, uri) in namespaces)
        {
            document.Namespaces.Add(new AXmlNamespace { Prefix = prefix, Uri = uri });
        }

        InternDocumentStrings(document, attributeResourceIds);
        var resourceMap = new List<uint>(document.StringPool.Count);
        for (var i = 0; i < document.StringPool.Count; i++)
        {
            resourceMap.Add(0);
        }

        foreach (var pair in attributeResourceIds)
        {
            if (pair.Value == 0)
            {
                continue;
            }

            var nameIndex = document.StringPool.Intern(pair.Key.Name);
            if (nameIndex >= resourceMap.Count)
            {
                while (resourceMap.Count <= nameIndex)
                {
                    resourceMap.Add(0);
                }
            }

            if (resourceMap[nameIndex] == 0)
            {
                resourceMap[nameIndex] = pair.Value;
            }
        }

        document.ResourceMap.AddRange(resourceMap);
        return AXmlWriter.Write(document);
    }

    private static void InternDocumentStrings(AXmlDocument document, Dictionary<AXmlAttribute, uint> attributeResourceIds)
    {
        var pool = document.StringPool;

        var stack = new Stack<AXmlElement>();
        stack.Push(document.Root);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            if (element.Namespace is { Length: > 0 })
            {
                pool.Intern(element.Namespace);
            }

            pool.Intern(element.Name);
            if (element.Text is not null)
            {
                pool.Intern(element.Text);
            }

            foreach (var attribute in element.Attributes)
            {
                if (attribute.Namespace is { Length: > 0 })
                {
                    pool.Intern(attribute.Namespace);
                }

                pool.Intern(attribute.Name);
                if (attribute.RawValue is not null)
                {
                    pool.Intern(attribute.RawValue);
                }
            }

            for (var i = element.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(element.Children[i]);
            }
        }

        foreach (var attribute in attributeResourceIds.Keys)
        {
            if (attribute.Name.Length > 0)
            {
                pool.Intern(attribute.Name);
            }
        }
    }

    private static ProtoNode ParseNode(ReadOnlySpan<byte> data, int depth, ref ParseBudget budget, CancellationToken cancellationToken)
    {
        if (depth > MaximumDepth)
        {
            throw new InvalidDataException("Proto XML nesting exceeds the supported depth.");
        }

        var result = new ProtoNode();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    result.Element = ParseElement(reader.ReadBytes(), depth, ref budget, cancellationToken);
                    break;
                case 2 when wire == 2:
                    result.Text = reader.ReadString();
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return result;
    }

    private static ProtoElement ParseElement(ReadOnlySpan<byte> data, int depth, ref ParseBudget budget, CancellationToken cancellationToken)
    {
        if (++budget.Elements > MaximumElements)
        {
            throw new InvalidDataException("Proto XML element count exceeds the limit.");
        }

        var element = new ProtoElement();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    ParseNamespace(reader.ReadBytes(), element, cancellationToken);
                    break;
                case 2 when wire == 2:
                    element.NamespaceUri = reader.ReadString();
                    break;
                case 3 when wire == 2:
                    element.Name = reader.ReadString();
                    break;
                case 4 when wire == 2:
                    if (++budget.Attributes > MaximumAttributes)
                    {
                        throw new InvalidDataException("Proto XML attribute count exceeds the limit.");
                    }

                    element.Attributes.Add(ParseAttribute(reader.ReadBytes(), cancellationToken));
                    break;
                case 5 when wire == 2:
                    var child = ParseNode(reader.ReadBytes(), depth + 1, ref budget, cancellationToken);
                    if (child.Element is not null)
                    {
                        element.Children.Add(child.Element);
                    }
                    else if (child.Text is not null)
                    {
                        element.Text = element.Text is null ? child.Text : element.Text + child.Text;
                    }
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return element;
    }

    private static void ParseNamespace(ReadOnlySpan<byte> data, ProtoElement element, CancellationToken cancellationToken)
    {
        var prefix = string.Empty;
        var uri = string.Empty;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    prefix = reader.ReadString();
                    break;
                case 2 when wire == 2:
                    uri = reader.ReadString();
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        element.Namespaces.Add((prefix, uri));
    }

    private static ProtoAttribute ParseAttribute(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var attribute = new ProtoAttribute();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    attribute.NamespaceUri = reader.ReadString();
                    break;
                case 2 when wire == 2:
                    attribute.Name = reader.ReadString();
                    break;
                case 3 when wire == 2:
                    attribute.Value = reader.ReadString();
                    break;
                case 4:
                    reader.SkipField(wire);
                    break;
                case 5 when wire == 0:
                    attribute.ResourceId = reader.ReadUInt32();
                    break;
                case 6 when wire == 2:
                    attribute.Item = ParseItem(reader.ReadBytes(), cancellationToken);
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return attribute;
    }

    private static ProtoItem ParseItem(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var item = new ProtoItem();
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 2:
                    ParseReference(reader.ReadBytes(), item, cancellationToken);
                    break;
                case 2 when wire == 2:
                    item.Kind = ProtoItemKind.String;
                    item.Text = ReadFirstStringField(reader.ReadBytes(), cancellationToken);
                    break;
                case 3 when wire == 2:
                    item.Kind = ProtoItemKind.String;
                    item.Text = ReadFirstStringField(reader.ReadBytes(), cancellationToken);
                    break;
                case 4 when wire == 2:
                    item.Kind = ProtoItemKind.String;
                    item.Text = ReadFirstStringField(reader.ReadBytes(), cancellationToken);
                    break;
                case 5 when wire == 2:
                    item.Kind = ProtoItemKind.String;
                    item.Text = ReadFileReferencePath(reader.ReadBytes(), cancellationToken);
                    break;
                case 6 when wire == 2:
                    item.Kind = ProtoItemKind.Integer;
                    item.IntegerData = 0;
                    ReadIdValue(reader.ReadBytes(), item, cancellationToken);
                    break;
                case 7 when wire == 2:
                    item.Kind = ProtoItemKind.Primitive;
                    item.Primitive = AabProtoPrimitive.Parse(reader.ReadBytes(), cancellationToken);
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }

        return item;
    }

    private static void ParseReference(ReadOnlySpan<byte> data, ProtoItem item, CancellationToken cancellationToken)
    {
        item.Kind = ProtoItemKind.Reference;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 1 when wire == 0:
                    item.ReferenceType = reader.ReadUInt32();
                    break;
                case 2 when wire == 0:
                    item.ReferenceId = reader.ReadUInt32();
                    break;
                case 3 when wire == 2:
                    _ = reader.ReadString();
                    break;
                case 5 when wire == 0:
                    item.ReferenceDynamic = reader.ReadVarint() != 0;
                    break;
                case 5 when wire == 2:
                    item.ReferenceDynamic = ReadBooleanMessage(reader.ReadBytes(), cancellationToken);
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }
    }

    private static bool ReadBooleanMessage(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var result = false;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 0)
            {
                result = reader.ReadVarint() != 0;
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        return result;
    }

    private static string ReadFirstStringField(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var value = string.Empty;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 2)
            {
                value = reader.ReadString();
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        return value;
    }

    private static string ReadFileReferencePath(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var value = string.Empty;
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 2)
            {
                value = reader.ReadString();
            }
            else
            {
                reader.SkipField(wire);
            }
        }

        return value;
    }

    private static void ReadIdValue(ReadOnlySpan<byte> data, ProtoItem item, CancellationToken cancellationToken)
    {
        var reader = new AabProtoWire(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 0)
            {
                item.IntegerData = reader.ReadUInt32();
            }
            else
            {
                reader.SkipField(wire);
            }
        }
    }

    private sealed class DocumentBuilder
    {
        private readonly AXmlDocument _document;
        private readonly Dictionary<AXmlAttribute, uint> _attributeResourceIds;
        private readonly HashSet<(string Prefix, string Uri)> _namespaces;
        private readonly CancellationToken _cancellationToken;

        internal DocumentBuilder(AXmlDocument document, Dictionary<AXmlAttribute, uint> attributeResourceIds, HashSet<(string Prefix, string Uri)> namespaces, CancellationToken cancellationToken)
        {
            _document = document;
            _attributeResourceIds = attributeResourceIds;
            _namespaces = namespaces;
            _cancellationToken = cancellationToken;
        }

        internal void CollectNamespaces(ProtoElement element)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            foreach (var ns in element.Namespaces)
            {
                if (ns.Prefix.Length > 0 || ns.Uri.Length > 0)
                {
                    _namespaces.Add(ns);
                }
            }

            foreach (var child in element.Children)
            {
                CollectNamespaces(child);
            }
        }

        internal AXmlElement BuildElement(ProtoElement element, int depth)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (depth > MaximumDepth)
            {
                throw new InvalidDataException("Proto XML nesting exceeds the supported depth.");
            }

            var node = new AXmlElement
            {
                Namespace = element.NamespaceUri.Length == 0 ? null : element.NamespaceUri,
                Name = element.Name,
                Text = element.Text,
                LineNumber = depth + 1,
                Depth = depth
            };

            foreach (var source in element.Attributes)
            {
                var attribute = new AXmlAttribute
                {
                    Namespace = source.NamespaceUri.Length == 0 ? null : source.NamespaceUri,
                    Name = source.Name
                };

                ApplyValue(attribute, source);
                node.Attributes.Add(attribute);
                if (source.ResourceId != 0)
                {
                    _attributeResourceIds[attribute] = source.ResourceId;
                }
            }

            foreach (var child in element.Children)
            {
                node.Children.Add(BuildElement(child, depth + 1));
            }

            return node;
        }

        private void ApplyValue(AXmlAttribute attribute, ProtoAttribute source)
        {
            var item = source.Item;
            if (item is null || item.Kind == ProtoItemKind.None)
            {
                attribute.ValueType = AXmlValueType.String;
                attribute.ValueData = unchecked((uint)_document.StringPool.Intern(source.Value));
                attribute.RawValue = null;
                return;
            }

            switch (item.Kind)
            {
                case ProtoItemKind.String:
                    attribute.ValueType = AXmlValueType.String;
                    attribute.ValueData = unchecked((uint)_document.StringPool.Intern(item.Text ?? string.Empty));
                    attribute.RawValue = null;
                    break;
                case ProtoItemKind.Reference:
                    attribute.ValueType = item.ReferenceDynamic
                        ? (item.ReferenceType == 1 ? AXmlValueType.DynamicAttribute : AXmlValueType.DynamicReference)
                        : (item.ReferenceType == 1 ? AXmlValueType.Attribute : AXmlValueType.Reference);
                    attribute.ValueData = item.ReferenceId;
                    attribute.RawValue = null;
                    break;
                case ProtoItemKind.Integer:
                    attribute.ValueType = AXmlValueType.IntDec;
                    attribute.ValueData = item.IntegerData;
                    attribute.RawValue = null;
                    break;
                case ProtoItemKind.Primitive when item.Primitive is { } primitive:
                    attribute.ValueType = (AXmlValueType)primitive.Type;
                    attribute.ValueData = primitive.Data;
                    attribute.RawValue = null;
                    break;
                default:
                    attribute.ValueType = AXmlValueType.String;
                    attribute.ValueData = unchecked((uint)_document.StringPool.Intern(source.Value));
                    attribute.RawValue = null;
                    break;
            }
        }
    }

    private struct ParseBudget
    {
        public int Elements;
        public int Attributes;
    }

    private sealed class ProtoNode
    {
        public ProtoElement? Element;
        public string? Text;
    }

    private sealed class ProtoElement
    {
        public List<(string Prefix, string Uri)> Namespaces = [];
        public string NamespaceUri = string.Empty;
        public string Name = string.Empty;
        public List<ProtoAttribute> Attributes = [];
        public List<ProtoElement> Children = [];
        public string? Text;
    }

    private sealed class ProtoAttribute
    {
        public string NamespaceUri = string.Empty;
        public string Name = string.Empty;
        public string Value = string.Empty;
        public uint ResourceId;
        public ProtoItem? Item;
    }

    private enum ProtoItemKind
    {
        None,
        Reference,
        String,
        Integer,
        Primitive
    }

    private sealed class ProtoItem
    {
        public ProtoItemKind Kind;
        public uint ReferenceId;
        public uint ReferenceType;
        public bool ReferenceDynamic;
        public string? Text;
        public uint IntegerData;
        public AabPrimitiveValue? Primitive;
    }
}