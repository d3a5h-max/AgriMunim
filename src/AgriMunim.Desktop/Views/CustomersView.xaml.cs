using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AgriMunim.Core.Domain;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class CustomersView : UserControl
{
    private readonly AppSession _session;
    private readonly CustomerRepository _customers;

    public CustomersView(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _customers = new CustomerRepository(session.Database);

        AddButton.Content = "Add customer";
        EditButton.Content = "Edit";

        Refresh();
    }

    private void Refresh()
    {
        var rows = _customers.List(SearchBox.Text);
        CustomerGrid.ItemsSource = rows;
        EmptyText.Text = "No customers yet. Add a farmer or buyer to start keeping a khata.";
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var dialog = new CustomerDialog { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        try
        {
            _customers.Add(dialog.Result);
            Refresh();
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Customers", ex.ToString());
            MessageBox.Show("The customer was not saved. Details are in the error log.", "AgriMunim");
        }
    }

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (CustomerGrid.SelectedItem is not Customer customer) return;

        var dialog = new CustomerDialog(customer) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        _customers.Update(dialog.Result);
        Refresh();
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e) => OnEdit(sender, e);
}
