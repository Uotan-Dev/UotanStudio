using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using UotanStudio.Hash.Digests;
using UotanStudio.Services;
using UotanStudio.Services.Hashing;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class DataNodeViewModel
{
    /// <summary>
    /// Creates a default checksum node.
    /// <para>创建默认的校验和节点。</para>
    /// </summary>
    public static DataNodeViewModel CreateChecksumNode()
    {
        var node = new DataNodeViewModel("Checksum")
        {
            Location = new Point(100, 100),
            TypeKey = "Validation.Data.Hash"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Text",
            PortType = NodePortType.Text,
            IsVisibleWhen = static owner => owner.Input.First(port => port.Title == "Data") is { HasConnectedSource: false }
        });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Encoding",
            PortType = NodePortType.Text,
            InitialValue = "utf8",
            Choices = [.. new[] { "utf8", "utf16le", "ascii" }.Select(value => new NodePortChoice(value))]
        });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Algorithm",
            PortType = NodePortType.Text,
            Choices = [.. new[] { "md5", "sha1", "sha256", "sha384", "sha512" }.Select(value => new NodePortChoice(value))],
            InitialValue = "sha256"
        });
        node.Output.Add(new NodeConnectorViewModel { Title = "Hash", PortType = NodePortType.Text });
        return node;
    }

    /// <summary>
    /// Creates a default comparison node.
    /// <para>创建默认的比较节点。</para>
    /// </summary>
    public static DataNodeViewModel CreateCompareNode()
    {
        var node = new DataNodeViewModel("Compare")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Value.Compare"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data A", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel { Title = "Data B", PortType = NodePortType.Data });
        node.Output.Add(new NodeConnectorViewModel { Title = "Match", PortType = NodePortType.Boolean });
        return node;
    }

    private async Task ExecuteChecksumAsync(INodeExecutionContext context)
    {
        var token = context.CancellationToken;
        token.ThrowIfCancellationRequested();
        var source = ReadInput("Data");
        var algorithm = (Convert.ToString(ReadInput("Algorithm"), CultureInfo.InvariantCulture) ?? "sha256")
            .Trim().ToLowerInvariant();
        string hash;
        if (NodeDataUtil.RequiresStreaming(source))
        {
            await using var stream = NodeDataUtil.OpenRead(source)
                ?? throw new InvalidDataException("Unable to open the hash input artifact.");
            var digest = algorithm switch
            {
                "md5" => Md5.ComputeHashAsync(stream, token),
                "sha1" => Sha1.ComputeHashAsync(stream, token),
                "sha256" => Sha256.ComputeHashAsync(stream, token),
                "sha384" => Sha384.ComputeHashAsync(stream, token),
                "sha512" => Sha512.ComputeHashAsync(stream, token),
                _ => throw new InvalidDataException($"Unsupported hash algorithm '{algorithm}'.")
            };
            hash = Convert.ToHexStringLower(await digest.ConfigureAwait(false));
        }
        else
        {
            var data = NodeDataUtil.ToBytes(source, token) ?? EncodeChecksumText();
            hash = HashFormatter.ComputeHex(data, algorithm)
                ?? throw new InvalidDataException($"Unsupported hash algorithm '{algorithm}'.");
        }

        token.ThrowIfCancellationRequested();
        WriteOutput("Hash", hash);
        context.Log.Write(LogLevel.Info, Title, $"{algorithm}: {hash}  校验和已计算。");
    }

    private byte[] EncodeChecksumText()
    {
        var text = Convert.ToString(ReadInput("Text"), CultureInfo.InvariantCulture);
        if (string.IsNullOrEmpty(text))
        {
            throw new InvalidDataException("No Data or Text input was provided.");
        }

        var encoding = (Convert.ToString(ReadInput("Encoding"), CultureInfo.InvariantCulture) ?? "utf8")
            .Trim().ToLowerInvariant();
        return encoding switch
        {
            "utf8" => Encoding.UTF8.GetBytes(text),
            "utf16le" => Encoding.Unicode.GetBytes(text),
            "ascii" => Encoding.ASCII.GetBytes(text),
            _ => throw new InvalidDataException($"Unsupported text encoding '{encoding}'.")
        };
    }

    private async Task ExecuteCompareAsync(INodeExecutionContext context)
    {
        var token = context.CancellationToken;
        token.ThrowIfCancellationRequested();
        await using var a = NodeDataUtil.OpenRead(ReadInput("Data A"))
            ?? throw new InvalidDataException("Both comparison inputs are required.");
        await using var b = NodeDataUtil.OpenRead(ReadInput("Data B"))
            ?? throw new InvalidDataException("Both comparison inputs are required.");
        var left = new byte[NodeDataUtil.StreamingBlockBytes];
        var right = new byte[NodeDataUtil.StreamingBlockBytes];
        var match = true;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var count = await a.ReadAtLeastAsync(left, left.Length, false, token).ConfigureAwait(false);
            var other = await b.ReadAtLeastAsync(right, right.Length, false, token).ConfigureAwait(false);
            if (count != other)
            {
                match = false;
                break;
            }

            match &= CryptographicOperations.FixedTimeEquals(left.AsSpan(0, count), right.AsSpan(0, count));
            if (count < left.Length)
            {
                break;
            }
        }

        token.ThrowIfCancellationRequested();
        WriteOutput("Match", match);
        context.Log.Write(LogLevel.Info, Title, $"Compare result: {match}  比较结果。");
    }
}