using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Gst;
using AgriMunim.Core.Security;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class SettingsView : UserControl
{
    private readonly AppSession _session;

    public SettingsView(AppSession session)
    {
        InitializeComponent();
        _session = session;

        TitleText.Text = session.T("settings.title");
        ProfileTitle.Text = session.T("settings.profile");
        SaveButton.Content = session.T("common.save");

        StateCombo.ItemsSource = IndianState.All;
        var profile = session.Profile;

        ShopNameBox.Text = profile.ShopName;
        OwnerBox.Text = profile.OwnerName;
        MobileBox.Text = profile.MobileNumber;
        AddressBox.Text = profile.AddressLine1;
        CityBox.Text = profile.City;
        PinBox.Text = profile.PinCode;
        GstinBox.Text = profile.Gstin ?? string.Empty;
        PrefixBox.Text = profile.InvoicePrefix;
        SelectState(profile.StateCode);
        SelectPaper(profile.PaperSize);

        PinStatus.Text = session.PinRequired ? session.T("settings.pin") : session.T("settings.pinNone");
        SupportPhoneBox.Text = session.Settings.Get("support_phone") ?? string.Empty;
        SupportWhatsAppBox.Text = session.Settings.Get("support_whatsapp") ?? string.Empty;

        BackupTitle.Text = "Backup and restore";
        BackupButton.Content = "Create backup";
        RestoreButton.Content = "Restore from backup";
        ReminderDaysBox.Text = session.Settings.Get("backup_remind_days") ?? "15";
        ShowLastBackup();
    }

    private void ShowLastBackup()
    {
        var stored = _session.Settings.Get("backup_last_at");
        BackupStatus.Text = DateTimeOffset.TryParse(stored, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var when)
            ? $"Last backup: {when.ToLocalTime().ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture)}"
            : "No backup has been made yet.";
    }

    private void OnBackup(object sender, RoutedEventArgs e)
    {
        BackupMessage.Text = string.Empty;
        var password = BackupPasswordBox.Password;
        if (password.Length < 6)
        {
            BackupMessage.Text = "Use a backup password of at least 6 characters.";
            return;
        }

        if (password != BackupConfirmBox.Password)
        {
            BackupMessage.Text = "The two passwords do not match.";
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save backup",
            Filter = "AgriMunim backup (*.agribackup)|*.agribackup",
            FileName = $"agrimunim-backup-{DateTime.Now:yyyyMMdd-HHmm}.agribackup",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        try
        {
            var bytes = EncryptedBackup.Create(_session.Database, password, _session.Profile.ShopName);
            File.WriteAllBytes(dialog.FileName, bytes);
            _session.Settings.Set("backup_last_at", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            RememberReminderDays();
            BackupPasswordBox.Clear();
            BackupConfirmBox.Clear();
            ShowLastBackup();
            BackupMessage.Foreground = (System.Windows.Media.Brush)FindResource("Brand");
            BackupMessage.Text = $"Backup saved to {dialog.FileName}";
            _session.Logger.Info("Backup", $"Backup created at {dialog.FileName}");
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Backup", ex.ToString());
            BackupMessage.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
            BackupMessage.Text = "The backup could not be saved. Details are in the error log.";
        }
    }

    private void OnRestore(object sender, RoutedEventArgs e)
    {
        BackupMessage.Text = string.Empty;

        if (_session.PinRequired && new LockWindow(_session) { Owner = Window.GetWindow(this) }.ShowDialog() != true)
        {
            BackupMessage.Text = "The restore needs the owner PIN.";
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a backup",
            Filter = "AgriMunim backup (*.agribackup)|*.agribackup|All files (*.*)|*.*"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        var password = BackupPasswordBox.Password;
        if (password.Length == 0)
        {
            BackupMessage.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
            BackupMessage.Text = "Type the backup password first.";
            return;
        }

        if (MessageBox.Show(
                Window.GetWindow(this),
                "Restoring replaces all current records with the backup. A copy of the current data is kept. Continue?",
                "Restore backup",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        try
        {
            var bytes = File.ReadAllBytes(dialog.FileName);
            var safety = EncryptedBackup.Restore(_session.Database, bytes, password);
            _session.Reload();
            ShowLastBackup();
            BackupMessage.Foreground = (System.Windows.Media.Brush)FindResource("Brand");
            BackupMessage.Text = $"Backup restored. The previous data was kept at {safety}. Restart the app to reload every screen.";
            _session.Logger.Info("Backup", $"Restored from {dialog.FileName}; previous data at {safety}");
        }
        catch (InvalidOperationException ex)
        {
            BackupMessage.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
            BackupMessage.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Backup", ex.ToString());
            BackupMessage.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
            BackupMessage.Text = "The backup could not be restored. Details are in the error log.";
        }
    }

    private void RememberReminderDays()
    {
        if (int.TryParse(ReminderDaysBox.Text.Trim(), out var days) && days is >= 1 and <= 365)
        {
            _session.Settings.Set("backup_remind_days", days.ToString(CultureInfo.InvariantCulture));
        }
    }

    private void SelectState(int code)
    {
        foreach (var option in StateCombo.ItemsSource.Cast<IndianStateOption>())
        {
            if (option.Code != code) continue;
            StateCombo.SelectedItem = option;
            return;
        }
    }

    private void SelectPaper(string paper)
    {
        foreach (var item in PaperCombo.Items.Cast<ComboBoxItem>())
        {
            if (string.Equals(item.Content?.ToString(), paper, StringComparison.OrdinalIgnoreCase))
            {
                item.IsSelected = true;
                return;
            }
        }
        ((ComboBoxItem)PaperCombo.Items[0]).IsSelected = true;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        if (string.IsNullOrWhiteSpace(ShopNameBox.Text) || string.IsNullOrWhiteSpace(OwnerBox.Text))
        {
            MessageText.Text = "Shop name and owner name are required. Nothing was saved.";
            return;
        }

        if (MobileBox.Text.Length != 10 || !MobileBox.Text.All(char.IsAsciiDigit))
        {
            MessageText.Text = "Mobile number must be 10 digits. Nothing was saved.";
            return;
        }

        if (StateCombo.SelectedItem is not IndianStateOption state)
        {
            MessageText.Text = "Please select the state. Nothing was saved.";
            return;
        }

        var gstin = GstinBox.Text.Trim().ToUpperInvariant();
        if (gstin.Length > 0 && Gstin.Validate(gstin) != GstinCheck.Valid)
        {
            MessageText.Text = "The GSTIN is not valid. Nothing was saved.";
            return;
        }

        var changingPin = RemovePinCheck.IsChecked == true || NewPinBox.Password.Length > 0;
        if (changingPin && _session.PinRequired && !_session.VerifyPin(CurrentPinBox.Password))
        {
            MessageText.Text = "Enter the current PIN before changing or removing it. Nothing was saved.";
            return;
        }

        if (RemovePinCheck.IsChecked != true && NewPinBox.Password.Length > 0)
        {
            if (!PinHasher.IsAcceptablePin(NewPinBox.Password) || NewPinBox.Password != ConfirmPinBox.Password)
            {
                MessageText.Text = "The PIN must be 4 to 6 digits and both entries must match. Nothing was saved.";
                return;
            }
        }

        var profile = _session.Profile;
        profile.ShopName = ShopNameBox.Text.Trim();
        profile.OwnerName = OwnerBox.Text.Trim();
        profile.MobileNumber = MobileBox.Text.Trim();
        profile.AddressLine1 = AddressBox.Text.Trim();
        profile.City = CityBox.Text.Trim();
        profile.PinCode = PinBox.Text.Trim();
        profile.StateCode = state.Code;
        profile.Gstin = gstin.Length == 0 ? null : gstin;
        profile.InvoicePrefix = string.IsNullOrWhiteSpace(PrefixBox.Text) ? "INV" : PrefixBox.Text.Trim().ToUpperInvariant();
        profile.PaperSize = (PaperCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "A4";

        var problems = profile.Validate();
        if (problems.Count > 0)
        {
            MessageText.Text = string.Join(" ", problems) + " Nothing was saved.";
            return;
        }

        try
        {
            _session.SaveProfile(profile);

            if (RemovePinCheck.IsChecked == true)
                _session.SetPin(null);
            else if (NewPinBox.Password.Length > 0)
                _session.SetPin(NewPinBox.Password);

            _session.Settings.Set("support_phone", SupportPhoneBox.Text.Trim());
            _session.Settings.Set("support_whatsapp", SupportWhatsAppBox.Text.Trim());

            PinStatus.Text = _session.PinRequired ? _session.T("settings.pin") : _session.T("settings.pinNone");
            NewPinBox.Clear();
            ConfirmPinBox.Clear();
            CurrentPinBox.Clear();
            RemovePinCheck.IsChecked = false;
            MessageText.Text = _session.T("settings.saved");
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Settings", ex.ToString());
            MessageText.Text = "Nothing was saved. Details are in the error log.";
        }
    }
}
