using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MoneyManagerPro.Data;
using MoneyManagerPro.Models;

namespace MoneyManagerPro.Views;

public sealed class DocumentsWindow : Window
{
    private readonly DataGrid _documents = new() { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, RowHeight = 38 };

    public DocumentsWindow(Database database)
    {
        Title = "Documents & Receipts - Money Manager Pro";
        Width = 900;
        Height = 600;
        MinWidth = 700;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = System.Windows.Media.Brushes.WhiteSmoke;

        _documents.Columns.Add(new DataGridTextColumn { Header = "DATE", Binding = new System.Windows.Data.Binding("TransactionDate") { StringFormat = "dd MMM yyyy" }, Width = 130 });
        _documents.Columns.Add(new DataGridTextColumn { Header = "CATEGORY", Binding = new System.Windows.Data.Binding("Category"), Width = 150 });
        _documents.Columns.Add(new DataGridTextColumn { Header = "TYPE", Binding = new System.Windows.Data.Binding("Type"), Width = 100 });
        _documents.Columns.Add(new DataGridTextColumn { Header = "ATTACHMENT", Binding = new System.Windows.Data.Binding("ReceiptPath"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _documents.ItemsSource = database.GetTransactions().Where(x => !string.IsNullOrWhiteSpace(x.ReceiptPath)).ToList();

        var open = new Button { Content = "Open selected document", Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0) };
        open.Click += OpenSelected_Click;
        var close = new Button { Content = "Close", Padding = new Thickness(14, 8, 14, 8) };
        close.Click += (_, _) => Close();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        actions.Children.Add(open);
        actions.Children.Add(close);

        var layout = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(actions, Dock.Bottom);
        layout.Children.Add(actions);
        layout.Children.Add(_documents);
        Content = layout;
    }

    private void OpenSelected_Click(object? sender, RoutedEventArgs e)
    {
        if (_documents.SelectedItem is not TransactionRecord selected)
        {
            MessageBox.Show(Application.Current.MainWindow, "Select a transaction with an attached document.", "Documents", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!File.Exists(selected.ReceiptPath))
        {
            MessageBox.Show(Application.Current.MainWindow, "The attached document could not be found at its saved location.", "Document not found", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(selected.ReceiptPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(Application.Current.MainWindow, $"Could not open the document.\n\n{ex.Message}", "Document error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
