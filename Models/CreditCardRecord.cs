namespace MoneyManagerPro.Models;
public sealed class CreditCardRecord
{
 public long Id{get;set;} public string AccountName{get;set;}=""; public int StatementDay{get;set;} public int PaymentDueDay{get;set;} public int GraceDays{get;set;} public string PaymentAccount{get;set;}=""; public string DisplayMode{get;set;}="TransactionDate"; public decimal Outstanding{get;set;} public string OutstandingDisplay=>MoneyFormatter.Format(Outstanding); public DateTime NextDueDate{get;set;}
}
