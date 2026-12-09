using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MoneyManagerPro.Data;
using MoneyManagerPro.Models;

namespace MoneyManagerPro.Views;

public sealed class SettingsWindow : Window
{
    public event EventHandler? SettingsSaved;
    private readonly Database _database;
    private readonly UserRecord _user;
    private readonly ComboBox _currency = new() { MinWidth = 250, Margin = new Thickness(0, 5, 0, 14) };

    private readonly PasswordBox _currentPassword = new() { Margin = new Thickness(0, 5, 0, 10), Padding = new Thickness(8) };
    private readonly PasswordBox _newPassword = new() { Margin = new Thickness(0, 5, 0, 10), Padding = new Thickness(8) };
    private readonly PasswordBox _confirmPassword = new() { Margin = new Thickness(0, 5, 0, 14), Padding = new Thickness(8) };
    private readonly TextBox _recoveryEmail = new() { Margin = new Thickness(0, 5, 0, 14), Padding = new Thickness(8) };
    private readonly TextBox _smtpHost = new() { Margin = new Thickness(0, 5, 0, 10), Padding = new Thickness(8) };
    private readonly TextBox _smtpPort = new() { Margin = new Thickness(0, 5, 0, 10), Padding = new Thickness(8), Text = "587" };
    private readonly TextBox _smtpUsername = new() { Margin = new Thickness(0, 5, 0, 10), Padding = new Thickness(8) };
    private readonly TextBox _smtpFrom = new() { Margin = new Thickness(0, 5, 0, 10), Padding = new Thickness(8) };
    private readonly PasswordBox _smtpPassword = new() { Margin = new Thickness(0, 5, 0, 10), Padding = new Thickness(8) };
    private readonly CheckBox _smtpSsl = new() { Content = "Use SSL/TLS (recommended)", IsChecked = true, Margin = new Thickness(0, 4, 0, 12) };
    private readonly StackPanel _smtpSection = new();
    private readonly TextBlock _saveStatus=new(){TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Foreground=Brush("#287A63"),Margin=new Thickness(18,0,12,0)};

