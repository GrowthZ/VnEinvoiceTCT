using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
namespace VnEinvoice.Desktop;
/// <summary>RadioButton ↔ chỉ số lựa chọn: IsChecked khi giá trị bằng ConverterParameter.</summary>
public sealed class IndexEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Equals(value?.ToString(), parameter?.ToString());
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? int.Parse((string)parameter, CultureInfo.InvariantCulture) : Binding.DoNothing;
}
public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent(); DataContext = viewModel; Closing += OnClosing;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width); Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }
    private void Invoice_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: InvoiceRow }) ((MainViewModel)DataContext).ViewInvoiceCommand.Execute(null);
    }
    private void Company_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: Core.Models.AccountProfile }) ((MainViewModel)DataContext).EditCompanyCommand.Execute(null);
    }
    private void PortalInvoice_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Nhấp đúp vào ô tích chỉ đổi lựa chọn, không mở hóa đơn.
        if (e.OriginalSource is FrameworkElement { DataContext: PortalInvoiceRow } element && element.TemplatedParent is not System.Windows.Controls.CheckBox && element is not System.Windows.Controls.CheckBox)
            ((MainViewModel)DataContext).ViewPortalInvoiceCommand.Execute(null);
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        var vm = (MainViewModel)DataContext;
        if (vm.IsBusy) { e.Cancel = true; vm.CancelCommand.Execute(null); vm.Message = "Đang hủy và lưu checkpoint. Đóng cửa sổ lại sau khi tác vụ dừng."; }
    }
}
