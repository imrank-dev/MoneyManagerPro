using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MoneyManagerPro.Data;
using MoneyManagerPro.Models;
using MoneyManagerPro.Views;

namespace MoneyManagerPro;

public partial class MainWindow : Window
{
    private readonly Database _database;
    private bool _darkMode;
    private readonly UserRecord _currentUser;
    public bool SignOutRequested { get; private set; }
    private Window? _activeFeatureWindow;
    private string? _activeFeatureName;
    private bool _changingFeature;
    private readonly DispatcherTimer _assetSnapshotTimer = new() { Interval = TimeSpan.FromHours(1) };
    private readonly DispatcherTimer _driveSyncTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private bool _driveSyncInProgress;

    public MainWindow(Database database, UserRecord currentUser)
    {
        _database = database;
        _currentUser = currentUser;
        InitializeComponent();
        UsersNavButton.Visibility = _currentUser.Role == "Admin" ? Visibility.Visible : Visibility.Collapsed;
        CurrentUserFooterText.Text = $"{_currentUser.DisplayName} ({_currentUser.Role})";
        UpdateDashboardClock();
        MonthLabel.Text = $"{DateTime.Now:MMMM yyyy}  •  Signed in as {_currentUser.DisplayName} ({_currentUser.Role})";
        _clockTimer.Tick += (_,_) => UpdateDashboardClock();
        _clockTimer.Start();
        MoneyFormatter.SetCurrency(_database.GetPreference("Currency", "PKR"));
        ApplyTheme(_database.GetPreference("DarkTheme", "false") == "true",_database.GetPreference("AccentTheme","Ocean Blue"));
        try { _database.ProcessDueRecurring(DateTime.Today); _database.ProcessDueInstallments(DateTime.Today); _database.ApplyBudgetTemplates(DateTime.Today); _database.GenerateDueCardStatements(DateTime.Today); _database.SaveAssetSnapshot(DateTime.Today); } catch (Exception ex) { MessageBox.Show($"Scheduled finance processing encountered an issue: {ex.Message}", "Scheduled transactions", MessageBoxButton.OK, MessageBoxImage.Warning); }
        _assetSnapshotTimer.Tick += (_,_) => { try { _database.SaveAssetSnapshot(DateTime.Today); } catch { } }; _assetSnapshotTimer.Start();
        _driveSyncTimer.Tick += async (_,_) => await RunScheduledDriveSyncAsync(); _driveSyncTimer.Start();
        Closed += (_,_) => { _assetSnapshotTimer.Stop(); _driveSyncTimer.Stop(); _clockTimer.Stop(); };
        RefreshDashboard();
    }

    private void UpdateDashboardClock()
    {
        CurrentDateTimeText.Text = DateTime.Now.ToString("dddd, dd MMMM yyyy  ·  h:mm tt");
    }

    private async Task RunScheduledDriveSyncAsync()
    {
        if(_driveSyncInProgress)return;
        _driveSyncInProgress=true;
        try
        {
            if(_database.GetPreference("GoogleDriveAutoSync","false")!="true")return;
            var interval=int.TryParse(_database.GetPreference("GoogleDriveIntervalMinutes","60"),out var configuredInterval)?Math.Clamp(configuredInterval,15,1440):60;
            var lastAttemptText=_database.GetPreference("GoogleDriveLastAttemptUtc","");
            if(DateTime.TryParse(lastAttemptText,null,System.Globalization.DateTimeStyles.RoundtripKind,out var lastAttempt)&&DateTime.UtcNow-lastAttempt.ToUniversalTime()<TimeSpan.FromMinutes(interval))return;
            _database.SavePreference("GoogleDriveLastAttemptUtc",DateTime.UtcNow.ToString("O"));
            var retention=int.TryParse(_database.GetPreference("GoogleDriveRetentionCount","10"),out var configuredRetention)?Math.Clamp(configuredRetention,1,100):10;
            await new GoogleDriveBackupService(_database).SyncAsync(retention);
        }
        catch(Exception ex)
        {
            try{_database.SavePreference("GoogleDriveLastStatus",$"Automatic Google Drive sync failed: {ex.Message}");}
            catch(Exception statusError){MessageBox.Show($"Automatic Google Drive sync failed: {ex.Message}\n\nThe failure status could not be saved: {statusError.Message}","Google Drive backup",MessageBoxButton.OK,MessageBoxImage.Warning);}
        }
        finally{_driveSyncInProgress=false;}
    }

