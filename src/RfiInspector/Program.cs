using Velopack;

namespace RfiInspector;

/// <summary>
/// Custom entry point so Velopack can handle install/update hooks before WPF starts.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
