using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Params.Data;

namespace VRCFaceTracking.Core.Library;

public sealed partial class UnifiedLibManager
{
    private async Task LoadCapabilityOverridesAsync(CancellationToken cancellationToken)
    {
        try
        {
            Dictionary<string, TrackingCapability>? stored = await _localSettingsService
                .ReadSettingAsync<Dictionary<string, TrackingCapability>>(CapabilityOverridesSettingKey, defaultValue: null, forceLocal: true, cancellationToken)
                .ConfigureAwait(false);
            lock (_overridesLock)
            {
                _capabilityOverrides = stored ?? [];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFailedLoadModuleCapabilityOverrides(_logger, ex.Message);
        }
    }

    private TrackingCapability? StoredCapabilityOverride(string modulePath)
    {
        lock (_overridesLock)
        {
            return _capabilityOverrides.TryGetValue(modulePath, out TrackingCapability stored) ? stored : null;
        }
    }

    private void OnAllowedCapabilitiesChanged(ModuleRuntimeInfo module)
    {
        ModuleMetadataInternal info = module.ModuleInformation;
        string path = module.SandboxModulePath;
        Dictionary<string, TrackingCapability> snapshot;
        lock (_overridesLock)
        {
            if (info.AllowedCapabilities is { } allowed)
            {
                _capabilityOverrides[path] = allowed;
            }
            else
            {
                _capabilityOverrides.Remove(path);
            }
            snapshot = new Dictionary<string, TrackingCapability>(_capabilityOverrides, StringComparer.Ordinal);
        }

        _ = SaveCapabilityOverridesAsync(snapshot, CancellationToken.None);

        if (NeedsReinitialization(module))
        {
            LogInitializedWithoutOneHalvesNow(_logger, module.ModuleClassName);
            ReinitializeModule(module);
            return;
        }

        RecomputeCapabilityAssignments();
    }

    private async Task SaveCapabilityOverridesAsync(Dictionary<string, TrackingCapability> snapshot, CancellationToken cancellationToken)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(CapabilityOverridesSettingKey, snapshot, forceLocal: true, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFailedSaveModuleCapabilityOverrides(_logger, ex.Message);
        }
    }

    public TrackingOwnershipSnapshot GetOwnershipSnapshot()
    {
        ModuleRuntimeInfo[] modules;
        lock (_modulesLock)
        {
            modules = [.. _availableSandboxModules.OrderBy(m => m.SpawnOrder)];
        }

        var claims = new List<ModuleClaim>(modules.Length);
        foreach (ModuleRuntimeInfo module in modules)
        {
            ModuleMetadataInternal info = module.ModuleInformation;
            if (module.TeardownRequested || !info.Active || info.Crashed)
            {
                continue;
            }

            claims.Add(new ModuleClaim(info.Name, module.EyeInitialized, module.ExpressionInitialized, info.AllowedCapabilities, info.EffectiveCapabilities));
        }

        return TrackingOwnershipSnapshot.Build(claims);
    }

    private void RecomputeCapabilityAssignments(TrackingCapability extraRevoked = TrackingCapability.None) =>
        _dispatcherService.Run(() => RecomputeCapabilityAssignmentsCore(extraRevoked));

    private void RecomputeCapabilityAssignmentsCore(TrackingCapability extraRevoked)
    {
        ModuleRuntimeInfo[] modules;
        lock (_modulesLock)
        {
            modules = [.. _availableSandboxModules.OrderBy(m => m.SpawnOrder)];
        }

        (TrackingCapability revoked, ModuleState eyeStatus, ModuleState expressionStatus) =
            ApplyCapabilityAssignments(modules, extraRevoked);
        EyeStatus = eyeStatus;
        ExpressionStatus = expressionStatus;

        if (revoked != TrackingCapability.None)
        {
            ResetTrackingData(revoked);
        }
    }

