using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using MoneyManagerPro.Data;
using MoneyManagerPro.Models;

namespace MoneyManagerPro.Views;

// Consolidated management workspace for advanced account, schedule, statement,
// budget carry-forward, asset history and backup operations.
public sealed class AdvancedFinanceWindow : Window
{
    private readonly Database _db;
    private readonly bool _isAdmin;
    private readonly DataGrid _accounts = GridView(), _recurring = GridView(), _installments = GridView(), _cards = GridView(), _statements = GridView();
    private readonly DataGrid _history = GridView(), _cardActivity=GridView(), _templates=GridView(), _driveBackups=GridView();
    private readonly TextBox _driveClientId=Box();
    private readonly CheckBox _driveAutoSync=new() { Content="Automatically sync backups while the app is running" };
    private readonly ComboBox _driveInterval=Combo("15","30","60","180","360","720","1440"), _driveRetention=Combo("3","5","10","20","50");
    private readonly TextBlock _driveStatus=new() { Margin=new Thickness(4), TextWrapping=TextWrapping.Wrap };
    private readonly ComboBox _accountType = Combo("Cash", "Bank", "Debit Card", "Credit Card", "Savings", "Investment", "Insurance", "Loan", "Overdraft", "Other");
    private readonly ComboBox _group = new();
    private readonly CheckBox _hidden = new() { Content = "Hide account from account lists" };
    private readonly CheckBox _exclude = new() { Content = "Exclude from net worth" };
    private readonly CheckBox _liability = new() { Content = "Treat as liability" };
    private readonly TextBox _sort = Box("0"), _groupName = Box();
    private readonly TextBox _rCategory=Box("Food"), _rAmount=Box(), _rNote=Box(), _rStart=Box(DateTime.Today.ToString("yyyy-MM-dd")), _rEnd=Box();
    private readonly ComboBox _rType=Combo("Expense","Income"), _rAccount=new(), _rFrequency=Combo("Daily","Weekly","Biweekly","Monthly","Quarterly","Yearly");
    private readonly TextBox _iTitle=Box(), _iTotal=Box(), _iAmount=Box(), _iCategory=Box("Shopping"), _iPayId=Box(), _iStart=Box(DateTime.Today.ToString("yyyy-MM-dd"));
    private readonly ComboBox _iAccount=new(), _iFrequency=Combo("Weekly","Monthly","Quarterly");
    private readonly TextBox _cardId=Box(), _statementDate=Box(DateTime.Today.ToString("yyyy-MM-dd")), _statementPayId=Box(), _statementAmount=Box(), _fromAccount=new TextBox();
    private readonly TextBox _templateCategory=Box(), _templateAmount=Box();
    private readonly ComboBox _carry=Combo("None","Remaining","Overspend");
    private readonly DatePicker _budgetMonth=new() { SelectedDate=DateTime.Today, Width=150 };
    private readonly Canvas _chart=new() { Height=220, Width=1000, Background=Brushes.WhiteSmoke, Margin=new Thickness(8) };
    private readonly TextBlock _status=new() { Margin=new Thickness(8), TextWrapping=TextWrapping.Wrap };

    public AdvancedFinanceWindow(Database db,bool isAdmin=false,int selectedTab=0)
    {
        _db=db; _isAdmin=isAdmin; _accounts.SelectionChanged += (_,_) => LoadSelectedAccountOptions(); _cards.SelectionChanged += (_,_) => { if(_cards.SelectedItem is CreditCardRecord c){_cardId.Text=c.Id.ToString();_fromAccount.Text=c.PaymentAccount;} }; _installments.SelectionChanged += (_,_) => { if(_installments.SelectedItem!=null)_iPayId.Text=_installments.SelectedItem.GetType().GetProperty("Id")?.GetValue(_installments.SelectedItem)?.ToString()??""; }; _statements.SelectionChanged += (_,_) => { if(_statements.SelectedItem!=null)_statementPayId.Text=_statements.SelectedItem.GetType().GetProperty("Id")?.GetValue(_statements.SelectedItem)?.ToString()??""; }; Title="Advanced Finance Management - Money Manager Pro"; Width=1180; Height=820; MinWidth=950; MinHeight=680; WindowStartupLocation=WindowStartupLocation.CenterOwner; Background=new SolidColorBrush(Color.FromRgb(243,245,249));
        var tabs=new TabControl { Margin=new Thickness(14) };
        tabs.Items.Add(Tab("Account settings",BuildAccounts())); tabs.Items.Add(Tab("Recurring & installments",BuildSchedules())); tabs.Items.Add(Tab("Credit-card statements",BuildCards())); tabs.Items.Add(Tab("Budget templates",BuildBudgets())); tabs.Items.Add(Tab("Asset history",BuildAssets())); tabs.Items.Add(Tab("Backup & restore",BuildBackup()));
        tabs.SelectedIndex=Math.Clamp(selectedTab,0,tabs.Items.Count-1);
        var root=new DockPanel(); DockPanel.SetDock(_status,Dock.Bottom); root.Children.Add(_status); root.Children.Add(tabs); Content=root;
        LoadAll();
    }

