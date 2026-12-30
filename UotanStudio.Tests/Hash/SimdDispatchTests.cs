using UotanStudio.Hash.Simd;
using Xunit;

namespace UotanStudio.Tests.Hash;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HashSimdDispatchCollection
{
    public const string Name = "Hash SIMD dispatch";
}

[Collection(HashSimdDispatchCollection.Name)]
public sealed class SimdDispatchTests
{
    [Fact]
    public void IsFamilyAllowed_ScalarCeiling_RejectsWiderFamilies()
    {
        WithDispatchState(static () =>
        {
            SimdOps.ProcessIsaCeiling = SimdIsa.Scalar;

            Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.Scalar));
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.PortableVectors));
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.Avx2));
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.LoongArchLsx));
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.RiscVVector));
        });
    }

    [Fact]
    public void IsFamilyAllowed_LoongArchLsxCeiling_AllowsFamiliesAtOrAfterCeiling()
    {
        WithDispatchState(static () =>
        {
            SimdOps.ProcessIsaCeiling = SimdIsa.LoongArchLsx;

            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.LoongArchLasx));
            Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.LoongArchLsx));
            Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.RiscVVector));
            Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.Avx2));
            Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.Scalar));
        });
    }

    [Fact]
    public void IsFamilyAllowed_NoneCeiling_RestoresUnrestrictedFamilies()
    {
        WithDispatchState(static () =>
        {
            SimdOps.ProcessIsaCeiling = SimdIsa.Scalar;
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.RiscVVector));

            SimdOps.ProcessIsaCeiling = SimdIsa.None;

            Assert.Equal(SimdIsa.None, SimdOps.ProcessIsaCeiling);
            Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.LoongArchLasx));
            Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.RiscVVector));
            Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.Avx2));
            Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.Scalar));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IsFamilyAllowed_SoftwareFallbackEnabled_RejectsEveryFamily(bool processWide)
    {
        WithDispatchState(() =>
        {
            SimdOps.ProcessIsaCeiling = SimdIsa.None;
            if (processWide)
            {
                SimdOps.ProcessSoftwareFallback = true;
            }
            else
            {
                SimdOps.ForceSoftwareFallback = true;
            }

            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.Scalar));
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.PortableVectors));
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.Avx2));
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.LoongArchLsx));
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.RiscVVector));
        });
    }

    [Fact]
    public void ProcessIsaCeiling_ScalarCeiling_ForcesScalarEffectiveDispatch()
    {
        WithDispatchState(static () =>
        {
            SimdOps.ProcessIsaCeiling = SimdIsa.Scalar;

            Assert.Equal(SimdIsa.Scalar, SimdCapabilities.EffectiveIsa);
            Assert.Equal(1, SimdCapabilities.EffectiveVectorWidthBytes);

            SimdOps.ProcessIsaCeiling = SimdIsa.None;

            Assert.Equal(SimdCapabilities.ActiveIsa, SimdCapabilities.EffectiveIsa);
            Assert.Equal(SimdCapabilities.ActiveVectorWidthBytes, SimdCapabilities.EffectiveVectorWidthBytes);
        });
    }

    private static void WithDispatchState(Action action)
    {
        var previousCeiling = SimdOps.ProcessIsaCeiling;
        var previousProcessFallback = SimdOps.ProcessSoftwareFallback;
        var previousThreadFallback = SimdOps.ForceSoftwareFallback;
        try
        {
            SimdOps.ProcessIsaCeiling = SimdIsa.None;
            SimdOps.ProcessSoftwareFallback = false;
            SimdOps.ForceSoftwareFallback = false;
            action();
        }
        finally
        {
            SimdOps.ProcessIsaCeiling = previousCeiling;
            SimdOps.ProcessSoftwareFallback = previousProcessFallback;
            SimdOps.ForceSoftwareFallback = previousThreadFallback;
        }
    }
}