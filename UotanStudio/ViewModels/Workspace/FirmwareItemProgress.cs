namespace UotanStudio.ViewModels.Workspace;

internal sealed class FirmwareItemProgress(IProgress<double> itemProgress) : UotanStudio.Core.IFirmwareProgress
{
    /// <inheritdoc />
    public void Report(double percent, string message) => itemProgress.Report(percent);
}