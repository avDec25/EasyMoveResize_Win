using System.ComponentModel;
using System.Reflection;
using Microsoft.Win32;

namespace EasyMoveResize;

internal static class Program
{
    internal const string StartupArgument = "--startup";
    private const string OpenMenuEvent = @"Local\EasyMoveResize.OpenMenu";

    [STAThread]
    private static void Main(string[] args)
    {
        bool startAtSignIn = args.Contains(StartupArgument, StringComparer.OrdinalIgnoreCase);
        ApplicationConfiguration.Initialize();
        using var instance = new Mutex(true, @"Local\EasyMoveResize", out bool firstInstance);
        if (!firstInstance)
        {
            if (!startAtSignIn)
            {
                if (EventWaitHandle.TryOpenExisting(OpenMenuEvent, out var request))
                {
                    using (request)
                        request.Set();
                }
                else
                {
                    MessageBox.Show(
                        "An earlier copy of Easy Move & Resize is running. Close it before starting this version.",
                        "Easy Move & Resize", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            return;
        }

        try
        {
            using var request = new EventWaitHandle(false, EventResetMode.AutoReset, OpenMenuEvent);
            using var tray = new TrayApplication();
            using var launchRequests = new System.Windows.Forms.Timer { Interval = 200 };
            launchRequests.Tick += (_, _) =>
            {
                if (request.WaitOne(0))
                    tray.ReopenTrayMenu();
            };
            launchRequests.Start();
            if (!startAtSignIn)
                tray.ShowLaunchNotification();
            Application.Run(tray);
        }
        catch (Win32Exception exception)
        {
            MessageBox.Show(exception.Message, "Easy Move & Resize",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

internal sealed class TrayApplication : ApplicationContext
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "EasyMoveResize";
    private const string SettingsKey = @"Software\EasyMoveResize";
    private const string HotkeyValue = "GestureHotkey";
    private const string SuppressionDelayValue = "StartMenuDelaySeconds";
    private static readonly int[] SuppressionDelays = [0, 1, 2, 3, 5, 10];
    private static readonly string LegacyStartupCommand = $"\"{Environment.ProcessPath}\"";
    private static readonly string StartupCommand = $"{LegacyStartupCommand} {Program.StartupArgument}";

    private readonly WindowGestures gestures;
    private readonly ContextMenuStrip menu = new();
    private readonly NotifyIcon icon;
    private readonly Icon trayIcon;
    private readonly ToolStripMenuItem moveHelp = new() { Enabled = false };
    private readonly ToolStripMenuItem resizeHelp = new() { Enabled = false };
    private readonly ToolStripMenuItem startup = new("Start at sign-in");
    private readonly ToolStripMenuItem suppression = new("Start menu suppression");

    public TrayApplication()
    {
        trayIcon = LoadTrayIcon();
        try
        {
            gestures = new WindowGestures(ReadHotkey()) { StartMenuDelaySeconds = ReadSuppressionDelay() };
        }
        catch
        {
            trayIcon.Dispose();
            menu.Dispose();
            throw;
        }

        RefreshHotkeyLabels();
        menu.Items.Add(moveHelp);
        menu.Items.Add(resizeHelp);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Gesture shortcut…", null, (_, _) => EditHotkey());
        foreach (int seconds in SuppressionDelays)
        {
            var option = new ToolStripMenuItem(seconds switch
            {
                0 => "During gesture only",
                1 => "During and 1 second after",
                _ => $"During and {seconds} seconds after"
            }) { Tag = seconds };
            option.Click += (_, _) => SetSuppressionDelay(seconds);
            suppression.DropDownItems.Add(option);
        }
        RefreshSuppressionDelay();
        menu.Items.Add(suppression);
        menu.Items.Add(startup);
        string version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];
        menu.Items.Add(new ToolStripMenuItem($"Version {version}") { Enabled = false });
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => RefreshStartup();
        startup.Click += (_, _) => ToggleStartup();

        icon = new NotifyIcon
        {
            Text = "Easy Move & Resize",
            Icon = trayIcon,
            ContextMenuStrip = menu,
            Visible = true
        };
    }

    public void ShowLaunchNotification() =>
        icon.ShowBalloonTip(4000, "Easy Move & Resize",
            "Running in the notification area. Right-click the tray icon for settings.", ToolTipIcon.Info);

    public void ReopenTrayMenu()
    {
        icon.Visible = false;
        icon.Visible = true;
        menu.Show(Cursor.Position);
    }

    private void RefreshHotkeyLabels()
    {
        moveHelp.Text = $"{gestures.Hotkey.MoveLabel} + mouse moves a window";
        resizeHelp.Text = $"{gestures.Hotkey.ResizeLabel} + mouse resizes a window";
    }

    private static GestureHotkey ReadHotkey()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SettingsKey);
            return GestureHotkey.Parse(key?.GetValue(HotkeyValue) as string);
        }
        catch (Exception exception) when (IsRegistryError(exception))
        {
            return GestureHotkey.Default;
        }
    }

    private static int ReadSuppressionDelay()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SettingsKey);
            if (key?.GetValue(SuppressionDelayValue) is int seconds && SuppressionDelays.Contains(seconds))
                return seconds;
        }
        catch (Exception exception) when (IsRegistryError(exception))
        {
        }
        return 2;
    }

    private void SetSuppressionDelay(int seconds)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(SettingsKey);
            key.SetValue(SuppressionDelayValue, seconds, RegistryValueKind.DWord);
            gestures.StartMenuDelaySeconds = seconds;
            RefreshSuppressionDelay();
        }
        catch (Exception exception) when (IsRegistryError(exception))
        {
            icon.ShowBalloonTip(4000, "Easy Move & Resize",
                "Windows could not save the Start menu suppression delay.", ToolTipIcon.Error);
        }
    }

    private void RefreshSuppressionDelay()
    {
        foreach (ToolStripMenuItem option in suppression.DropDownItems)
            option.Checked = (int)option.Tag! == gestures.StartMenuDelaySeconds;
    }

    private void EditHotkey()
    {
        var shortcut = gestures.Hotkey;
        gestures.Suspend();
        try
        {
            using var dialog = new HotkeyDialog(shortcut, trayIcon);
            if (dialog.ShowDialog() != DialogResult.OK || dialog.Selection == shortcut)
                return;

            using var key = Registry.CurrentUser.CreateSubKey(SettingsKey);
            key.SetValue(HotkeyValue, dialog.Selection.Serialize(), RegistryValueKind.String);
            shortcut = dialog.Selection;
        }
        catch (Exception exception) when (IsRegistryError(exception))
        {
            icon.ShowBalloonTip(4000, "Easy Move & Resize",
                "Windows could not save the gesture shortcut.", ToolTipIcon.Error);
        }
        finally
        {
            gestures.Resume(shortcut);
            RefreshHotkeyLabels();
        }
    }

    private static Icon LoadTrayIcon()
    {
        using var resource = typeof(TrayApplication).Assembly
            .GetManifestResourceStream("EasyMoveResize.move-button.png")!;
        using var image = new Bitmap(resource);
        using var smallImage = new Bitmap(image, SystemInformation.SmallIconSize);
        nint handle = smallImage.GetHicon();
        try
        {
            using var borrowedIcon = Icon.FromHandle(handle);
            return (Icon)borrowedIcon.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }

    private void RefreshStartup()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            string? command = key?.GetValue(RunValue) as string;
            startup.Checked = string.Equals(command, StartupCommand, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(command, LegacyStartupCommand, StringComparison.OrdinalIgnoreCase);
            startup.Enabled = true;
        }
        catch (Exception exception) when (IsRegistryError(exception))
        {
            startup.Enabled = false;
        }
    }

    private void ToggleStartup()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (startup.Checked)
                key.DeleteValue(RunValue, throwOnMissingValue: false);
            else
                key.SetValue(RunValue, StartupCommand, RegistryValueKind.String);
        }
        catch (Exception exception) when (IsRegistryError(exception))
        {
            icon.ShowBalloonTip(4000, "Easy Move & Resize",
                "Windows could not update the sign-in setting.", ToolTipIcon.Error);
        }
        RefreshStartup();
    }

    private static bool IsRegistryError(Exception exception) =>
        exception is UnauthorizedAccessException or System.Security.SecurityException or IOException;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            gestures.Dispose();
            icon.Dispose();
            trayIcon.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
