# Money Manager Pro — Version 1.5.0

Windows desktop personal-finance application built with .NET 8 WPF, C# and SQLite. This release extends the supplied V1.4.0 project and uses additive database migrations.

## New advanced finance features

### Accounts
- Account types: Cash, Bank, Debit Card, Credit Card, Savings, Investment, Insurance, Loan, Overdraft and Other.
- Create account groups and assign accounts to them.
- Reorder accounts, hide accounts from entry/transfer selectors, and exclude accounts from net-worth calculations.
- Hidden accounts remain in balances and reports; excluded accounts remain in account balances but are omitted from net worth.

### Recurring transactions and installments
- Daily, weekly, biweekly, monthly, quarterly and yearly recurring rules, with optional end dates.
- Due recurring entries are generated automatically when the user signs in. The next-due date advances in the same database transaction to prevent duplicate processing.
- Installment plans calculate the number of payments and cap the final payment to the exact remaining amount. Due installments are posted automatically on sign-in; plans can be paused/resumed.

### Credit cards
- Statement day, payment due day, grace days and payment account.
- Monthly statement snapshots, previous unpaid carryover and partial payments. Re-generating a statement does not overwrite payments already recorded.
- Display modes: TransactionDate (purchase entries), StatementDate (cycle bill) and PaymentDate (actual payments).
- Credit-card payments are account transfers, not duplicate expenses.

### Budgets
- Reusable category budget templates.
- Carry-forward modes: None, Remaining and Overspend.
- Templates are applied for the current month at sign-in without overwriting a month budget that already exists. Carry-forward uses the previous month's effective saved budget when available.
- Carry-forward amounts are stored separately and displayed in the budget overview.

### Charts and asset history
- Clickable income and expense pie-chart slices open the matching category/type transaction list.
- Net-worth snapshots are stored at sign-in and refreshed hourly while the application remains open; users can also save a snapshot manually.
- Historical net-worth chart points are clickable and show assets, liabilities and net worth for that date. Historical graphs begin from the first snapshot created after this upgrade; earlier history cannot be reconstructed reliably from current balances.

### Backup and restore
- Every user can export/restore their own financial database and attachment folder as a ZIP.
- Administrators can create/restore a full archive containing the master user registry, every user's financial database and all attachment folders.
- Restore validates SQLite integrity and relinks receipt paths. A full restore replaces all users' local data; create a fresh backup first.

## Installation

1. Extract this ZIP into a new folder. Do not extract over your existing installation.
2. Open PowerShell in the extracted project directory.
3. Run:

```powershell
dotnet restore
dotnet clean
dotnet build
dotnet run
```

## Data preservation

The master database remains at `%LOCALAPPDATA%\MoneyManagerPro\money-manager.db`. Separate user databases remain under `%LOCALAPPDATA%\MoneyManagerPro\Users\user_<id>.db`. Attachments are stored in `Attachments` for the legacy owner and in `Users/Attachments/user_<id>` for each other user. V1.4 shared attachment paths are migrated per user when they next sign in.

The migration adds tables and columns with `CREATE TABLE IF NOT EXISTS` and `ALTER TABLE ... ADD COLUMN` where required. It does not intentionally delete existing transactions, accounts, transfers, budgets or users. Back up the whole MoneyManagerPro folder before upgrading.

## Important behavior

- Recurring transactions and installments are posted on sign-in when due. Review the schedules before first launch if you have old or test entries.
- Credit-card statement cycles start the day after the previous month's statement date and end on the configured statement day.
- Admin full restore overwrites the master user registry and all per-user stores.
- Amounts are stored as invariant decimal strings; statement and budget calculations use decimal arithmetic where applicable.

## Verification note

The ZIP archive and XAML XML were validated. Database DDL was executed against SQLite in a local schema check. This environment does not have the Windows .NET 8 SDK/WPF build toolchain, so a full `dotnet build` and runtime test could not be performed here. Run the build commands on your Windows PC before replacing your working copy.