    private void RefreshDashboard()
    {
        var totals = _database.GetMonthTotals(DateTime.Today);
        var balance = _database.GetNetBalance();
        BalanceText.Text = MoneyFormatter.Format(balance);
        var netWorth = _database.GetNetWorth();
        NetWorthText.Text = $"Net worth: {MoneyFormatter.Format(netWorth.NetWorth)}";
        var budgets = _database.GetBudgetOverview(DateTime.Today);
        var budgetLimit = budgets.Sum(x => x.LimitAmount);
        var budgetSpent = budgets.Sum(x => x.Spent);
        var overBudgetCount = budgets.Count(x => x.Spent > x.LimitAmount);
        BudgetStatusText.Text = budgets.Count == 0
            ? "No budgets set up for this month."
            : $"{budgets.Count} categories · {MoneyFormatter.CurrencySymbol} {budgetSpent:N0} of {MoneyFormatter.CurrencySymbol} {budgetLimit:N0} used · {(overBudgetCount == 0 ? "On track" : $"{overBudgetCount} over limit")}";
        BudgetStatusText.Foreground = overBudgetCount == 0
            ? (Brush)Resources["MutedText"]
            : new SolidColorBrush(Color.FromRgb(217, 77, 89));
        IncomeText.Text = MoneyFormatter.Format(totals.Income);
        ExpenseText.Text = MoneyFormatter.Format(totals.Expenses);
        var net = totals.Income - totals.Expenses;
        NetText.Text = MoneyFormatter.Format(net);
        NetText.Foreground = net >= 0 ? new SolidColorBrush(Color.FromRgb(22, 163, 106)) : new SolidColorBrush(Color.FromRgb(224, 91, 99));
        IncomeChartValue.Text = $"{MoneyFormatter.CurrencySymbol} {totals.Income:N0}";
        ExpenseChartValue.Text = $"{MoneyFormatter.CurrencySymbol} {totals.Expenses:N0}";
        var max = Math.Max(Math.Max(totals.Income, totals.Expenses), 1);
        IncomeBar.Height = Math.Max(8, (double)(totals.Income / max) * 75);
        ExpenseBar.Height = Math.Max(8, (double)(totals.Expenses / max) * 75);
        TransactionsGrid.ItemsSource = _database.GetRecentTransactions();
    }

