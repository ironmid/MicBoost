using System.Text.Json;
using Microsoft.Win32;

namespace MicBoost;

static class Program
{
    public const string TrayArgument = "--tray";

    [STAThread]
    static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "MicBoost.SingleInstance", out bool first);
        using var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "MicBoost.Show");
        if (!first)
        {
            showRequest.Set();
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System);
        Application.Run(new MainForm(args.Contains(TrayArgument), showRequest));
    }
}

static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "MicBoost";

    static string Command => $"\"{Environment.ProcessPath}\" {Program.TrayArgument}";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) as string == Command;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(Name, Command);
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
    }
}

sealed class Settings
{
    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MicBoost", "settings.json");

    public string? InputId { get; set; }
    public string? OutputId { get; set; }
    public int GainDb { get; set; } = 12;
    public NoiseMode Noise { get; set; } = NoiseMode.Standard;
    public bool CloseToTray { get; set; } = true;

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }
}
