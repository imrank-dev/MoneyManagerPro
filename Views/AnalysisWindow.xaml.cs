using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using MoneyManagerPro.Models;
using MoneyManagerPro.Data;

namespace MoneyManagerPro.Views;

public partial class AnalysisWindow : Window
{
    private readonly Database _database;
    public AnalysisWindow(Database database)
    {
        InitializeComponent(); _database=database;
        ((DataGridTextColumn)IncomeGrid.Columns[1]).Header=$"AMOUNT ({MoneyFormatter.CurrencyCode})";
        ((DataGridTextColumn)IncomeGrid.Columns[1]).Binding=new System.Windows.Data.Binding(nameof(CategoryTotal.AmountDisplay));
        ((DataGridTextColumn)ExpenseGrid.Columns[1]).Header=$"AMOUNT ({MoneyFormatter.CurrencyCode})";
        ((DataGridTextColumn)ExpenseGrid.Columns[1]).Binding=new System.Windows.Data.Binding(nameof(CategoryTotal.AmountDisplay));
        MonthPicker.SelectedDate=DateTime.Today; LoadReport();
    }
    private void MonthPicker_Changed(object sender,SelectionChangedEventArgs e){if(IsLoaded&&MonthPicker.SelectedDate.HasValue)LoadReport();}
    private void Period_Changed(object sender,SelectionChangedEventArgs e){if(IsLoaded)LoadReport();}
    private void Refresh_Click(object sender,RoutedEventArgs e)=>LoadReport();

    private void DrawPie(Canvas canvas,List<CategoryTotal> rows,string type,DateTime periodStart,DateTime periodEnd)
    {
        canvas.Children.Clear(); if(rows.Count==0){canvas.Children.Add(new TextBlock{Text="No data for this period",Margin=new Thickness(65,70,0,0),Foreground=Brushes.Gray});return;}
        var total=rows.Sum(x=>x.Amount); if(total<=0)return; double angle=-90; double radius=78; var center=new Point(130,87); var colors=new[]{Colors.RoyalBlue,Colors.Orange,Colors.MediumSeaGreen,Colors.MediumPurple,Colors.Coral,Colors.Teal,Colors.Goldenrod,Colors.SlateBlue,Colors.HotPink,Colors.SteelBlue};
        for(int i=0;i<rows.Count;i++){var item=rows[i];double sweep=(double)(item.Amount/total)*360;var sliceStart=PointAt(center,radius,angle);var sliceEnd=PointAt(center,radius,angle+sweep);Geometry geo;if(sweep>=359.9)geo=new EllipseGeometry(center,radius,radius);else{var shape=new StreamGeometry();using(var g=shape.Open()){g.BeginFigure(center,true,true);g.LineTo(sliceStart,true,true);g.ArcTo(sliceEnd,new Size(radius,radius),0,sweep>180,SweepDirection.Clockwise,true,true);}shape.Freeze();geo=shape;}var path=new System.Windows.Shapes.Path{Data=geo,Fill=new SolidColorBrush(colors[i%colors.Length]),Stroke=Brushes.White,StrokeThickness=1,Tag=item,ToolTip=$"{item.Category}: {MoneyFormatter.Format(item.Amount)} ({(double)(item.Amount/total)*100:F1}%)",Cursor=Cursors.Hand};path.MouseLeftButtonUp+=(sender,args)=>{if(((FrameworkElement)sender!).Tag is CategoryTotal selected){var w=new TransactionsWindow(_database,selected.Category,type,periodStart,periodEnd.AddDays(-1)){Owner=(Window)Application.Current.MainWindow};w.ShowDialog();}};canvas.Children.Add(path);angle+=sweep;}
    }
    private static Point PointAt(Point center,double radius,double degrees){var radians=degrees*Math.PI/180;return new Point(center.X+radius*Math.Cos(radians),center.Y+radius*Math.Sin(radians));}

    private void LoadReport()
    {
        var date=MonthPicker.SelectedDate??DateTime.Today;
        var period=(PeriodBox.SelectedItem as ComboBoxItem)?.Content?.ToString()??"Month";
        DateTime start,end;
        switch(period)
        {
            case "Day": start=date.Date; end=start.AddDays(1); break;
            case "Week": start=date.Date.AddDays(-(((int)date.DayOfWeek+6)%7)); end=start.AddDays(7); break;
            case "Year": start=new DateTime(date.Year,1,1); end=start.AddYears(1); break;
            default: start=new DateTime(date.Year,date.Month,1); end=start.AddMonths(1); break;
        }
        var report=_database.GetAnalysis(start,end);
        IncomeValue.Text=MoneyFormatter.Format(report.Income); ExpenseValue.Text=MoneyFormatter.Format(report.Expenses);
        var net=report.Income-report.Expenses; NetValue.Text=MoneyFormatter.Format(net);
        NetValue.Foreground=net>=0?new SolidColorBrush(Color.FromRgb(21,151,101)):new SolidColorBrush(Color.FromRgb(217,77,89));
        IncomeGrid.ItemsSource=report.IncomeCategories; ExpenseGrid.ItemsSource=report.ExpenseCategories;
        DrawPie(IncomePie,report.IncomeCategories,"Income",start,end); DrawPie(ExpensePie,report.ExpenseCategories,"Expense",start,end);
        Title=$"Income & Spending Analysis — {period}: {start:dd MMM yyyy} to {end.AddDays(-1):dd MMM yyyy}";
    }
}
