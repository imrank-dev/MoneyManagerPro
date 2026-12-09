namespace MoneyManagerPro.Models;
public sealed class UserRecord { public long Id {get;set;} public string Username {get;set;}=""; public string DisplayName {get;set;}=""; public string Role {get;set;}="User"; public bool IsActive {get;set;} public string RecoveryEmail {get;set;}=""; }
