using System.Globalization;
using System.IO;
using System.IO.Compression;
using Microsoft.Data.Sqlite;
using MoneyManagerPro.Models;

namespace MoneyManagerPro.Data;

public sealed class Database
{
    private string _connectionString;
    private readonly string _masterConnectionString;
    private readonly string _rootFolder;
    public string DatabasePath { get; private set; }

    public Database()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoneyManagerPro");
        _rootFolder = folder;
        Directory.CreateDirectory(folder);
        DatabasePath = Path.Combine(folder, "money-manager.db");
        _masterConnectionString = new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString();
        _connectionString = _masterConnectionString;
        Initialize();
    }

    private void Initialize()
    {
        using var c = new SqliteConnection(_connectionString); c.Open();
        using var q = c.CreateCommand();
        q.CommandText = """
            CREATE TABLE IF NOT EXISTS Transactions(Id INTEGER PRIMARY KEY AUTOINCREMENT,TransactionDate TEXT NOT NULL,Type TEXT NOT NULL,Category TEXT NOT NULL,Account TEXT NOT NULL,Amount TEXT NOT NULL,Note TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS Accounts(Id INTEGER PRIMARY KEY AUTOINCREMENT,Name TEXT NOT NULL UNIQUE,OpeningBalance TEXT NOT NULL DEFAULT '0');
            CREATE TABLE IF NOT EXISTS Transfers(Id INTEGER PRIMARY KEY AUTOINCREMENT,TransferDate TEXT NOT NULL,FromAccount TEXT NOT NULL,ToAccount TEXT NOT NULL,Amount TEXT NOT NULL,Note TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS Budgets(Id INTEGER PRIMARY KEY AUTOINCREMENT,Category TEXT NOT NULL,Month TEXT NOT NULL,LimitAmount TEXT NOT NULL,UNIQUE(Category,Month));
            CREATE TABLE IF NOT EXISTS Users(Id INTEGER PRIMARY KEY AUTOINCREMENT,Username TEXT NOT NULL UNIQUE,DisplayName TEXT NOT NULL,PasswordHash TEXT NOT NULL,PasswordSalt TEXT NOT NULL,Role TEXT NOT NULL DEFAULT 'User',IsActive INTEGER NOT NULL DEFAULT 1,CreatedAt TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS AppMeta(Key TEXT PRIMARY KEY,Value TEXT NOT NULL);

            CREATE TABLE IF NOT EXISTS DailyNotes(NoteDate TEXT PRIMARY KEY,Note TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS RecurringTransactions(Id INTEGER PRIMARY KEY AUTOINCREMENT,Type TEXT NOT NULL,Category TEXT NOT NULL,Account TEXT NOT NULL,Amount TEXT NOT NULL,Note TEXT NOT NULL DEFAULT '',Frequency TEXT NOT NULL,StartDate TEXT NOT NULL,EndDate TEXT,NextDueDate TEXT NOT NULL,IsActive INTEGER NOT NULL DEFAULT 1);
            CREATE TABLE IF NOT EXISTS Installments(Id INTEGER PRIMARY KEY AUTOINCREMENT,Title TEXT NOT NULL,TotalAmount TEXT NOT NULL,InstallmentAmount TEXT NOT NULL,Frequency TEXT NOT NULL,StartDate TEXT NOT NULL,RemainingCount INTEGER NOT NULL,Account TEXT NOT NULL,Category TEXT NOT NULL,IsActive INTEGER NOT NULL DEFAULT 1);
            CREATE TABLE IF NOT EXISTS AccountGroups(Id INTEGER PRIMARY KEY AUTOINCREMENT,Name TEXT NOT NULL UNIQUE,SortOrder INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS CreditCards(Id INTEGER PRIMARY KEY AUTOINCREMENT,AccountName TEXT NOT NULL,StatementDay INTEGER NOT NULL,PaymentDueDay INTEGER NOT NULL,GraceDays INTEGER NOT NULL DEFAULT 0,PaymentAccount TEXT,DisplayMode TEXT NOT NULL DEFAULT 'TransactionDate');
            CREATE TABLE IF NOT EXISTS CreditCardPayments(Id INTEGER PRIMARY KEY AUTOINCREMENT,CreditCardId INTEGER NOT NULL,PaymentDate TEXT NOT NULL,Amount TEXT NOT NULL,FromAccount TEXT NOT NULL,Note TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS BudgetTemplates(Id INTEGER PRIMARY KEY AUTOINCREMENT,Category TEXT NOT NULL UNIQUE,MonthlyLimit TEXT NOT NULL,CarryForwardMode TEXT NOT NULL DEFAULT 'None');
            CREATE TABLE IF NOT EXISTS BudgetCarryForward(Category TEXT NOT NULL,Month TEXT NOT NULL,Amount TEXT NOT NULL,PRIMARY KEY(Category,Month));
            CREATE TABLE IF NOT EXISTS CreditCardStatements(Id INTEGER PRIMARY KEY AUTOINCREMENT,CreditCardId INTEGER NOT NULL,CycleStart TEXT NOT NULL,CycleEnd TEXT NOT NULL,DueDate TEXT NOT NULL,StatementAmount TEXT NOT NULL,PaidAmount TEXT NOT NULL DEFAULT '0',PreviousUnpaid TEXT NOT NULL DEFAULT '0',DisplayMode TEXT NOT NULL DEFAULT 'TransactionDate',UNIQUE(CreditCardId,CycleEnd));
            CREATE TABLE IF NOT EXISTS AssetSnapshots(Id INTEGER PRIMARY KEY AUTOINCREMENT,SnapshotDate TEXT NOT NULL UNIQUE,TotalAssets TEXT NOT NULL,TotalLiabilities TEXT NOT NULL,NetWorth TEXT NOT NULL);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_CreditCards_AccountName ON CreditCards(AccountName);
            INSERT OR IGNORE INTO Accounts(Name,OpeningBalance) VALUES('Cash','0'),('Bank','0'),('Savings','0');
            """;
        q.ExecuteNonQuery();
        using var owner = c.CreateCommand();
        owner.CommandText = "INSERT OR IGNORE INTO AppMeta(Key,Value) SELECT 'LegacyOwnerUserId', CAST(MIN(Id) AS TEXT) FROM Users HAVING COUNT(*)>0;";
        owner.ExecuteNonQuery();
        using(var recoveryTables=c.CreateCommand())
        {
            recoveryTables.CommandText="CREATE TABLE IF NOT EXISTS PasswordResetChallenges(UserId INTEGER PRIMARY KEY,CodeSalt TEXT NOT NULL,CodeHash TEXT NOT NULL,ExpiresUtc TEXT NOT NULL,CreatedUtc TEXT NOT NULL,AttemptCount INTEGER NOT NULL DEFAULT 0); CREATE TABLE IF NOT EXISTS PasswordResetRequestLog(UserId INTEGER NOT NULL,RequestedUtc TEXT NOT NULL);";
            recoveryTables.ExecuteNonQuery();
        }
        EnsureTransactionColumns(c);
        EnsureAccountColumns(c);
        EnsureInstallmentColumns(c);
        EnsureUserRecoveryColumns(c);
    }

    // Each login receives a separate financial database. The original database remains the
    // legacy owner's store so existing transactions, accounts, transfers and budgets survive.
    public void SwitchUser(UserRecord user)
    {
        using var master = new SqliteConnection(_masterConnectionString);
        master.Open();
        long? ownerId = null;
        using (var read = master.CreateCommand())
        {
            read.CommandText = "SELECT Value FROM AppMeta WHERE Key='LegacyOwnerUserId';";
            var value = read.ExecuteScalar() as string;
            if (long.TryParse(value, out var parsed)) ownerId = parsed;
        }
        if (ownerId is null)
        {
            using var set = master.CreateCommand();
            set.CommandText = "INSERT OR IGNORE INTO AppMeta(Key,Value) VALUES('LegacyOwnerUserId',$id);";
            set.Parameters.AddWithValue("$id", user.Id.ToString(CultureInfo.InvariantCulture));
            set.ExecuteNonQuery();
            ownerId = user.Id;
        }
        if (user.Id == ownerId.Value)
        {
            DatabasePath = Path.Combine(_rootFolder, "money-manager.db");
            _connectionString = _masterConnectionString;
            return;
        }
        var userFolder = Path.Combine(_rootFolder, "Users");
        Directory.CreateDirectory(userFolder);
        DatabasePath = Path.Combine(userFolder, $"user_{user.Id}.db");
        _connectionString = new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString();
        InitializeFinancialStore();
        // V1.4 stored non-owner attachments in a shared Users\Attachments folder.
        // Copy only files referenced by this user's records into the isolated folder.
        MigrateLegacyAttachments(DatabasePath, Path.Combine(_rootFolder, "Users", "Attachments"), GetAttachmentFolderPath());
    }

    private void InitializeFinancialStore()
    {
        using var c = new SqliteConnection(_connectionString);
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = """
            CREATE TABLE IF NOT EXISTS Transactions(Id INTEGER PRIMARY KEY AUTOINCREMENT,TransactionDate TEXT NOT NULL,Type TEXT NOT NULL,Category TEXT NOT NULL,Account TEXT NOT NULL,Amount TEXT NOT NULL,Note TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS Accounts(Id INTEGER PRIMARY KEY AUTOINCREMENT,Name TEXT NOT NULL UNIQUE,OpeningBalance TEXT NOT NULL DEFAULT '0');
            CREATE TABLE IF NOT EXISTS Transfers(Id INTEGER PRIMARY KEY AUTOINCREMENT,TransferDate TEXT NOT NULL,FromAccount TEXT NOT NULL,ToAccount TEXT NOT NULL,Amount TEXT NOT NULL,Note TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS Budgets(Id INTEGER PRIMARY KEY AUTOINCREMENT,Category TEXT NOT NULL,Month TEXT NOT NULL,LimitAmount TEXT NOT NULL,UNIQUE(Category,Month));
            CREATE TABLE IF NOT EXISTS Users(Id INTEGER PRIMARY KEY AUTOINCREMENT,Username TEXT NOT NULL UNIQUE,DisplayName TEXT NOT NULL,PasswordHash TEXT NOT NULL,PasswordSalt TEXT NOT NULL,Role TEXT NOT NULL DEFAULT 'User',IsActive INTEGER NOT NULL DEFAULT 1,CreatedAt TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS AppMeta(Key TEXT PRIMARY KEY,Value TEXT NOT NULL);

            CREATE TABLE IF NOT EXISTS DailyNotes(NoteDate TEXT PRIMARY KEY,Note TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS RecurringTransactions(Id INTEGER PRIMARY KEY AUTOINCREMENT,Type TEXT NOT NULL,Category TEXT NOT NULL,Account TEXT NOT NULL,Amount TEXT NOT NULL,Note TEXT NOT NULL DEFAULT '',Frequency TEXT NOT NULL,StartDate TEXT NOT NULL,EndDate TEXT,NextDueDate TEXT NOT NULL,IsActive INTEGER NOT NULL DEFAULT 1);
            CREATE TABLE IF NOT EXISTS Installments(Id INTEGER PRIMARY KEY AUTOINCREMENT,Title TEXT NOT NULL,TotalAmount TEXT NOT NULL,InstallmentAmount TEXT NOT NULL,Frequency TEXT NOT NULL,StartDate TEXT NOT NULL,RemainingCount INTEGER NOT NULL,Account TEXT NOT NULL,Category TEXT NOT NULL,IsActive INTEGER NOT NULL DEFAULT 1);
            CREATE TABLE IF NOT EXISTS AccountGroups(Id INTEGER PRIMARY KEY AUTOINCREMENT,Name TEXT NOT NULL UNIQUE,SortOrder INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS CreditCards(Id INTEGER PRIMARY KEY AUTOINCREMENT,AccountName TEXT NOT NULL,StatementDay INTEGER NOT NULL,PaymentDueDay INTEGER NOT NULL,GraceDays INTEGER NOT NULL DEFAULT 0,PaymentAccount TEXT,DisplayMode TEXT NOT NULL DEFAULT 'TransactionDate');
            CREATE TABLE IF NOT EXISTS CreditCardPayments(Id INTEGER PRIMARY KEY AUTOINCREMENT,CreditCardId INTEGER NOT NULL,PaymentDate TEXT NOT NULL,Amount TEXT NOT NULL,FromAccount TEXT NOT NULL,Note TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS BudgetTemplates(Id INTEGER PRIMARY KEY AUTOINCREMENT,Category TEXT NOT NULL UNIQUE,MonthlyLimit TEXT NOT NULL,CarryForwardMode TEXT NOT NULL DEFAULT 'None');
            CREATE TABLE IF NOT EXISTS BudgetCarryForward(Category TEXT NOT NULL,Month TEXT NOT NULL,Amount TEXT NOT NULL,PRIMARY KEY(Category,Month));
            CREATE TABLE IF NOT EXISTS CreditCardStatements(Id INTEGER PRIMARY KEY AUTOINCREMENT,CreditCardId INTEGER NOT NULL,CycleStart TEXT NOT NULL,CycleEnd TEXT NOT NULL,DueDate TEXT NOT NULL,StatementAmount TEXT NOT NULL,PaidAmount TEXT NOT NULL DEFAULT '0',PreviousUnpaid TEXT NOT NULL DEFAULT '0',DisplayMode TEXT NOT NULL DEFAULT 'TransactionDate',UNIQUE(CreditCardId,CycleEnd));
            CREATE TABLE IF NOT EXISTS AssetSnapshots(Id INTEGER PRIMARY KEY AUTOINCREMENT,SnapshotDate TEXT NOT NULL UNIQUE,TotalAssets TEXT NOT NULL,TotalLiabilities TEXT NOT NULL,NetWorth TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS AccountGroups(Id INTEGER PRIMARY KEY AUTOINCREMENT,Name TEXT NOT NULL UNIQUE,SortOrder INTEGER NOT NULL DEFAULT 0);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_CreditCards_AccountName ON CreditCards(AccountName);
            INSERT OR IGNORE INTO Accounts(Name,OpeningBalance) VALUES('Cash','0'),('Bank','0'),('Savings','0');
            """;
        q.ExecuteNonQuery();
        EnsureTransactionColumns(c);
        EnsureAccountColumns(c);
        EnsureInstallmentColumns(c);
        EnsureUserRecoveryColumns(c);
    }

    private static void EnsureUserRecoveryColumns(SqliteConnection connection)
    {
        using var check=connection.CreateCommand();
        check.CommandText="PRAGMA table_info(Users);";
        using var reader=check.ExecuteReader();
        var hasEmail=false;
        while(reader.Read())
            if(reader.GetString(1).Equals("RecoveryEmail",StringComparison.OrdinalIgnoreCase))hasEmail=true;
        reader.Close();
        if(!hasEmail)
        {
            using var alter=connection.CreateCommand();
            alter.CommandText="ALTER TABLE Users ADD COLUMN RecoveryEmail TEXT NOT NULL DEFAULT '';";
            alter.ExecuteNonQuery();
        }
    }

    private static void EnsureTransactionColumns(SqliteConnection c)
    {
        var columns = new Dictionary<string,string> {
            ["Payee"]="TEXT NOT NULL DEFAULT ''", ["Description"]="TEXT NOT NULL DEFAULT ''",
            ["Subcategory"]="TEXT NOT NULL DEFAULT ''", ["Tags"]="TEXT NOT NULL DEFAULT ''",
            ["ReceiptPath"]="TEXT NOT NULL DEFAULT ''", ["IsBookmarked"]="INTEGER NOT NULL DEFAULT 0"
        };
        foreach (var item in columns)
        {
            using var check = c.CreateCommand(); check.CommandText = "PRAGMA table_info(Transactions);";
            using var reader = check.ExecuteReader(); bool found = false;
            while (reader.Read()) if (reader.GetString(1).Equals(item.Key,StringComparison.OrdinalIgnoreCase)) found=true;
            reader.Close();
            if (!found) { using var alter=c.CreateCommand(); alter.CommandText=$"ALTER TABLE Transactions ADD COLUMN {item.Key} {item.Value};"; alter.ExecuteNonQuery(); }
        }
    }

    private static void EnsureAccountColumns(SqliteConnection c)
    {
        var columns = new Dictionary<string,string> { ["AccountType"]="TEXT NOT NULL DEFAULT 'Cash'", ["GroupId"]="INTEGER", ["SortOrder"]="INTEGER NOT NULL DEFAULT 0", ["IsHidden"]="INTEGER NOT NULL DEFAULT 0", ["ExcludeFromNetWorth"]="INTEGER NOT NULL DEFAULT 0", ["IsLiability"]="INTEGER NOT NULL DEFAULT 0" };
        bool addedOrder=false; foreach (var item in columns) { using var check=c.CreateCommand(); check.CommandText="PRAGMA table_info(Accounts);"; using var r=check.ExecuteReader(); bool found=false; while(r.Read()) if(r.GetString(1).Equals(item.Key,StringComparison.OrdinalIgnoreCase)) found=true; r.Close(); if(!found){using var a=c.CreateCommand();a.CommandText=$"ALTER TABLE Accounts ADD COLUMN {item.Key} {item.Value};";a.ExecuteNonQuery();if(item.Key=="SortOrder")addedOrder=true;} } if(addedOrder){using var order=c.CreateCommand();order.CommandText="UPDATE Accounts SET SortOrder=Id;";order.ExecuteNonQuery();}
    }
    private static void EnsureInstallmentColumns(SqliteConnection c)
    {
        var columns = new Dictionary<string,string> { ["NextDueDate"]="TEXT NOT NULL DEFAULT ''", ["PaidCount"]="INTEGER NOT NULL DEFAULT 0", ["Note"]="TEXT NOT NULL DEFAULT ''" };
        foreach (var item in columns) { using var check=c.CreateCommand(); check.CommandText="PRAGMA table_info(Installments);"; using var r=check.ExecuteReader(); bool found=false; while(r.Read()) if(r.GetString(1).Equals(item.Key,StringComparison.OrdinalIgnoreCase)) found=true; r.Close(); if(!found){using var a=c.CreateCommand();a.CommandText=$"ALTER TABLE Installments ADD COLUMN {item.Key} {item.Value};";a.ExecuteNonQuery();} } using(var fix=c.CreateCommand()){fix.CommandText="UPDATE Installments SET NextDueDate=StartDate WHERE NextDueDate='' OR NextDueDate IS NULL;";fix.ExecuteNonQuery();}
    }

    private string GetAttachmentFolderPath() => GetAttachmentFolderForDatabasePath(DatabasePath);

    private static string GetAttachmentFolderForDatabasePath(string databasePath)
    {
        var parent = Path.GetDirectoryName(databasePath)!;
        if (string.Equals(Path.GetFileName(parent), "Users", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(parent, "Attachments", Path.GetFileNameWithoutExtension(databasePath));
        return Path.Combine(parent, "Attachments");
    }

    private static void MigrateLegacyAttachments(string databasePath, string legacyFolder, string targetFolder)
    {
        if (!Directory.Exists(legacyFolder) || string.Equals(Path.GetFullPath(legacyFolder), Path.GetFullPath(targetFolder), StringComparison.OrdinalIgnoreCase)) return;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
        db.Open();
        var refs = new List<(long Id, string Path)>();
        using (var q = db.CreateCommand())
        {
            q.CommandText = "SELECT Id,ReceiptPath FROM Transactions WHERE COALESCE(ReceiptPath,'')<>'';";
            using var r = q.ExecuteReader();
            while (r.Read()) refs.Add((r.GetInt64(0), r.GetString(1)));
        }
        Directory.CreateDirectory(targetFolder);
        foreach (var item in refs)
        {
            if (!File.Exists(item.Path)) continue;
            var target = Path.Combine(targetFolder, Path.GetFileName(item.Path));
            if (!File.Exists(target)) File.Copy(item.Path, target, false);
            using var update = db.CreateCommand();
            update.CommandText = "UPDATE Transactions SET ReceiptPath=$p WHERE Id=$i;";
            update.Parameters.AddWithValue("$p", target);
            update.Parameters.AddWithValue("$i", item.Id);
            update.ExecuteNonQuery();
        }
    }

    public string StoreAttachment(string sourcePath)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Attachment file was not found.", sourcePath);
        var folder = GetAttachmentFolderPath(); Directory.CreateDirectory(folder);
        var ext = Path.GetExtension(sourcePath); var target = Path.Combine(folder, $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}{ext}");
        File.Copy(sourcePath,target,false); return target;
    }

    private static void AddTransactionParams(SqliteCommand q, TransactionRecord x)
    {
        q.Parameters.AddWithValue("$date", x.TransactionDate.ToString("O")); q.Parameters.AddWithValue("$type", x.Type);
        q.Parameters.AddWithValue("$category", x.Category); q.Parameters.AddWithValue("$account", x.Account);
        q.Parameters.AddWithValue("$amount", x.Amount.ToString(CultureInfo.InvariantCulture)); q.Parameters.AddWithValue("$note", x.Note); q.Parameters.AddWithValue("$payee",x.Payee); q.Parameters.AddWithValue("$description",x.Description); q.Parameters.AddWithValue("$subcategory",x.Subcategory); q.Parameters.AddWithValue("$tags",x.Tags); q.Parameters.AddWithValue("$receipt",x.ReceiptPath); q.Parameters.AddWithValue("$bookmark",x.IsBookmarked?1:0);
    }
    private static TransactionRecord ReadTransaction(SqliteDataReader r) => new()
    { Id=r.GetInt64(0), TransactionDate=DateTime.Parse(r.GetString(1),null,DateTimeStyles.RoundtripKind), Type=r.GetString(2), Category=r.GetString(3), Account=r.GetString(4), Amount=decimal.Parse(r.GetString(5),CultureInfo.InvariantCulture), Note=r.GetString(6), Payee=r.GetString(7), Description=r.GetString(8), Subcategory=r.GetString(9), Tags=r.GetString(10), ReceiptPath=r.GetString(11), IsBookmarked=r.GetInt64(12)==1 };
    public void AddTransaction(TransactionRecord x) { using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO Transactions(TransactionDate,Type,Category,Account,Amount,Note,Payee,Description,Subcategory,Tags,ReceiptPath,IsBookmarked) VALUES($date,$type,$category,$account,$amount,$note,$payee,$description,$subcategory,$tags,$receipt,$bookmark);";AddTransactionParams(q,x);q.ExecuteNonQuery(); }
    public void ImportTransactions(IEnumerable<TransactionRecord> records)
    {
        using var c=new SqliteConnection(_connectionString);c.Open();using var tx=c.BeginTransaction();
        foreach(var record in records){using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="INSERT INTO Transactions(TransactionDate,Type,Category,Account,Amount,Note,Payee,Description,Subcategory,Tags,ReceiptPath,IsBookmarked) VALUES($date,$type,$category,$account,$amount,$note,$payee,$description,$subcategory,$tags,$receipt,$bookmark);";AddTransactionParams(q,record);q.ExecuteNonQuery();}
        tx.Commit();
    }
    public void UpdateTransaction(TransactionRecord x) { using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="UPDATE Transactions SET TransactionDate=$date,Type=$type,Category=$category,Account=$account,Amount=$amount,Note=$note,Payee=$payee,Description=$description,Subcategory=$subcategory,Tags=$tags,ReceiptPath=$receipt,IsBookmarked=$bookmark WHERE Id=$id;";AddTransactionParams(q,x);q.Parameters.AddWithValue("$id",x.Id);q.ExecuteNonQuery(); }
    public void DeleteTransaction(long id) { using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="DELETE FROM Transactions WHERE Id=$id;";q.Parameters.AddWithValue("$id",id);q.ExecuteNonQuery(); }
    public List<TransactionRecord> GetTransactions(string search="",string type="All",DateTime? from=null,DateTime? to=null,string account="All",string category="All") { var rows=new List<TransactionRecord>();using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();var sql="SELECT Id,TransactionDate,Type,Category,Account,Amount,Note,Payee,Description,Subcategory,Tags,ReceiptPath,IsBookmarked FROM Transactions WHERE 1=1";if(!string.IsNullOrWhiteSpace(search))sql+=" AND (Category LIKE $search OR Account LIKE $search OR Note LIKE $search OR Payee LIKE $search OR Description LIKE $search OR Tags LIKE $search)";if(type!="All")sql+=" AND Type=$type";if(account!="All")sql+=" AND Account=$account";if(category!="All")sql+=" AND Category=$category";if(from.HasValue)sql+=" AND TransactionDate >= $from";if(to.HasValue)sql+=" AND TransactionDate < $to";q.CommandText=sql+" ORDER BY TransactionDate DESC,Id DESC;";if(!string.IsNullOrWhiteSpace(search))q.Parameters.AddWithValue("$search",$"%{search.Trim()}%");if(type!="All")q.Parameters.AddWithValue("$type",type);if(account!="All")q.Parameters.AddWithValue("$account",account);if(category!="All")q.Parameters.AddWithValue("$category",category);if(from.HasValue)q.Parameters.AddWithValue("$from",from.Value.Date.ToString("O"));if(to.HasValue)q.Parameters.AddWithValue("$to",to.Value.Date.AddDays(1).ToString("O"));using var r=q.ExecuteReader();while(r.Read())rows.Add(ReadTransaction(r));return rows; }
    public List<TransactionRecord> GetRecentTransactions(int limit=12) { var rows=new List<TransactionRecord>();using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Id,TransactionDate,Type,Category,Account,Amount,Note,Payee,Description,Subcategory,Tags,ReceiptPath,IsBookmarked FROM Transactions ORDER BY TransactionDate DESC,Id DESC LIMIT $limit;";q.Parameters.AddWithValue("$limit",limit);using var r=q.ExecuteReader();while(r.Read())rows.Add(ReadTransaction(r));return rows; }
    public List<TransactionRecord> GetTransactionsForDate(DateTime date)
    {
        var rows=new List<TransactionRecord>(); using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();
        q.CommandText="SELECT Id,TransactionDate,Type,Category,Account,Amount,Note,Payee,Description,Subcategory,Tags,ReceiptPath,IsBookmarked FROM Transactions WHERE TransactionDate >= $s AND TransactionDate < $e ORDER BY TransactionDate,Id;";
        q.Parameters.AddWithValue("$s",date.Date.ToString("O"));q.Parameters.AddWithValue("$e",date.Date.AddDays(1).ToString("O"));using var r=q.ExecuteReader();while(r.Read())rows.Add(ReadTransaction(r));return rows;
    }
    public string GetDailyNote(DateTime date)
    { using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Note FROM DailyNotes WHERE NoteDate=$d;";q.Parameters.AddWithValue("$d",date.ToString("yyyy-MM-dd"));return (string?)q.ExecuteScalar()??""; }
    public void SaveDailyNote(DateTime date,string note)
    { using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO DailyNotes(NoteDate,Note) VALUES($d,$n) ON CONFLICT(NoteDate) DO UPDATE SET Note=excluded.Note;";q.Parameters.AddWithValue("$d",date.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$n",note??"");q.ExecuteNonQuery(); }
    public (decimal Income,decimal Expenses) GetPeriodTotals(DateTime start,DateTime endExclusive)
    { decimal income=0,expense=0;using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Type,Amount FROM Transactions WHERE TransactionDate >= $s AND TransactionDate < $e;";q.Parameters.AddWithValue("$s",start.Date.ToString("O"));q.Parameters.AddWithValue("$e",endExclusive.Date.ToString("O"));using var r=q.ExecuteReader();while(r.Read()){var amount=decimal.Parse(r.GetString(1),CultureInfo.InvariantCulture);if(r.GetString(0)=="Income")income+=amount;else if(r.GetString(0)=="Expense")expense+=amount;}return(income,expense); }

    public (decimal Income,decimal Expenses) GetMonthTotals(DateTime month) { using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Type,Amount FROM Transactions WHERE TransactionDate >= $start AND TransactionDate < $end;";q.Parameters.AddWithValue("$start",new DateTime(month.Year,month.Month,1).ToString("O"));q.Parameters.AddWithValue("$end",new DateTime(month.Year,month.Month,1).AddMonths(1).ToString("O"));decimal income=0,expenses=0;using var r=q.ExecuteReader();while(r.Read()){var a=decimal.Parse(r.GetString(1),CultureInfo.InvariantCulture);if(r.GetString(0)=="Income")income+=a;else if(r.GetString(0)=="Expense")expenses+=a;}return(income,expenses); }
    public decimal GetNetBalance() => GetAccountBalances().Sum(a=>a.Balance);

    public string GetPreference(string key,string defaultValue){using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Value FROM AppMeta WHERE Key=$k;";q.Parameters.AddWithValue("$k",key);return (string?)q.ExecuteScalar()??defaultValue;}
    public void SavePreference(string key,string value){if(string.IsNullOrWhiteSpace(key))throw new ArgumentException("Preference key is required.",nameof(key));using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO AppMeta(Key,Value) VALUES($k,$v) ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value;";q.Parameters.AddWithValue("$k",key);q.Parameters.AddWithValue("$v",value);q.ExecuteNonQuery();}
    public string GetMasterPreference(string key,string defaultValue){using var c=new SqliteConnection(_masterConnectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Value FROM AppMeta WHERE Key=$k;";q.Parameters.AddWithValue("$k",key);return (string?)q.ExecuteScalar()??defaultValue;}
    public void SaveMasterPreference(string key,string value){if(string.IsNullOrWhiteSpace(key))throw new ArgumentException("Preference key is required.",nameof(key));using var c=new SqliteConnection(_masterConnectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO AppMeta(Key,Value) VALUES($k,$v) ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value;";q.Parameters.AddWithValue("$k",key);q.Parameters.AddWithValue("$v",value);q.ExecuteNonQuery();}

    public List<string> GetAccountNames(bool includeHidden=false) { var names=new List<string>();using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText=includeHidden?"SELECT Name FROM Accounts ORDER BY SortOrder,Name;":"SELECT Name FROM Accounts WHERE IsHidden=0 ORDER BY SortOrder,Name;";using var r=q.ExecuteReader();while(r.Read())names.Add(r.GetString(0));return names; }
    public List<AccountRecord> GetAccountBalances()
    {
        var rows = new List<AccountRecord>();
        using var c = new SqliteConnection(_connectionString); c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT a.Id,a.Name,a.OpeningBalance,a.AccountType,COALESCE(a.GroupId,0),a.SortOrder,a.IsHidden,a.ExcludeFromNetWorth,a.IsLiability,COALESCE(g.Name,'Ungrouped') FROM Accounts a LEFT JOIN AccountGroups g ON g.Id=a.GroupId ORDER BY a.SortOrder,a.Name;";
        using var r = q.ExecuteReader();
        while (r.Read()) rows.Add(new AccountRecord { Id=r.GetInt64(0), Name=r.GetString(1), OpeningBalance=decimal.Parse(r.GetString(2),CultureInfo.InvariantCulture), Balance=decimal.Parse(r.GetString(2),CultureInfo.InvariantCulture), AccountType=r.GetString(3), GroupId=r.IsDBNull(4)?0:r.GetInt64(4), SortOrder=r.GetInt32(5), IsHidden=r.GetInt64(6)==1, ExcludeFromNetWorth=r.GetInt64(7)==1, IsLiability=r.GetInt64(8)==1, GroupName=r.GetString(9) });
        r.Close();
        var byName = rows.ToDictionary(x=>x.Name, StringComparer.OrdinalIgnoreCase);
        using var activity = c.CreateCommand();
        activity.CommandText = "SELECT Account,Type,Amount FROM Transactions UNION ALL SELECT FromAccount,'TransferOut',Amount FROM Transfers UNION ALL SELECT ToAccount,'TransferIn',Amount FROM Transfers;";
        using var ar = activity.ExecuteReader();
        while(ar.Read())
        {
            var name=ar.GetString(0); if(!byName.TryGetValue(name,out var account)) continue;
            var amount=decimal.Parse(ar.GetString(2),CultureInfo.InvariantCulture);
            account.Balance += ar.GetString(1) switch { "Income"=>amount, "Expense"=>-amount, "TransferIn"=>amount, "TransferOut"=>-amount, _=>0m };
        }
        return rows;
    }
    public void AddAccount(string name,decimal openingBalance) { using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO Accounts(Name,OpeningBalance) VALUES($name,$balance);";q.Parameters.AddWithValue("$name",name.Trim());q.Parameters.AddWithValue("$balance",openingBalance.ToString(CultureInfo.InvariantCulture));q.ExecuteNonQuery(); }
    public void UpdateAccount(long id,string name,decimal openingBalance) { using var c=new SqliteConnection(_connectionString);c.Open();using var tx=c.BeginTransaction();using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT Name FROM Accounts WHERE Id=$id;";q.Parameters.AddWithValue("$id",id);var old=(string?)q.ExecuteScalar()??throw new InvalidOperationException("Account not found.");using var u=c.CreateCommand();u.Transaction=tx;u.CommandText="UPDATE Accounts SET Name=$name,OpeningBalance=$balance WHERE Id=$id;";u.Parameters.AddWithValue("$name",name.Trim());u.Parameters.AddWithValue("$balance",openingBalance.ToString(CultureInfo.InvariantCulture));u.Parameters.AddWithValue("$id",id);u.ExecuteNonQuery();if(!old.Equals(name.Trim(),StringComparison.Ordinal)){using var a=c.CreateCommand();a.Transaction=tx;a.CommandText="UPDATE Transactions SET Account=$new WHERE Account=$old; UPDATE Transfers SET FromAccount=$new WHERE FromAccount=$old; UPDATE Transfers SET ToAccount=$new WHERE ToAccount=$old;";a.Parameters.AddWithValue("$new",name.Trim());a.Parameters.AddWithValue("$old",old);a.ExecuteNonQuery();}}tx.Commit(); }
    public bool CanDeleteAccount(long id) { using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Name FROM Accounts WHERE Id=$id;";q.Parameters.AddWithValue("$id",id);var name=(string?)q.ExecuteScalar();if(name is null)return false;using var check=c.CreateCommand();check.CommandText="SELECT (SELECT COUNT(*) FROM Transactions WHERE Account=$name)+(SELECT COUNT(*) FROM Transfers WHERE FromAccount=$name OR ToAccount=$name);";check.Parameters.AddWithValue("$name",name);return Convert.ToInt64(check.ExecuteScalar())==0; }
    public void DeleteAccount(long id) { if(!CanDeleteAccount(id))throw new InvalidOperationException("This account has transactions or transfers. It cannot be deleted.");using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="DELETE FROM Accounts WHERE Id=$id;";q.Parameters.AddWithValue("$id",id);q.ExecuteNonQuery(); }
    public void AddTransfer(DateTime date,string from,string to,decimal amount,string note) { if(from==to)throw new InvalidOperationException("Choose two different accounts.");if(amount<=0)throw new InvalidOperationException("Transfer amount must be greater than zero.");using var c=new SqliteConnection(_connectionString);c.Open();using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="INSERT INTO Transfers(TransferDate,FromAccount,ToAccount,Amount,Note) VALUES($date,$from,$to,$amount,$note);";q.Parameters.AddWithValue("$date",date.ToString("O"));q.Parameters.AddWithValue("$from",from);q.Parameters.AddWithValue("$to",to);q.Parameters.AddWithValue("$amount",amount.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$note",note);q.ExecuteNonQuery();tx.Commit(); }

    public List<string> GetCategories(string type = "Expense")
    {
        var values = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        using var c = new SqliteConnection(_connectionString); c.Open();
        using var q = c.CreateCommand(); q.CommandText = "SELECT DISTINCT Category FROM Transactions WHERE Type=$type ORDER BY Category;"; q.Parameters.AddWithValue("$type", type);
        using var r = q.ExecuteReader(); while (r.Read()) if (!string.IsNullOrWhiteSpace(r.GetString(0))) values.Add(r.GetString(0));
        foreach (var item in (type == "Income" ? new[] { "Salary", "Business", "Investment", "Gift", "Other Income" } : new[] { "Food", "Transport", "Shopping", "Bills", "Health", "Education", "Entertainment", "Home", "Other" })) values.Add(item);
        return values.ToList();
    }
    public List<BudgetRecord> GetBudgetOverview(DateTime month)
    {
        var key = new DateTime(month.Year, month.Month, 1).ToString("yyyy-MM");
        var result = new List<BudgetRecord>();
        using var c = new SqliteConnection(_connectionString); c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT b.Id,b.Category,b.LimitAmount,COALESCE(f.Amount,'0') FROM Budgets b LEFT JOIN BudgetCarryForward f ON f.Category=b.Category AND f.Month=b.Month WHERE b.Month=$month ORDER BY b.Category;"; q.Parameters.AddWithValue("$month", key);
        using (var r = q.ExecuteReader()) while (r.Read()) result.Add(new BudgetRecord { Id=r.GetInt64(0), Category=r.GetString(1), LimitAmount=decimal.Parse(r.GetString(2), CultureInfo.InvariantCulture), CarryForward=decimal.Parse(r.GetString(3),CultureInfo.InvariantCulture) });
        foreach (var b in result)
        {
            using var used = c.CreateCommand(); used.CommandText = "SELECT Amount FROM Transactions WHERE Type='Expense' AND Category=$category AND TransactionDate >= $start AND TransactionDate < $end;";
            used.Parameters.AddWithValue("$category", b.Category); used.Parameters.AddWithValue("$start", new DateTime(month.Year,month.Month,1).ToString("O")); used.Parameters.AddWithValue("$end", new DateTime(month.Year,month.Month,1).AddMonths(1).ToString("O"));
            using var r = used.ExecuteReader(); while(r.Read()) b.Spent += decimal.Parse(r.GetString(0), CultureInfo.InvariantCulture);
        }
        return result;
    }
    public void SaveBudget(long id, string category, DateTime month, decimal limit)
    {
        if (string.IsNullOrWhiteSpace(category) || limit <= 0) throw new InvalidOperationException("Enter a category and a budget amount greater than zero.");
        using var c = new SqliteConnection(_connectionString); c.Open(); using var q = c.CreateCommand();
        if (id == 0) q.CommandText = "INSERT INTO Budgets(Category,Month,LimitAmount) VALUES($category,$month,$amount) ON CONFLICT(Category,Month) DO UPDATE SET LimitAmount=excluded.LimitAmount;";
        else { q.CommandText = "UPDATE Budgets SET Category=$category,Month=$month,LimitAmount=$amount WHERE Id=$id;"; q.Parameters.AddWithValue("$id", id); }
        q.Parameters.AddWithValue("$category", category.Trim()); q.Parameters.AddWithValue("$month", new DateTime(month.Year,month.Month,1).ToString("yyyy-MM")); q.Parameters.AddWithValue("$amount", limit.ToString(CultureInfo.InvariantCulture)); q.ExecuteNonQuery();
    }
    public void DeleteBudget(long id) { using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="DELETE FROM Budgets WHERE Id=$id;";q.Parameters.AddWithValue("$id",id);q.ExecuteNonQuery(); }
    public (decimal Income, decimal Expenses, List<CategoryTotal> IncomeCategories, List<CategoryTotal> ExpenseCategories) GetAnalysis(DateTime month)
        => GetAnalysis(new DateTime(month.Year,month.Month,1),new DateTime(month.Year,month.Month,1).AddMonths(1));

    public (decimal Income, decimal Expenses, List<CategoryTotal> IncomeCategories, List<CategoryTotal> ExpenseCategories) GetAnalysis(DateTime start, DateTime endExclusive)
    {
        decimal income=0,expenses=0; var inc=new List<CategoryTotal>(); var exp=new List<CategoryTotal>();
        using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Type,Category,Amount FROM Transactions WHERE TransactionDate >= $start AND TransactionDate < $end ORDER BY Category;";q.Parameters.AddWithValue("$start",start.Date.ToString("O"));q.Parameters.AddWithValue("$end",endExclusive.Date.ToString("O"));
        using var r=q.ExecuteReader();while(r.Read()){var type=r.GetString(0);var category=r.GetString(1);var amount=decimal.Parse(r.GetString(2),CultureInfo.InvariantCulture);if(type=="Income"){income+=amount;inc.Add(new CategoryTotal{Category=category,Amount=amount});}else if(type=="Expense"){expenses+=amount;exp.Add(new CategoryTotal{Category=category,Amount=amount});}}
        return(income,expenses,inc.GroupBy(x=>x.Category).Select(g=>new CategoryTotal{Category=g.Key,Amount=g.Sum(x=>x.Amount)}).OrderByDescending(x=>x.Amount).ToList(),exp.GroupBy(x=>x.Category).Select(g=>new CategoryTotal{Category=g.Key,Amount=g.Sum(x=>x.Amount)}).OrderByDescending(x=>x.Amount).ToList());
    }
    public List<CreditCardRecord> GetCreditCards()
    {
        var balances=GetAccountBalances().ToDictionary(x=>x.Name,StringComparer.OrdinalIgnoreCase); var list=new List<CreditCardRecord>();
        using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Id,AccountName,StatementDay,PaymentDueDay,GraceDays,COALESCE(PaymentAccount,''),DisplayMode FROM CreditCards ORDER BY AccountName;";
        using var r=q.ExecuteReader();while(r.Read()){var name=r.GetString(1);var outstanding=balances.TryGetValue(name,out var a)?Math.Max(0m,-a.Balance):0m;var due=NextDueDate(r.GetInt32(3)).AddDays(Math.Max(0,r.GetInt32(4)));list.Add(new CreditCardRecord{Id=r.GetInt64(0),AccountName=name,StatementDay=r.GetInt32(2),PaymentDueDay=r.GetInt32(3),GraceDays=r.GetInt32(4),PaymentAccount=r.GetString(5),DisplayMode=r.GetString(6),Outstanding=outstanding,NextDueDate=due});}return list;
    }
    private static DateTime NextDueDate(int day)
    { var today=DateTime.Today;var safe=Math.Clamp(day,1,DateTime.DaysInMonth(today.Year,today.Month));var candidate=new DateTime(today.Year,today.Month,safe);if(candidate<today){var next=today.AddMonths(1);candidate=new DateTime(next.Year,next.Month,Math.Min(day,DateTime.DaysInMonth(next.Year,next.Month)));}return candidate; }
    public void SaveCreditCard(string accountName,int statementDay,int dueDay,int graceDays,string paymentAccount,string displayMode)
    {
        if(string.IsNullOrWhiteSpace(accountName))throw new InvalidOperationException("Enter the credit-card account name.");
        if(statementDay<1||statementDay>31||dueDay<1||dueDay>31)throw new InvalidOperationException("Statement and due days must be between 1 and 31.");if(displayMode is not ("TransactionDate" or "StatementDate" or "PaymentDate"))throw new InvalidOperationException("Choose a supported credit-card display mode.");
        using var c=new SqliteConnection(_connectionString);c.Open();using var tx=c.BeginTransaction();
        using(var account=c.CreateCommand()){account.Transaction=tx;account.CommandText="INSERT INTO Accounts(Name,OpeningBalance,AccountType,IsLiability) VALUES($n,'0','Credit Card',1) ON CONFLICT(Name) DO UPDATE SET AccountType='Credit Card',IsLiability=1;";account.Parameters.AddWithValue("$n",accountName.Trim());account.ExecuteNonQuery();}
        using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="INSERT INTO CreditCards(AccountName,StatementDay,PaymentDueDay,GraceDays,PaymentAccount,DisplayMode) VALUES($n,$s,$d,$g,$p,$m) ON CONFLICT(AccountName) DO UPDATE SET StatementDay=excluded.StatementDay,PaymentDueDay=excluded.PaymentDueDay,GraceDays=excluded.GraceDays,PaymentAccount=excluded.PaymentAccount,DisplayMode=excluded.DisplayMode;";
            q.Parameters.AddWithValue("$n",accountName.Trim());q.Parameters.AddWithValue("$s",statementDay);q.Parameters.AddWithValue("$d",dueDay);q.Parameters.AddWithValue("$g",graceDays);q.Parameters.AddWithValue("$p",paymentAccount??"");q.Parameters.AddWithValue("$m",displayMode);q.ExecuteNonQuery();}
        tx.Commit();
    }

    // Advanced account configuration: account type, groups, order, visibility and net-worth treatment.
    public void SaveAccountOptions(long id,string accountType,long? groupId,int sortOrder,bool hidden,bool excludeFromNetWorth,bool liability)
    { liability = liability || accountType is "Loan" or "Overdraft" or "Credit Card"; using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="UPDATE Accounts SET AccountType=$t,GroupId=$g,SortOrder=$s,IsHidden=$h,ExcludeFromNetWorth=$e,IsLiability=$l WHERE Id=$id;";q.Parameters.AddWithValue("$t",accountType);q.Parameters.AddWithValue("$g",(object?)groupId??DBNull.Value);q.Parameters.AddWithValue("$s",sortOrder);q.Parameters.AddWithValue("$h",hidden?1:0);q.Parameters.AddWithValue("$e",excludeFromNetWorth?1:0);q.Parameters.AddWithValue("$l",liability?1:0);q.Parameters.AddWithValue("$id",id);q.ExecuteNonQuery(); }
    public List<(long Id,string Name)> GetAccountGroups(){var x=new List<(long,string)>();using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Id,Name FROM AccountGroups ORDER BY SortOrder,Name;";using var r=q.ExecuteReader();while(r.Read())x.Add((r.GetInt64(0),r.GetString(1)));return x;}
    public void SaveAccountGroup(string name){if(string.IsNullOrWhiteSpace(name))throw new InvalidOperationException("Enter a group name.");using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO AccountGroups(Name,SortOrder) VALUES($n,COALESCE((SELECT MAX(SortOrder)+1 FROM AccountGroups),0)) ON CONFLICT(Name) DO NOTHING;";q.Parameters.AddWithValue("$n",name.Trim());q.ExecuteNonQuery();}
    public void MoveAccount(long id,int direction){using var c=new SqliteConnection(_connectionString);c.Open();using var tx=c.BeginTransaction();var ids=new List<long>();using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT Id FROM Accounts ORDER BY SortOrder,Id;";using var r=q.ExecuteReader();while(r.Read())ids.Add(r.GetInt64(0));}var index=ids.IndexOf(id);var target=index+Math.Sign(direction);if(index<0||target<0||target>=ids.Count){tx.Commit();return;}(ids[index],ids[target])=(ids[target],ids[index]);for(int i=0;i<ids.Count;i++){using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE Accounts SET SortOrder=$s WHERE Id=$i;";q.Parameters.AddWithValue("$s",i);q.Parameters.AddWithValue("$i",ids[i]);q.ExecuteNonQuery();}tx.Commit();}
    public (decimal Assets,decimal Liabilities,decimal NetWorth) GetNetWorth(){decimal assets=0,liabilities=0;using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Id,Name,OpeningBalance,IsLiability,ExcludeFromNetWorth FROM Accounts;";var rows=new List<(long id,string name,bool liability,bool exclude)>();using(var r=q.ExecuteReader()){while(r.Read())rows.Add((r.GetInt64(0),r.GetString(1),r.GetInt64(3)==1,r.GetInt64(4)==1));}var balances=GetAccountBalances().ToDictionary(x=>x.Name,StringComparer.OrdinalIgnoreCase);foreach(var row in rows){if(row.exclude||!balances.TryGetValue(row.name,out var a))continue;var value=Math.Abs(a.Balance);if(row.liability||a.Balance<0)liabilities+=value;else assets+=value;}return(assets,liabilities,assets-liabilities);}

    // Recurring transactions are materialized once per due date; NextDueDate advances in the same transaction.
    public void AddRecurring(string type,string category,string account,decimal amount,string note,string frequency,DateTime firstDue,DateTime? endDate){if(amount<=0)throw new InvalidOperationException("Amount must be positive.");using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO RecurringTransactions(Type,Category,Account,Amount,Note,Frequency,StartDate,EndDate,NextDueDate,IsActive) VALUES($t,$c,$a,$v,$n,$f,$s,$e,$d,1);";q.Parameters.AddWithValue("$t",type);q.Parameters.AddWithValue("$c",category);q.Parameters.AddWithValue("$a",account);q.Parameters.AddWithValue("$v",amount.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$n",note??"");q.Parameters.AddWithValue("$f",frequency);q.Parameters.AddWithValue("$s",firstDue.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$e",(object?)endDate?.ToString("yyyy-MM-dd")??DBNull.Value);q.Parameters.AddWithValue("$d",firstDue.ToString("yyyy-MM-dd"));q.ExecuteNonQuery();}
    public int ProcessDueRecurring(DateTime throughDate){int created=0;using var c=new SqliteConnection(_connectionString);c.Open();using var tx=c.BeginTransaction();var due=new List<(long id,string type,string cat,string acc,string amount,string note,string freq,string next,string? end)>();using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT Id,Type,Category,Account,Amount,Note,Frequency,NextDueDate,EndDate FROM RecurringTransactions WHERE IsActive=1 AND NextDueDate<=$d ORDER BY NextDueDate;";q.Parameters.AddWithValue("$d",throughDate.ToString("yyyy-MM-dd"));using var r=q.ExecuteReader();while(r.Read())due.Add((r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6),r.GetString(7),r.IsDBNull(8)?null:r.GetString(8)));}foreach(var item in due){var date=DateTime.Parse(item.next);while(date<=throughDate&&(item.end==null||date<=DateTime.Parse(item.end))){using var ins=c.CreateCommand();ins.Transaction=tx;ins.CommandText="INSERT INTO Transactions(TransactionDate,Type,Category,Account,Amount,Note) VALUES($d,$t,$c,$a,$v,$n);";ins.Parameters.AddWithValue("$d",date.ToString("O"));ins.Parameters.AddWithValue("$t",item.type);ins.Parameters.AddWithValue("$c",item.cat);ins.Parameters.AddWithValue("$a",item.acc);ins.Parameters.AddWithValue("$v",item.amount);ins.Parameters.AddWithValue("$n",item.note+" [Recurring]");ins.ExecuteNonQuery();created++;date=item.freq switch{"Daily"=>date.AddDays(1),"Weekly"=>date.AddDays(7),"Biweekly"=>date.AddDays(14),"Monthly"=>date.AddMonths(1),"Quarterly"=>date.AddMonths(3),"Yearly"=>date.AddYears(1),_=>date.AddMonths(1)};}using var upd=c.CreateCommand();upd.Transaction=tx;upd.CommandText="UPDATE RecurringTransactions SET NextDueDate=$d,IsActive=$active WHERE Id=$i;";upd.Parameters.AddWithValue("$d",date.ToString("yyyy-MM-dd"));upd.Parameters.AddWithValue("$active",item.end!=null&&date>DateTime.Parse(item.end)?0:1);upd.Parameters.AddWithValue("$i",item.id);upd.ExecuteNonQuery();}tx.Commit();return created;}
    public void AddInstallment(string title,decimal total,decimal amount,string frequency,DateTime start,string account,string category){if(total<=0||amount<=0||amount>total)throw new InvalidOperationException("Check total and installment amounts.");var count=(int)Math.Ceiling(total/amount);using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO Installments(Title,TotalAmount,InstallmentAmount,Frequency,StartDate,RemainingCount,Account,Category,IsActive,NextDueDate,PaidCount) VALUES($t,$v,$a,$f,$s,$n,$acc,$cat,1,$s,0);";q.Parameters.AddWithValue("$t",title);q.Parameters.AddWithValue("$v",total.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$a",amount.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$f",frequency);q.Parameters.AddWithValue("$s",start.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$n",count);q.Parameters.AddWithValue("$acc",account);q.Parameters.AddWithValue("$cat",category);q.ExecuteNonQuery();}
    public void PayInstallment(long id,DateTime paymentDate){using var c=new SqliteConnection(_connectionString);c.Open();using var tx=c.BeginTransaction();string title,amount,total,account,category,freq;int remaining,paidCount;DateTime due;using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT Title,TotalAmount,InstallmentAmount,Account,Category,Frequency,RemainingCount,NextDueDate,PaidCount FROM Installments WHERE Id=$i AND IsActive=1;";q.Parameters.AddWithValue("$i",id);using var r=q.ExecuteReader();if(!r.Read())throw new InvalidOperationException("Installment plan not found or completed.");title=r.GetString(0);total=r.GetString(1);amount=r.GetString(2);account=r.GetString(3);category=r.GetString(4);freq=r.GetString(5);remaining=r.GetInt32(6);due=DateTime.TryParse(r.GetString(7),out var d)?d:paymentDate;paidCount=r.GetInt32(8);}var installmentValue=Math.Min(decimal.Parse(amount,CultureInfo.InvariantCulture),Math.Max(0m,decimal.Parse(total,CultureInfo.InvariantCulture)-decimal.Parse(amount,CultureInfo.InvariantCulture)*paidCount));if(installmentValue<=0)throw new InvalidOperationException("The installment plan is already fully paid.");using(var ins=c.CreateCommand()){ins.Transaction=tx;ins.CommandText="INSERT INTO Transactions(TransactionDate,Type,Category,Account,Amount,Note) VALUES($d,'Expense',$c,$a,$v,$n);";ins.Parameters.AddWithValue("$d",paymentDate.ToString("O"));ins.Parameters.AddWithValue("$c",category);ins.Parameters.AddWithValue("$a",account);ins.Parameters.AddWithValue("$v",installmentValue.ToString(CultureInfo.InvariantCulture));ins.Parameters.AddWithValue("$n",$"Installment: {title}");ins.ExecuteNonQuery();}remaining--;due=freq switch{"Weekly"=>due.AddDays(7),"Quarterly"=>due.AddMonths(3),_=>due.AddMonths(1)};using(var upd=c.CreateCommand()){upd.Transaction=tx;upd.CommandText="UPDATE Installments SET RemainingCount=$r,PaidCount=PaidCount+1,NextDueDate=$d,IsActive=$a WHERE Id=$i;";upd.Parameters.AddWithValue("$r",remaining);upd.Parameters.AddWithValue("$d",due.ToString("yyyy-MM-dd"));upd.Parameters.AddWithValue("$a",remaining>0?1:0);upd.Parameters.AddWithValue("$i",id);upd.ExecuteNonQuery();}tx.Commit();}
    public int ProcessDueInstallments(DateTime throughDate){var plans=GetInstallments().Where(x=>x.Active&&x.NextDue<=throughDate).ToList();int count=0;foreach(var p in plans){var due=p.NextDue;var remaining=p.Remaining;while(remaining>0&&due<=throughDate){PayInstallment(p.Id,due);count++;remaining--;due=p.Frequency switch{"Weekly"=>due.AddDays(7),"Quarterly"=>due.AddMonths(3),_=>due.AddMonths(1)};}}return count;}
    public int GenerateDueCardStatements(DateTime today){var cards=new List<(long id,int day,DateTime? last)>();using(var c=new SqliteConnection(_connectionString)){c.Open();using var q=c.CreateCommand();q.CommandText="SELECT c.Id,c.StatementDay,(SELECT MAX(CycleEnd) FROM CreditCardStatements s WHERE s.CreditCardId=c.Id) FROM CreditCards c;";using var r=q.ExecuteReader();while(r.Read())cards.Add((r.GetInt64(0),r.GetInt32(1),r.IsDBNull(2)?null:DateTime.Parse(r.GetString(2))));}int count=0;foreach(var card in cards){var month=card.last.HasValue?new DateTime(card.last.Value.Year,card.last.Value.Month,1).AddMonths(1):new DateTime(today.Year,today.Month,1);while(month<=new DateTime(today.Year,today.Month,1)){var end=new DateTime(month.Year,month.Month,Math.Min(card.day,DateTime.DaysInMonth(month.Year,month.Month)));if(end.Date<=today.Date){GenerateCardStatement(card.id,end);count++;}month=month.AddMonths(1);}}return count;}

    public void SetRecurringActive(long id,bool active){using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="UPDATE RecurringTransactions SET IsActive=$a WHERE Id=$i;";q.Parameters.AddWithValue("$a",active?1:0);q.Parameters.AddWithValue("$i",id);q.ExecuteNonQuery();}
    public void SetInstallmentActive(long id,bool active){using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="UPDATE Installments SET IsActive=$a WHERE Id=$i;";q.Parameters.AddWithValue("$a",active?1:0);q.Parameters.AddWithValue("$i",id);q.ExecuteNonQuery();}
    public List<(string Category,decimal MonthlyLimit,string CarryMode)> GetBudgetTemplates(){var a=new List<(string,decimal,string)>();using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Category,MonthlyLimit,CarryForwardMode FROM BudgetTemplates ORDER BY Category;";using var r=q.ExecuteReader();while(r.Read())a.Add((r.GetString(0),decimal.Parse(r.GetString(1),CultureInfo.InvariantCulture),r.GetString(2)));return a;}
    public void DeleteBudgetTemplate(string category){using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="DELETE FROM BudgetTemplates WHERE Category=$c;";q.Parameters.AddWithValue("$c",category);q.ExecuteNonQuery();}
    // Monthly budget templates and explicit carry-forward ledger.
    public void SaveBudgetTemplate(string category,decimal monthlyLimit,string carryMode){if(string.IsNullOrWhiteSpace(category)||monthlyLimit<=0)throw new InvalidOperationException("Enter a category and positive limit.");using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO BudgetTemplates(Category,MonthlyLimit,CarryForwardMode) VALUES($c,$m,$f) ON CONFLICT(Category) DO UPDATE SET MonthlyLimit=excluded.MonthlyLimit,CarryForwardMode=excluded.CarryForwardMode;";q.Parameters.AddWithValue("$c",category.Trim());q.Parameters.AddWithValue("$m",monthlyLimit.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$f",carryMode);q.ExecuteNonQuery();}
    public int ApplyBudgetTemplates(DateTime month){int count=0;var key=new DateTime(month.Year,month.Month,1);using var c=new SqliteConnection(_connectionString);c.Open();using var tx=c.BeginTransaction();var templates=new List<(string cat,string limit,string mode)>();using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT Category,MonthlyLimit,CarryForwardMode FROM BudgetTemplates;";using var r=q.ExecuteReader();while(r.Read())templates.Add((r.GetString(0),r.GetString(1),r.GetString(2)));}foreach(var t in templates){decimal carry=0;if(t.mode!="None"&&key>new DateTime(2000,1,1)){var prev=key.AddMonths(-1);var oldLimit=decimal.Parse(t.limit,CultureInfo.InvariantCulture);using(var prior=c.CreateCommand()){prior.Transaction=tx;prior.CommandText="SELECT LimitAmount FROM Budgets WHERE Category=$c AND Month=$m;";prior.Parameters.AddWithValue("$c",t.cat);prior.Parameters.AddWithValue("$m",prev.ToString("yyyy-MM"));var stored=prior.ExecuteScalar() as string;if(decimal.TryParse(stored,NumberStyles.Number,CultureInfo.InvariantCulture,out var previousLimit))oldLimit=previousLimit;}decimal oldSpent=0;using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT Amount FROM Transactions WHERE Type='Expense' AND Category=$c AND TransactionDate >= $s AND TransactionDate < $e;";q.Parameters.AddWithValue("$c",t.cat);q.Parameters.AddWithValue("$s",prev.ToString("O"));q.Parameters.AddWithValue("$e",key.ToString("O"));using var r=q.ExecuteReader();while(r.Read())oldSpent+=decimal.Parse(r.GetString(0),CultureInfo.InvariantCulture);}var remainder=oldLimit-oldSpent;if(t.mode=="Remaining"&&remainder>0)carry=remainder;else if(t.mode=="Overspend"&&remainder<0)carry=remainder;}var effective=decimal.Parse(t.limit,CultureInfo.InvariantCulture)+carry;using var ins=c.CreateCommand();ins.Transaction=tx;ins.CommandText="INSERT OR IGNORE INTO Budgets(Category,Month,LimitAmount) VALUES($c,$m,$v);";ins.Parameters.AddWithValue("$c",t.cat);ins.Parameters.AddWithValue("$m",key.ToString("yyyy-MM"));ins.Parameters.AddWithValue("$v",effective.ToString(CultureInfo.InvariantCulture));if(ins.ExecuteNonQuery()>0){using var carryRow=c.CreateCommand();carryRow.Transaction=tx;carryRow.CommandText="INSERT OR REPLACE INTO BudgetCarryForward(Category,Month,Amount) VALUES($c,$m,$carry);";carryRow.Parameters.AddWithValue("$c",t.cat);carryRow.Parameters.AddWithValue("$m",key.ToString("yyyy-MM"));carryRow.Parameters.AddWithValue("$carry",carry.ToString(CultureInfo.InvariantCulture));carryRow.ExecuteNonQuery();count++;}}tx.Commit();return count;}

    // Credit-card statement snapshots preserve prior unpaid amounts and statement display modes.
    public void GenerateCardStatement(long cardId,DateTime cycleEnd){using var c=new SqliteConnection(_connectionString);c.Open();using var tx=c.BeginTransaction();string account,mode;int statementDay,dueDay,graceDays;using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT AccountName,StatementDay,PaymentDueDay,DisplayMode,GraceDays FROM CreditCards WHERE Id=$i;";q.Parameters.AddWithValue("$i",cardId);using var r=q.ExecuteReader();if(!r.Read())throw new InvalidOperationException("Card not found.");account=r.GetString(0);statementDay=r.GetInt32(1);dueDay=r.GetInt32(2);mode=r.GetString(3);graceDays=r.GetInt32(4);}var end=new DateTime(cycleEnd.Year,cycleEnd.Month,Math.Min(statementDay,DateTime.DaysInMonth(cycleEnd.Year,cycleEnd.Month)));var previousMonth=end.AddMonths(-1);var previousEnd=new DateTime(previousMonth.Year,previousMonth.Month,Math.Min(statementDay,DateTime.DaysInMonth(previousMonth.Year,previousMonth.Month)));var start=previousEnd.AddDays(1);decimal purchases=0;using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT Amount FROM Transactions WHERE Account=$a AND Type='Expense' AND TransactionDate >= $s AND TransactionDate < $e;";q.Parameters.AddWithValue("$a",account);q.Parameters.AddWithValue("$s",start.ToString("O"));q.Parameters.AddWithValue("$e",end.AddDays(1).ToString("O"));using var r=q.ExecuteReader();while(r.Read())purchases+=decimal.Parse(r.GetString(0),CultureInfo.InvariantCulture);}decimal earlyPayments=0;using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT Amount FROM CreditCardPayments WHERE CreditCardId=$i AND Note='Early payment' AND PaymentDate >= $s AND PaymentDate <= $e;";q.Parameters.AddWithValue("$i",cardId);q.Parameters.AddWithValue("$s",start.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$e",end.ToString("yyyy-MM-dd"));using var r=q.ExecuteReader();while(r.Read())earlyPayments+=decimal.Parse(r.GetString(0),CultureInfo.InvariantCulture);}decimal previous=0;using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT StatementAmount,PaidAmount,PreviousUnpaid FROM CreditCardStatements WHERE CreditCardId=$i AND CycleEnd < $e ORDER BY CycleEnd DESC LIMIT 1;";q.Parameters.AddWithValue("$i",cardId);q.Parameters.AddWithValue("$e",end.ToString("yyyy-MM-dd"));using var r=q.ExecuteReader();if(r.Read())previous=Math.Max(0,decimal.Parse(r.GetString(0),CultureInfo.InvariantCulture)+decimal.Parse(r.GetString(2),CultureInfo.InvariantCulture)-decimal.Parse(r.GetString(1),CultureInfo.InvariantCulture));}var due=new DateTime(end.Year,end.Month,Math.Min(dueDay,DateTime.DaysInMonth(end.Year,end.Month)));if(due<=end)due=due.AddMonths(1);due=due.AddDays(Math.Max(0,graceDays));using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="INSERT INTO CreditCardStatements(CreditCardId,CycleStart,CycleEnd,DueDate,StatementAmount,PaidAmount,PreviousUnpaid,DisplayMode) VALUES($i,$s,$e,$d,$a,$paid,$p,$m) ON CONFLICT(CreditCardId,CycleEnd) DO UPDATE SET StatementAmount=excluded.StatementAmount,PreviousUnpaid=excluded.PreviousUnpaid,DueDate=excluded.DueDate,DisplayMode=excluded.DisplayMode;";q.Parameters.AddWithValue("$i",cardId);q.Parameters.AddWithValue("$s",start.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$e",end.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$d",due.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$a",purchases.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$paid",earlyPayments.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$p",previous.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$m",mode);q.ExecuteNonQuery();}tx.Commit();}
    public void PayCardStatement(long statementId,decimal amount,DateTime paymentDate,string fromAccount){if(amount<=0)throw new InvalidOperationException("Payment must be positive.");if(string.IsNullOrWhiteSpace(fromAccount))throw new InvalidOperationException("Choose a payment account.");using var c=new SqliteConnection(_connectionString);c.Open();using var tx=c.BeginTransaction();long cardId;string cardName;decimal statement,paid,previous;using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="SELECT s.CreditCardId,c.AccountName,s.StatementAmount,s.PaidAmount,s.PreviousUnpaid FROM CreditCardStatements s JOIN CreditCards c ON c.Id=s.CreditCardId WHERE s.Id=$i;";q.Parameters.AddWithValue("$i",statementId);using var r=q.ExecuteReader();if(!r.Read())throw new InvalidOperationException("Statement not found.");cardId=r.GetInt64(0);cardName=r.GetString(1);statement=decimal.Parse(r.GetString(2),CultureInfo.InvariantCulture);paid=decimal.Parse(r.GetString(3),CultureInfo.InvariantCulture);previous=decimal.Parse(r.GetString(4),CultureInfo.InvariantCulture);}if(string.Equals(fromAccount,cardName,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Choose a different account to pay the card.");var maxDue=Math.Max(0m,statement+previous-paid);if(amount>maxDue)throw new InvalidOperationException($"Payment exceeds the remaining statement balance of {MoneyFormatter.Format(maxDue)}.");using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="INSERT INTO Transfers(TransferDate,FromAccount,ToAccount,Amount,Note) VALUES($d,$f,$t,$a,'Credit card statement payment');";q.Parameters.AddWithValue("$d",paymentDate.ToString("O"));q.Parameters.AddWithValue("$f",fromAccount);q.Parameters.AddWithValue("$t",cardName);q.Parameters.AddWithValue("$a",amount.ToString(CultureInfo.InvariantCulture));q.ExecuteNonQuery();}using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="UPDATE CreditCardStatements SET PaidAmount=$p WHERE Id=$i;";q.Parameters.AddWithValue("$p",(paid+amount).ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$i",statementId);q.ExecuteNonQuery();}using(var q=c.CreateCommand()){q.Transaction=tx;q.CommandText="INSERT INTO CreditCardPayments(CreditCardId,PaymentDate,Amount,FromAccount,Note) VALUES($i,$d,$a,$f,'Statement payment');";q.Parameters.AddWithValue("$i",cardId);q.Parameters.AddWithValue("$d",paymentDate.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$a",amount.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$f",fromAccount);q.ExecuteNonQuery();}tx.Commit();}
    public void SettleCreditCard(long cardId,decimal amount,DateTime paymentDate,string fromAccount){if(amount<=0)throw new InvalidOperationException("Payment must be positive.");long? statementId=null;decimal remainingDue=0;string cardName="";using(var c=new SqliteConnection(_connectionString)){c.Open();using var q=c.CreateCommand();q.CommandText="SELECT AccountName FROM CreditCards WHERE Id=$i;";q.Parameters.AddWithValue("$i",cardId);cardName=(string?)q.ExecuteScalar()??throw new InvalidOperationException("Credit card not found.");using var st=c.CreateCommand();st.CommandText="SELECT Id,StatementAmount,PaidAmount,PreviousUnpaid FROM CreditCardStatements WHERE CreditCardId=$i ORDER BY CycleEnd DESC LIMIT 1;";st.Parameters.AddWithValue("$i",cardId);using var r=st.ExecuteReader();if(r.Read()){statementId=r.GetInt64(0);remainingDue=Math.Max(0m,decimal.Parse(r.GetString(1),CultureInfo.InvariantCulture)+decimal.Parse(r.GetString(3),CultureInfo.InvariantCulture)-decimal.Parse(r.GetString(2),CultureInfo.InvariantCulture));}}if(string.Equals(fromAccount,cardName,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Choose a different account to pay the card.");var applied=Math.Min(amount,remainingDue);if(statementId.HasValue&&applied>0)PayCardStatement(statementId.Value,applied,paymentDate,fromAccount);var early=amount-applied;if(early>0){AddTransfer(paymentDate,fromAccount,cardName,early,"Early credit card payment");using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO CreditCardPayments(CreditCardId,PaymentDate,Amount,FromAccount,Note) VALUES($i,$d,$a,$f,'Early payment');";q.Parameters.AddWithValue("$i",cardId);q.Parameters.AddWithValue("$d",paymentDate.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$a",early.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$f",fromAccount);q.ExecuteNonQuery();}if(!statementId.HasValue&&amount>0&&early==0){AddTransfer(paymentDate,fromAccount,cardName,amount,"Credit card payment");using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO CreditCardPayments(CreditCardId,PaymentDate,Amount,FromAccount,Note) VALUES($i,$d,$a,$f,'Card payment');";q.Parameters.AddWithValue("$i",cardId);q.Parameters.AddWithValue("$d",paymentDate.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$a",amount.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$f",fromAccount);q.ExecuteNonQuery();}}
    public List<(DateTime Date,string Description,decimal Amount,string Mode)> GetCardDisplayActivity(long cardId){string account,mode;using var c=new SqliteConnection(_connectionString);c.Open();using(var q=c.CreateCommand()){q.CommandText="SELECT AccountName,DisplayMode FROM CreditCards WHERE Id=$i;";q.Parameters.AddWithValue("$i",cardId);using var r=q.ExecuteReader();if(!r.Read())throw new InvalidOperationException("Card not found.");account=r.GetString(0);mode=r.GetString(1);}var rows=new List<(DateTime,string,decimal,string)>();using var cmd=c.CreateCommand();if(mode=="TransactionDate"){cmd.CommandText="SELECT TransactionDate,COALESCE(NULLIF(Description,''),Category),Amount FROM Transactions WHERE Account=$a AND Type='Expense' ORDER BY TransactionDate;";cmd.Parameters.AddWithValue("$a",account);using var r=cmd.ExecuteReader();while(r.Read())rows.Add((DateTime.Parse(r.GetString(0)),r.GetString(1),decimal.Parse(r.GetString(2),CultureInfo.InvariantCulture),mode));}else{cmd.CommandText=mode=="StatementDate"?"SELECT CycleEnd,'Card statement',StatementAmount,PreviousUnpaid,PaidAmount FROM CreditCardStatements WHERE CreditCardId=$i ORDER BY CycleEnd;":"SELECT PaymentDate,'Card payment',Amount,'0','0' FROM CreditCardPayments WHERE CreditCardId=$i ORDER BY PaymentDate;";cmd.Parameters.AddWithValue("$i",cardId);using var r=cmd.ExecuteReader();while(r.Read()){var amount=decimal.Parse(r.GetString(2),CultureInfo.InvariantCulture)+decimal.Parse(r.GetString(3),CultureInfo.InvariantCulture)-decimal.Parse(r.GetString(4),CultureInfo.InvariantCulture);rows.Add((DateTime.Parse(r.GetString(0)),r.GetString(1),amount,mode));}}return rows;}
    public List<(long Id,string Card,string Cycle,string Due,decimal Statement,decimal Paid,decimal Previous,string Mode)> GetCardStatements(){var a=new List<(long,string,string,string,decimal,decimal,decimal,string)>();using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT s.Id,c.AccountName,s.CycleEnd,s.DueDate,s.StatementAmount,s.PaidAmount,s.PreviousUnpaid,s.DisplayMode FROM CreditCardStatements s JOIN CreditCards c ON c.Id=s.CreditCardId ORDER BY s.CycleEnd DESC;";using var r=q.ExecuteReader();while(r.Read())a.Add((r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),decimal.Parse(r.GetString(4),CultureInfo.InvariantCulture),decimal.Parse(r.GetString(5),CultureInfo.InvariantCulture),decimal.Parse(r.GetString(6),CultureInfo.InvariantCulture),r.GetString(7)));return a;}

    public List<(long Id,string Title,string Category,string Account,decimal Amount,string Frequency,DateTime NextDue,int Remaining,bool Active)> GetInstallments(){var a=new List<(long,string,string,string,decimal,string,DateTime,int,bool)>();using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Id,Title,Category,Account,InstallmentAmount,Frequency,NextDueDate,RemainingCount,IsActive FROM Installments ORDER BY IsActive DESC,NextDueDate;";using var r=q.ExecuteReader();while(r.Read())a.Add((r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),decimal.Parse(r.GetString(4),CultureInfo.InvariantCulture),r.GetString(5),DateTime.TryParse(r.GetString(6),out var d)?d:DateTime.MinValue,r.GetInt32(7),r.GetInt64(8)==1));return a;}
    public List<(long Id,string Type,string Category,string Account,decimal Amount,string Frequency,DateTime NextDue,bool Active)> GetRecurring(){var a=new List<(long,string,string,string,decimal,string,DateTime,bool)>();using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Id,Type,Category,Account,Amount,Frequency,NextDueDate,IsActive FROM RecurringTransactions ORDER BY IsActive DESC,NextDueDate;";using var r=q.ExecuteReader();while(r.Read())a.Add((r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),decimal.Parse(r.GetString(4),CultureInfo.InvariantCulture),r.GetString(5),DateTime.Parse(r.GetString(6)),r.GetInt64(7)==1));return a;}
    public void SaveAssetSnapshot(DateTime date){var nw=GetNetWorth();using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO AssetSnapshots(SnapshotDate,TotalAssets,TotalLiabilities,NetWorth) VALUES($d,$a,$l,$n) ON CONFLICT(SnapshotDate) DO UPDATE SET TotalAssets=excluded.TotalAssets,TotalLiabilities=excluded.TotalLiabilities,NetWorth=excluded.NetWorth;";q.Parameters.AddWithValue("$d",date.ToString("yyyy-MM-dd"));q.Parameters.AddWithValue("$a",nw.Assets.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$l",nw.Liabilities.ToString(CultureInfo.InvariantCulture));q.Parameters.AddWithValue("$n",nw.NetWorth.ToString(CultureInfo.InvariantCulture));q.ExecuteNonQuery();}
    public List<(DateTime Date,decimal Assets,decimal Liabilities,decimal NetWorth)> GetAssetHistory(){var a=new List<(DateTime,decimal,decimal,decimal)>();using var c=new SqliteConnection(_connectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT SnapshotDate,TotalAssets,TotalLiabilities,NetWorth FROM AssetSnapshots ORDER BY SnapshotDate;";using var r=q.ExecuteReader();while(r.Read())a.Add((DateTime.Parse(r.GetString(0)),decimal.Parse(r.GetString(1),CultureInfo.InvariantCulture),decimal.Parse(r.GetString(2),CultureInfo.InvariantCulture),decimal.Parse(r.GetString(3),CultureInfo.InvariantCulture)));return a;}
    public void CreateBackup(string destinationZip,bool includeAllUsers=false){var temp=Path.Combine(Path.GetTempPath(),"MMPBackup_"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);try{using(var live=new SqliteConnection(_connectionString)){live.Open();using var ck=live.CreateCommand();ck.CommandText="PRAGMA wal_checkpoint(FULL);";ck.ExecuteNonQuery();}if(includeAllUsers){foreach(var dbFile in Directory.GetFiles(_rootFolder,"*.db",SearchOption.AllDirectories))CheckpointDatabase(dbFile);var master=Path.Combine(temp,"Full","Master");Directory.CreateDirectory(master);File.Copy(Path.Combine(_rootFolder,"money-manager.db"),Path.Combine(master,"money-manager.db"),true);var rootAttach=Path.Combine(_rootFolder,"Attachments");if(Directory.Exists(rootAttach))DirectoryCopy(rootAttach,Path.Combine(master,"Attachments"));var users=Path.Combine(_rootFolder,"Users");if(Directory.Exists(users))DirectoryCopy(users,Path.Combine(temp,"Full","Users"));}else{File.Copy(DatabasePath,Path.Combine(temp,"financial.db"),true);var attach=GetAttachmentFolderPath();if(Directory.Exists(attach))DirectoryCopy(attach,Path.Combine(temp,"Attachments"));}using var zip=System.IO.Compression.ZipFile.Open(destinationZip,System.IO.Compression.ZipArchiveMode.Create);foreach(var file in Directory.GetFiles(temp,"*",SearchOption.AllDirectories)){var rel=Path.GetRelativePath(temp,file);zip.CreateEntryFromFile(file,rel,System.IO.Compression.CompressionLevel.Optimal);}}finally{Directory.Delete(temp,true);}}
    public void RestoreBackup(string sourceZip,bool allowFullRestore=false){var temp=Path.Combine(Path.GetTempPath(),"MMPRestore_"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);try{System.IO.Compression.ZipFile.ExtractToDirectory(sourceZip,temp);var fullMaster=Path.Combine(temp,"Full","Master","money-manager.db");if(File.Exists(fullMaster)){if(!allowFullRestore)throw new InvalidOperationException("This archive contains all users' databases. Sign in as an administrator to restore a full backup.");ValidateDatabaseFile(fullMaster);var usersSource=Path.Combine(temp,"Full","Users");if(Directory.Exists(usersSource))foreach(var f in Directory.GetFiles(usersSource,"*.db",SearchOption.AllDirectories))ValidateDatabaseFile(f);using(var checkpoint=new SqliteConnection(_connectionString)){checkpoint.Open();using var q=checkpoint.CreateCommand();q.CommandText="PRAGMA wal_checkpoint(FULL);";q.ExecuteNonQuery();}File.Copy(fullMaster,Path.Combine(_rootFolder,"money-manager.db.restore.tmp"),true);File.Move(Path.Combine(_rootFolder,"money-manager.db.restore.tmp"),Path.Combine(_rootFolder,"money-manager.db"),true);var oldAttach=Path.Combine(_rootFolder,"Attachments");if(Directory.Exists(oldAttach))Directory.Delete(oldAttach,true);var masterAttach=Path.Combine(temp,"Full","Master","Attachments");if(Directory.Exists(masterAttach))DirectoryCopy(masterAttach,oldAttach);var userDest=Path.Combine(_rootFolder,"Users");if(Directory.Exists(userDest))Directory.Delete(userDest,true);Directory.CreateDirectory(userDest);if(Directory.Exists(usersSource))DirectoryCopy(usersSource,userDest);RelinkAttachments(Path.Combine(_rootFolder,"money-manager.db"),oldAttach);foreach(var f in Directory.GetFiles(userDest,"*.db",SearchOption.AllDirectories)){var perUser=GetAttachmentFolderForDatabasePath(f);MigrateLegacyAttachments(f,Path.Combine(userDest,"Attachments"),perUser);RelinkAttachments(f,perUser);}return;}var db=Path.Combine(temp,"financial.db");if(!File.Exists(db))throw new InvalidDataException("Backup does not contain financial.db.");ValidateDatabaseFile(db);using(var checkpoint=new SqliteConnection(_connectionString)){checkpoint.Open();using var q=checkpoint.CreateCommand();q.CommandText="PRAGMA wal_checkpoint(FULL);";q.ExecuteNonQuery();}File.Copy(db,DatabasePath+".restore.tmp",true);File.Move(DatabasePath+".restore.tmp",DatabasePath,true);var src=Path.Combine(temp,"Attachments");var dest=GetAttachmentFolderPath();if(Directory.Exists(dest))Directory.Delete(dest,true);if(Directory.Exists(src))DirectoryCopy(src,dest);RelinkAttachments(DatabasePath,dest);}finally{Directory.Delete(temp,true);}}
    private static void CheckpointDatabase(string path){if(!File.Exists(path))return;using var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path}.ToString());c.Open();using var q=c.CreateCommand();q.CommandText="PRAGMA wal_checkpoint(FULL);";q.ExecuteNonQuery();}
    private static void ValidateDatabaseFile(string path){using var test=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path}.ToString());test.Open();using var q=test.CreateCommand();q.CommandText="PRAGMA integrity_check;";if(!string.Equals(q.ExecuteScalar()?.ToString(),"ok",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException($"Database integrity check failed: {Path.GetFileName(path)}");}
    private static void RelinkAttachments(string databasePath,string attachmentFolder){using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=databasePath}.ToString());db.Open();using var q=db.CreateCommand();q.CommandText="SELECT Id,ReceiptPath FROM Transactions WHERE ReceiptPath<>'';";var paths=new List<(long id,string path)>();using(var r=q.ExecuteReader())while(r.Read())paths.Add((r.GetInt64(0),r.GetString(1)));foreach(var item in paths){var target=Path.Combine(attachmentFolder,Path.GetFileName(item.path));using var u=db.CreateCommand();u.CommandText="UPDATE Transactions SET ReceiptPath=$p WHERE Id=$i;";u.Parameters.AddWithValue("$p",File.Exists(target)?target:"");u.Parameters.AddWithValue("$i",item.id);u.ExecuteNonQuery();}}
    private static void DirectoryCopy(string source,string dest){Directory.CreateDirectory(dest);foreach(var f in Directory.GetFiles(source))File.Copy(f,Path.Combine(dest,Path.GetFileName(f)),true);foreach(var d in Directory.GetDirectories(source))DirectoryCopy(d,Path.Combine(dest,Path.GetFileName(d)));}

    public int UserCount { get { using var c=new SqliteConnection(_masterConnectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT COUNT(*) FROM Users;";return Convert.ToInt32(q.ExecuteScalar()); } }
    public bool ValidateUser(string username,string password,out UserRecord? user)
    {
        user=null; using var c=new SqliteConnection(_masterConnectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Id,Username,DisplayName,PasswordHash,PasswordSalt,Role,IsActive FROM Users WHERE Username=$u COLLATE NOCASE;";q.Parameters.AddWithValue("$u",username.Trim());using var r=q.ExecuteReader();if(!r.Read()||r.GetInt64(6)!=1)return false;
        var salt=Convert.FromBase64String(r.GetString(4));var expected=Convert.FromBase64String(r.GetString(3));var actual=System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(password,salt,210000,System.Security.Cryptography.HashAlgorithmName.SHA256,32);if(!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(expected,actual))return false;
        user=new UserRecord{Id=r.GetInt64(0),Username=r.GetString(1),DisplayName=r.GetString(2),Role=r.GetString(5)};return true;
    }
    public void CreateUser(string username,string displayName,string password,string role,string recoveryEmail="")
    {
        if(string.IsNullOrWhiteSpace(username)||string.IsNullOrWhiteSpace(displayName)||password.Length<8)throw new InvalidOperationException("Enter a username, display name and a password of at least 8 characters.");
        if(!System.Net.Mail.MailAddress.TryCreate(recoveryEmail,out _))throw new InvalidOperationException("Enter a valid recovery email address.");
        var salt=System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);var hash=System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(password,salt,210000,System.Security.Cryptography.HashAlgorithmName.SHA256,32);
        using var c=new SqliteConnection(_masterConnectionString);c.Open();using var q=c.CreateCommand();q.CommandText="INSERT INTO Users(Username,DisplayName,PasswordHash,PasswordSalt,Role,IsActive,CreatedAt,RecoveryEmail) VALUES($u,$d,$h,$s,$r,1,$date,$email);";q.Parameters.AddWithValue("$u",username.Trim());q.Parameters.AddWithValue("$d",displayName.Trim());q.Parameters.AddWithValue("$h",Convert.ToBase64String(hash));q.Parameters.AddWithValue("$s",Convert.ToBase64String(salt));q.Parameters.AddWithValue("$r",role);q.Parameters.AddWithValue("$date",DateTime.UtcNow.ToString("O"));q.Parameters.AddWithValue("$email",recoveryEmail.Trim());q.ExecuteNonQuery();
    }
    public List<UserRecord> GetUsers(){var a=new List<UserRecord>();using var c=new SqliteConnection(_masterConnectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Id,Username,DisplayName,Role,IsActive,RecoveryEmail FROM Users ORDER BY Username;";using var r=q.ExecuteReader();while(r.Read())a.Add(new UserRecord{Id=r.GetInt64(0),Username=r.GetString(1),DisplayName=r.GetString(2),Role=r.GetString(3),IsActive=r.GetInt64(4)==1,RecoveryEmail=r.GetString(5)});return a;}
    public void UpdateUser(long id,string displayName,string role,bool active,string? newPassword=null,string recoveryEmail=""){if(!System.Net.Mail.MailAddress.TryCreate(recoveryEmail,out _))throw new InvalidOperationException("Enter a valid recovery email address.");using var c=new SqliteConnection(_masterConnectionString);c.Open();using var q=c.CreateCommand();if(string.IsNullOrEmpty(newPassword)){q.CommandText="UPDATE Users SET DisplayName=$d,Role=$r,IsActive=$a,RecoveryEmail=$email WHERE Id=$id;";}else{if(newPassword.Length<8)throw new InvalidOperationException("Password must contain at least 8 characters.");var salt=System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);var hash=System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(newPassword,salt,210000,System.Security.Cryptography.HashAlgorithmName.SHA256,32);q.CommandText="UPDATE Users SET DisplayName=$d,Role=$r,IsActive=$a,RecoveryEmail=$email,PasswordHash=$h,PasswordSalt=$s WHERE Id=$id;";q.Parameters.AddWithValue("$h",Convert.ToBase64String(hash));q.Parameters.AddWithValue("$s",Convert.ToBase64String(salt));}q.Parameters.AddWithValue("$d",displayName.Trim());q.Parameters.AddWithValue("$r",role);q.Parameters.AddWithValue("$a",active?1:0);q.Parameters.AddWithValue("$email",recoveryEmail.Trim());q.Parameters.AddWithValue("$id",id);q.ExecuteNonQuery();}
    public string GetRecoveryEmail(string username)
    {
        using var c=new SqliteConnection(_masterConnectionString);c.Open();using var q=c.CreateCommand();q.CommandText="SELECT RecoveryEmail FROM Users WHERE Username=$u COLLATE NOCASE AND IsActive=1;";q.Parameters.AddWithValue("$u",username.Trim());return q.ExecuteScalar() as string??"";
    }

    public void SetRecoveryEmail(string username,string email)
    {
        if(!System.Net.Mail.MailAddress.TryCreate(email,out _))throw new InvalidOperationException("Enter a valid recovery email address.");
        using var c=new SqliteConnection(_masterConnectionString);c.Open();using var q=c.CreateCommand();q.CommandText="UPDATE Users SET RecoveryEmail=$email WHERE Username=$u COLLATE NOCASE AND IsActive=1;";q.Parameters.AddWithValue("$email",email.Trim());q.Parameters.AddWithValue("$u",username.Trim());if(q.ExecuteNonQuery()!=1)throw new InvalidOperationException("The active account could not be updated.");
    }

    public string? CreatePasswordResetChallenge(string username,string codeSalt,string codeHash,DateTime expiresUtc)
    {
        using var c=new SqliteConnection(_masterConnectionString);c.Open();using var transaction=c.BeginTransaction();
        using var find=c.CreateCommand();find.Transaction=transaction;find.CommandText="SELECT Id,RecoveryEmail FROM Users WHERE Username=$u COLLATE NOCASE AND IsActive=1;";find.Parameters.AddWithValue("$u",username.Trim());
        long userId;string email;
        using(var reader=find.ExecuteReader()){if(!reader.Read())return null;userId=reader.GetInt64(0);email=reader.GetString(1);}
        if(string.IsNullOrWhiteSpace(email))return null;
        using(var prune=c.CreateCommand()){prune.Transaction=transaction;prune.CommandText="DELETE FROM PasswordResetRequestLog WHERE RequestedUtc<$cutoff;";prune.Parameters.AddWithValue("$cutoff",DateTime.UtcNow.AddHours(-24).ToString("O"));prune.ExecuteNonQuery();}
        using(var count=c.CreateCommand()){count.Transaction=transaction;count.CommandText="SELECT COUNT(*) FROM PasswordResetRequestLog WHERE UserId=$id;";count.Parameters.AddWithValue("$id",userId);if(Convert.ToInt32(count.ExecuteScalar())>=5)throw new InvalidOperationException("Too many password recovery requests. Please try again later.");}
        var now=DateTime.UtcNow;
        using(var cooldown=c.CreateCommand()){cooldown.Transaction=transaction;cooldown.CommandText="SELECT RequestedUtc FROM PasswordResetRequestLog WHERE UserId=$id ORDER BY RequestedUtc DESC LIMIT 1;";cooldown.Parameters.AddWithValue("$id",userId);if(cooldown.ExecuteScalar() is string previous&&DateTime.TryParse(previous,null,System.Globalization.DateTimeStyles.RoundtripKind,out var requested)&&now-requested<TimeSpan.FromMinutes(1))throw new InvalidOperationException("Please wait a minute before requesting another recovery code.");}
        using(var challenge=c.CreateCommand()){challenge.Transaction=transaction;challenge.CommandText="INSERT INTO PasswordResetChallenges(UserId,CodeSalt,CodeHash,ExpiresUtc,CreatedUtc,AttemptCount) VALUES($id,$salt,$hash,$expires,$created,0) ON CONFLICT(UserId) DO UPDATE SET CodeSalt=excluded.CodeSalt,CodeHash=excluded.CodeHash,ExpiresUtc=excluded.ExpiresUtc,CreatedUtc=excluded.CreatedUtc,AttemptCount=0;";challenge.Parameters.AddWithValue("$id",userId);challenge.Parameters.AddWithValue("$salt",codeSalt);challenge.Parameters.AddWithValue("$hash",codeHash);challenge.Parameters.AddWithValue("$expires",expiresUtc.ToString("O"));challenge.Parameters.AddWithValue("$created",now.ToString("O"));challenge.ExecuteNonQuery();}
        using(var log=c.CreateCommand()){log.Transaction=transaction;log.CommandText="INSERT INTO PasswordResetRequestLog(UserId,RequestedUtc) VALUES($id,$now);";log.Parameters.AddWithValue("$id",userId);log.Parameters.AddWithValue("$now",now.ToString("O"));log.ExecuteNonQuery();}
        transaction.Commit();return email;
    }

    public bool ResetPasswordWithCode(string username,string code,string newPassword)
    {
        if(newPassword.Length<8)throw new InvalidOperationException("Password must contain at least 8 characters.");
        if(code.Length!=8||!code.All(char.IsAsciiDigit))return false;
        using var c=new SqliteConnection(_masterConnectionString);c.Open();using var transaction=c.BeginTransaction();
        using var find=c.CreateCommand();find.Transaction=transaction;find.CommandText="SELECT u.Id,ch.CodeSalt,ch.CodeHash,ch.ExpiresUtc,ch.AttemptCount FROM Users u JOIN PasswordResetChallenges ch ON ch.UserId=u.Id WHERE u.Username=$u COLLATE NOCASE AND u.IsActive=1;";find.Parameters.AddWithValue("$u",username.Trim());
        long userId;byte[] salt,expected;DateTime expires;int attempts;
        using(var reader=find.ExecuteReader()){if(!reader.Read())return false;userId=reader.GetInt64(0);salt=Convert.FromBase64String(reader.GetString(1));expected=Convert.FromBase64String(reader.GetString(2));expires=DateTime.Parse(reader.GetString(3),null,System.Globalization.DateTimeStyles.RoundtripKind);attempts=reader.GetInt32(4);}
        if(attempts>=5||expires<=DateTime.UtcNow){using var delete=c.CreateCommand();delete.Transaction=transaction;delete.CommandText="DELETE FROM PasswordResetChallenges WHERE UserId=$id;";delete.Parameters.AddWithValue("$id",userId);delete.ExecuteNonQuery();transaction.Commit();return false;}
        var actual=System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(code,salt,210000,System.Security.Cryptography.HashAlgorithmName.SHA256,32);
        if(!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(expected,actual))
        {
            using var failed=c.CreateCommand();failed.Transaction=transaction;failed.CommandText="UPDATE PasswordResetChallenges SET AttemptCount=AttemptCount+1 WHERE UserId=$id;";failed.Parameters.AddWithValue("$id",userId);failed.ExecuteNonQuery();transaction.Commit();return false;
        }
        var passwordSalt=System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);var passwordHash=System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(newPassword,passwordSalt,210000,System.Security.Cryptography.HashAlgorithmName.SHA256,32);
        using(var update=c.CreateCommand()){update.Transaction=transaction;update.CommandText="UPDATE Users SET PasswordHash=$hash,PasswordSalt=$salt WHERE Id=$id AND IsActive=1;";update.Parameters.AddWithValue("$hash",Convert.ToBase64String(passwordHash));update.Parameters.AddWithValue("$salt",Convert.ToBase64String(passwordSalt));update.Parameters.AddWithValue("$id",userId);if(update.ExecuteNonQuery()!=1)return false;}
        using(var delete=c.CreateCommand()){delete.Transaction=transaction;delete.CommandText="DELETE FROM PasswordResetChallenges WHERE UserId=$id;";delete.Parameters.AddWithValue("$id",userId);delete.ExecuteNonQuery();}
        transaction.Commit();return true;
    }

    public void ChangePassword(string username,string currentPassword,string newPassword)
    {
        if(newPassword.Length<8)throw new InvalidOperationException("Password must contain at least 8 characters.");
        if(!ValidateUser(username,currentPassword,out var user)||user is null)throw new InvalidOperationException("The current password is incorrect.");
        var salt=System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        var hash=System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(newPassword,salt,210000,System.Security.Cryptography.HashAlgorithmName.SHA256,32);
        using var c=new SqliteConnection(_masterConnectionString);c.Open();using var q=c.CreateCommand();
        q.CommandText="UPDATE Users SET PasswordHash=$h,PasswordSalt=$s WHERE Id=$id AND IsActive=1;";
        q.Parameters.AddWithValue("$h",Convert.ToBase64String(hash));q.Parameters.AddWithValue("$s",Convert.ToBase64String(salt));q.Parameters.AddWithValue("$id",user.Id);
        if(q.ExecuteNonQuery()!=1)throw new InvalidOperationException("The account could not be updated. It may have been deactivated.");
    }

}
