namespace UotanStudio.Core;

internal sealed class FirmwareProgressAdapter(IFirmwareProgress sink, string label) : IProgress<double>
{
    private readonly IFirmwareProgress _sink = sink;
    private readonly string _label = label;

    /// <inheritdoc/>
    public void Report(double value) => _sink.Report(value * 100, _label);
}

internal sealed class CallbackProgress<T>(Action<T> report) : IProgress<T>
{
    private readonly Action<T> _report = report;

    /// <inheritdoc/>
    public void Report(T value) => _report(value);
}