    internal static (TrackingCapability Revoked, ModuleState EyeStatus, ModuleState ExpressionStatus) ApplyCapabilityAssignments(
        IReadOnlyList<ModuleRuntimeInfo> modules,
        TrackingCapability extraRevoked = TrackingCapability.None)
    {
        var participants = new List<ModuleRuntimeInfo>(modules.Count);
        var candidates = new List<CapabilityCandidate>(modules.Count);
        TrackingCapability revoked = extraRevoked;
        foreach (ModuleRuntimeInfo module in modules)
        {
            ModuleMetadataInternal info = module.ModuleInformation;
            bool participates = !module.TeardownRequested && info.Active && !info.Crashed &&
                               (module.EyeInitialized || module.ExpressionInitialized);
            if (participates)
            {
                participants.Add(module);
                candidates.Add(new CapabilityCandidate(module.EyeInitialized, module.ExpressionInitialized, info.AllowedCapabilities));
            }
            else
            {
                revoked |= ApplyAssignment(info, TrackingCapability.None);
            }
        }

        TrackingCapability[] assigned = CapabilityAssigner.Assign(candidates);
        for (int i = 0; i < participants.Count; i++)
        {
            revoked |= ApplyAssignment(participants[i].ModuleInformation, assigned[i]);
        }

        ModuleState eyeStatus = participants.Any(m => m.EyeInitialized && m.ModuleInformation.UsingEye)
            ? ModuleState.Active
            : ModuleState.Uninitialized;
        ModuleState expressionStatus = participants.Any(m => m.ExpressionInitialized && m.ModuleInformation.UsingExpression)
            ? ModuleState.Active
            : ModuleState.Uninitialized;
        return (revoked, eyeStatus, expressionStatus);
    }

    internal static bool IsSuppressedByCapabilityOverride(ModuleRuntimeInfo module)
    {
        if (!module.SupportsEyeTracking && !module.SupportsExpressionTracking)
        {
            return false;
        }

        TrackingCapability allowed = module.ModuleInformation.AllowedCapabilities ?? TrackingCapability.All;
        bool eyeAllowed = module.SupportsEyeTracking && (allowed & TrackingCapabilities.EyeHalf) != TrackingCapability.None;
        bool expressionAllowed = module.SupportsExpressionTracking && (allowed & TrackingCapabilities.ExpressionHalf) != TrackingCapability.None;
        return !eyeAllowed && !expressionAllowed;
    }

    internal static bool NeedsReinitialization(ModuleRuntimeInfo module)
    {
        ModuleMetadataInternal info = module.ModuleInformation;
        TrackingCapability allowedMask = info.AllowedCapabilities ?? TrackingCapability.All;
        bool needsEye = (allowedMask & TrackingCapabilities.EyeHalf) != TrackingCapability.None && info.SupportedEye && !module.EyeInitialized;
        bool needsExpression = (allowedMask & TrackingCapabilities.ExpressionHalf) != TrackingCapability.None && info.SupportedExpression && !module.ExpressionInitialized;
        return needsEye || needsExpression;
    }

    internal static void ResetTrackingData(TrackingCapability groups)
    {
        using (UnifiedTracking.LockData())
        {
            TrackingCapabilities.ResetData(UnifiedTracking.Data, groups);
        }

        SignalCapabilityTracker.Shared.Reset();
        UnifiedTracking.MarkDataUpdated();
    }

    private static TrackingCapability ApplyAssignment(ModuleMetadataInternal info, TrackingCapability assigned)
    {
        TrackingCapability revoked = info.EffectiveCapabilities & ~assigned;
        info.EffectiveCapabilities = assigned;
        info.UsingEye = (assigned & TrackingCapabilities.EyeHalf) != TrackingCapability.None;
        info.UsingExpression = (assigned & TrackingCapabilities.ExpressionHalf) != TrackingCapability.None;
        return revoked;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to load module capability overrides: {Message}")]
    private static partial void LogFailedLoadModuleCapabilityOverrides(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Module} was initialized without one of the halves now allowed; restart modules to activate it")]
    private static partial void LogInitializedWithoutOneHalvesNow(ILogger logger, string module);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to save module capability overrides: {Message}")]
    private static partial void LogFailedSaveModuleCapabilityOverrides(ILogger logger, string message);
}
