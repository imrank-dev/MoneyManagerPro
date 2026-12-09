using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MoneyManagerPro.Views;

public sealed class AboutWindow : Window
{
    public AboutWindow()
    {
        Title = "About Money Manager Pro";
        Background = (Brush)Application.Current.Resources["WindowBackground"];

        var content = new StackPanel { Margin = new Thickness(28) };
        content.Children.Add(new TextBlock
        {
            Text = "About the app",
            FontSize = 26,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)Application.Current.Resources["MainText"]
        });
        content.Children.Add(new TextBlock
        {
            Text = "Learn more about Money Manager Pro.",
            Foreground = (Brush)Application.Current.Resources["MutedText"],
            Margin = new Thickness(0, 5, 0, 22)
        });

        var identity = new Border
        {
            Background = (Brush)Application.Current.Resources["CardBackground"],
            BorderBrush = new SolidColorBrush(Color.FromRgb(227, 233, 241)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(20),
            Margin = new Thickness(0, 0, 0, 18)
        };
        var identityContent = new StackPanel();
        identityContent.Children.Add(new TextBlock
        {
            Text = "Money Manager Pro",
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)Application.Current.Resources["MainText"]
        });
        identityContent.Children.Add(new TextBlock
        {
            Text = "Personal finance management for Windows",
            FontSize = 13,
            Foreground = (Brush)Application.Current.Resources["MutedText"],
            Margin = new Thickness(0, 4, 0, 14)
        });
        identityContent.Children.Add(new TextBlock
        {
            Text = "Version 1.5.0",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["AccentBrush"]
        });
        identity.Child = identityContent;
        content.Children.Add(identity);

        content.Children.Add(Heading("APPLICATION DETAILS"));
        content.Children.Add(Detail("Created by", "Ali Imran Khan"));
        content.Children.Add(Detail("Platform", "Windows desktop application"));
        content.Children.Add(Detail("Technology", ".NET 8, WPF, C# and SQLite"));
        content.Children.Add(Detail("Purpose", "Track personal finances, accounts, budgets, income and expenses in one place."));
        content.Children.Add(Heading("FEATURES"));
        content.Children.Add(new TextBlock
        {
            Text = "Transactions and transfers · Accounts and credit cards · Budgets and reports · Recurring transactions and installments · Categories and receipts · Assets and liabilities · Local and Google Drive backup",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["MutedText"],
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 14)
        });
        content.Children.Add(new TextBlock
        {
            Text = "Your financial data is stored locally on this PC. Manage backups and restore options from Backup & Restore.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["MutedText"],
            FontSize = 11,
            Margin = new Thickness(0, 8, 0, 0)
        });

        Content = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontSize = 10,
        FontWeight = FontWeights.Bold,
        Foreground = (Brush)Application.Current.Resources["AccentBrush"],
        Margin = new Thickness(0, 8, 0, 10)
    };

    private static UIElement Detail(string label, string value)
    {
        var row = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        row.Children.Add(new TextBlock
        {
            Text = label.ToUpperInvariant(),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)Application.Current.Resources["MutedText"]
        });
        row.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 13,
            Foreground = (Brush)Application.Current.Resources["MainText"],
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        });
        return row;
    }
}
