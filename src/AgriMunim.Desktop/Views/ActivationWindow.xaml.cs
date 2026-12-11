using System.Windows;
using System.Windows.Input;
using AgriMunim.Core.Security;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class ActivationWindow : Window
{
    private readonly string _machineId;

    public ActivationWindow()
    {
        InitializeComponent();
        _machineId = License.MachineId(MachineIdentity.Seed());
        MachineIdBox.Text = _machineId;
    }

    private void OnMachineIdFocused(object sender, KeyboardFocusChangedEventArgs e) => MachineIdBox.SelectAll();

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(_machineId);
        CopyButton.Content = "Copied";
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnActivate(sender, e);
    }

    private void OnActivate(object sender, RoutedEventArgs e)
    {
        if (License.IsValid(_machineId, KeyBox.Text))
        {
            LicenseFile.Save(_machineId, KeyBox.Text.Trim());
            DialogResult = true;
            return;
        }

        ErrorText.Text = "That key is not valid for this PC. Check it and try again.";
        ErrorText.Visibility = Visibility.Visible;
        KeyBox.SelectAll();
        KeyBox.Focus();
    }

    private void OnClose(object sender, RoutedEventArgs e) => DialogResult = false;
}
