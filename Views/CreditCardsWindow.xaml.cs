using System.Globalization;
using System.Windows;
using MoneyManagerPro.Data;
using MoneyManagerPro.Models;
namespace MoneyManagerPro.Views;
public partial class CreditCardsWindow : Window
{
 private readonly Database _db;
 public CreditCardsWindow(Database db){InitializeComponent();_db=db;PaymentAccountBox.ItemsSource=db.GetAccountNames();if(PaymentAccountBox.Items.Count>0)PaymentAccountBox.SelectedIndex=0;Refresh();}
 private void Refresh(){CardsGrid.ItemsSource=_db.GetCreditCards();var cards=(System.Collections.Generic.List<CreditCardRecord>)CardsGrid.ItemsSource;StatusText.Text=$"{cards.Count} card(s) configured. A settlement is recorded as a transfer, not a second expense.";}
 private void SaveCard_Click(object sender,RoutedEventArgs e){try{if(!int.TryParse(StatementDayBox.Text,out var statement)||!int.TryParse(DueDayBox.Text,out var due)||!int.TryParse(GraceDaysBox.Text,out var grace))throw new InvalidOperationException("Enter valid statement, due and grace days.");_db.SaveCreditCard(CardNameBox.Text,statement,due,grace,PaymentAccountBox.SelectedItem?.ToString()??"",(DisplayModeBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString()??"TransactionDate");Refresh();MessageBox.Show("Credit card settings saved. The card is available as an account.","Credit cards",MessageBoxButton.OK,MessageBoxImage.Information);}catch(Exception ex){MessageBox.Show(ex.Message,"Credit card error",MessageBoxButton.OK,MessageBoxImage.Warning);}}
 private void Settle_Click(object sender,RoutedEventArgs e){if(CardsGrid.SelectedItem is not CreditCardRecord card){MessageBox.Show("Select a credit card first.");return;}if(!decimal.TryParse(PaymentAmountBox.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var amount)||amount<=0){MessageBox.Show("Enter a valid payment amount.");return;}var from=card.PaymentAccount;if(string.IsNullOrWhiteSpace(from)){MessageBox.Show("Set a payment account for this card first.");return;}if(MessageBox.Show($"Transfer {MoneyFormatter.Format(amount)} from {from} to {card.AccountName}?","Confirm card settlement",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes){try{_db.SettleCreditCard(card.Id,amount,DateTime.Today,from);PaymentAmountBox.Clear();Refresh();}catch(Exception ex){MessageBox.Show(ex.Message,"Settlement error",MessageBoxButton.OK,MessageBoxImage.Error);}}}
}
