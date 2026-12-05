using System.Text;
using UotanStudio.Comm.Protocols.Edl;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Pins the storage policy that guards which medium a configure exchange may declare and switch to.
/// <para>固定存储策略，用于约束一次 configure 交互可以声明并切换到哪种介质。</para>
/// </summary>
public sealed class FirehoseStoragePolicyTests
{
    private static byte[] Ack(string status = "ACK")
        => Encoding.UTF8.GetBytes($"<?xml version=\"1.0\" encoding=\"UTF-8\" ?>\n<data>\n<response value=\"{status}\" />\n</data>\n");

    private static byte[] Nak(string memoryName)
        => Encoding.UTF8.GetBytes("<?xml version=\"1.0\" ?>\n<data>\n<response value=\"NAK\" MemoryName=\""
            + memoryName + "\" />\n</data>\n");

    [Theory]
    [InlineData(FirehoseStorageType.Ufs)]
    [InlineData(FirehoseStorageType.Emmc)]
    [InlineData(FirehoseStorageType.Spinor)]
    [InlineData(FirehoseStorageType.Nand)]
    [InlineData(FirehoseStorageType.Nvme)]
    public void Constructor_DeclaredMediumOnly_PinsAndForbidsAnyTransition(FirehoseStorageType media)
    {
        var policy = new FirehoseStoragePolicy(media);

        Assert.Equal(media, policy.StorageType);
        Assert.Null(policy.FallbackStorageType);
        Assert.True(policy.IsSatisfiedBy(media));
        Assert.False(policy.AllowsTransitionTo(FirehoseStorageType.Ufs));
        Assert.False(policy.AllowsTransitionTo(FirehoseStorageType.Emmc));
    }

    [Fact]
    public void Constructor_UfsToEmmc_AllowsOnlyThatFallback()
    {
        var policy = new FirehoseStoragePolicy(FirehoseStorageType.Ufs, FirehoseStorageType.Emmc);

        Assert.True(policy.AllowsTransitionTo(FirehoseStorageType.Emmc));
        Assert.False(policy.AllowsTransitionTo(FirehoseStorageType.Ufs));
        Assert.False(policy.AllowsTransitionTo(FirehoseStorageType.Spinor));
    }

