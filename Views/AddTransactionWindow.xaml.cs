using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MoneyManagerPro.Data;
using MoneyManagerPro.Models;

namespace MoneyManagerPro.Views;

public partial class AddTransactionWindow : Window
{
    private readonly TransactionRecord? _existing;
    private readonly Database _database;
    public TransactionRecord? Result { get; private set; }

    public AddTransactionWindow(Database database, TransactionRecord? existing = null)
    {
        InitializeComponent();
        _database = database;
        _existing = existing;
        AmountLabel.Text = $"AMOUNT ({MoneyFormatter.CurrencyCode})";
        RefreshCategories(existing?.Category);
        AccountBox.ItemsSource = database.GetAccountNames(existing is not null);
        if (AccountBox.Items.Count > 0) AccountBox.SelectedIndex = 0;
        DateBox.SelectedDate = existing?.TransactionDate ?? DateTime.Today;

        if (existing is not null)
        {
            Title = "Edit transaction";
            AmountBox.Text = existing.Amount.ToString("0.00", CultureInfo.CurrentCulture);
            NoteBox.Text = existing.Note;
            PayeeBox.Text = existing.Payee; DescriptionBox.Text = existing.Description;
            SubcategoryBox.Text = existing.Subcategory; TagsBox.Text = existing.Tags;
            ReceiptBox.Text = existing.ReceiptPath; BookmarkBox.IsChecked = existing.IsBookmarked;
            SelectItem(TypeBox, existing.Type);
            SelectItem(CategoryBox, existing.Category);
            SelectItem(AccountBox, existing.Account);
        }
    }

    private void Type_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized)
            RefreshCategories();
    }

    private void RefreshCategories(string? selectedCategory = null)
    {
        var selectedType = TypeBox.SelectedItem is ComboBoxItem item ? item.Content?.ToString() ?? "Expense" : "Expense";
        CategoryBox.ItemsSource = _database.GetCategories(selectedType);
        if (!string.IsNullOrWhiteSpace(selectedCategory))
            CategoryBox.Text = selectedCategory;
        else if (CategoryBox.Items.Count > 0)
            CategoryBox.SelectedIndex = 0;
    }

    private static void SelectItem(ComboBox box, string value)
    {
        foreach (var item in box.Items)
        {
            var text = item is ComboBoxItem ci ? ci.Content?.ToString() : item?.ToString();
            if (string.Equals(text, value, StringComparison.OrdinalIgnoreCase))
            { box.SelectedItem = item; return; }
        }
        if (box.IsEditable) box.Text = value;
    }

    private static string SelectedText(ComboBox box) =>
        box.SelectedItem is ComboBoxItem ci ? ci.Content?.ToString() ?? "" : box.SelectedItem?.ToString() ?? box.Text.Trim();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!decimal.TryParse(AmountBox.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) || amount <= 0)
        {
            MessageBox.Show("Enter a valid amount greater than zero.", "Invalid amount", MessageBoxButton.OK, MessageBoxImage.Warning);
            AmountBox.Focus(); return;
        }
        var category = SelectedText(CategoryBox);
        var account = SelectedText(AccountBox);
        if (string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(account))
        { MessageBox.Show("Please select a category and account.", "Missing information", MessageBoxButton.OK, MessageBoxImage.Warning); return; }

        Result = new TransactionRecord
        {
            Id = _existing?.Id ?? 0,
            TransactionDate = DateBox.SelectedDate ?? DateTime.Today,
            Type = SelectedText(TypeBox), Category = category, Account = account,
            Amount = amount, Note = NoteBox.Text.Trim(), Payee=PayeeBox.Text.Trim(), Description=DescriptionBox.Text.Trim(),
            Subcategory=SubcategoryBox.Text.Trim(), Tags=TagsBox.Text.Trim(), ReceiptPath=ReceiptBox.Text.Trim(), IsBookmarked=BookmarkBox.IsChecked==true
        };
        DialogResult = true;
    }
    private void BrowseReceipt_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title="Select receipt or supporting document", Filter="Images and documents|*.jpg;*.jpeg;*.png;*.bmp;*.pdf;*.doc;*.docx|All files|*.*" };
        if (dialog.ShowDialog()==true)
        {
            try { ReceiptBox.Text = _database.StoreAttachment(dialog.FileName); }
            catch(Exception ex) { MessageBox.Show($"Could not copy attachment: {ex.Message}","Attachment error",MessageBoxButton.OK,MessageBoxImage.Error); }
        }
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
