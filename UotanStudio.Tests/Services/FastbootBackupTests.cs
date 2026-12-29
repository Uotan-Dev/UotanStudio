using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Services.Flash;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Services;

public sealed class FastbootBackupTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BackupFastbootPartition_PayloadReceived_PublishesOnlyAfterOkay(bool success)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "boot.img");
            File.WriteAllBytes(path, "old"u8.ToArray());
            using var transport = new ScriptedCommTransport
            {
                OnWrite = command => Encoding.ASCII.GetString(command) switch
                {
                    "getvar:partition-size:boot_a" => ["OKAY0x4"u8.ToArray()],
                    "getvar:max-fetch-size" => ["OKAY0x1000"u8.ToArray()],
                    "fetch:boot_a:0x00000000:0x00000004" =>
                        ["DATA00000004"u8.ToArray(), "data"u8.ToArray(), success ? "OKAY"u8.ToArray() : "FAILdenied"u8.ToArray()],
                    _ => throw new InvalidOperationException(Encoding.ASCII.GetString(command))
                }
            };
            using var session = new FastbootSession(transport, 500);
            var ct = TestContext.Current.CancellationToken;

            if (success)
            {
                var result = BackupService.BackupFastbootPartition(session, "boot_a", path, null, ct);
                Assert.True(result.Success);
                Assert.Equal(4, result.Bytes);
                Assert.Equal("data"u8.ToArray(), File.ReadAllBytes(path));
            }
            else
            {
                Assert.Throws<FastbootException>(() => BackupService.BackupFastbootPartition(session, "boot_a", path, null, ct));
                Assert.Equal("old"u8.ToArray(), File.ReadAllBytes(path));
            }

            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.FullName)));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}