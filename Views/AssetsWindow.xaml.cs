using System.Windows;
using MoneyManagerPro.Data;
using MoneyManagerPro.Models;
namespace MoneyManagerPro.Views;
public partial class AssetsWindow : Window
{
 public AssetsWindow(Database db){InitializeComponent();var rows=db.GetAccountBalances();AccountsGrid.ItemsSource=rows;var nw=db.GetNetWorth();AssetsValue.Text=MoneyFormatter.Format(nw.Assets);LiabilitiesValue.Text=MoneyFormatter.Format(nw.Liabilities);NetWorthValue.Text=MoneyFormatter.Format(nw.NetWorth);}
}