    [Fact]
    public void Constructor_UnknownDeclaredMedia_Throws()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new FirehoseStoragePolicy(FirehoseStorageType.Unknown));

    [Fact]
    public void Constructor_UnknownFallbackMedia_Throws()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new FirehoseStoragePolicy(FirehoseStorageType.Ufs, FirehoseStorageType.Unknown));

    [Fact]
    public void Constructor_FallbackEqualToDeclaredMedia_Throws()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new FirehoseStoragePolicy(FirehoseStorageType.Ufs, FirehoseStorageType.Ufs));

    [Theory]
    [InlineData(FirehoseStorageType.Spinor, "spinor")]
    [InlineData(FirehoseStorageType.Nand, "nand")]
    [InlineData(FirehoseStorageType.Nvme, "NVMe")]
    public void BuildConfigure_WithPolicy_DeclaresPolicyMedium(FirehoseStorageType media, string expectedToken)
    {
        var configuration = new FirehoseConfiguration
        {
            StorageType = FirehoseStorageType.Emmc,
            StoragePolicy = new FirehoseStoragePolicy(media)
        };

        var xml = FirehoseXmlBuilder.BuildConfigure(configuration);

        Assert.Contains($"MemoryName=\"{expectedToken}\"", xml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Configure_PinnedPolicyRefusedMedia_DoesNotSwitchAndFails()
    {
        var transport = new ScriptedFirehoseTransport();
        transport.EnqueueRead(Nak("ufs"), Nak("ufs"));

        var firehose = new FirehoseProtocol(transport,
            new FirehoseConfiguration
            {
                StorageType = FirehoseStorageType.Ufs,
                StoragePolicy = new FirehoseStoragePolicy(FirehoseStorageType.Spinor),
                ConfigureRetryIntervalMs = 0
            });
        try
        {
            var logs = new List<string>();
            firehose.LogMessage += (_, message) => logs.Add(message);

            await Assert.ThrowsAnyAsync<EdlException>(() =>
                firehose.ConfigureAsync(2, TestContext.Current.CancellationToken));

            Assert.Equal(FirehoseStorageType.Spinor, firehose.Configuration.StorageType);
            Assert.Contains(logs, entry => entry.Contains("Storage policy declares", StringComparison.Ordinal));
        }
        finally
        {
            firehose.Dispose();
        }
    }

    [Fact]
    public async Task Configure_PinnedUfsRefusedEmmc_KeepsUfsAndFails()
    {
        var transport = new ScriptedFirehoseTransport();
        transport.EnqueueRead(Nak("ufs"), Nak("emmc"));

        var firehose = new FirehoseProtocol(transport,
            new FirehoseConfiguration
            {
                StoragePolicy = new FirehoseStoragePolicy(FirehoseStorageType.Ufs),
                ConfigureRetryIntervalMs = 0
            });
        try
        {
            await Assert.ThrowsAnyAsync<EdlException>(() =>
                firehose.ConfigureAsync(2, TestContext.Current.CancellationToken));

            Assert.Equal(FirehoseStorageType.Ufs, firehose.Configuration.StorageType);
        }
        finally
        {
            firehose.Dispose();
        }
    }

    [Fact]
    public async Task Configure_UfsToEmmcPolicyRefusedUfs_SwitchesToEmmc()
    {
        var transport = new ScriptedFirehoseTransport();
        transport.EnqueueRead(Nak("eMMC"));
        transport.EnqueueRead(Ack(), Ack());

        var firehose = new FirehoseProtocol(transport,
            new FirehoseConfiguration
            {
                StoragePolicy = new FirehoseStoragePolicy(FirehoseStorageType.Ufs, FirehoseStorageType.Emmc),
                ConfigureRetryIntervalMs = 0
            });
        try
        {
            var response = await firehose.ConfigureAsync(2, TestContext.Current.CancellationToken);

            Assert.True(response.IsAck);
            Assert.Equal(FirehoseStorageType.Emmc, firehose.Configuration.StorageType);
        }
        finally
        {
            firehose.Dispose();
        }
    }

    [Fact]
    public async Task Configure_LegacyNoPolicy_KeepsAutomaticPairSwitch()
    {
        var transport = new ScriptedFirehoseTransport();
        transport.EnqueueRead(Nak("eMMC"));
        transport.EnqueueRead(Ack(), Ack());

        var firehose = new FirehoseProtocol(transport,
            new FirehoseConfiguration { ConfigureRetryIntervalMs = 0 });
        try
        {
            var response = await firehose.ConfigureAsync(2, TestContext.Current.CancellationToken);

            Assert.True(response.IsAck);
            Assert.Equal(FirehoseStorageType.Emmc, firehose.Configuration.StorageType);
        }
        finally
        {
            firehose.Dispose();
        }
    }

    /// <summary>
    /// Pins the automatic order the removed UFS-to-eMMC row used to expose: with no policy the session asks for UFS,
    /// falls back to the paired eMMC, and only then follows a third medium the refusal actually names.
    /// <para>固定被移除的 UFS 到 eMMC 条目原本表达的自动顺序：无策略时会话先请求 UFS，回退到成对的 eMMC，
    /// 之后才跟随拒绝语真正指明的第三种介质。</para>
    /// </summary>
    [Fact]
    public async Task Configure_AutoPath_FollowsUfsThenEmmcThenNamedMedium()
    {
        var transport = new ScriptedFirehoseTransport();
        transport.EnqueueRead(Nak("eMMC"));
        transport.EnqueueRead(Ack(), Ack());

        var firehose = new FirehoseProtocol(transport,
            new FirehoseConfiguration { ConfigureRetryIntervalMs = 0 });
        try
        {
            Assert.Null(firehose.Configuration.StoragePolicy);
            Assert.Equal(FirehoseStorageType.Ufs, firehose.Configuration.StorageType);

            var response = await firehose.ConfigureAsync(2, TestContext.Current.CancellationToken);

            Assert.True(response.IsAck);
            Assert.Equal(FirehoseStorageType.Emmc, firehose.Configuration.StorageType);
        }
        finally
        {
            firehose.Dispose();
        }
    }

    /// <summary>
    /// The third step of the automatic order: a refusal naming a medium outside the UFS/eMMC pair switches to that
    /// medium, which is what keeps the automatic row from dead-ending on hardware that reports NAND or SPI NOR.
    /// <para>自动顺序的第三步：拒绝语指明 UFS 与 eMMC 之外的介质时切换到它，这正是自动项不会在报告 NAND 或
    /// SPI NOR 的硬件上死路的原因。</para>
    /// </summary>
    [Theory]
    [InlineData("nand", FirehoseStorageType.Nand)]
    [InlineData("spinor", FirehoseStorageType.Spinor)]
    public async Task Configure_AutoPathRefusedPair_SwitchesToNamedThirdMedium(string named, FirehoseStorageType expected)
    {
        var transport = new ScriptedFirehoseTransport();
        transport.EnqueueRead(Nak(named));
        transport.EnqueueRead(Ack(), Ack());

        var firehose = new FirehoseProtocol(transport,
            new FirehoseConfiguration { ConfigureRetryIntervalMs = 0 });
        try
        {
            var response = await firehose.ConfigureAsync(2, TestContext.Current.CancellationToken);

            Assert.True(response.IsAck);
            Assert.Equal(expected, firehose.Configuration.StorageType);
        }
        finally
        {
            firehose.Dispose();
        }
    }
}