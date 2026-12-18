using System;
using System.Windows.Forms;

namespace SysBot.Pokemon.WinForms;

internal static class Program
{
    public static readonly ProgramConfig Config;

    static Program()
    {
        var cmd = Environment.GetCommandLineArgs();
        var use = Array.Find(cmd, z => z.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        var cfg = Config = ConfigLoader.LoadConfig(use);
        Application.SetCompatibleTextRenderingDefault(false);

        var mode = cfg.DarkMode switch
        {
            true => SystemColorMode.Dark,
            false => SystemColorMode.Classic,
            _ => SystemColorMode.System,
        };
        Application.SetColorMode(mode);
    }

    /// <summary>
    /// The main entry point for the application.
    /// </summary>
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.Run(new Main());
    }
}
