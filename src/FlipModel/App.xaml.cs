using System.IO;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using FlipModel.Core;

namespace FlipModel;

public partial class App : Application
{
    public static Window? MainWindow { get; private set; }

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            try
            {
                Directory.CreateDirectory(Paths.LogDir);
                File.AppendAllText(Path.Combine(Paths.LogDir, "crash.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + e.Exception + Environment.NewLine);
            }
            catch { }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var command = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(command, "--elevated-task");
        if (index >= 0 && index + 1 < command.Length)
        {
            var code = ElevationHost.Run(command[index + 1]);
            Environment.Exit(code);
            return;
        }

        Paths.Ensure();
        Paths.CleanTemp();
        SettingsStore.Load();
        Flip.FlipStore.Load();
        TaskCatalog.EnsureReady();
        Ui.Dispatcher = DispatcherQueue.GetForCurrentThread();

        MainWindow = new MainWindow();
        MainWindow.Activate();
    }
}
