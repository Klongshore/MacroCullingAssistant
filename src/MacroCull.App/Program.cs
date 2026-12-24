using MacroCull.App.Ui;

namespace MacroCull.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
        var folder = args.FirstOrDefault(Directory.Exists);
        Application.Run(new MainForm(AppSettings.Load(), folder));
    }
}

internal static class AppInfo
{
    public const string Name = "Macro Culling Assistant";

    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacroCullingAssistant");

    public static Icon? LoadIcon()
    {
        using var stream = typeof(AppInfo).Assembly.GetManifestResourceStream("app.ico");
        return stream is null ? null : new Icon(stream);
    }
}
