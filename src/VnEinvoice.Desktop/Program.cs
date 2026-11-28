using Velopack;

namespace VnEinvoice.Desktop;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        // Must run before any window: handles the installer/updater hooks and exits for them.
        VelopackApp.Build().Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
