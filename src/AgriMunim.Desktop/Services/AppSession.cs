using AgriMunim.Core.Domain;
using AgriMunim.Core.Localization;
using AgriMunim.Core.Security;
using AgriMunim.Data;

namespace AgriMunim.Desktop.Services;

/// <summary>Everything the open windows share: one database, one profile, one language.</summary>
public sealed class AppSession
{
    public AppSession(AppDatabase database, AppLogger logger)
    {
        Database = database;
        Logger = logger;
        Business = new BusinessRepository(database);
        Settings = new SettingsRepository(database);
        Profile = Business.Load() ?? new BusinessProfile();
    }

    public AppDatabase Database { get; }

    public AppLogger Logger { get; }

    public BusinessRepository Business { get; }

    public SettingsRepository Settings { get; }

    public BusinessProfile Profile { get; private set; }

    public bool PinRequired => !string.IsNullOrEmpty(Business.GetPinHash());

    public void Reload() => Profile = Business.Load() ?? new BusinessProfile();

    public string T(string key) => AppStrings.T(Profile.Language, key);

    public bool VerifyPin(string pin) => PinHasher.Verify(pin, Business.GetPinHash());

    public void SaveProfile(BusinessProfile profile)
    {
        Business.Save(profile);
        Reload();
    }

    public void SetPin(string? pin) =>
        Business.SetPinHash(string.IsNullOrEmpty(pin) ? null : PinHasher.Hash(pin));
}