    public SettingsWindow(Database database, UserRecord user)
    {
        _database = database;
        _user = user;
        Title = "Settings - Money Manager Pro";
        Width = 580;
        Height = 820;
        MinWidth = 540;
        MinHeight = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["WindowBackground"];
        Icon = new BitmapImage(new Uri("pack://application:,,,/Assets/app-icon.png", UriKind.Absolute));

        _currency.ItemsSource = new[] { "PKR - Pakistani Rupee", "USD - US Dollar", "EUR - Euro", "GBP - British Pound", "INR - Indian Rupee" };
        _currency.SelectedIndex = database.GetPreference("Currency", "PKR") switch { "USD" => 1, "EUR" => 2, "GBP" => 3, "INR" => 4, _ => 0 };
        _recoveryEmail.Text=database.GetRecoveryEmail(user.Username);
        _smtpHost.Text=database.GetMasterPreference("PasswordRecoverySmtpHost", "smtp.gmail.com");
        _smtpPort.Text=database.GetMasterPreference("PasswordRecoverySmtpPort", "587");
        _smtpUsername.Text=database.GetMasterPreference("PasswordRecoverySmtpUsername", _recoveryEmail.Text);
        _smtpFrom.Text=database.GetMasterPreference("PasswordRecoveryFromAddress", _recoveryEmail.Text);
        _smtpSsl.IsChecked=database.GetMasterPreference("PasswordRecoveryEnableSsl", "true")=="true";

        var title=new TextBlock{Text="Settings",FontSize=26,FontWeight=FontWeights.Bold,Foreground=Brush("#182438"),Margin=new Thickness(24,18,24,4)};
        var subtitle=new TextBlock{Text="Choose a section to manage your preferences.",Foreground=Brush("#738197"),Margin=new Thickness(25,0,24,12)};
        var tabs=new TabControl{Margin=new Thickness(18,0,18,12),Background=(Brush)Application.Current.Resources["WindowBackground"],BorderThickness=new Thickness(0)};
        tabs.Items.Add(new TabItem{Header="Regional display",Content=BuildAppearancePage()});
        tabs.Items.Add(new TabItem{Header="Account & security",Content=BuildSecurityPage()});
        tabs.Items.Add(new TabItem{Header="Recovery email",Content=BuildRecoveryPage()});
        if(_user.Role=="Admin")tabs.Items.Add(new TabItem{Header="Email delivery",Content=BuildEmailDeliveryPage()});
        tabs.Items.Add(new TabItem{Header="Storage",Content=BuildStoragePage()});

        var save=new Button{Content="Save changes",Padding=new Thickness(20,10,20,10),Background=AccentBrush(),Foreground=Brushes.White,BorderThickness=new Thickness(0),FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(12,0,24,18)};
        save.Click+=Save_Click;
        var footer=new DockPanel();
        DockPanel.SetDock(save,Dock.Right);footer.Children.Add(save);footer.Children.Add(_saveStatus);
        var root=new DockPanel();
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var header=new StackPanel();header.Children.Add(title);header.Children.Add(subtitle);
        DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);root.Children.Add(tabs);
        Content=root;
    }

    private UIElement BuildAppearancePage()
    {
        var content=new StackPanel{Margin=new Thickness(24)};
        content.Children.Add(Heading("LOOK & FEEL"));
        content.Children.Add(Heading("REGIONAL DISPLAY"));
        content.Children.Add(new TextBlock{Text="For color palette and light/dark choices, open Theme & Appearance from the main navigation.",TextWrapping=TextWrapping.Wrap,Foreground=Brush("#738197"),FontSize=11,Margin=new Thickness(0,0,0,14)});
        content.Children.Add(Label("Display currency"));
        content.Children.Add(_currency);
        content.Children.Add(new TextBlock{Text="Currency selection changes the display label only. It does not convert or alter saved amounts.",TextWrapping=TextWrapping.Wrap,Foreground=Brush("#738197"),FontSize=11});
        return SettingsPage(content);
    }

    private UIElement BuildSecurityPage()
    {
        var content=new StackPanel{Margin=new Thickness(24)};
        content.Children.Add(Heading("ACCOUNT"));
        content.Children.Add(new TextBlock{Text=$"Signed in as {_user.DisplayName} ({_user.Username})",Foreground=Brush("#738197"),Margin=new Thickness(0,0,0,16)});
        content.Children.Add(Heading("CHANGE PASSWORD"));
        content.Children.Add(Label("Current password"));content.Children.Add(_currentPassword);
        content.Children.Add(Label("New password (minimum 8 characters)"));content.Children.Add(_newPassword);
        content.Children.Add(Label("Confirm new password"));content.Children.Add(_confirmPassword);
        content.Children.Add(new TextBlock{Text="Leave the new password fields blank to keep your current password.",Foreground=Brush("#738197"),FontSize=11,TextWrapping=TextWrapping.Wrap});
        return SettingsPage(content);
    }

    private UIElement BuildRecoveryPage()
    {
        var content=new StackPanel{Margin=new Thickness(24)};
        content.Children.Add(Heading("PASSWORD RECOVERY"));
        content.Children.Add(new TextBlock{Text="A one-time reset code is sent to this address when you choose Forgot password on the sign-in screen. Keep it up to date.",TextWrapping=TextWrapping.Wrap,Foreground=Brush("#738197"),Margin=new Thickness(0,0,0,14)});
        content.Children.Add(Label("Recovery email address"));content.Children.Add(_recoveryEmail);
        content.Children.Add(new TextBlock{Text="You must enter your current password to change this address.",Foreground=Brush("#738197"),FontSize=11,TextWrapping=TextWrapping.Wrap});
        return SettingsPage(content);
    }

    private UIElement BuildEmailDeliveryPage()
    {
        var content=new StackPanel{Margin=new Thickness(24)};
        content.Children.Add(Heading("OUTGOING EMAIL"));
        content.Children.Add(new TextBlock{Text="Gmail defaults are prefilled (smtp.gmail.com, port 587, SSL/TLS). Enter your Gmail address and a Google App Password; the sender address must match. SMTP password is stored in Windows Credential Manager.",TextWrapping=TextWrapping.Wrap,Foreground=Brush("#738197"),FontSize=11,Margin=new Thickness(0,0,0,12)});
        AddSmtpSetting("SMTP host",_smtpHost);AddSmtpSetting("SMTP port",_smtpPort);AddSmtpSetting("SMTP username",_smtpUsername);AddSmtpSetting("SMTP password (leave blank to keep saved password)",_smtpPassword);AddSmtpSetting("Sender email address",_smtpFrom);
        _smtpSection.Children.Add(_smtpSsl);
        var saveEmail=new Button{Content="Save email delivery settings",Padding=new Thickness(12,9,12,9),Margin=new Thickness(0,4,0,8),Background=AccentBrush(),Foreground=Brushes.White,BorderThickness=new Thickness(0)};
        saveEmail.Click+=SaveEmailSettings_Click;_smtpSection.Children.Add(saveEmail);
        var testEmail=new Button{Content="Save and send test email to my recovery address",Padding=new Thickness(12,9,12,9),Margin=new Thickness(0,0,0,14),Background=Brush("#E8EEF7"),Foreground=Brush("#263247"),BorderThickness=new Thickness(0)};
        testEmail.Click+=TestEmail_Click;_smtpSection.Children.Add(testEmail);
        content.Children.Add(_smtpSection);
        return SettingsPage(content);
    }

    private UIElement BuildStoragePage()
    {
        var content=new StackPanel{Margin=new Thickness(24)};
        content.Children.Add(Heading("LOCAL DATA"));
        content.Children.Add(new TextBlock{Text="Your financial database and attachments are stored on this PC. Use the Backup & Restore workspace to create local backups or configure Google Drive backup.",TextWrapping=TextWrapping.Wrap,Foreground=Brush("#738197"),Margin=new Thickness(0,0,0,14)});
        content.Children.Add(Label("Database location"));
        content.Children.Add(new TextBlock{Text=_database.DatabasePath,TextWrapping=TextWrapping.Wrap,Foreground=Brush("#263247"),Margin=new Thickness(0,5,0,14)});
        return SettingsPage(content);
    }

    private static ScrollViewer SettingsPage(UIElement content)=>new(){Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        var currency = _currency.SelectedIndex switch { 1 => "USD", 2 => "EUR", 3 => "GBP", 4 => "INR", _ => "PKR" };
        var changePassword = !string.IsNullOrEmpty(_newPassword.Password);
        var recoveryEmail=_recoveryEmail.Text.Trim();
        var changeRecoveryEmail=!string.Equals(recoveryEmail,_database.GetRecoveryEmail(_user.Username),StringComparison.OrdinalIgnoreCase);
        if(changeRecoveryEmail&&!System.Net.Mail.MailAddress.TryCreate(recoveryEmail,out _))
        {
            MessageBox.Show(this,"Enter a valid recovery email address.","Password recovery email",MessageBoxButton.OK,MessageBoxImage.Warning);
            return;
        }
        if (changePassword && _newPassword.Password != _confirmPassword.Password)
        {
            MessageBox.Show(Application.Current.MainWindow, "The new passwords do not match.", "Password change", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (changePassword && _newPassword.Password.Length < 8)
        {
            MessageBox.Show(Application.Current.MainWindow, "The new password must contain at least 8 characters.", "Password change", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            if(changeRecoveryEmail&&!changePassword&&!_database.ValidateUser(_user.Username,_currentPassword.Password,out _))
                throw new InvalidOperationException("Enter your current password to change your recovery email address.");
            if (changePassword)
            {
                _database.ChangePassword(_user.Username, _currentPassword.Password, _newPassword.Password);
                var remembered=RememberedLoginStore.Load();
                if(remembered is not null&&string.Equals(remembered.Username,_user.Username,StringComparison.OrdinalIgnoreCase))
                    RememberedLoginStore.Save(_user.Username,_newPassword.Password);
            }
            if(changeRecoveryEmail)_database.SetRecoveryEmail(_user.Username,recoveryEmail);
            _database.SavePreference("Currency", currency);
            MoneyFormatter.SetCurrency(currency);
            _currentPassword.Clear();_newPassword.Clear();_confirmPassword.Clear();
            _saveStatus.Text="Changes saved.";
            SettingsSaved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Application.Current.MainWindow, ex.Message, "Could not save settings", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveSmtpSettings()
    {
        if(!int.TryParse(_smtpPort.Text,out var port))throw new InvalidOperationException("Enter a valid SMTP port number.");
        EmailPasswordRecoveryService.SaveSettings(_database,_smtpHost.Text,port,_smtpUsername.Text,_smtpFrom.Text,_smtpSsl.IsChecked==true,_smtpPassword.Password);
        _smtpPassword.Clear();
    }

    private void SaveEmailSettings_Click(object? sender,RoutedEventArgs e)
    {
        try
        {
            SaveSmtpSettings();
            MessageBox.Show(this,"Email delivery settings were saved.","Email settings",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Email settings",MessageBoxButton.OK,MessageBoxImage.Error);}
    }

    private async void TestEmail_Click(object? sender,RoutedEventArgs e)
    {
        try
        {
            SaveSmtpSettings();
            await new EmailPasswordRecoveryService(_database).SendTestEmailAsync(_recoveryEmail.Text.Trim());
            MessageBox.Show(this,"A test email was sent successfully.","Email delivery test",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        catch(Exception ex)
        {
            MessageBox.Show(this,$"Could not send the test email. Check the SMTP settings and recovery address.\n\n{ex.Message}","Email delivery test",MessageBoxButton.OK,MessageBoxImage.Error);
        }
    }

    private void AddSmtpSetting(string label,Control control)
    {
        _smtpSection.Children.Add(Label(label));
        _smtpSection.Children.Add(control);
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = AccentBrush(), Margin = new Thickness(0, 8, 0, 10) };
    private static TextBlock Label(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brush("#263247") };
    private static SolidColorBrush AccentBrush()=>Application.Current.Resources["AccentBrush"] as SolidColorBrush??Brush("#2D5A9D");
    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
}
