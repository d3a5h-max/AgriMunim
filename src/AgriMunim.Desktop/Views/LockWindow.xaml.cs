using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AgriMunim.Core.Security;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class LockWindow : Window
{
    private const string FailuresKey = "pin.failures";
    private const string LockedUntilKey = "pin.locked_until";

    private readonly AppSession _session;
    private DispatcherTimer? _ticker;

    public LockWindow(AppSession session)
    {
        InitializeComponent();
        _session = session;
        LockTitle.Text = _session.T("lock.title");
        LockPrompt.Text = _session.T("lock.prompt");
        UnlockButton.Content = _session.T("lock.unlock");
        PinBox.Focus();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyLockout();
        PinBox.Focus();
    }

    private void OnPinKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnUnlock(sender, e);
    }

    private void OnUnlock(object sender, RoutedEventArgs e)
    {
        if (RemainingSeconds() > 0)
        {
            ApplyLockout();
            return;
        }

        if (_session.VerifyPin(PinBox.Password))
        {
            ClearFailures();
            DialogResult = true;
            return;
        }

        RecordFailure();
        ErrorText.Text = _session.T("lock.wrong");
        ErrorText.Visibility = Visibility.Visible;
        PinBox.Clear();
        PinBox.Focus();
        ApplyLockout();
    }

    private int Failures() =>
        int.TryParse(_session.Settings.Get(FailuresKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var failures)
            ? failures
            : 0;

    private DateTimeOffset LockedUntil()
    {
        var stored = _session.Settings.Get(LockedUntilKey);
        return DateTimeOffset.TryParse(stored, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until)
            ? until
            : DateTimeOffset.MinValue;
    }

    private int RemainingSeconds() => PinThrottle.RemainingSeconds(LockedUntil(), DateTimeOffset.UtcNow);

    private void RecordFailure()
    {
        var failures = Failures() + 1;
        var until = DateTimeOffset.UtcNow + PinThrottle.DelayFor(failures);
        _session.Settings.Set(FailuresKey, failures.ToString(CultureInfo.InvariantCulture));
        _session.Settings.Set(LockedUntilKey, until.ToString("O", CultureInfo.InvariantCulture));
    }

    private void ClearFailures()
    {
        _session.Settings.Set(FailuresKey, "0");
        _session.Settings.Set(LockedUntilKey, string.Empty);
        _ticker?.Stop();
        _ticker = null;
    }

    private void ApplyLockout()
    {
        var seconds = RemainingSeconds();
        if (seconds <= 0)
        {
            _ticker?.Stop();
            _ticker = null;
            UnlockButton.IsEnabled = true;
            PinBox.IsEnabled = true;
            ErrorText.Visibility = Visibility.Collapsed;
            PinBox.Focus();
            return;
        }

        UnlockButton.IsEnabled = false;
        PinBox.IsEnabled = false;
        var plural = seconds == 1 ? "second" : "seconds";
        ErrorText.Text = $"Too many wrong tries. Wait {seconds} {plural} before trying again.";
        ErrorText.Visibility = Visibility.Visible;

        _ticker ??= StartTicker();
    }

    private DispatcherTimer StartTicker()
    {
        var ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        ticker.Tick += (_, _) => ApplyLockout();
        ticker.Start();
        return ticker;
    }
}
