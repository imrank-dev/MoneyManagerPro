namespace MoneyManagerPro.Models;
public sealed class TransactionRecord
{
 public long Id{get;set;} public DateTime TransactionDate{get;set;} public string Type{get;set;}="Expense";
 public string Category{get;set;}="Other"; public string Account{get;set;}="Cash"; public decimal Amount{get;set;}
 public string Note{get;set;}=""; public string Payee{get;set;}=""; public string Description{get;set;}="";
 public string Subcategory{get;set;}=""; public string Tags{get;set;}=""; public string ReceiptPath{get;set;}=""; public bool IsBookmarked{get;set;}
 public string AmountDisplay=>$"{(Type=="Income"?"+":"-")}{MoneyFormatter.Format(Amount)}";
}
