using System.Globalization;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Profile;

namespace UotanStudio.ViewModels.Flash;

public sealed partial class FlashViewModel
{
    private static readonly string[] MtkCommands = ["DA", "EMI", "SLA", "AUTH"];
    private MtkLoaderProfile? _mtkProfile;
    private (MtkLoaderProfile Profile, MtkDeviceInfo Identity, MtkDaProtocol Family, int? Entry)? _mtkPreview;
    private string? _mtkResourceError;
    private int _mtkResourceVersion;
    private CancellationTokenSource? _mtkValidation;
    private (FlashPartitionEntry Row, string Command, string Path)[] _mtkResources = [];

    internal static string? MtkResourceCommand(string? command) => command?.Trim().ToUpperInvariant() switch
    {
        "DA" => "DA",
        "EMI" => "EMI",
        "SLA" => "SLA",
        "AUTH" => "AUTH",
        _ => null
    };

    internal static IEnumerable<FlashPartitionEntry> MtkResourceRows(IReadOnlyList<FlashPartitionEntry> existing)
    {
        foreach (var command in MtkCommands)
        {
            var matches = existing.Where(r => MtkResourceCommand(r.Command) == command);
            foreach (var row in matches.DefaultIfEmpty())
            {
                yield return row ?? new FlashPartitionEntry { Command = command };
            }
        }
    }

