using UotanStudio.Comm.Protocols.Mtk;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkDaProtocolFamilyTests
{
    [Theory]
    [InlineData(MtkSessionState.LegacyStageOneReady)]
    [InlineData(MtkSessionState.LegacyRuntimeReady)]
    [InlineData(MtkSessionState.LegacyStorageReady)]
    [InlineData(MtkSessionState.LegacyShutdownAcknowledged)]
    public void FamilyOf_LegacyStorageStates_ReturnsLegacy(MtkSessionState state)
    {
        Assert.Equal(MtkDaProtocolFamily.Legacy, state.FamilyOf());
        Assert.True(state.IsLegacyState());
        Assert.False(state.IsXFlashState());
        Assert.False(state.IsXmlState());
    }

    [Theory]
    [InlineData(MtkSessionState.XFlashStageOneReady)]
    [InlineData(MtkSessionState.XFlashStageTwoStarted)]
    [InlineData(MtkSessionState.XFlashStorageReady)]
    [InlineData(MtkSessionState.XFlashShutdownAcknowledged)]
    public void FamilyOf_XFlashStorageStates_ReturnsXFlash(MtkSessionState state)
    {
        Assert.Equal(MtkDaProtocolFamily.XFlash, state.FamilyOf());
        Assert.True(state.IsXFlashState());
        Assert.False(state.IsLegacyState());
        Assert.False(state.IsXmlState());
    }

    [Theory]
    [InlineData(MtkSessionState.XmlControlReady)]
    [InlineData(MtkSessionState.XmlRuntimeConfigured)]
    [InlineData(MtkSessionState.XmlHardwareInitialized)]
    [InlineData(MtkSessionState.XmlStageTwoStarted)]
    [InlineData(MtkSessionState.XmlStageTwoHardwareInitialized)]
    [InlineData(MtkSessionState.XmlStorageGeometryKnown)]
    [InlineData(MtkSessionState.XmlRebootAcknowledged)]
    public void FamilyOf_XmlStorageStates_ReturnsXml(MtkSessionState state)
    {
        Assert.Equal(MtkDaProtocolFamily.Xml, state.FamilyOf());
        Assert.True(state.IsXmlState());
        Assert.False(state.IsLegacyState());
        Assert.False(state.IsXFlashState());
    }

    [Theory]
    [InlineData(MtkSessionState.Created)]
    [InlineData(MtkSessionState.Bootloader)]
    [InlineData(MtkSessionState.AgentUploaded)]
    [InlineData(MtkSessionState.AgentStarted)]
    [InlineData(MtkSessionState.Faulted)]
    [InlineData(MtkSessionState.Reconnecting)]
    [InlineData(MtkSessionState.Disposed)]
    public void FamilyOf_SharedAndBootStates_ReturnsCommon(MtkSessionState state)
    {
        Assert.Equal(MtkDaProtocolFamily.Common, state.FamilyOf());
        Assert.False(state.IsLegacyState());
        Assert.False(state.IsXFlashState());
        Assert.False(state.IsXmlState());
    }

    [Fact]
    public void FamilyOf_EveryDefinedState_HasExactlyOneClassification()
    {
        var families = Enum.GetValues<MtkSessionState>()
            .Select(state => state.FamilyOf())
            .Distinct()
            .ToArray();

        Assert.All(families, family => Assert.True(Enum.IsDefined(family)));
    }

    [Fact]
    public void DescribeTransitionMismatch_CrossFamilyTransition_NamesBothFamilies()
    {
        var message = MtkDaProtocolFamilyExtensions.DescribeTransitionMismatch(
            MtkSessionState.XFlashStorageReady, MtkSessionState.LegacyStorageReady);

        Assert.Contains("XFlashStorageReady", message, StringComparison.Ordinal);
        Assert.Contains("LegacyStorageReady", message, StringComparison.Ordinal);
        Assert.Contains("XFlash family", message, StringComparison.Ordinal);
        Assert.Contains("Legacy family", message, StringComparison.Ordinal);
    }
}