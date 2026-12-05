using UotanStudio.Diagnostics;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class OperationErrorCategoryTests
{
    [Theory]
    [InlineData("comp.general.invalid_argument", OperationErrorCategory.InvalidInput)]
    [InlineData("fw.apk.invalid_options", OperationErrorCategory.InvalidInput)]
    [InlineData("fw.apk.not_found", OperationErrorCategory.NotFound)]
    [InlineData("fw.filesystem.corrupted", OperationErrorCategory.InvalidData)]
    [InlineData("comp.general.truncated", OperationErrorCategory.InvalidData)]
    [InlineData("comp.general.magic_invalid", OperationErrorCategory.InvalidData)]
    [InlineData("comp.general.checksum_mismatch", OperationErrorCategory.IntegrityMismatch)]
    [InlineData("fw.apk.signature_invalid", OperationErrorCategory.IntegrityMismatch)]
    [InlineData("fw.apk.limit_exceeded", OperationErrorCategory.LimitExceeded)]
    [InlineData("fw.apk.size_mismatch", OperationErrorCategory.LimitExceeded)]
    [InlineData("edl.flash.confirmation-required", OperationErrorCategory.ProtocolRejected)]
    [InlineData("edl.flash.confirmation_required", OperationErrorCategory.ProtocolRejected)]
    [InlineData("comm.transport.connection_lost", OperationErrorCategory.Connection)]
    [InlineData("comm.protocol.timeout", OperationErrorCategory.Connection)]
    [InlineData("comm.operation.cancelled", OperationErrorCategory.Cancelled)]
    [InlineData("comp.general.unsupported_feature", OperationErrorCategory.Unsupported)]
    [InlineData("fw.archive.unsupported_format", OperationErrorCategory.Unsupported)]
    [InlineData("comm.protocol.rejected", OperationErrorCategory.ProtocolRejected)]
    [InlineData("fw.vendor.failed", OperationErrorCategory.ProtocolRejected)]
    public void Categorize_ReasonSegment_MapsToExpectedCategory(string code, OperationErrorCategory expected)
        => Assert.Equal(expected, new ErrorCode(code).Categorize());

    [Fact]
    public void Categorize_UnknownReason_FallsBackToOther()
        => Assert.Equal(OperationErrorCategory.Other, new ErrorCode("vendor.custom.weird_reason").Categorize());

    [Fact]
    public void Categorize_DefaultCode_FallsBackToUnknown()
        => Assert.Equal(OperationErrorCategory.Unknown, default(ErrorCode).Categorize());

    [Fact]
    public void Categorize_EmptyCode_FallsBackToUnknown()
        => Assert.Equal(OperationErrorCategory.Unknown, new ErrorCode(string.Empty).Categorize());

    [Fact]
    public void Categorize_CodeIgnoresModuleAndFormat()
    {
        var first = ErrorCode.Create("comp", "general", "truncated").Categorize();
        var second = ErrorCode.Create("fw", "apk", "truncated").Categorize();

        Assert.Equal(OperationErrorCategory.InvalidData, first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Categorize_Exception_PrefersInnermostResolvedCode()
    {
        var inner = ErrorCodeTag.Tag(new FormatException("bad"), ErrorCode.Create("comp", "general", "truncated"));
        var outer = new InvalidDataException("wrapper", inner);

        Assert.Equal(OperationErrorCategory.InvalidData, outer.Categorize());
    }

    [Fact]
    public void Categorize_UntaggedException_FallsBackToUnknown()
        => Assert.Equal(OperationErrorCategory.Unknown, new InvalidDataException("plain").Categorize());

    [Fact]
    public void Categorize_NullException_FallsBackToUnknown()
        => Assert.Equal(OperationErrorCategory.Unknown, ((Exception?)null).Categorize());
}