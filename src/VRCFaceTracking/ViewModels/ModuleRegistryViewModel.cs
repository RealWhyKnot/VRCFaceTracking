using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Models;
using VRCFaceTracking.Core.Services;

namespace VRCFaceTracking.ViewModels;

internal sealed partial class ModuleRegistryViewModel : ObservableRecipient
{
    private readonly IModuleDataService _moduleDataService;
    [ObservableProperty] private InstallableTrackingModule? _selected;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _canInstall;
    [ObservableProperty] private bool _canUninstall;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _installButtonText = Strings.Resources.ModuleActionInstall;
    [ObservableProperty] private string _uninstallButtonText = Strings.Resources.ModuleActionUninstall;
    private bool _loading;
    private bool _suppressFilter;

    public ObservableCollection<InstallableTrackingModule> ModuleInfos { get; } = [];
    public ObservableCollection<InstallableTrackingModule> FilteredModuleInfos { get; } = [];

    public ModuleRegistryViewModel(IModuleDataService moduleDataService)
    {
        _moduleDataService = moduleDataService;
        ModuleInfos.CollectionChanged += (_, _) =>
        {
            if (!_suppressFilter)
            {
                ApplyFilter();
            }
        };
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    partial void OnSelectedChanged(InstallableTrackingModule? value) => RefreshActionState();

    public void RefreshActionState()
    {
        InstallState? state = Selected?.InstallationState;
        CanInstall = state is not null and not InstallState.Installed;
        CanUninstall = state is InstallState.Installed or InstallState.Outdated;
        IsBusy = false;
        InstallButtonText = Strings.Resources.ModuleActionInstall;
        UninstallButtonText = Strings.Resources.ModuleActionUninstall;
    }

    private void ApplyFilter()
    {
        string? query = SearchQuery?.Trim();
        var desired = new List<InstallableTrackingModule>(ModuleInfos.Count);
        for (int i = 0; i < ModuleInfos.Count; i++)
        {
            InstallableTrackingModule module = ModuleInfos[i];
            if (string.IsNullOrEmpty(query)
                || (module.ModuleName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || (module.AuthorName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                desired.Add(module);
            }
        }

        var desiredSet = new HashSet<InstallableTrackingModule>(desired);
        for (int i = FilteredModuleInfos.Count - 1; i >= 0; i--)
        {
            if (!desiredSet.Contains(FilteredModuleInfos[i]))
            {
                FilteredModuleInfos.RemoveAt(i);
            }
        }

        if (FilteredModuleInfos.Count == 0)
        {
            for (int i = 0; i < desired.Count; i++)
            {
                FilteredModuleInfos.Add(desired[i]);
            }

            return;
        }

        for (int i = 0; i < desired.Count; i++)
        {
            InstallableTrackingModule module = desired[i];
            if (i < FilteredModuleInfos.Count && ReferenceEquals(FilteredModuleInfos[i], module))
            {
                continue;
            }

            int current = FilteredModuleInfos.IndexOf(module);
            if (current < 0)
            {
                FilteredModuleInfos.Insert(i, module);
            }
            else if (current != i)
            {
                FilteredModuleInfos.Move(current, i);
            }
        }
    }

    public async Task LoadModulesAsync(CancellationToken cancellationToken)
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        _suppressFilter = true;

        try
        {
            ModuleInfos.Clear();

            IEnumerable<InstallableTrackingModule> data = await _moduleDataService.GetRemoteModulesAsync(cancellationToken);

            var remoteModules = data
                .OrderByDescending(x => string.Equals(x.AuthorName, "VRCFT Team", StringComparison.Ordinal))
                .ThenBy(x => x.ModuleName, StringComparer.Ordinal)
                .ToList();
            var byId = new Dictionary<Guid, InstallableTrackingModule>(remoteModules.Count);
            foreach (InstallableTrackingModule module in remoteModules)
            {
                module.InstallationState = InstallState.NotInstalled;
                ModuleInfos.Add(module);
                if (module.ModuleId != Guid.Empty)
                {
                    byId.TryAdd(module.ModuleId, module);
                }
            }

            List<InstallableTrackingModule> installedModules = await Task.Run(
                () => _moduleDataService.GetInstalledModules().Concat(_moduleDataService.GetLegacyModules()).ToList(),
                cancellationToken);
            foreach (InstallableTrackingModule installedModule in installedModules)
            {
                if (!byId.TryGetValue(installedModule.ModuleId, out InstallableTrackingModule? remoteModule))
                {
                    installedModule.InstallationState = InstallState.Installed;
                    ModuleInfos.Insert(0, installedModule);
                }
                else
                {
                    remoteModule.InstallationState = ModuleUpdates.IsUpdate(remoteModule, installedModule)
                        ? InstallState.Outdated
                        : InstallState.Installed;
                    ModuleInfos.Move(ModuleInfos.IndexOf(remoteModule), 0);
                }
            }
        }
        finally
        {
            _suppressFilter = false;
            _loading = false;
            ApplyFilter();
        }
    }
}
