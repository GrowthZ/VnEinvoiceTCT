using System.Windows;
using VnEinvoice.Application;
namespace VnEinvoice.Desktop;
public partial class ImportPreviewDialog : Window
{
    public bool UpdateDuplicates => UpdateExisting.IsChecked == true;
    public ImportPreviewDialog(List<AccountImportRow> rows) { InitializeComponent(); DataContext = rows; }
    private void Import_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