    private void AddTransaction_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddTransactionWindow(_database) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is TransactionRecord record)
        {
            try
            {
                _database.AddTransaction(record);
                RefreshDashboard();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not save the transaction.\n\n{ex.Message}", "Database error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshDashboard();
    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        var menu=new ContextMenu();
        var modeHeader=new MenuItem{Header="Appearance mode",IsEnabled=false};
        menu.Items.Add(modeHeader);
        foreach(var mode in new[]{("Light",false),("Dark",true)})
        {
            var item=new MenuItem{Header=mode.Item1,IsCheckable=true,IsChecked=_darkMode==mode.Item2};
            item.Click+=(_,_)=>SaveTheme(mode.Item2,_database.GetPreference("AccentTheme","Ocean Blue"));
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem{Header="Accent color",IsEnabled=false});
        var selected=_database.GetPreference("AccentTheme","Ocean Blue");
        foreach(var palette in ThemePalette.All)
        {
            var item=new MenuItem{Header=palette.Name,IsCheckable=true,IsChecked=string.Equals(selected,palette.Name,StringComparison.OrdinalIgnoreCase)};
            item.Icon=new Border{Width=14,Height=14,CornerRadius=new CornerRadius(4),Background=new SolidColorBrush((Color)ColorConverter.ConvertFromString(palette.Accent))};
            item.Click+=(_,_)=>SaveTheme(_darkMode,palette.Name);
            menu.Items.Add(item);
        }
        ThemeButton.ContextMenu=menu;
        menu.PlacementTarget=ThemeButton;
        menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen=true;
    }

    private void SaveTheme(bool dark,string accentName)
    {
        _database.SavePreference("DarkTheme",dark.ToString().ToLowerInvariant());
        _database.SavePreference("AccentTheme",ThemePalette.FromName(accentName).Name);
        ApplyTheme(dark,accentName);
    }

    private void ApplyTheme(bool dark,string accentName="Ocean Blue")
    {
        _darkMode = dark;
        var palette=ThemePalette.FromName(accentName);
        var r = Resources;
        SetBrush(r, "WindowBackground", dark ? "#151A23" : "#EEEFEA");
        SetBrush(r, "CardBackground", dark ? "#202735" : "#F8F7F2");
        SetBrush(r, "MainText", dark ? "#F0F3F8" : "#172033");
        SetBrush(r, "MutedText", dark ? "#A0AABD" : "#7B879A");
        SetBrush(r, "SidebarBackground", dark ? "#111722" : "#F4F3EE");
        SetBrush(r, "SidebarText", dark ? "#E5EAF2" : "#263247");
        SetBrush(r, "NavHover", dark ? "#293447" : "#E7E8E2");
        SetBrush(r, "NavSelected", dark ? "#293447" : palette.AccentSoft);
        SetBrush(r, "AccentText", dark ? "#B9C9E8" : palette.Accent);
        SetBrush(r, "AccentBrush", palette.Accent);
        SetBrush(r, "AccentSoft", dark ? "#293447" : palette.AccentSoft);
        SetBrush(Application.Current.Resources,"AccentBrush",palette.Accent);
        SetBrush(Application.Current.Resources,"AccentText",dark?"#B9C9E8":palette.Accent);
        SetBrush(Application.Current.Resources,"AccentSoft",dark?"#293447":palette.AccentSoft);
        Background = (Brush)r["WindowBackground"];
        ThemeButton.Content = $"🎨  Theme: {palette.Name}";
    }

    private static void SetBrush(ResourceDictionary resources, string key, string hex)
    {
        resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    private void ShowFeatureWindow(string feature, Func<Window> createWindow, bool refreshOnClose = true)
    {
        if (_activeFeatureName == feature && _activeFeatureWindow is not null)
            return;

        CloseActiveFeature();
        var window = createWindow();
        var featureContent = window.Content;
        if (featureContent is null)
        {
            window.Close();
            throw new InvalidOperationException($"The {feature} screen has no content to display.");
        }

        window.Content = null;
        _activeFeatureName = feature;
        _activeFeatureWindow = window;
        FeatureTitle.Text = feature;
        DashboardContent.Visibility = Visibility.Collapsed;
        FeatureView.Visibility = Visibility.Visible;
        FeatureContentHost.Content = featureContent;
        window.Closed += (_, _) =>
        {
            if (_changingFeature || !ReferenceEquals(_activeFeatureWindow, window))
                return;
            FeatureContentHost.Content = null;
            _activeFeatureWindow = null;
            _activeFeatureName = null;
            FeatureView.Visibility = Visibility.Collapsed;
            DashboardContent.Visibility = Visibility.Visible;
            if (refreshOnClose)
                RefreshDashboard();
        };
    }

    private void CloseActiveFeature()
    {
        var window = _activeFeatureWindow;
        FeatureContentHost.Content = null;
        _activeFeatureWindow = null;
        _activeFeatureName = null;
        if (window is null)
            return;

        _changingFeature = true;
        window.Close();
        _changingFeature = false;
    }

    private void SignOut_Click(object sender,RoutedEventArgs e)
    {
        var result=MessageBox.Show(this,"Sign out and return to the sign-in screen? You can choose another user there. Each user has a separate financial database.","Sign out / Switch user",MessageBoxButton.YesNo,MessageBoxImage.Question);
        if(result!=MessageBoxResult.Yes)return;
        SignOutRequested=true;
        Close();
    }

    private void DashboardNav_Click(object sender, RoutedEventArgs e)
    {
        CloseActiveFeature();
        FeatureView.Visibility = Visibility.Collapsed;
        DashboardContent.Visibility = Visibility.Visible;
        RefreshDashboard();
    }

    private void TransactionsNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Transactions", () =>
    {
        var window = new TransactionsWindow(_database) { Owner = this };
        window.TransactionsChanged += (_, _) => RefreshDashboard();
        return window;
    });

    private void CalendarNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Calendar", () => new CalendarWindow(_database) { Owner = this });
    private void AccountsNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Accounts", () =>
    {
        var window = new AccountsWindow(_database) { Owner = this };
        window.AccountsChanged += (_, _) => RefreshDashboard();
        return window;
    });
    private void CreditCardsNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Credit Cards", () => new CreditCardsWindow(_database) { Owner = this });
    private void BudgetsNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Budgets", () => new BudgetsWindow(_database) { Owner = this });
    private void CategoriesNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Categories", () => new CategoriesWindow(_database) { Owner = this });
    private void StatisticsNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Statistics", () => new AnalysisWindow(_database) { Owner = this }, false);
    private void AssetsNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Assets & Liabilities", () => new AssetsWindow(_database) { Owner = this });
    private void AdvancedNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Advanced Finance", () => new AdvancedFinanceWindow(_database, _currentUser.Role == "Admin") { Owner = this });
    private void RecurringNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Recurring & Installments", () => new AdvancedFinanceWindow(_database, _currentUser.Role == "Admin", 1) { Owner = this });
    private void BackupNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Backup & Restore", () => new AdvancedFinanceWindow(_database, _currentUser.Role == "Admin", 5) { Owner = this }, false);
    private void TransferNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Transfers", () =>
    {
        var window = new TransferWindow(_database) { Owner = this };
        window.TransferSaved += (_, _) => RefreshDashboard();
        return window;
    });
    private void DocumentsNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Documents", () => new DocumentsWindow(_database) { Owner = this }, false);
    private void UsersNav_Click(object sender, RoutedEventArgs e)
    {
        if (_currentUser.Role != "Admin")
        {
            MessageBox.Show("Only administrators can manage users.", "Access denied", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        ShowFeatureWindow("User Management", () => new UsersWindow(_database, _currentUser) { Owner = this }, false);
    }
    private void ThemeNav_Click(object sender,RoutedEventArgs e) => ShowFeatureWindow("Theme & Appearance",()=>new ThemeWindow(_database,ApplyTheme){Owner=this},false);
    private void AboutNav_Click(object sender,RoutedEventArgs e) => ShowFeatureWindow("About",()=>new AboutWindow{Owner=this},false);

    private void SettingsNav_Click(object sender, RoutedEventArgs e) => ShowFeatureWindow("Settings", () =>
    {
        var settings = new SettingsWindow(_database, _currentUser) { Owner = this };
        settings.SettingsSaved += (_, _) =>
        {
            MoneyFormatter.SetCurrency(_database.GetPreference("Currency", "PKR"));
            ApplyTheme(_database.GetPreference("DarkTheme", "false") == "true",_database.GetPreference("AccentTheme","Ocean Blue"));
            RefreshDashboard();
        };
        return settings;
    }, false);
}
