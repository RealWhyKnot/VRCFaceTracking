using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Models;
using VRCFaceTracking.Core.Services;
using VRCFaceTracking.Strings;

namespace VRCFaceTracking.ViewModels;

internal sealed partial class ModuleRegistryViewModel : ObservableRecipient
{
    private readonly IModuleDataService _moduleDataService;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstall), nameof(CanUninstall), nameof(InstallButtonText),
        nameof(ShowModulePage), nameof(IsLegacyModule))]
    private InstallableTrackingModule? _selected;

    [ObservableProperty] private string _searchQuery = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanInteract), nameof(InstallButtonText), nameof(UninstallButtonText))]
    private ModuleOperation _operation;

    [ObservableProperty] private string _actionMessage = string.Empty;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _registryUnavailable;
    private bool _replacing;

    public ObservableCollection<InstallableTrackingModule> ModuleInfos { get; } = [];

    public IReadOnlyList<InstallableTrackingModule> FilteredModuleInfos
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public bool IsBusy => Operation != ModuleOperation.None;
    public bool CanInteract => !IsBusy && !IsLoading;
    public bool HasResults => FilteredModuleInfos.Count > 0;
    public bool CanClearSearch => !IsLoading && !HasResults && !string.IsNullOrWhiteSpace(SearchQuery);

    public bool IsLegacyModule => Selected is { AssemblyLoadPath.Length: > 0 } module && module.ModuleId == Guid.Empty;
    public bool ShowModulePage => Selected?.ModulePageUrl is { IsAbsoluteUri: true, Scheme: "https" or "http" };
    public bool CanInstall => Selected is { InstallationState: InstallState.NotInstalled or InstallState.Outdated }
        && Selected.DownloadUrl is { IsAbsoluteUri: true, Scheme: "https" or "http" } && Selected.ModuleId != Guid.Empty;
    public bool CanUninstall => Selected is { InstallationState: InstallState.Installed or InstallState.Outdated } && Selected.ModuleId != Guid.Empty;

    public string InstallButtonText => Operation == ModuleOperation.Install ? Resources.ModuleActionInstalling
        : Selected?.InstallationState == InstallState.Outdated ? Resources.ModuleActionUpdate : Resources.ModuleActionInstall;
    public string UninstallButtonText => Operation == ModuleOperation.Uninstall ? Resources.ModuleActionUninstalling : Resources.ModuleActionUninstall;

    public string SelectionHint => IsLoading ? Resources.ModuleRegistry_Loading
        : HasResults ? Resources.ModuleRegistry_NoSelection_Text
        : CanClearSearch ? Resources.ModuleRegistry_NoMatches
        : Resources.ModuleRegistry_Empty;

    public ModuleRegistryViewModel(IModuleDataService moduleDataService)
    {
        _moduleDataService = moduleDataService;
        ModuleInfos.CollectionChanged += (_, _) =>
        {
            if (!_replacing)
            {
                ApplyFilter();
            }
        };
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInteract));
        OnPropertyChanged(nameof(SelectionHint));
        OnPropertyChanged(nameof(CanClearSearch));
    }

    private void ApplyFilter()
    {
        string? query = SearchQuery?.Trim();
        InstallableTrackingModule? selected = Selected;
        FilteredModuleInfos = [.. ModuleInfos.Where(module => string.IsNullOrEmpty(query)
            || module.ModuleName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
            || module.AuthorName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)];
        Selected = selected == null ? null : FilteredModuleInfos.FirstOrDefault(module =>
            ReferenceEquals(selected, module) || (selected.ModuleId != Guid.Empty && module.ModuleId == selected.ModuleId)
            || (selected.ModuleId == Guid.Empty && module.ModuleId == Guid.Empty && selected.AssemblyLoadPath.Length > 0
                && string.Equals(selected.AssemblyLoadPath, module.AssemblyLoadPath, StringComparison.OrdinalIgnoreCase)));
        OnPropertyChanged(nameof(SelectionHint));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(CanClearSearch));
    }

    public async Task LoadModulesAsync(CancellationToken cancellationToken)
    {
        if (IsLoading)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        IsLoading = true;
        try
        {
            IEnumerable<InstallableTrackingModule> data = await _moduleDataService.GetRemoteModulesAsync(cancellationToken);
            List<InstallableTrackingModule> installed = await Task.Run(
                () => _moduleDataService.GetInstalledModules().Concat(_moduleDataService.GetLegacyModules()).ToList(),
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            List<InstallableTrackingModule> remote = [.. data.OrderByDescending(x => string.Equals(x.AuthorName, "VRCFT Team", StringComparison.Ordinal))
                .ThenBy(x => x.ModuleName, StringComparer.Ordinal)];
            RegistryUnavailable = remote.Count == 0;
            ReplaceModules(Combine(remote, installed));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            RegistryUnavailable = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static List<InstallableTrackingModule> Combine(List<InstallableTrackingModule> remote, List<InstallableTrackingModule> installed)
    {
        var byId = new Dictionary<Guid, InstallableTrackingModule>(remote.Count);
        foreach (InstallableTrackingModule module in remote)
        {
            module.InstallationState = InstallState.NotInstalled;
            if (module.ModuleId != Guid.Empty)
            {
                byId.TryAdd(module.ModuleId, module);
            }
        }

        var result = new List<InstallableTrackingModule>(installed.Count + remote.Count);
        foreach (InstallableTrackingModule module in installed)
        {
            if (byId.TryGetValue(module.ModuleId, out InstallableTrackingModule? entry))
            {
                entry.InstallationState = ModuleUpdates.IsUpdate(entry, module) ? InstallState.Outdated : InstallState.Installed;
                result.Add(entry);
            }
            else
            {
                module.InstallationState = InstallState.Installed;
                result.Add(module);
            }
        }

        result.AddRange(remote.Where(module => module.InstallationState == InstallState.NotInstalled));
        return result;
    }

    private void ReplaceModules(IEnumerable<InstallableTrackingModule> modules)
    {
        _replacing = true;
        try
        {
            ModuleInfos.Clear();
            foreach (InstallableTrackingModule module in modules)
            {
                ModuleInfos.Add(module);
            }
        }
        finally
        {
            _replacing = false;
            ApplyFilter();
        }
    }
}
