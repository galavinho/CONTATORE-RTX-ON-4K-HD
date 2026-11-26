namespace Ripetitore;

public partial class App : System.Windows.Application
{
    public App()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ripetitore_crash.log"), e.Exception.ToString()); } catch { }
        };
    }
}
