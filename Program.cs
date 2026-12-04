using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace PickerCancelRepro;

internal static class Program
{
    static readonly string[] Legs = ["bug", "control", "fix"];
    static readonly TimeSpan WatchdogTimeout = TimeSpan.FromMinutes(4);

    [STAThread]
    static int Main(string[] args)
    {
        var leg = GetArgument(args, "--leg");
        var outputDirectory = GetArgument(args, "--out");

        if (leg is null || outputDirectory is null || Array.IndexOf(Legs, leg) < 0)
        {
            Console.Error.WriteLine("usage: PickerCancelRepro --leg bug|control|fix --out <directory>");
            return 2;
        }

        Directory.CreateDirectory(outputDirectory);

        using var watchdog = new System.Threading.Timer(_ =>
        {
            Console.Error.WriteLine("D13-REPRO-WATCHDOG-TIMEOUT");
            Environment.Exit(3);
        }, null, WatchdogTimeout, Timeout.InfiniteTimeSpan);

        Application.EnableVisualStyles();
        using var owner = new Form
        {
            Text = "Picker cancel repro owner",
            Width = 480,
            Height = 240,
            StartPosition = FormStartPosition.CenterScreen
        };

        var exitCode = 0;
        owner.Shown += async (_, _) =>
        {
            exitCode = await new PickerCancelRunner(owner, leg, outputDirectory).RunAsync();
            owner.Close();
        };

        Application.Run(owner);
        return exitCode;
    }

    static string? GetArgument(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
