using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Helpers;
using VRCFaceTracking.Models;

namespace VRCFaceTracking.Services;

internal sealed partial class LocalSettingsService : ILocalSettingsService, IDisposable
{
    private const string DefaultApplicationDataFolder = "VRCFaceTracking/ApplicationData";
    private const string DefaultLocalSettingsFile = "LocalSettings.json";

    private readonly IFileService _fileService;
    private readonly LocalSettingsOptions _options;
    private readonly ILogger<LocalSettingsService> _logger;

    private readonly string _localApplicationData = Core.Utils.PersistentDataDirectory;
    private readonly string _applicationDataFolder;
    private readonly string _localSettingsFile;

    private IDictionary<string, object> _settings;

    private volatile bool _isInitialized;
    private readonly SemaphoreSlim _initSemaphore = new(1, 1);
    private readonly Lock _settingsLock = new();
    private readonly Dictionary<object, int> _loading = new(ReferenceEqualityComparer.Instance);

    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly CancellationToken _disposeToken;
    private int _disposed;
    private long _saveGeneration;
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    public LocalSettingsService(IFileService fileService, IOptions<LocalSettingsOptions> options, ILogger<LocalSettingsService> logger)
    {
        _fileService = fileService;
        _options = options.Value;
        _logger = logger;
        _disposeToken = _disposeCts.Token;

        _applicationDataFolder = Path.Combine(_localApplicationData, _options.ApplicationDataFolder ?? DefaultApplicationDataFolder);
        _localSettingsFile = _options.LocalSettingsFile ?? DefaultLocalSettingsFile;

        _settings = new Dictionary<string, object>(StringComparer.Ordinal);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _disposeCts.Cancel();
        bool acquiredWrite = _semaphore.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);
        bool acquiredInit = _initSemaphore.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);
        try
        {
            _disposeCts.Dispose();
        }
        finally
        {
            if (acquiredWrite)
            {
                _semaphore.Dispose();
            }

            if (acquiredInit)
            {
                _initSemaphore.Dispose();
            }
        }
    }

    private CancellationTokenSource? TryCreateLinkedTokenSource(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return null;
        }

        try
        {
            return CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeToken);
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
        {
            return null;
        }
    }

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (_isInitialized || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        using CancellationTokenSource? linkedCts = TryCreateLinkedTokenSource(cancellationToken);
        if (linkedCts == null)
        {
            return;
        }

        try
        {
            await _initSemaphore.WaitAsync(linkedCts.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException && Volatile.Read(ref _disposed) != 0 && !cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            if (_isInitialized || Volatile.Read(ref _disposed) != 0)
            {
                return;
            }
            await InitializeCoreAsync(linkedCts.Token);
            _isInitialized = true;
        }
        catch (OperationCanceledException) when (Volatile.Read(ref _disposed) != 0 && !cancellationToken.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            _initSemaphore.Release();
        }
    }

    private async Task InitializeCoreAsync(CancellationToken cancellationToken)
    {
        string backupFile = _localSettingsFile + ".bak";
        string mainPath = Path.Combine(_applicationDataFolder, _localSettingsFile);
        string backupPath = Path.Combine(_applicationDataFolder, backupFile);

        IDictionary<string, object>? loaded = await Task.Run(() => TestSettingsFileRead(_localSettingsFile), cancellationToken);
        if (loaded == null)
        {
            LogPrimarySettingsCorrupt(_logger);
            loaded = await Task.Run(() => TestSettingsFileRead(backupFile), cancellationToken);
            if (loaded != null)
            {
                LogRestoringPrimarySettingsSessionBackup(_logger);
                Directory.CreateDirectory(_applicationDataFolder);
                File.Copy(backupPath, mainPath, overwrite: true);
            }
        }

        _settings = loaded ?? new Dictionary<string, object>(StringComparer.Ordinal);

        if (loaded == null)
        {
            LogRestoringDefaultSettings(_logger);
            await _fileService.SaveAsync(_applicationDataFolder, _localSettingsFile, _settings, cancellationToken);
        }

        if (File.Exists(mainPath))
        {
            Directory.CreateDirectory(_applicationDataFolder);
            File.Copy(mainPath, backupPath, overwrite: true);
        }
    }

    private IDictionary<string, object>? TestSettingsFileRead(string fileName)
    {
        try
        {
            return _fileService.Read<IDictionary<string, object>>(_applicationDataFolder, fileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public async Task<T?> ReadSettingAsync<T>(string key, T? defaultValue, bool forceLocal, CancellationToken cancellationToken)
    {
        await InitializeAsync(cancellationToken);

        object? obj;
        bool found;
        lock (_settingsLock)
        {
            found = _settings != null && _settings.TryGetValue(key, out _);
            obj = found ? _settings![key] : null;
        }
        return found ? await ParseSettingAsync(key, obj, defaultValue, cancellationToken) : defaultValue;
    }

    private async Task<T?> ParseSettingAsync<T>(string key, object? raw, T? defaultValue, CancellationToken cancellationToken)
    {
        try
        {
            if (raw is not string json)
            {
                LogSettingHoldsInsteadStringUsing(_logger, key, raw?.GetType().Name ?? "null");
                return defaultValue;
            }
            return await JsonText.ToObjectAsync<T>(json, cancellationToken);
        }
        catch (JsonException e)
        {
            LogSettingCouldNotParsedUsing(_logger, key, e.Message);
            return defaultValue;
        }
    }

    public async Task SaveSettingAsync<T>(string key, T value, bool forceLocal, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        await InitializeAsync(cancellationToken);

        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_settingsLock)
        {
            StoreSetting(key, value);
        }

        _ = FlushAfterDebounceAsync(Interlocked.Increment(ref _saveGeneration), _disposeToken);
    }

    public async Task LoadAsync(object target, CancellationToken cancellationToken)
    {
        BeginLoad(target);
        try
        {
            var loaded = new List<(PropertyInfo Property, object? Value)>();
            foreach ((PropertyInfo property, SavedSettingAttribute attribute) in SavedSettings(target))
            {
                object? setting = await ReadSettingAsync(attribute.SettingName, attribute.DefaultValue, attribute.ForceLocal, cancellationToken);
                loaded.Add((property, ValidatedSetting(property, attribute, setting)));
            }

            foreach ((PropertyInfo property, object? value) in loaded)
            {
                property.SetValue(target, value);
            }
        }
        finally
        {
            EndLoad(target);
        }
    }

    public async Task SaveAsync(object target, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        await InitializeAsync(cancellationToken);

        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_settingsLock)
        {
            if (_loading.ContainsKey(target))
            {
                return;
            }

            var values = new List<(string Key, object? Value)>();
            foreach ((PropertyInfo property, SavedSettingAttribute attribute) in SavedSettings(target))
            {
                object? value = property.GetValue(target);
                if (!IsPropertyValid(property, value))
                {
                    return;
                }

                values.Add((attribute.SettingName, value));
            }

            foreach ((string key, object? value) in values)
            {
                StoreSetting(key, value);
            }
        }

        await FlushAsync(cancellationToken);
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (!_isInitialized || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Interlocked.Increment(ref _saveGeneration);
        await WriteSettingsAsync(cancellationToken);
    }

    private static IEnumerable<(PropertyInfo Property, SavedSettingAttribute Attribute)> SavedSettings(object target)
    {
        foreach (PropertyInfo property in target.GetType().GetProperties())
        {
            if (property.GetCustomAttribute<SavedSettingAttribute>(inherit: false) is { } attribute)
            {
                yield return (property, attribute);
            }
        }
    }

    private object? ValidatedSetting(PropertyInfo property, SavedSettingAttribute attribute, object? setting)
    {
        Type type = property.PropertyType;
        if (setting == null && type.IsValueType && Nullable.GetUnderlyingType(type) == null)
        {
            LogSettingInvalidUsingDefault(_logger, attribute.SettingName, "null");
            return attribute.DefaultValue;
        }

        object? converted;
        try
        {
            converted = Convert.ChangeType(setting, type, CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException)
        {
            LogSettingInvalidUsingDefault(_logger, attribute.SettingName, FormatLogValue(setting));
            return attribute.DefaultValue;
        }

        if (!IsPropertyValid(property, converted))
        {
            LogSettingInvalidUsingDefault(_logger, attribute.SettingName, FormatLogValue(converted));
            return attribute.DefaultValue;
        }

        return converted;
    }

    private static bool IsPropertyValid(PropertyInfo property, object? value)
    {
        foreach (ValidationAttribute validation in property.GetCustomAttributes<ValidationAttribute>(inherit: true))
        {
            if (!validation.IsValid(value))
            {
                return false;
            }
        }

        return true;
    }

    private static string FormatLogValue(object? value)
    {
        const int MaxLength = 64;
        string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "null";
        return text.Length <= MaxLength ? text : string.Concat(text.AsSpan(0, MaxLength), "...");
    }

    private void StoreSetting(string key, object? value) => _settings[key] = JsonConvert.SerializeObject(value);

    private void BeginLoad(object target)
    {
        lock (_settingsLock)
        {
            _loading[target] = _loading.GetValueOrDefault(target) + 1;
        }
    }

    private void EndLoad(object target)
    {
        lock (_settingsLock)
        {
            int remaining = _loading[target] - 1;
            if (remaining == 0)
            {
                _loading.Remove(target);
            }
            else
            {
                _loading[target] = remaining;
            }
        }
    }

    private async Task FlushAfterDebounceAsync(long generation, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(Debounce, cancellationToken);
            if (Volatile.Read(ref _disposed) == 0 && Interlocked.Read(ref _saveGeneration) == generation)
            {
                await WriteSettingsAsync(cancellationToken);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }
    }

    private async Task WriteSettingsAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        using CancellationTokenSource? linkedCts = TryCreateLinkedTokenSource(cancellationToken);
        if (linkedCts == null)
        {
            return;
        }

        try
        {
            await _semaphore.WaitAsync(linkedCts.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            Dictionary<string, object> snapshot;
            lock (_settingsLock)
            {
                snapshot = new Dictionary<string, object>(_settings, StringComparer.Ordinal);
            }
            await _fileService.SaveAsync(_applicationDataFolder, _localSettingsFile, snapshot, linkedCts.Token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException)
        {
            if (e is IOException or UnauthorizedAccessException)
            {
                LogFailedSaveSettings(_logger, e);
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Primary settings is was corrupt")]
    private static partial void LogPrimarySettingsCorrupt(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Restoring primary settings from session backup")]
    private static partial void LogRestoringPrimarySettingsSessionBackup(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Restoring default settings")]
    private static partial void LogRestoringDefaultSettings(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Setting {Key} holds a {Type} instead of a string; using its default")]
    private static partial void LogSettingHoldsInsteadStringUsing(ILogger logger, string key, string type);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Setting {Key} could not be parsed; using its default: {Message}")]
    private static partial void LogSettingCouldNotParsedUsing(ILogger logger, string key, string message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Setting {Key} holds an invalid value {Value}; using its default")]
    private static partial void LogSettingInvalidUsingDefault(ILogger logger, string key, string value);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to save settings")]
    private static partial void LogFailedSaveSettings(ILogger logger, Exception exception);
}
