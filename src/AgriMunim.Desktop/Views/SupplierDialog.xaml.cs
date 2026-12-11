using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Domain;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class SupplierDialog : Window
{
    private readonly AppSession _session;
    private readonly SupplierRepository _suppliers;
    private readonly Supplier _supplier;
    private readonly bool _isNew;

    public SupplierDialog(AppSession session, Supplier? supplier = null)
    {
        InitializeComponent();
        _session = session;
        _suppliers = new SupplierRepository(session.Database);
        _isNew = supplier is null;
        _supplier = supplier ?? new Supplier { StateCode = session.Profile.StateCode };

        TitleText.Text = _isNew ? "New supplier" : "Edit supplier";
        SaveButton.Content = _isNew ? "Add supplier" : "Save changes";
        CancelButton.Content = "Cancel";

        StateCombo.ItemsSource = IndianState.All;
        StateCombo.DisplayMemberPath = "Name";
        StateCombo.SelectedValuePath = "Code";
        StateCombo.SelectedValue = _supplier.StateCode;

        NameBox.Text = _supplier.Name;
        ContactBox.Text = _supplier.ContactPerson;
        MobileBox.Text = _supplier.Mobile;
        GstinBox.Text = _supplier.Gstin;
        AddressBox.Text = _supplier.AddressLine;
        CityBox.Text = _supplier.City;
        NotesBox.Text = _supplier.Notes;
        ActiveCheck.IsChecked = _supplier.IsActive;
    }

    public Supplier? Result { get; private set; }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        var supplier = new Supplier
        {
            Id = _supplier.Id,
            Name = NameBox.Text,
            ContactPerson = ContactBox.Text,
            Mobile = MobileBox.Text,
            Gstin = GstinBox.Text,
            AddressLine = AddressBox.Text,
            City = CityBox.Text,
            StateCode = StateCombo.SelectedValue is int code ? code : 0,
            Notes = NotesBox.Text,
            IsActive = ActiveCheck.IsChecked == true
        };

        try
        {
            if (_isNew)
                supplier.Id = _suppliers.Add(supplier);
            else
                _suppliers.Update(supplier);

            Result = supplier;
            DialogResult = true;
        }
        catch (InvalidOperationException ex)
        {
            MessageText.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Supplier", ex.ToString());
            MessageText.Text = "The supplier was not saved. Details are in the error log.";
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
