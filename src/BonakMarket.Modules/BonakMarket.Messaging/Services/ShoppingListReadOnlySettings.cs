using BonakMarket.Core.Configuration;

namespace BonakMarket.Messaging.Services;

// Native settings are cached singleton objects. Return local clones and prohibit
// repair writes (for example CurrencyService's missing-primary-currency fallback).
internal sealed class ShoppingListReadOnlySettings(SettingFactory inner) : ISettingFactory
{
    private readonly Dictionary<(Type, int), ISettings> _snapshots = new();

    public T LoadSettings<T>(int storeId = 0) where T : ISettings, new() =>
        (T)LoadSettings(typeof(T), storeId);

    public async Task<T> LoadSettingsAsync<T>(int storeId = 0) where T : ISettings, new() =>
        (T)await LoadSettingsAsync(typeof(T), storeId);

    public ISettings LoadSettings(Type settingType, int storeId = 0)
    {
        var key = (settingType, storeId);
        if (!_snapshots.TryGetValue(key, out var value))
        {
            value = (ISettings)inner.LoadSettings(settingType, storeId).Clone();
            _snapshots.Add(key, value);
        }
        return value;
    }

    public async Task<ISettings> LoadSettingsAsync(Type settingType, int storeId = 0)
    {
        var key = (settingType, storeId);
        if (!_snapshots.TryGetValue(key, out var value))
        {
            value = (ISettings)(await inner.LoadSettingsAsync(settingType, storeId)).Clone();
            _snapshots.Add(key, value);
        }
        return value;
    }

    public Task<int> SaveSettingsAsync<T>(T settings, int storeId = 0) where T : ISettings, new() =>
        throw new InvalidOperationException("Saved-list evaluation cannot save settings.");
}
