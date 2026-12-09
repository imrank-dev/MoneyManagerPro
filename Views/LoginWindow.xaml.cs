using System;
using System.Windows;
using MoneyManagerPro.Data;
using MoneyManagerPro.Models;

namespace MoneyManagerPro.Views;

public partial class LoginWindow : Window
{
    private readonly Database _db;
    public UserRecord? AuthenticatedUser { get; private set; }

    public LoginWindow(Database db)
    {
        InitializeComponent();
        _db = db;
        try
        {
            var remembered = RememberedLoginStore.Load();
            if (remembered is not null)
            {
                UsernameBox.Text = remembered.Username;
                PasswordBox.Password = remembered.Password;
                RememberMeBox.IsChecked = true;
            }
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"Could not load remembered sign-in: {ex.Message}";
        }

        if (_db.UserCount == 0)
        {
            SubtitleText.Text = "Create the first administrator account";
            FirstAdminEmailPanel.Visibility = Visibility.Visible;
            if (string.IsNullOrWhiteSpace(UsernameBox.Text))
                UsernameBox.Text = "admin";
        }
    }

    private void ForgotPassword_Click(object sender, RoutedEventArgs e)
    {
        var recovery = new PasswordRecoveryWindow(_db) { Owner = this };
        recovery.ShowDialog();
    }

    private void Login_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        var username = UsernameBox.Text.Trim();
        var password = PasswordBox.Password;

        if (string.IsNullOrWhiteSpace(username))
        {
            ErrorText.Text = "Enter your username.";
            UsernameBox.Focus();
            return;
        }
        if (string.IsNullOrEmpty(password))
        {
            ErrorText.Text = "Enter your password.";
            PasswordBox.Focus();
            return;
        }

        try
        {
            // On a fresh database, the first successful sign-in creates the administrator.
            if (_db.UserCount == 0)
            {
                if (password.Length < 8)
                {
                    ErrorText.Text = "For security, the first administrator password must contain at least 8 characters.";
                    return;
                }
                if (!System.Net.Mail.MailAddress.TryCreate(FirstAdminEmailBox.Text.Trim(), out _))
                {
                    ErrorText.Text = "Enter a valid recovery email address for the administrator account.";
                    FirstAdminEmailBox.Focus();
                    return;
                }
                _db.CreateUser(username, "Administrator", password, "Admin", FirstAdminEmailBox.Text.Trim());
            }

            if (!_db.ValidateUser(username, password, out var user) || user is null)
            {
                ErrorText.Text = "Invalid username or password, or this account is inactive.";
                PasswordBox.Clear();
                PasswordBox.Focus();
                return;
            }

            if (RememberMeBox.IsChecked == true)
            {
                try
                {
                    RememberedLoginStore.Save(username, password);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"Sign-in succeeded, but the password could not be remembered.\n\n{ex.Message}", "Remember sign-in", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            else
            {
                try
                {
                    RememberedLoginStore.Delete();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"Sign-in succeeded, but the previously remembered password could not be removed.\n\n{ex.Message}", "Remember sign-in", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            AuthenticatedUser = user;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"Sign-in failed: {ex.Message}";
        }
    }
}
