using System.IO;
using System.Windows;

namespace EQParser.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // An unexpected error is written to a file and shown, instead of the app just vanishing.
        DispatcherUnhandledException += (_, args) =>
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EQParser", "crash.log");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, $"{DateTime.Now:u}\n{args.Exception}\n\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            MessageBox.Show($"{args.Exception.Message}\n\nDetails were saved to:\n{path}", "EQ Parser error",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        base.OnStartup(e);
    }
}
