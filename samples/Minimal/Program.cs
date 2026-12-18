using Helix;

namespace Minimal;

internal static class Program
{
    [STAThread]
    private static void Main() => StaticWindow.Run(new WindowOptions { Title = "Helix · Minimal", BackgroundColor = 0xFF11151C }, new Minimal.Views.Main());
}


