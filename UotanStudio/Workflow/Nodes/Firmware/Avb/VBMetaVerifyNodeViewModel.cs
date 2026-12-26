using System.Security.Cryptography;
using System.Text;
using Avalonia;
using UotanStudio.Firmware.Formats.Avb.Verification;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

internal sealed class VBMetaVerifyNodeViewModel : FirmwareNodeViewModel
{
    internal const string VerifyTypeKey = "Validation.Signature.Verify";

    private VBMetaVerifyNodeViewModel() : base("Verify Signature", VerifyTypeKey)
    {
    }

    /// <summary>
    /// Creates a default signature verification node.
    /// <para>创建默认的签名验证节点。</para>
    /// </summary>
    public static VBMetaVerifyNodeViewModel CreateVerifyNode()
    {
        var node = new VBMetaVerifyNodeViewModel { Location = new Point(100, 100) };
        node.Input.Add(new NodeConnectorViewModel { Title = "Firmware", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel { Title = "Public Key", PortType = NodePortType.Data });
        node.Output.Add(new NodeConnectorViewModel { Title = "Valid", PortType = NodePortType.Boolean });
        node.Output.Add(new NodeConnectorViewModel { Title = "Report", PortType = NodePortType.Text });
        return node;
    }

    private protected override Task ExecuteImageAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var bytes = RequireByteValue(ReadInput("Firmware"), "Firmware");
        var keyInput = ReadInput("Public Key");
        var publicKey = keyInput is null or "" ? null : RequireByteValue(keyInput, "Public Key");
        if (!bytes.AsSpan().StartsWith("AVB0"u8))
        {
            throw new InvalidDataException("Signature verification requires an AVB VBMeta image.");
        }

        using var trustedKey = publicKey is null ? null : ImportPublicKey(publicKey);
        if (publicKey is not null && trustedKey is null)
        {
            PublishResult(context, false, "Failed to import the AVB public key.");
            return Task.CompletedTask;
        }

        var result = AvbSignatureVerifier.Verify(bytes, trustedKey);
        context.CancellationToken.ThrowIfCancellationRequested();
        var valid = result.IsSigned && result.HashIsValid && result.SignatureIsValid;
        PublishResult(context, valid, Describe(result));
        return Task.CompletedTask;
    }

    private void PublishResult(INodeExecutionContext context, bool valid, string summary)
    {
        var report = valid ? summary : $"Verification failed: {summary}  校验失败。";
        WriteOutput("Valid", valid);
        WriteOutput("Report", report);
        context.Log.Write(valid ? LogLevel.Info : LogLevel.Error, Title, report);
        if (!valid)
        {
            throw new InvalidDataException(report);
        }
    }

    private static RSA? ImportPublicKey(byte[] key) =>
        AvbSignatureVerifier.ImportAvbRsaPublicKey(key) ?? AvbSignatureVerifier.ImportPublicKeyPem(key);

    private static string Describe(AvbSignatureVerifyResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine(result.IsSigned
            ? $"Signed VBMeta image. Algorithm: {result.AlgorithmName}  已签名 VBMeta 镜像。算法：{result.AlgorithmName}"
            : "Unsigned VBMeta image (algorithm NONE). 未签名 VBMeta 镜像（算法 NONE）。");
        sb.AppendLine(result.HashIsValid
            ? "Embedded digest: VALID. 内嵌摘要：有效。"
            : "Embedded digest: invalid or absent. 内嵌摘要：无效或缺失。");
        sb.AppendLine(result.SignatureIsValid
            ? "Signature: VALID. 签名：有效。"
            : "Signature: INVALID. 签名：无效。");
        if (!string.IsNullOrEmpty(result.ErrorMessage))
        {
            sb.AppendLine($"Detail: {result.ErrorMessage}");
        }

        sb.AppendLine($"Descriptors ({result.Descriptors.Count}):");
        foreach (var d in result.Descriptors)
        {
            sb.AppendLine($"  - tag={d.Tag} type={d.TypeName} size={d.Size} partition={d.PartitionName ?? "-"} hashAlg={d.HashAlgorithm ?? "-"}");
        }
        return sb.ToString().TrimEnd();
    }
}