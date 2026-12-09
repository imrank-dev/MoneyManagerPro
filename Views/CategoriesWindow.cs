using System.Windows;
using System.Windows.Controls;
using MoneyManagerPro.Data;
using MoneyManagerPro.Models;

namespace MoneyManagerPro.Views;

public sealed class CategoriesWindow : Window
{
    private readonly Database _database;
    private readonly DataGrid _categories = new() { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, RowHeight = 38 };

    public CategoriesWindow(Database database)
    {
        _database = database;
        Title = "Categories, Subcategories & Tags - Money Manager Pro";
        Width = 900;
        Height = 620;
        MinWidth = 720;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _categories.Columns.Add(new DataGridTextColumn { Header = "TYPE", Binding = new System.Windows.Data.Binding("Type"), Width = 110 });
        _categories.Columns.Add(new DataGridTextColumn { Header = "CATEGORY", Binding = new System.Windows.Data.Binding("Category"), Width = 180 });
        _categories.Columns.Add(new DataGridTextColumn { Header = "SUBCATEGORY", Binding = new System.Windows.Data.Binding("Subcategory"), Width = 180 });
        _categories.Columns.Add(new DataGridTextColumn { Header = "TAGS", Binding = new System.Windows.Data.Binding("Tags"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _categories.Columns.Add(new DataGridTextColumn { Header = "TRANSACTIONS", Binding = new System.Windows.Data.Binding("Count"), Width = 110 });

        var add = new Button { Content = "+ Add transaction / category", Padding = new Thickness(14, 8, 14, 8), Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(45, 90, 157)), Foreground = System.Windows.Media.Brushes.White, BorderThickness = new Thickness(0) };
        add.Click += AddTransaction_Click;
        var close = new Button { Content = "Close", Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(8, 0, 0, 0) };
        close.Click += (_, _) => Close();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        actions.Children.Add(add);
        actions.Children.Add(close);

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        header.Children.Add(new TextBlock { Text = "Categories & tags", FontSize = 25, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 36, 56)) });
        header.Children.Add(new TextBlock { Text = "Review the categories, subcategories and tags used in your transaction history. Add a transaction to create a new category or tag.", TextWrapping = TextWrapping.Wrap, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(115, 129, 151)), Margin = new Thickness(0, 4, 0, 0) });

        var layout = new DockPanel { Margin = new Thickness(22) };
        var top = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(actions, Dock.Bottom);
        top.Children.Add(header);
        top.Children.Add(actions);
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(_categories);
        Content = layout;
        RefreshCategories();
    }

    private void RefreshCategories()
    {
        _categories.ItemsSource = _database.GetTransactions()
            .GroupBy(x => new { x.Type, x.Category, x.Subcategory, x.Tags })
            .Select(group => new { group.Key.Type, group.Key.Category, group.Key.Subcategory, group.Key.Tags, Count = group.Count() })
            .OrderBy(x => x.Type)
            .ThenBy(x => x.Category)
            .ThenBy(x => x.Subcategory)
            .ToList();
    }

    private void AddTransaction_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new AddTransactionWindow(_database) { Owner = (Window)Application.Current.MainWindow };
        if (dialog.ShowDialog() == true && dialog.Result is TransactionRecord transaction)
        {
            try
            {
                _database.AddTransaction(transaction);
                RefreshCategories();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not save the transaction.\n\n{ex.Message}", "Transaction error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
