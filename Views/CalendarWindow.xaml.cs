using System.Windows;
using System.Windows.Controls;
using MoneyManagerPro.Data;
using MoneyManagerPro.Models;

namespace MoneyManagerPro.Views;

public partial class CalendarWindow : Window
{
    private readonly Database _database;
    public CalendarWindow(Database database)
    {
        InitializeComponent(); _database=database; DateSelector.SelectedDate=DateTime.Today; LoadDay(DateTime.Today);
    }
    private void CalendarPicker_SelectedDatesChanged(object? sender, SelectionChangedEventArgs e)
    { if(IsLoaded && DateSelector.SelectedDate is DateTime date) LoadDay(date); }
    private void LoadDay(DateTime date)
    {
        var rows=_database.GetTransactionsForDate(date); DailyGrid.ItemsSource=rows;
        var income=rows.Where(x=>x.Type=="Income").Sum(x=>x.Amount); var expense=rows.Where(x=>x.Type=="Expense").Sum(x=>x.Amount);
        SelectedDateLabel.Text=date.ToString("dddd, dd MMMM yyyy");
        DayTotals.Text=$"Income: {MoneyFormatter.Format(income)}     Expenses: {MoneyFormatter.Format(expense)}     Net: {MoneyFormatter.Format(income-expense)}";
        DailyNoteBox.Text=_database.GetDailyNote(date);
    }
    private void SaveNote_Click(object sender,RoutedEventArgs e)
    { if(DateSelector.SelectedDate is not DateTime date)return; _database.SaveDailyNote(date,DailyNoteBox.Text); MessageBox.Show("Daily note saved.","Calendar",MessageBoxButton.OK,MessageBoxImage.Information); }
}