    private async Task ChooseMtkDaRowAsync()
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel)
        {
            return;
        }
        var row = Partitions.FirstOrDefault(r => MtkResourceCommand(r.Command) == "DA");
        if (row is null)
        {
            row = new FlashPartitionEntry { Command = "DA" };
            Partitions.Add(row);
        }
        await ChooseMtkResourceAsync(row, "DA", topLevel);
    }

    private async Task ChooseMtkResourceAsync(FlashPartitionEntry row, string command, TopLevel topLevel)
    {
        try
        {
            var title = _localizer.GetString(command switch
            {
                "DA" => "Flash_MtkDaFile",
                "EMI" => "Flash_MtkEmiFile",
                "SLA" => "Flash_MtkKeyDir",
                _ => "Flash_MtkAuthFile"
            });
            var folder = command == "SLA";
            IReadOnlyList<IStorageItem> items = folder
                ? await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title })
                : await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title });
            if (_busy || _confirming || !Partitions.Contains(row) || MtkResourceCommand(row.Command) != command
                || items.Count != 1 || items[0].TryGetLocalPath() is not { } path)
            {
                return;
            }
            var size = folder ? string.Empty : FormatByteSize(new FileInfo(path).Length);
            var repeat = row.FilePath == path;
            row.FileName = items[0].Name;
            row.Size = size;
            row.FilePath = path;
            if (repeat)
            {
                RefreshMtkResources(force: true);
            }
            await SpecialFileRowCheck;
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            AppendError(error);
        }
    }

    private void RefreshMtkResources(bool force = false)
    {
        var resources = Partitions.Where(r => !r.IsScriptStep && MtkResourceCommand(r.Command) is not null)
            .Select(r => (Row: r, Command: MtkResourceCommand(r.Command)!, Path: r.FilePath)).ToArray();
        if (!force && _mtkResources.SequenceEqual(resources))
        {
            return;
        }
        _mtkResources = resources;
        _mtkResourceVersion++;
        _mtkValidation?.Cancel();
        _mtkProfile = null;
        _mtkPreview = null;
        _mtkEmi = null;
        _mtkAuthFile = null;
        _mtkKeyDirectory = null;
        _mtkResourceError = null;
        foreach (var (row, _, _) in resources)
        {
            row.StatusText = string.Empty;
        }
        var populated = resources.Where(r => r.Path.Length > 0).ToArray();
        if (populated.Length != 0)
        {
            _mtkResourceError = "Flash_LoaderChecking";
            SpecialFileRowCheck = ValidateMtkResourcesAsync(populated, _mtkResourceVersion);
        }
        if (_surface is not null)
        {
            UpdateEdlButton();
        }
    }

    private async Task ValidateMtkResourcesAsync((FlashPartitionEntry Row, string Command, string Path)[] resources, int version)
    {
        using var cancellation = new CancellationTokenSource();
        _mtkValidation = cancellation;
        string? errorKey = null;
        try
        {
            foreach (var group in resources.GroupBy(item => item.Command))
            {
                if (group.Count() != 1)
                {
                    errorKey = "Flash_MtkDuplicateResource";
                    foreach (var duplicate in group)
                    {
                        duplicate.Row.StatusText = _localizer.GetString(errorKey);
                    }
                    continue;
                }
                var (row, command, path) = group.First();
                try
                {
                    var valid = command == "SLA" ? Directory.Exists(path) : File.Exists(path);
                    if (valid && command == "DA")
                    {
                        row.StatusText = _localizer.GetString("Flash_LoaderChecking");
                        var verdict = await InspectMtkLoaderAsync(path, cancellation.Token);
                        cancellation.Token.ThrowIfCancellationRequested();
                        _mtkProfile = verdict.MtkProfile;
                        valid = verdict.Valid;
                        if (_surface is not null)
                        {
                            if (valid)
                            {
                                LogLoaderAccepted(Path.GetFileName(path), verdict);
                            }
                            else
                            {
                                LogLoaderRejected(Path.GetFileName(path), verdict);
                            }
                        }
                    }
                    else if (valid && command == "EMI")
                    {
                        var emi = await Task.Run(() => ReadEmi(path), cancellation.Token);
                        cancellation.Token.ThrowIfCancellationRequested();
                        _mtkEmi = emi;
                    }
                    else if (valid && command == "SLA")
                    {
                        _mtkKeyDirectory = path;
                    }
                    else if (valid && command == "AUTH")
                    {
                        _mtkAuthFile = path;
                    }
                    if (command == "DA")
                    {
                        PublishLoaderStatus(row, LoaderTarget.MtkPreloader, valid);
                    }
                    else
                    {
                        row.StatusText = _localizer.GetString(valid ? "Flash_MtkResourceReady" : "Flash_MtkResourceInvalid");
                    }
                    if (!valid)
                    {
                        errorKey ??= command == "DA" ? "Flash_LoaderInvalidStatus" : "Flash_MtkResourceInvalid";
                    }
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    errorKey ??= "Flash_MtkResourceInvalid";
                    row.StatusText = _localizer.GetString("Flash_MtkResourceInvalid");
                    if (_surface is not null)
                    {
                        AppendError(ex);
                    }
                }
            }
            if (version == _mtkResourceVersion)
            {
                _mtkResourceError = errorKey;
                if (_surface is not null)
                {
                    UpdateEdlButton();
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_mtkValidation, cancellation))
            {
                _mtkValidation = null;
            }
        }
    }

    internal static int? FindMtkEntry(MtkLoaderProfile profile, MtkDeviceInfo identity, MtkDaProtocol family,
        MtkDaIdentityMatch policy = MtkDaIdentityMatch.Exact)
    {
        if (family != MtkDaProtocol.LegacyIoT)
        {
            return MtkMatchedEntry(profile.SelectEntry(identity, policy));
        }
        try
        {
            return MtkBootstrap.MatchLegacyIoTEntry(profile, identity, policy);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    private string FormatMtkMatch(int index, MtkDeviceInfo identity) =>
        string.Format(CultureInfo.InvariantCulture, _localizer.GetString("Flash_MtkLoaderEntry"),
            index, identity.HardwareCode.ToString("X4"), identity.HardwareSubCode.ToString("X4"),
            $"{identity.HardwareVersion}.{identity.SoftwareVersion}");

    internal string? RefreshMtkMatch(MtkDeviceInfo? identity, MtkDaProtocol family)
    {
        var error = _mtkResourceError;
        var text = _localizer.GetString(error ?? "Flash_MtkAwaitMatch");
        if (_mtkProfile is { } profile)
        {
            var row = _mtkResources.First(item => item.Command == "DA" && item.Path.Length != 0).Row;
            if (identity is null)
            {
                text = _localizer.GetString("Flash_MtkAwaitMatch");
                PublishLoaderStatus(row, LoaderTarget.MtkPreloader, valid: true);
            }
            else
            {
                if (_mtkPreview is not { } preview || preview.Profile != profile || preview.Identity != identity || preview.Family != family)
                {
                    _mtkPreview = (profile, identity, family, FindMtkEntry(profile, identity, family));
                }
                if (_mtkPreview.Value.Entry is { } index)
                {
                    text = FormatMtkMatch(index, identity);
                }
                else
                {
                    error = "Flash_MtkNoMatch";
                    text = _localizer.GetString(error);
                }
                row.StatusText = text;
            }
        }
        if (_surface is not null)
        {
            Field<TextBlock>("MtkMatchText").Text = text;
        }
        return error;
    }
}