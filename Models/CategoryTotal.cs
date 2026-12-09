namespace MoneyManagerPro.Models;
public sealed class CategoryTotal { public string Category {get;set;}=""; public decimal Amount {get;set;} public string AmountDisplay=>MoneyFormatter.Format(Amount); }
