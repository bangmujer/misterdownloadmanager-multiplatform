using System.Windows;

namespace Mdm.Windows;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // CefSharp: inisialisasi sekali, sebelum browser pertama dibuat.
        // AnyCpu / x64: CefSharp membutuhkan proses x64 (AnyCPU dengan
        // prefer 32-bit mati). Cef.Initialize dipanggil di MainWindow.
    }
}