    private static DataGrid GridView()=>new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,Margin=new Thickness(4),MinHeight=150};
    private static TextBox Box(string value="")=>new(){Text=value,MinWidth=130,Margin=new Thickness(4),Padding=new Thickness(6)};
    private static ComboBox Combo(params string[] values){var c=new ComboBox{ItemsSource=values,SelectedIndex=0,MinWidth=130,Margin=new Thickness(4),Padding=new Thickness(5)};return c;}
    private static TabItem Tab(string title,UIElement content)=>new(){Header=title,Content=content};
    private static StackPanel Panel()=>new(){Margin=new Thickness(14)};
    private static Button Btn(string label,RoutedEventHandler click){var b=new Button{Content=label,Padding=new Thickness(12,7,12,7),Margin=new Thickness(4),MinWidth=100};b.Click+=click;return b;}
    private static StackPanel Row(params UIElement[] items){var p=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};foreach(var i in items)p.Children.Add(i);return p;}
    private static TextBlock Label(string t)=>new(){Text=t,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4),Foreground=new SolidColorBrush(Color.FromRgb(50,60,75))};
    private static ScrollViewer Scroll(UIElement e)=>new(){Content=e,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};

    private UIElement BuildAccounts(){var p=Panel();p.Children.Add(new TextBlock{Text="Account types, groups, display order and net-worth rules",FontSize=18,FontWeight=FontWeights.Bold,Margin=new Thickness(4,4,4,12)});p.Children.Add(_accounts);p.Children.Add(Row(Btn("Save selected settings",SaveAccountOptions),Btn("Move up",(s,e)=>MoveAccount(-1)),Btn("Move down",(s,e)=>MoveAccount(1)),Btn("Refresh",(s,e)=>LoadAccounts())));p.Children.Add(Row(Label("Type"),_accountType,Label("Group"),_group,Label("Order"),_sort));p.Children.Add(Row(_hidden,_exclude,_liability));p.Children.Add(new Separator{Margin=new Thickness(4,10,4,4)});p.Children.Add(Row(Label("New group"),_groupName,Btn("Create group",(s,e)=>{try{_db.SaveAccountGroup(_groupName.Text);_groupName.Clear();LoadAccounts();}catch(Exception ex){Error(ex);}})));return Scroll(p);}
    private UIElement BuildSchedules(){var p=Panel();p.Children.Add(new TextBlock{Text="Recurring transactions",FontSize=18,FontWeight=FontWeights.Bold});p.Children.Add(_recurring);p.Children.Add(Row(Label("Type"),_rType,Label("Category"),_rCategory,Label("Account"),_rAccount,Label("Amount"),_rAmount));p.Children.Add(Row(Label("Frequency"),_rFrequency,Label("First due (yyyy-MM-dd)"),_rStart,Label("End date optional"),_rEnd));p.Children.Add(Row(Label("Note"),_rNote,Btn("Create recurring rule",AddRecurring),Btn("Process due now",ProcessRecurring),Btn("Pause / resume selected",ToggleRecurring)));p.Children.Add(new Separator{Margin=new Thickness(4,12,4,8)});p.Children.Add(new TextBlock{Text="Installment plans",FontSize=18,FontWeight=FontWeights.Bold});p.Children.Add(_installments);p.Children.Add(Row(Label("Title"),_iTitle,Label("Total"),_iTotal,Label("Each payment"),_iAmount));p.Children.Add(Row(Label("Category"),_iCategory,Label("Account"),_iAccount,Label("Frequency"),_iFrequency,Label("First due (yyyy-MM-dd)"),_iStart));p.Children.Add(Row(Btn("Create installment plan",AddInstallment),Label("Pay selected plan ID"),_iPayId,Btn("Record next payment",PayInstallment),Btn("Pause / resume selected",ToggleInstallment)));return Scroll(p);}
    private UIElement BuildCards(){var p=Panel();p.Children.Add(new TextBlock{Text="Configured cards",FontSize=18,FontWeight=FontWeights.Bold});p.Children.Add(_cards);p.Children.Add(Row(Label("Card ID"),_cardId,Label("Statement cycle end (yyyy-MM-dd)"),_statementDate,Btn("Generate statement",GenerateStatement)));p.Children.Add(new TextBlock{Text="Statement history • previous unpaid amount is carried into the next statement",FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,14,4,4)});p.Children.Add(_statements);p.Children.Add(Row(Btn("Show selected card activity",ShowCardActivity)));p.Children.Add(_cardActivity);p.Children.Add(Row(Label("Statement ID"),_statementPayId,Label("Payment amount"),_statementAmount,Label("From account"),_fromAccount,Btn("Record payment",PayStatement)));p.Children.Add(new TextBlock{Text="Display modes are stored per card: TransactionDate or StatementDate. Payments are transfers, not expenses.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,10,4,4)});return Scroll(p);}
    private UIElement BuildBudgets(){var p=Panel();p.Children.Add(new TextBlock{Text="Monthly budget templates and carry-forward",FontSize=18,FontWeight=FontWeights.Bold});p.Children.Add(Row(Label("Category"),_templateCategory,Label("Monthly limit"),_templateAmount,Label("Carry"),_carry,Btn("Save template",SaveTemplate)));p.Children.Add(Row(Label("Apply templates for month"),_budgetMonth,Btn("Apply templates",ApplyTemplates),Btn("Delete selected template",DeleteTemplate)));p.Children.Add(_templates);p.Children.Add(new TextBlock{Text="Remaining carries forward only when selected. Overspend mode carries the negative balance into the next month's effective budget.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,12,4,4)});return Scroll(p);}
    private UIElement BuildAssets(){var p=Panel();var head=Row(Btn("Save today's asset snapshot",(s,e)=>{try{_db.SaveAssetSnapshot(DateTime.Today);LoadAssets();Status("Snapshot saved. Historical values are retained by date.");}catch(Exception ex){Error(ex);}}),Btn("Refresh graph",(s,e)=>LoadAssets()));p.Children.Add(head);p.Children.Add(new TextBlock{Text="Net worth (blue) • Assets (green) • Liabilities (red)",Margin=new Thickness(4)});p.Children.Add(_chart);p.Children.Add(_history);p.Children.Add(new TextBlock{Text="Select any point on the graph to inspect that date's assets, liabilities and net worth.",Margin=new Thickness(4),TextWrapping=TextWrapping.Wrap});return Scroll(p);}
    private UIElement BuildBackup()
    {
        var p=Panel();
        p.Children.Add(new TextBlock{Text="Local backup & restore",FontSize=18,FontWeight=FontWeights.Bold});
        p.Children.Add(new TextBlock{Text="Creates a ZIP containing the active user's database and receipt attachments. Administrators can include all users. Restoring replaces the selected backup scope, so make a backup first.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,8,4,10)});
        p.Children.Add(Row(Btn("Create backup ZIP",Backup),Btn("Restore from backup ZIP",Restore)));
        p.Children.Add(new Separator{Margin=new Thickness(4,16,4,12)});
        p.Children.Add(new TextBlock{Text="Google Drive backup",FontSize=18,FontWeight=FontWeights.Bold});
        p.Children.Add(new TextBlock{Text="Connect with a Google OAuth Desktop App client ID. Backups are stored privately in this app's Google Drive data area and include the active user's database and attachments. Automatic sync runs only while Money Manager Pro is open.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,8,4,8)});
        p.Children.Add(Row(Label("OAuth Desktop client ID"),_driveClientId));
        p.Children.Add(new TextBlock{Text="Create a Desktop app OAuth client in Google Cloud Console, enable the Google Drive API, and paste its client ID here. No client secret is needed. Google sign-in opens in your browser.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,2,4,8)});
        p.Children.Add(Row(Btn("Save Drive settings",SaveDriveSettings),Btn("Connect Google Drive",ConnectDrive),Btn("Disconnect",DisconnectDrive)));
        p.Children.Add(Row(_driveAutoSync,Label("Interval (minutes)"),_driveInterval,Label("Keep newest backups"),_driveRetention));
        p.Children.Add(Row(Btn("Sync now",SyncDrive),Btn("Refresh backup list",RefreshDriveBackups),Btn("Restore selected Drive backup",RestoreDriveBackup)));
        p.Children.Add(_driveStatus);
        p.Children.Add(_driveBackups);
        return Scroll(p);
    }

    private void LoadAll(){LoadAccounts();_rAccount.ItemsSource=_db.GetAccountNames();_iAccount.ItemsSource=_db.GetAccountNames();if(_rAccount.Items.Count>0)_rAccount.SelectedIndex=0;if(_iAccount.Items.Count>0)_iAccount.SelectedIndex=0;_fromAccount.Text=_db.GetAccountNames().FirstOrDefault()??"";_recurring.ItemsSource=_db.GetRecurring().Select(x=>new{ x.Id,x.Type,x.Category,x.Account,x.Amount,x.Frequency,NextDue=x.NextDue.ToString("dd MMM yyyy"),x.Active }).ToList();_installments.ItemsSource=_db.GetInstallments().Select(x=>new{ x.Id,x.Title,x.Category,x.Account,x.Amount,x.Frequency,NextDue=x.NextDue.ToString("dd MMM yyyy"),x.Remaining,x.Active }).ToList();_cards.ItemsSource=_db.GetCreditCards();_templates.ItemsSource=_db.GetBudgetTemplates().Select(x=>new{ x.Category,x.MonthlyLimit,x.CarryMode }).ToList();_statements.ItemsSource=_db.GetCardStatements().Select(x=>new{ x.Id,x.Card,x.Cycle,x.Due,x.Statement,x.Paid,x.Previous,x.Mode }).ToList();LoadAssets();LoadDriveSettings();}

    private void LoadDriveSettings()
    {
        _driveClientId.Text=_db.GetPreference("GoogleDriveClientId","");
        _driveAutoSync.IsChecked=_db.GetPreference("GoogleDriveAutoSync","false")=="true";
        SelectComboValue(_driveInterval,_db.GetPreference("GoogleDriveIntervalMinutes","60"));
        SelectComboValue(_driveRetention,_db.GetPreference("GoogleDriveRetentionCount","10"));
        var connected=new GoogleDriveBackupService(_db).IsConnected;
        var status=_db.GetPreference("GoogleDriveLastStatus","");
        _driveStatus.Text=$"Google Drive: {(connected?"Connected":"Not connected")}. {(string.IsNullOrWhiteSpace(status)?"Save settings and connect to enable cloud backup.":status)}";
    }

    private static void SelectComboValue(ComboBox combo,string value)
    {
        for(var i=0;i<combo.Items.Count;i++)
            if(string.Equals(combo.Items[i]?.ToString(),value,StringComparison.Ordinal)){combo.SelectedIndex=i;return;}
        combo.SelectedIndex=0;
    }

    private void SaveDriveSettings(object? s,RoutedEventArgs e)
    {
        try{SaveDriveSettingsCore();_driveStatus.Text="Google Drive settings saved. Automatic sync runs while the app is open.";}
        catch(Exception ex){Error(ex);}
    }

    private void SaveDriveSettingsCore()
    {
        var interval=int.Parse(_driveInterval.SelectedItem?.ToString()??"60");
        var retention=int.Parse(_driveRetention.SelectedItem?.ToString()??"10");
        _db.SavePreference("GoogleDriveClientId",_driveClientId.Text.Trim());
        _db.SavePreference("GoogleDriveAutoSync",(_driveAutoSync.IsChecked==true).ToString().ToLowerInvariant());
        _db.SavePreference("GoogleDriveIntervalMinutes",Math.Clamp(interval,15,1440).ToString());
        _db.SavePreference("GoogleDriveRetentionCount",Math.Clamp(retention,1,100).ToString());
    }

    private async void ConnectDrive(object? s,RoutedEventArgs e)
    {
        try
        {
            SaveDriveSettingsCore();
            if(string.IsNullOrWhiteSpace(_driveClientId.Text))throw new InvalidOperationException("Enter and save your Google OAuth Desktop App client ID first.");
            _driveStatus.Text="Waiting for Google authorization in your browser…";
            await new GoogleDriveBackupService(_db).ConnectAsync(_driveClientId.Text.Trim());
            _driveStatus.Text="Google Drive connected. Your backup files remain private to this app.";
            await RefreshDriveBackupsAsync();
        }
        catch(Exception ex){Error(ex);}
    }

    private void DisconnectDrive(object? s,RoutedEventArgs e)
    {
        if(MessageBox.Show("Disconnect Google Drive and remove this app's saved authorization from this Windows account? Existing backups in Google Drive will not be deleted.","Disconnect Google Drive",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        try
        {
            new GoogleDriveBackupService(_db).Disconnect();
            _driveAutoSync.IsChecked=false;
            SaveDriveSettingsCore();
            _driveBackups.ItemsSource=null;
            _driveStatus.Text="Google Drive disconnected. Existing cloud backups were not deleted.";
        }
        catch(Exception ex){Error(ex);}
    }

    private async void SyncDrive(object? s,RoutedEventArgs e)
    {
        try
        {
            SaveDriveSettingsCore();
            _driveStatus.Text="Creating and uploading a backup over an encrypted connection…";
            await new GoogleDriveBackupService(_db).SyncAsync(int.Parse(_driveRetention.SelectedItem?.ToString()??"10"));
            _driveStatus.Text=_db.GetPreference("GoogleDriveLastStatus","Backup synced.");
            await RefreshDriveBackupsAsync();
        }
        catch(Exception ex){_db.SavePreference("GoogleDriveLastStatus",$"Last sync failed: {ex.Message}");Error(ex);}
    }

    private async void RefreshDriveBackups(object? s,RoutedEventArgs e)
    {
        try{await RefreshDriveBackupsAsync();}
        catch(Exception ex){Error(ex);}
    }

    private async Task RefreshDriveBackupsAsync()
    {
        var backups=await new GoogleDriveBackupService(_db).ListBackupsAsync();
        _driveBackups.ItemsSource=backups;
        _driveStatus.Text=$"Google Drive connected. {backups.Count} backup(s) available.";
    }

    private async void RestoreDriveBackup(object? s,RoutedEventArgs e)
    {
        if(_driveBackups.SelectedItem is not GoogleDriveBackup selected){Status("Select a Google Drive backup first.");return;}
        var warning=$"Restore '{selected.Name}'? This replaces your current financial database and receipt attachments. Make sure you have a separate backup before continuing.";
        if(MessageBox.Show(warning,"Confirm Google Drive restore",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        string? path=null;
        try
        {
            _driveStatus.Text="Downloading selected Drive backup…";
            path=await new GoogleDriveBackupService(_db).DownloadBackupAsync(selected.Id);
            bool fullArchive;
            using(var archive=System.IO.Compression.ZipFile.OpenRead(path))fullArchive=archive.GetEntry("Full/Master/money-manager.db") is not null;
            if(fullArchive)
            {
                if(!_isAdmin){MessageBox.Show("This Drive backup contains all users' data. Sign in as an administrator to restore it.","Access denied",MessageBoxButton.OK,MessageBoxImage.Warning);return;}
                var fullWarning="This is a FULL application restore. It replaces the master user registry, all user databases and attachments. The application will close after the restore. Make a separate backup first. Continue?";
                if(MessageBox.Show(fullWarning,"Confirm full Google Drive restore",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
            }
            _db.RestoreBackup(path,_isAdmin);
            if(fullArchive){MessageBox.Show("Full restore completed. Money Manager Pro will now close. Restart the application and sign in again.","Restore completed",MessageBoxButton.OK,MessageBoxImage.Information);Application.Current.Shutdown();return;}
            LoadAll();
            _driveStatus.Text="Your financial database and attachments were restored from Google Drive.";
        }
        catch(Exception ex){Error(ex);}
        finally{if(path is not null&&File.Exists(path))File.Delete(path);}
    }
    private void LoadAccounts(){_accounts.ItemsSource=_db.GetAccountBalances();_group.ItemsSource=_db.GetAccountGroups().Select(x=>new {x.Id,x.Name}).ToList();_group.DisplayMemberPath="Name";_group.SelectedValuePath="Id";LoadSelectedAccountOptions();}
    private void LoadSelectedAccountOptions(){if(_accounts.SelectedItem is not AccountRecord a)return;_accountType.SelectedItem=a.AccountType;_group.SelectedValue=a.GroupId==0?null:a.GroupId;_sort.Text=a.SortOrder.ToString();_hidden.IsChecked=a.IsHidden;_exclude.IsChecked=a.ExcludeFromNetWorth;_liability.IsChecked=a.IsLiability;}
    private void SaveAccountOptions(object? s,RoutedEventArgs e){if(_accounts.SelectedItem is not AccountRecord a){Status("Select an account first.");return;}try{long? gid=_group.SelectedValue is long n&&n>0?n:null;_db.SaveAccountOptions(a.Id,_accountType.SelectedItem?.ToString()??"Other",gid,int.TryParse(_sort.Text,out var order)?order:a.SortOrder,_hidden.IsChecked==true,_exclude.IsChecked==true,_liability.IsChecked==true);LoadAccounts();Status("Account settings saved.");}catch(Exception ex){Error(ex);}}
    private void MoveAccount(int direction){if(_accounts.SelectedItem is not AccountRecord a){Status("Select an account first.");return;}try{_db.MoveAccount(a.Id,direction);LoadAccounts();Status("Account order updated.");}catch(Exception ex){Error(ex);}}
    private void AddRecurring(object? s,RoutedEventArgs e){try{if(!decimal.TryParse(_rAmount.Text,out var amount)||!DateTime.TryParse(_rStart.Text,out var start))throw new InvalidOperationException("Enter a valid amount and first due date.");DateTime? end=DateTime.TryParse(_rEnd.Text,out var parsed)?parsed:null;_db.AddRecurring(_rType.SelectedItem?.ToString()??"Expense",_rCategory.Text,_rAccount.SelectedItem?.ToString()??"",amount,_rNote.Text,_rFrequency.SelectedItem?.ToString()??"Monthly",start,end);_recurring.ItemsSource=_db.GetRecurring().Select(x=>new{ x.Id,x.Type,x.Category,x.Account,x.Amount,x.Frequency,NextDue=x.NextDue.ToString("dd MMM yyyy"),x.Active }).ToList();Status("Recurring rule saved.");}catch(Exception ex){Error(ex);}}
    private void ToggleRecurring(object? s,RoutedEventArgs e){try{var id=SelectedId(_recurring);if(id==0)throw new InvalidOperationException("Select a recurring rule.");var active=_db.GetRecurring().First(x=>x.Id==id).Active;_db.SetRecurringActive(id,!active);_recurring.ItemsSource=_db.GetRecurring().Select(x=>new{ x.Id,x.Type,x.Category,x.Account,x.Amount,x.Frequency,NextDue=x.NextDue.ToString("dd MMM yyyy"),x.Active }).ToList();Status("Recurring rule status updated.");}catch(Exception ex){Error(ex);}}
    private void ProcessRecurring(object? s,RoutedEventArgs e){try{int n=_db.ProcessDueRecurring(DateTime.Today);_recurring.ItemsSource=_db.GetRecurring().Select(x=>new{ x.Id,x.Type,x.Category,x.Account,x.Amount,x.Frequency,NextDue=x.NextDue.ToString("dd MMM yyyy"),x.Active }).ToList();Status($"Created {n} due recurring transaction(s). Re-running will not duplicate processed dates.");}catch(Exception ex){Error(ex);}}
    private void AddInstallment(object? s,RoutedEventArgs e){try{if(!decimal.TryParse(_iTotal.Text,out var total)||!decimal.TryParse(_iAmount.Text,out var amount))throw new InvalidOperationException("Enter valid installment amounts.");_db.AddInstallment(_iTitle.Text,total,amount,_iFrequency.SelectedItem?.ToString()??"Monthly",DateTime.TryParse(_iStart.Text,out var firstDue)?firstDue:DateTime.Today,_iAccount.SelectedItem?.ToString()??"",_iCategory.Text);_installments.ItemsSource=_db.GetInstallments().Select(x=>new{ x.Id,x.Title,x.Category,x.Account,x.Amount,x.Frequency,NextDue=x.NextDue.ToString("dd MMM yyyy"),x.Remaining,x.Active }).ToList();Status("Installment plan created.");}catch(Exception ex){Error(ex);}}
    private void PayInstallment(object? s,RoutedEventArgs e){try{if(!long.TryParse(_iPayId.Text,out var id))throw new InvalidOperationException("Enter the installment plan ID.");_db.PayInstallment(id,DateTime.Today);_installments.ItemsSource=_db.GetInstallments().Select(x=>new{ x.Id,x.Title,x.Category,x.Account,x.Amount,x.Frequency,NextDue=x.NextDue.ToString("dd MMM yyyy"),x.Remaining,x.Active }).ToList();Status("Installment payment recorded as an expense.");}catch(Exception ex){Error(ex);}}
    private void ToggleInstallment(object? s,RoutedEventArgs e){try{var id=SelectedId(_installments);if(id==0)throw new InvalidOperationException("Select an installment plan.");var active=_db.GetInstallments().First(x=>x.Id==id).Active;_db.SetInstallmentActive(id,!active);_installments.ItemsSource=_db.GetInstallments().Select(x=>new{ x.Id,x.Title,x.Category,x.Account,x.Amount,x.Frequency,NextDue=x.NextDue.ToString("dd MMM yyyy"),x.Remaining,x.Active }).ToList();Status("Installment plan status updated.");}catch(Exception ex){Error(ex);}}
    private void GenerateStatement(object? s,RoutedEventArgs e){try{if(!long.TryParse(_cardId.Text,out var id)||!DateTime.TryParse(_statementDate.Text,out var date))throw new InvalidOperationException("Enter a valid card ID and cycle date.");_db.GenerateCardStatement(id,date);_statements.ItemsSource=_db.GetCardStatements().Select(x=>new{ x.Id,x.Card,x.Cycle,x.Due,x.Statement,x.Paid,x.Previous,x.Mode }).ToList();Status("Card statement generated.");}catch(Exception ex){Error(ex);}}
    private void ShowCardActivity(object? s,RoutedEventArgs e){try{if(!long.TryParse(_cardId.Text,out var id))throw new InvalidOperationException("Enter a card ID first.");_cardActivity.ItemsSource=_db.GetCardDisplayActivity(id).Select(x=>new{Date=x.Date.ToString("dd MMM yyyy"),x.Description,x.Amount,x.Mode}).ToList();Status("Card activity displayed using the card's selected display mode.");}catch(Exception ex){Error(ex);}}
    private void PayStatement(object? s,RoutedEventArgs e){try{if(!long.TryParse(_statementPayId.Text,out var id)||!decimal.TryParse(_statementAmount.Text,out var amount))throw new InvalidOperationException("Enter statement ID and payment amount.");_db.PayCardStatement(id,amount,DateTime.Today,_fromAccount.Text);_statements.ItemsSource=_db.GetCardStatements().Select(x=>new{ x.Id,x.Card,x.Cycle,x.Due,x.Statement,x.Paid,x.Previous,x.Mode }).ToList();Status("Card payment recorded as a transfer.");}catch(Exception ex){Error(ex);}}
    private void SaveTemplate(object? s,RoutedEventArgs e){try{if(!decimal.TryParse(_templateAmount.Text,out var amount))throw new InvalidOperationException("Enter a valid monthly limit.");_db.SaveBudgetTemplate(_templateCategory.Text,amount,_carry.SelectedItem?.ToString()??"None");_templates.ItemsSource=_db.GetBudgetTemplates().Select(x=>new{ x.Category,x.MonthlyLimit,x.CarryMode }).ToList();Status("Budget template saved.");}catch(Exception ex){Error(ex);}}
    private void DeleteTemplate(object? s,RoutedEventArgs e){if(_templates.SelectedItem==null){Status("Select a budget template.");return;}var category=_templates.SelectedItem.GetType().GetProperty("Category")?.GetValue(_templates.SelectedItem)?.ToString()??"";if(MessageBox.Show($"Delete the {category} template? Existing monthly budgets will remain.","Delete template",MessageBoxButton.YesNo,MessageBoxImage.Warning)==MessageBoxResult.Yes){_db.DeleteBudgetTemplate(category);_templates.ItemsSource=_db.GetBudgetTemplates().Select(x=>new{ x.Category,x.MonthlyLimit,x.CarryMode }).ToList();Status("Template deleted.");}}
    private void ApplyTemplates(object? s,RoutedEventArgs e){try{int n=_db.ApplyBudgetTemplates(_budgetMonth.SelectedDate??DateTime.Today);Status($"Applied {n} budget template(s) for the selected month. Existing month budgets were not overwritten.");}catch(Exception ex){Error(ex);}}
    private void LoadAssets(){var h=_db.GetAssetHistory();_history.ItemsSource=h.Select(x=>new{Date=x.Date.ToString("dd MMM yyyy"),x.Assets,x.Liabilities,x.NetWorth}).ToList();_chart.Children.Clear();if(h.Count==0){_chart.Children.Add(new TextBlock{Text="No snapshots yet. Save today's snapshot to start your historical graph.",Margin=new Thickness(12)});return;}double max=(double)h.Max(x=>Math.Max(x.Assets,Math.Max(x.Liabilities,Math.Abs(x.NetWorth))));double min=(double)Math.Min(0m,h.Min(x=>x.NetWorth));double range=Math.Max(1,max-min);var assetPoints=new PointCollection();var liabilityPoints=new PointCollection();var netPoints=new PointCollection();for(int i=0;i<h.Count;i++){double x=24+(double)i/Math.Max(1,h.Count-1)*950;double ya=190-((double)h[i].Assets-min)/range*160;double yl=190-((double)h[i].Liabilities-min)/range*160;double yn=190-((double)h[i].NetWorth-min)/range*160;assetPoints.Add(new Point(x,ya));liabilityPoints.Add(new Point(x,yl));netPoints.Add(new Point(x,yn));var snapshot=new AssetPoint(h[i].Date,h[i].Assets,h[i].Liabilities,h[i].NetWorth);AddSnapshotPoint(x,ya,snapshot,Brushes.SeaGreen);AddSnapshotPoint(x,yl,snapshot,Brushes.IndianRed);AddSnapshotPoint(x,yn,snapshot,Brushes.RoyalBlue);} _chart.Children.Insert(0,new Polyline{Points=assetPoints,Stroke=Brushes.SeaGreen,StrokeThickness=2});_chart.Children.Insert(1,new Polyline{Points=liabilityPoints,Stroke=Brushes.IndianRed,StrokeThickness=2,StrokeDashArray=new DoubleCollection{4,2}});_chart.Children.Insert(2,new Polyline{Points=netPoints,Stroke=Brushes.RoyalBlue,StrokeThickness=3});}
    private void AddSnapshotPoint(double x,double y,AssetPoint snapshot,Brush color){var dot=new Ellipse{Width=10,Height=10,Fill=color,ToolTip=$"{snapshot.Date:d}\nAssets: {MoneyFormatter.Format(snapshot.Assets)}\nLiabilities: {MoneyFormatter.Format(snapshot.Liabilities)}\nNet worth: {MoneyFormatter.Format(snapshot.NetWorth)}",Tag=snapshot};dot.MouseLeftButtonUp+=(s,e)=>{var d=(AssetPoint)((FrameworkElement)s!).Tag;MessageBox.Show($"{d.Date:d}\nAssets: {MoneyFormatter.Format(d.Assets)}\nLiabilities: {MoneyFormatter.Format(d.Liabilities)}\nNet worth: {MoneyFormatter.Format(d.NetWorth)}","Asset history");};Canvas.SetLeft(dot,x-5);Canvas.SetTop(dot,y-5);_chart.Children.Add(dot);}

    private void Backup(object? s,RoutedEventArgs e){var d=new SaveFileDialog{Filter="Money Manager backup (*.zip)|*.zip",FileName=$"MoneyManager_{DateTime.Now:yyyyMMdd_HHmm}.zip"};if(d.ShowDialog()==true)try{_db.CreateBackup(d.FileName,_isAdmin);Status(_isAdmin?"Full application backup created, including all users and attachments.":"Your database and attachments backed up.");}catch(Exception ex){Error(ex);}}
    private void Restore(object? s,RoutedEventArgs e)
    {
        var d=new OpenFileDialog{Filter="Money Manager backup (*.zip)|*.zip"};
        if(d.ShowDialog()!=true)return;
        bool fullArchive;
        try{using var archive=System.IO.Compression.ZipFile.OpenRead(d.FileName);fullArchive=archive.GetEntry("Full/Master/money-manager.db") is not null;}
        catch(Exception ex){Error(ex);return;}
        var warning=fullArchive
            ? "This is a FULL application restore. It replaces the master user registry, all user databases and all attachments. The application will close after the restore. Make a separate backup first. Continue?"
            : "This restore replaces only your financial database and attachments. Continue?";
        if(MessageBox.Show(warning,"Confirm restore",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try
        {
            _db.RestoreBackup(d.FileName,_isAdmin);
            if(fullArchive){MessageBox.Show("Full restore completed. Money Manager Pro will now close. Restart the application and sign in again.","Restore completed",MessageBoxButton.OK,MessageBoxImage.Information);Application.Current.Shutdown();return;}
            LoadAll();Status("Your financial database and attachments were restored successfully.");
        }
        catch(Exception ex){Error(ex);}
    }
    private static long SelectedId(DataGrid grid){if(grid.SelectedItem==null)return 0;var value=grid.SelectedItem.GetType().GetProperty("Id")?.GetValue(grid.SelectedItem);return value==null?0:Convert.ToInt64(value);}
    private sealed record AssetPoint(DateTime Date,decimal Assets,decimal Liabilities,decimal NetWorth);
    private void Error(Exception ex){Status(ex.Message);MessageBox.Show(ex.Message,"Money Manager Pro",MessageBoxButton.OK,MessageBoxImage.Warning);} private void Status(string s)=>_status.Text=s;
}
