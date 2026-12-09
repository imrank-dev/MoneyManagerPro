using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;

namespace MoneyManagerPro.Data;

public sealed class EmailPasswordRecoveryService
{
    public const string SmtpPasswordCredentialName = "MoneyManagerPro.PasswordRecovery.SmtpPassword";
    private const int HashIterations = 210000;
    private readonly Database _database;

    public EmailPasswordRecoveryService(Database database) => _database = database;

    public async Task RequestResetCodeAsync(string username)
    {
        var settings = LoadSettings();
        var code = RandomNumberGenerator.GetInt32(0, 100000000).ToString("D8");
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(code, salt, HashIterations, HashAlgorithmName.SHA256, 32);
        var recipient = _database.CreatePasswordResetChallenge(username, Convert.ToBase64String(salt), Convert.ToBase64String(hash), DateTime.UtcNow.AddMinutes(15));
        if (recipient is null)
            return;

        using var message = new MailMessage
        {
            From = new MailAddress(settings.FromAddress, "Money Manager Pro"),
            Subject = "Your Money Manager Pro password reset code",
            Body = $"A password reset was requested for your Money Manager Pro account.\r\n\r\nYour one-time code is: {code}\r\n\r\nIt expires in 15 minutes. If you did not request this, you can ignore this email.",
            IsBodyHtml = false
        };
        message.To.Add(recipient);
        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = settings.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false
        };
        var smtpPassword = RememberedLoginStore.LoadSecret(SmtpPasswordCredentialName);
        if (!string.IsNullOrWhiteSpace(settings.Username))
            client.Credentials = new NetworkCredential(settings.Username, smtpPassword ?? string.Empty);
        await client.SendMailAsync(message);
    }

    public static void SaveSettings(Database database, string host, int port, string username, string fromAddress, bool enableSsl, string? password)
    {
        if (string.IsNullOrWhiteSpace(host)) throw new InvalidOperationException("Enter the outgoing email server host.");
        if (port is < 1 or > 65535) throw new InvalidOperationException("Enter a valid outgoing email server port.");
        _ = new MailAddress(fromAddress);
        if (!string.IsNullOrWhiteSpace(username) && string.IsNullOrWhiteSpace(password) && RememberedLoginStore.LoadSecret(SmtpPasswordCredentialName) is null)
            throw new InvalidOperationException("Enter the SMTP password for the configured email account.");
        if (!string.IsNullOrEmpty(password))
            RememberedLoginStore.SaveSecret(SmtpPasswordCredentialName, password);
        database.SaveMasterPreference("PasswordRecoverySmtpHost", host.Trim());
        database.SaveMasterPreference("PasswordRecoverySmtpPort", port.ToString());
        database.SaveMasterPreference("PasswordRecoverySmtpUsername", username.Trim());
        database.SaveMasterPreference("PasswordRecoveryFromAddress", fromAddress.Trim());
        database.SaveMasterPreference("PasswordRecoveryEnableSsl", enableSsl.ToString().ToLowerInvariant());
    }

    public static bool IsConfigured(Database database)
    {
        return !string.IsNullOrWhiteSpace(database.GetMasterPreference("PasswordRecoverySmtpHost", ""))
            && !string.IsNullOrWhiteSpace(database.GetMasterPreference("PasswordRecoveryFromAddress", ""));
    }

    public async Task SendTestEmailAsync(string recipient)
    {
        _ = new MailAddress(recipient);
        var settings=LoadSettings();
        using var message=new MailMessage
        {
            From=new MailAddress(settings.FromAddress,"Money Manager Pro"),
            Subject="Money Manager Pro email delivery test",
            Body="This message confirms that password recovery email delivery is configured.",
            IsBodyHtml=false
        };
        message.To.Add(recipient);
        using var client=new SmtpClient(settings.Host,settings.Port)
        {
            EnableSsl=settings.EnableSsl,
            DeliveryMethod=SmtpDeliveryMethod.Network,
            UseDefaultCredentials=false
        };
        var smtpPassword=RememberedLoginStore.LoadSecret(SmtpPasswordCredentialName);
        if(!string.IsNullOrWhiteSpace(settings.Username))client.Credentials=new NetworkCredential(settings.Username,smtpPassword??string.Empty);
        await client.SendMailAsync(message);
    }

    private SmtpSettings LoadSettings()
    {
        var host = _database.GetMasterPreference("PasswordRecoverySmtpHost", "");
        var from = _database.GetMasterPreference("PasswordRecoveryFromAddress", "");
        var username = _database.GetMasterPreference("PasswordRecoverySmtpUsername", "");
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from))
            throw new InvalidOperationException("Password recovery email is not configured. An administrator must configure SMTP in Settings first.");
        if (!int.TryParse(_database.GetMasterPreference("PasswordRecoverySmtpPort", "587"), out var port) || port is < 1 or > 65535)
            throw new InvalidOperationException("The configured outgoing email server port is invalid. Ask an administrator to check SMTP settings.");
        _ = new MailAddress(from);
        var enabled = _database.GetMasterPreference("PasswordRecoveryEnableSsl", "true") == "true";
        if (!string.IsNullOrWhiteSpace(username) && RememberedLoginStore.LoadSecret(SmtpPasswordCredentialName) is null)
            throw new InvalidOperationException("The SMTP password is missing from Windows Credential Manager. Ask an administrator to save email settings again.");
        return new SmtpSettings(host, port, username, from, enabled);
    }

    private sealed record SmtpSettings(string Host, int Port, string Username, string FromAddress, bool EnableSsl);
}
