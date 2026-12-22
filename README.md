# Easy Move & Resize

Easy Move & Resize is a Windows 10/11 tray utility. It uses the .NET 8 Desktop Runtime. The tray menu shows the version of the running app.

## Install

1. Install the [.NET 8 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) if it is missing.
2. Run the `EasyMoveResize-<version>-win-x64.msi` from [GitHub Releases](https://github.com/avDec25/EasyMoveResize_Win/releases), click **Install**, then **Finish** when setup completes.
3. Open **Easy Move & Resize** from the Start menu.

Setup installs the app for your Windows account. Close the tray app before installing an update or uninstalling it from **Settings > Apps > Installed apps**. If you enabled **Start at sign-in**, turn it off before uninstalling.

## Gestures

The default shortcut is Ctrl. A previously saved shortcut remains in effect after updating.

| Gesture | Action |
| --- | --- |
| Hold either Ctrl key and move the pointer | Move the window under the pointer |
| Hold Ctrl + Shift and move the pointer | Resize from the right edge, bottom edge, or both, depending on pointer movement |

No mouse button is needed. The gesture selects the window under the pointer at the start of the movement. Moving or resizing that window brings it to the foreground and raises it above other regular windows. Over the desktop, the gesture uses the foreground window. Releasing any required shortcut key ends the gesture. Maximized windows are restored before they move or resize. Windows security can restrict interaction with elevated apps.

Right-click the **Easy Move & Resize** tray icon and choose **Gesture shortcut…** to select one or two keys. Hold both keys together for a two-key shortcut. The dialog and tray menu show the resulting move and resize shortcuts. Resize adds Shift by default, Ctrl if Shift is already selected, or Alt if both Shift and Ctrl are selected. Your choice is saved for your Windows account. Shortcut keys still reach the active app and may perform their usual actions there.

Windows key presses pass through normally, including during and after a move or resize. Releasing the Windows key can open Start.

Use the same tray menu to toggle **Start at sign-in** or select **Exit**. If the icon is hidden, check the notification-area overflow or open the executable again to bring up the running app's menu. Enable startup after placing the app in its permanent location.

## Build and run

Build and run from PowerShell with the .NET 8 SDK or newer installed.

```powershell
dotnet build -c Release
.\bin\Release\net8.0-windows\EasyMoveResize.exe
```

## Build the installer

Run `pwsh -File installer/Build-Msi.ps1` on Windows x64. The versioned MSI is written to `dist/`.

Push a Git tag that matches the project version, such as `v1.1.0`, to build the installer in GitHub Actions and attach it to the corresponding GitHub Release.
