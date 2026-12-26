using System.Security.Cryptography;
using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class ExtendedDataNodeViewModel
{
    /// <summary>
    /// Creates a default encrypt node that encrypts data with a specified algorithm.
    /// <para>创建默认的加密节点，使用指定算法加密数据。</para>
    /// </summary>
    public static ExtendedDataNodeViewModel CreateEncryptNode()
    {
        var node = new ExtendedDataNodeViewModel("Encrypt")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Cipher.Encrypt"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel { Title = "Key", PortType = NodePortType.Data, IsRequired = true, IsSensitive = true });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Algorithm",
            PortType = NodePortType.Text,
            InitialValue = "aes",
            Choices = [.. DataNodePorts.CipherAlgorithms.Select(value => new NodePortChoice(value))]
        });
        node.Output.Add(new NodeConnectorViewModel { Title = "Cipher", PortType = NodePortType.Data });
        return node;
    }

    private void ExecuteEncrypt(INodeExecutionContext context)
    {
        var source = ReadInput("Data");
        var streaming = StreamOutputPump.ShouldStream(source);
        var data = streaming ? null : NodeDataUtil.ToBytes(source);
        if (!streaming && data is not { Length: > 0 })
        {
            throw new InvalidDataException("No data was provided for encryption.");
        }

        var key = NodeDataUtil.ToBytes(ReadInput("Key"), context.CancellationToken);
        if (key is not { Length: > 0 })
        {
            throw new InvalidDataException("A nonempty encryption key is required.");
        }
        var algorithm = (Convert.ToString(ReadInput("Algorithm"), System.Globalization.CultureInfo.InvariantCulture) ?? "aes").Trim().ToLowerInvariant();
        if (algorithm is not ("aes" or "aes-256" or "xor"))
        {
            throw new InvalidDataException($"Unsupported cipher algorithm '{algorithm}'.");
        }

        if (streaming)
        {
            var streamed = StreamOutputPump.Publish(context, "encrypt", (target, token) =>
            {
                using var input = NodeDataUtil.OpenRead(source)
                    ?? throw new InvalidDataException("No data was provided for encryption.");
                if (algorithm == "xor")
                {
                    DataCipherStream.Xor(input, target, key, token);
                }
                else
                {
                    DataCipherStream.AesEncrypt(input, target, key, token);
                }
            });
            WriteOutput("Cipher", streamed);
            context.Log.Write(LogLevel.Info, Title,
                $"Encrypted a streamed payload into {streamed.Length} bytes with {algorithm}.  已流式加密。");
            return;
        }

        var cipher = algorithm switch
        {
            "aes" or "aes-256" => AesEncrypt(data!, key),
            "xor" => XorCipher(data!, key),
            _ => throw new InvalidDataException($"Unsupported cipher algorithm '{algorithm}'.")
        };
        WriteOutput("Cipher", cipher);
        context.Log.Write(LogLevel.Info, Title, $"Encrypted {data!.Length} bytes with {algorithm}.  已加密。");
    }

    private static byte[] AesEncrypt(byte[] data, byte[] keyMaterial)
    {
        using var aes = Aes.Create();
        aes.Key = Hash.Digests.Sha256.ComputeHash(keyMaterial);
        aes.IV = RandomNumberGenerator.GetBytes(aes.BlockSize / 8);
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        var encrypted = encryptor.TransformFinalBlock(data, 0, data.Length);
        return [.. aes.IV, .. encrypted];
    }

    private static byte[] XorCipher(byte[] data, byte[] keyMaterial)
    {
        var key = Hash.Digests.Sha256.ComputeHash(keyMaterial);
        var result = new byte[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            result[i] = (byte)(data[i] ^ key[i % key.Length]);
        }

        return result;
    }
}