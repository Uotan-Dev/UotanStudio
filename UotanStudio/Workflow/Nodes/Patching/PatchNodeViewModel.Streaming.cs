using System.Text;
using UotanStudio.Hash.Digests;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public sealed partial class PatchNodeViewModel
{
    private async Task PublishPatchStreamAsync(INodeExecutionContext context, bool text,
        Func<Stream, CancellationToken, Task> copy, string? verifiedHash = null)
    {
        var token = context.CancellationToken;
        token.ThrowIfCancellationRequested();
        var path = NodeDataUtil.CreateStagingPath("patch");
        var output = NodeDataUtil.CreateStagingWriteStream(path);
        string? encoding = null;
        StagedStreamArtifact artifact;
        try
        {
            await using (output.ConfigureAwait(false))
            {
                await copy(output, token).ConfigureAwait(false);
                await output.FlushAsync(token).ConfigureAwait(false);
                if (text)
                {
                    output.Position = 0;
                    encoding = await ValidateTextStreamAsync(output, token).ConfigureAwait(false);
                }
                if (verifiedHash is null)
                {
                    output.Position = 0;
                    verifiedHash = Convert.ToHexString(await Sha256.ComputeHashAsync(output, token).ConfigureAwait(false));
                }
                artifact = new StagedStreamArtifact(path, output.Length);
            }
            token.ThrowIfCancellationRequested();
            context.RegisterResource(artifact);
        }
        catch
        {
            NodeDataUtil.DeleteStagingFile(path);
            throw;
        }

        WriteOutput(text ? "Text" : "Data", artifact);
        if (text)
        {
            WriteOutput("Encoding", encoding);
        }
        WriteOutput("Hash", verifiedHash);
    }

    private static async Task<string> ValidateTextStreamAsync(Stream stream, CancellationToken token)
    {
        var prefix = new byte[3];
        var count = await stream.ReadAtLeastAsync(prefix, prefix.Length, throwOnEndOfStream: false, cancellationToken: token)
            .ConfigureAwait(false);
        (string name, Encoding codec, int skip) = prefix.AsSpan(0, count) switch
        {
            [0xef, 0xbb, 0xbf] => ("utf8-bom", (Encoding)new UTF8Encoding(false, true), 3),
            [0xff, 0xfe, ..] => ("utf16-le", new UnicodeEncoding(false, false, true), 2),
            [0xfe, 0xff, ..] => ("utf16-be", new UnicodeEncoding(true, false, true), 2),
            _ => ("utf8", new UTF8Encoding(false, true), 0)
        };
        stream.Position = skip;
        using var reader = new StreamReader(stream, codec, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var buffer = new char[8192];
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            if (buffer.AsSpan(0, count).Contains('\0'))
            {
                throw new InvalidDataException("Configuration text contains a NUL character.");
            }
        }
        return name;
    }
}