using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MoneyManagerPro.Data;

namespace MoneyManagerPro.Views;

public sealed class PasswordRecoveryWindow : Window
{
    private readonly Database _database;
    private readonly TextBox _username = new() { Height = 38, Padding = new Thickness(9), Margin = new Thickness(0, 5, 0, 12) };
    private readonly TextBox _code = new() { Height = 38, Padding = new Thickness(9), Margin = new Thickness(0, 5, 0, 12), MaxLength = 8 };
    private readonly PasswordBox _password = new() { Height = 38, Padding = new Thickness(9), Margin = new Thickness(0, 5, 0, 12) };
    private readonly PasswordBox _confirm = new() { Height = 38, Padding = new Thickness(9), Margin = new Thickness(0, 5, 0, 12) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 12) };

    public PasswordRecoveryWindow(Database database)
    {
        _database = database;
        Title = "Recover password - Money Manager Pro";
        Width = 460;
        Height = 590;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(244, 247, 251));

        var content = new StackPanel { Margin = new Thickness(30) };
        content.Children.Add(new TextBlock { Text = "Recover your password", FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Brush("#182438") });
        content.Children.Add(new TextBlock { Text = "A one-time code will be sent to the recovery email saved on your account. Codes expire after 15 minutes.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("#738197"), Margin = new Thickness(0, 6, 0, 16) });
        content.Children.Add(Label("USERNAME"));
        content.Children.Add(_username);
        var send = Button("Email me a reset code");
        send.Click += SendCode_Click;
        content.Children.Add(send);
        content.Children.Add(Label("8-DIGIT EMAIL CODE"));
        content.Children.Add(_code);
        content.Children.Add(Label("NEW PASSWORD (MINIMUM 8 CHARACTERS)"));
        content.Children.Add(_password);
        content.Children.Add(Label("CONFIRM NEW PASSWORD"));
        content.Children.Add(_confirm);
        content.Children.Add(_status);
        var reset = Button("Reset password");
        reset.Margin = new Thickness(0, 4, 0, 0);
        reset.Click += Reset_Click;
        content.Children.Add(reset);
        Content = content;
    }

    private async void SendCode_Click(object? sender, RoutedEventArgs e)
    {
        _status.Text = "";
        if (string.IsNullOrWhiteSpace(_username.Text))
        {
            _status.Text = "Enter your username first.";
            return;
        }
        if (!EmailPasswordRecoveryService.IsConfigured(_database))
        {
            _status.Text = "Email recovery is not configured yet. Ask an administrator to configure outgoing email in Settings.";
            return;
        }
        try
        {
            await new EmailPasswordRecoveryService(_database).RequestResetCodeAsync(_username.Text.Trim());
            _status.Text = "If this active account has a recovery email, a code has been sent. Check your inbox and spam folder. You can request another code after one minute.";
        }
        catch (Exception ex)
        {
            try
            {
                LogDeliveryFailure(ex);
                _status.Text = "If this active account has a recovery email, a code has been sent. Check your inbox and spam folder. If no email arrives, contact your administrator.";
            }
            catch (Exception logError)
            {
                _status.Text = $"Recovery email delivery failed, and the diagnostic log could not be written. Contact your administrator. ({logError.Message})";
            }
        }
    }

    private void Reset_Click(object? sender, RoutedEventArgs e)
    {
        _status.Text = "";
        if (string.IsNullOrWhiteSpace(_username.Text) || _code.Text.Length != 8)
        {
            _status.Text = "Enter your username and the 8-digit code from your email.";
            return;
        }
        if (_password.Password.Length < 8)
        {
            _status.Text = "The new password must contain at least 8 characters.";
            return;
        }
        if (_password.Password != _confirm.Password)
        {
            _status.Text = "The new passwords do not match.";
            return;
        }
        try
        {
            if (!_database.ResetPasswordWithCode(_username.Text.Trim(), _code.Text.Trim(), _password.Password))
            {
                _status.Text = "The code is invalid, expired, or has reached its attempt limit. Request a new code and try again.";
                return;
            }
            try
            {
                var remembered=RememberedLoginStore.Load();
                if(remembered is not null&&string.Equals(remembered.Username,_username.Text.Trim(),StringComparison.OrdinalIgnoreCase))
                    RememberedLoginStore.Delete();
            }
            catch(Exception ex)
            {
                MessageBox.Show(this,$"Your password was reset, but the saved sign-in could not be removed from Windows Credential Manager.\n\n{ex.Message}","Saved sign-in",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            MessageBox.Show(this, "Your password was reset. Sign in with your new password.", "Password reset", MessageBoxButton.OK, MessageBoxImage.Information);
            Close();
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }

    private static void LogDeliveryFailure(Exception exception)
    {
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MoneyManagerPro");
        Directory.CreateDirectory(folder);
        File.AppendAllText(Path.Combine(folder,"password-recovery.log"),$"[{DateTime.UtcNow:O}] {exception}\r\n\r\n");
    }

    private static TextBlock Label(string text) => new() { Text = text, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brush("#69758A") };
    private static Button Button(string text) => new() { Content = text, Height = 42, Margin = new Thickness(0, 0, 0, 14), Background = AccentBrush(), Foreground = Brushes.White, BorderThickness = new Thickness(0), FontWeight = FontWeights.Bold };
    private static SolidColorBrush AccentBrush()=>Application.Current.Resources["AccentBrush"] as SolidColorBrush??Brush("#2D5A9D");
    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
}
