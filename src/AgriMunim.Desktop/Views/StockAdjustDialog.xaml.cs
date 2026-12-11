using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class StockAdjustDialog : Window
{
    private readonly AppSession _session;
    private readonly Product _product;
    private readonly ProductRepository _products;

    public StockAdjustDialog(AppSession session, Product product, long? batchId = null, int reasonIndex = 0)
    {
        InitializeComponent();
        _session = session;
        _product = product;
        _products = new ProductRepository(session.Database);

        Title = session.T("stock.adjust");
        ProductLine.Text = $"{product.Name} - {Units.Label(product.Unit)}";
        BatchLabel.Text = session.T("stock.batch");
        ReasonLabel.Text = session.T("stock.reason");
        StateLabel.Text = session.T("stock.batchState");
        NoteLabel.Text = session.T("stock.note");
        CancelButton.Content = session.T("common.cancel");
        SaveButton.Content = session.T("common.save");
        ReasonAdjustItem.Content = session.T("stock.reasonAdjust");
        ReasonDamageItem.Content = session.T("stock.reasonDamage");
        ReasonExpiryItem.Content = session.T("stock.reasonExpiry");
        StateKeepItem.Content = session.T("stock.stateKeep");
        StateDamagedItem.Content = session.T("stock.stateDamaged");
        StateRecalledItem.Content = session.T("stock.stateRecalled");

        BatchCombo.ItemsSource = _products.Batches(product.Id)
            .Select(batch => new BatchChoice(batch, Describe(batch)))
            .ToList();

        ReasonCombo.SelectedIndex = 0;
        StateCombo.SelectedIndex = 0;

        if (BatchCombo.Items.Count == 0)
        {
            HintText.Text = session.T("stock.noBatches");
            SaveButton.IsEnabled = false;
            return;
        }

        var choices = (List<BatchChoice>)BatchCombo.ItemsSource;
        BatchCombo.SelectedItem = batchId is null
            ? choices[0]
            : choices.FirstOrDefault(choice => choice.Batch.Id == batchId) ?? choices[0];

        ReasonCombo.SelectedIndex = Math.Clamp(reasonIndex, 0, 2);
        UpdateHint();

        QuantityBox.Focus();
    }

    private BatchChoice? Choice => BatchCombo.SelectedItem as BatchChoice;

    private string Describe(ProductBatch batch)
    {
        var number = string.IsNullOrWhiteSpace(batch.BatchNumber) ? _session.T("stock.batchNumber") : batch.BatchNumber;
        var quantity = $"{batch.Quantity.ToString("0.###", CultureInfo.InvariantCulture)} {Units.Label(_product.Unit)}";
        var expiry = batch.ExpiryDate is null ? string.Empty : $" - {_session.T("stock.expiry")} {batch.ExpiryDate:dd MMM yyyy}";
        return $"{number}: {quantity}{expiry}";
    }

    private void OnBatchChanged(object sender, SelectionChangedEventArgs e) => UpdateHint();

    private void OnReasonChanged(object sender, SelectionChangedEventArgs e) => UpdateHint();

    private void UpdateHint()
    {
        MessageText.Text = string.Empty;
        if (Choice is null) return;

        var batch = Choice.Batch;
        var current = batch.Quantity.ToString("0.###", CultureInfo.InvariantCulture);

        if (ReasonCombo.SelectedIndex == 0)
        {
            QuantityLabel.Text = _session.T("stock.counted");
            HintText.Text = string.Format(_session.T("stock.countedHint"), current);
        }
        else
        {
            QuantityLabel.Text = _session.T("stock.qtyToRemove");
            HintText.Text = string.Format(_session.T("stock.writeOffHint"), current);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;
        if (Choice is null) return;

        var batch = Choice.Batch;
        var isCorrection = ReasonCombo.SelectedIndex == 0;

        if (!decimal.TryParse(QuantityBox.Text?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var entered) || entered < 0)
        {
            MessageText.Text = _session.T("stock.quantityInvalid");
            return;
        }

        var reason = ReasonCombo.SelectedIndex switch
        {
            1 => StockMovementType.Damage,
            2 => StockMovementType.ExpiryWriteOff,
            _ => StockMovementType.Adjustment
        };

        decimal change;
        if (isCorrection)
        {
            change = entered - batch.Quantity;
            if (change == 0)
            {
                MessageText.Text = _session.T("stock.noChange");
                return;
            }
        }
        else
        {
            if (entered <= 0)
            {
                MessageText.Text = _session.T("stock.quantityInvalid");
                return;
            }
            if (entered > batch.Quantity)
            {
                MessageText.Text = string.Format(_session.T("stock.tooMuchToRemove"), batch.Quantity.ToString("0.###", CultureInfo.InvariantCulture));
                return;
            }
            change = -entered;
        }

        var note = NoteBox.Text?.Trim() ?? string.Empty;
        if (reason == StockMovementType.Damage && note.Length == 0) note = _session.T("stock.reasonDamage");
        if (reason == StockMovementType.ExpiryWriteOff && note.Length == 0) note = _session.T("stock.reasonExpiry");
        if (reason == StockMovementType.Adjustment && note.Length == 0) note = _session.T("stock.reasonAdjust");

        try
        {
            _products.ApplyMovement(_product.Id, batch.Id, reason, change, note);

            var state = StateCombo.SelectedIndex switch
            {
                1 => (BatchState?)BatchState.Damaged,
                2 => BatchState.Recalled,
                _ => null
            };
            if (state is not null) _products.SetBatchState(batch.Id, state.Value);
        }
        catch (Exception ex)
        {
            _session.Logger.Error("StockAdjust", ex.ToString());
            MessageText.Text = _session.T("stock.adjustFailed");
            return;
        }

        DialogResult = true;
    }

    private sealed record BatchChoice(ProductBatch Batch, string Title)
    {
        public override string ToString() => Title;
    }
}
