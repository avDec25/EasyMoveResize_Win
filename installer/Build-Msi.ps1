[CmdletBinding()]
param(
    [switch]$NoRestore,
    [string]$RestoreConfigFile
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'EasyMoveResize.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') {
    throw 'The application must have a three-part Windows Installer version.'
}

$work = Join-Path $root ('obj/installer/' + [guid]::NewGuid().ToString('N'))
$payload = Join-Path $work 'publish'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $work, $dist | Out-Null

$publishOptions = @('publish', $project, '-c', 'Release', '--self-contained', 'false', '-o', $payload)
if ($NoRestore) { $publishOptions += '--no-restore' }
if ($RestoreConfigFile) { $publishOptions += "-p:RestoreConfigFile=$RestoreConfigFile" }
& dotnet @publishOptions
if ($LASTEXITCODE -ne 0) { throw 'Application publish failed.' }

# The package uses the x64 .NET app host produced by the Windows x64 SDK.
$exe = Join-Path $payload 'EasyMoveResize.exe'
$header = [IO.File]::ReadAllBytes($exe)
$peOffset = [BitConverter]::ToInt32($header, 0x3c)
if ([BitConverter]::ToUInt16($header, $peOffset + 4) -ne 0x8664) {
    throw 'Build the x64 installer with the Windows x64 .NET SDK.'
}

$files = @('EasyMoveResize.exe', 'EasyMoveResize.dll', 'EasyMoveResize.deps.json', 'EasyMoveResize.runtimeconfig.json')
$fileRows = @()
$cabinet = @(
    '.OPTION EXPLICIT'
    '.Set CabinetNameTemplate=payload.cab'
    '.Set DiskDirectoryTemplate=.'
    '.Set CompressionType=MSZIP'
    '.Set MaxDiskSize=0'
    '.Set Cabinet=ON'
    '.Set Compress=ON'
)
$shortNames = @('EMR.EXE', 'EMR.DLL', 'EMRDEP~1.JSO', 'EMRRT~1.JSO')
for ($index = 0; $index -lt $files.Count; $index++) {
    $name = $files[$index]
    $path = Join-Path $payload $name
    $size = (Get-Item -LiteralPath $path).Length
    $sequence = $index + 1
    $id = "ApplicationFile$sequence"
    $cabinet += "`"$path`" $id"
    $fileRows += "$id`tAppFiles`t$($shortNames[$index])|$name`t$size`t`t`t16384`t$sequence"
}

Set-Content -LiteralPath (Join-Path $work 'payload.ddf') -Value $cabinet -Encoding ascii
Push-Location $work
try {
    $cabinetOutput = & makecab.exe /F payload.ddf
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath 'payload.cab')) {
        throw "Cabinet creation failed. $($cabinetOutput -join ' ')"
    }
}
finally {
    Pop-Location
}

function Import-InstallerTable {
    param($Name, $Columns, $Types, $Keys, $Rows)

    $fileName = "$Name.idt"
    $data = @($Columns -join "`t"; $Types -join "`t"; (@($Name) + $Keys) -join "`t") + $Rows
    Set-Content -LiteralPath (Join-Path $work $fileName) -Value $data -Encoding ascii
    $database.Import($work, $fileName)
}

# Keep these identifiers stable across releases. Product codes identify versions.
$upgradeCode = '{1AE2BC31-5B0E-4436-8821-37BBCE1C460D}'
$componentCode = '{B116B499-67A4-413A-902E-237855B893B2}'
$hash = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("$upgradeCode/$version/x64"))
$productCode = ([guid]::new([byte[]]($hash[0..15]))).ToString('B').ToUpperInvariant()
$packageCode = [guid]::NewGuid().ToString('B').ToUpperInvariant()
$product = 'Easy Move & Resize'
$manufacturer = 'Amar Vashishth'
$outputName = "EasyMoveResize-$version-win-x64.msi"
$package = Join-Path $work $outputName

$installer = New-Object -ComObject WindowsInstaller.Installer
$database = $installer.OpenDatabase($package, 3)
try {
    Import-InstallerTable Property @('Property','Value') @('s72','l0') @('Property') @(
        "ProductName`t$product"
        "Manufacturer`t$manufacturer"
        "ProductLanguage`t1033"
        "ProductVersion`t$version"
        "ProductCode`t$productCode"
        "UpgradeCode`t$upgradeCode"
        "SecureCustomProperties`tOLDPRODUCTS;NEWERPRODUCT"
        "ARPNOMODIFY`t1"
        "DefaultUIFont`tSetupFont"
    )

    Import-InstallerTable Directory @('Directory','Directory_Parent','DefaultDir') @('s72','S72','l255') @('Directory') @(
        "TARGETDIR`t`tSourceDir"
        "LocalAppDataFolder`tTARGETDIR`t."
        "INSTALLFOLDER`tLocalAppDataFolder`tEMR|EasyMoveResize"
        "ProgramMenuFolder`tTARGETDIR`t."
    )

    Import-InstallerTable Component @('Component','ComponentId','Directory_','Attributes','Condition','KeyPath') @('s72','S38','s72','i2','S255','S72') @('Component') @(
        "AppFiles`t$componentCode`tINSTALLFOLDER`t260`t`tInstalledPath"
    )

    Import-InstallerTable Feature @('Feature','Feature_Parent','Title','Description','Display','Level','Directory_','Attributes') @('s38','S38','L64','L255','I2','i2','S72','i2') @('Feature') @(
        "Application`t`t$product`tTray utility for moving and resizing windows`t1`t1`tINSTALLFOLDER`t0"
    )

    Import-InstallerTable FeatureComponents @('Feature_','Component_') @('s38','s72') @('Feature_','Component_') @(
        "Application`tAppFiles"
    )

    Import-InstallerTable File @('File','Component_','FileName','FileSize','Version','Language','Attributes','Sequence') @('s72','s72','l255','i4','S72','S20','I2','i2') @('File') $fileRows

    Import-InstallerTable Registry @('Registry','Root','Key','Name','Value','Component_') @('s72','i2','l255','L255','L0','s72') @('Registry') @(
        "InstalledPath`t1`tSoftware\EasyMoveResize`tInstallPath`t[INSTALLFOLDER]`tAppFiles"
    )

    Import-InstallerTable Shortcut @('Shortcut','Directory_','Name','Component_','Target','Arguments','Description','Hotkey','Icon_','IconIndex','ShowCmd','WkDir') @('s72','s72','l128','s72','s72','S255','L255','I2','S72','I2','I2','S72') @('Shortcut') @(
        "StartMenu`tProgramMenuFolder`tEMR|$product`tAppFiles`t[#ApplicationFile1]`t`tMove and resize windows from the tray`t`t`t`t1`tINSTALLFOLDER"
    )

    Import-InstallerTable Media @('DiskId','LastSequence','DiskPrompt','Cabinet','VolumeLabel','Source') @('i2','i2','L64','S255','S32','S72') @('DiskId') @(
        "1`t$($files.Count)`t`t#payload.cab`t`t"
    )

    Import-InstallerTable Upgrade @('UpgradeCode','VersionMin','VersionMax','Language','Attributes','Remove','ActionProperty') @('s38','S20','S20','S255','i4','S255','s72') @('UpgradeCode','VersionMin','VersionMax','Language','Attributes') @(
        "$upgradeCode`t`t$version`t`t1`t`tOLDPRODUCTS"
        "$upgradeCode`t$version`t`t`t2`t`tNEWERPRODUCT"
    )

    Import-InstallerTable LaunchCondition @('Condition','Description') @('s255','l255') @('Condition') @(
        "Installed OR NOT NEWERPRODUCT`tA newer version of Easy Move & Resize is already installed."
    )

    # Double-clicking an MSI uses full UI. Without an authored UI sequence,
    # Windows Installer executes silently and exits without explaining the result.
    Import-InstallerTable TextStyle @('TextStyle','FaceName','Size','Color','StyleBits') @('s72','l32','i2','I4','I2') @('TextStyle') @(
        "SetupFont`tSegoe UI`t9`t0`t0"
        "HeadingFont`tSegoe UI`t12`t0`t1"
    )

    $dialogs = @(
        ,@('WelcomeDlg', 'Ready to install', 'Close Easy Move & Resize before continuing. Setup will install or repair the app for your Windows account. Click Install to continue.', 'Install')
        ,@('FinishedDlg', 'Setup completed', 'Easy Move & Resize is installed. Open it from the Start menu. The app runs in the notification area; right-click its tray icon for settings.', 'Finish')
        ,@('CancelledDlg', 'Setup cancelled', 'Setup was cancelled. Click Close to exit.', 'Close')
        ,@('FailedDlg', 'Setup could not complete', 'Installation failed. Close the running app and try again. If the problem continues, run the installer with verbose logging to see the error.', 'Close')
    )
    $dialogRows = @()
    $controlRows = @()
    $eventRows = @()
    foreach ($dialog in $dialogs) {
        $id, $heading, $body, $button = $dialog
        $nextControl = if ($id -eq 'WelcomeDlg') { 'Cancel' } else { 'Continue' }
        $dialogRows += "$id`t50`t50`t340`t190`t3`t$product Setup`tContinue`tContinue`t$nextControl"
        $controlRows += "$id`tHeading`tText`t18`t18`t304`t25`t3`t`t{\HeadingFont}$heading`t`t"
        $controlRows += "$id`tBody`tText`t18`t55`t304`t85`t3`t`t$body`t`t"
        $controlRows += "$id`tContinue`tPushButton`t225`t155`t95`t20`t3`t`t$button`t$nextControl`t"
        if ($id -eq 'WelcomeDlg') {
            $controlRows += "$id`tCancel`tPushButton`t120`t155`t95`t20`t3`t`tCancel`tContinue`t"
            $eventRows += "$id`tCancel`tEndDialog`tExit`t1`t1"
            $eventRows += "$id`tContinue`t[REINSTALL]`tALL`tInstalled AND NOT REMOVE`t1"
            $eventRows += "$id`tContinue`t[REINSTALLMODE]`tomus`tInstalled AND NOT REMOVE`t2"
        }
        $eventRows += "$id`tContinue`tEndDialog`tReturn`t1`t3"
    }

    # Keep a modeless progress window visible while ExecuteAction installs files.
    $dialogRows += "ProgressDlg`t50`t50`t340`t190`t1`t$product Setup`t`t`t"
    $controlRows += "ProgressDlg`tHeading`tText`t18`t18`t304`t25`t3`t`t{\HeadingFont}Installing Easy Move & Resize`t`t"
    $controlRows += "ProgressDlg`tBody`tText`t18`t55`t304`t45`t3`t`tPlease wait while setup applies the changes.`t`t"
    $controlRows += "ProgressDlg`tProgress`tProgressBar`t18`t115`t304`t15`t65537`t`t`t`t"

    Import-InstallerTable Dialog @('Dialog','HCentering','VCentering','Width','Height','Attributes','Title','Control_First','Control_Default','Control_Cancel') @('s72','i2','i2','i2','i2','i4','L128','S50','S50','S50') @('Dialog') $dialogRows
    Import-InstallerTable Control @('Dialog_','Control','Type','X','Y','Width','Height','Attributes','Property','Text','Control_Next','Help') @('s72','s50','s20','i2','i2','i2','i2','i4','S72','L0','S50','L50') @('Dialog_','Control') $controlRows
    Import-InstallerTable ControlEvent @('Dialog_','Control_','Event','Argument','Condition','Ordering') @('s72','s50','s50','l255','S255','I2') @('Dialog_','Control_','Event','Argument','Condition') $eventRows
    Import-InstallerTable EventMapping @('Dialog_','Control_','Event','Attribute') @('s72','s50','s50','s50') @('Dialog_','Control_','Event') @(
        "ProgressDlg`tProgress`tSetProgress`tProgress"
    )
    Import-InstallerTable InstallUISequence @('Action','Condition','Sequence') @('s72','S255','I2') @('Action') @(
        "FindRelatedProducts`t`t25"
        "LaunchConditions`t`t100"
        "CostInitialize`t`t800"
        "FileCost`t`t900"
        "CostFinalize`t`t1000"
        "WelcomeDlg`tNOT (REMOVE = `"ALL`")`t1230"
        "ProgressDlg`t`t1290"
        "ExecuteAction`t`t1300"
        "FinishedDlg`tNOT (REMOVE = `"ALL`")`t-1"
        "CancelledDlg`t`t-2"
        "FailedDlg`t`t-3"
    )

    Import-InstallerTable InstallExecuteSequence @('Action','Condition','Sequence') @('s72','S255','I2') @('Action') @(
        "FindRelatedProducts`t`t25"
        "LaunchConditions`t`t100"
        "CostInitialize`t`t800"
        "FileCost`t`t900"
        "CostFinalize`t`t1000"
        "InstallValidate`t`t1400"
        "InstallInitialize`t`t1500"
        "RemoveExistingProducts`tOLDPRODUCTS`t1510"
        "ProcessComponents`t`t1600"
        "UnpublishFeatures`t`t1800"
        "RemoveRegistryValues`t`t2600"
        "RemoveShortcuts`t`t3200"
        "RemoveFiles`t`t3500"
        "InstallFiles`t`t4000"
        "CreateShortcuts`t`t4500"
        "WriteRegistryValues`t`t5000"
        "RegisterProduct`t`t6100"
        "PublishFeatures`t`t6300"
        "PublishProduct`t`t6400"
        "InstallFinalize`t`t6600"
    )

    Import-InstallerTable AdminExecuteSequence @('Action','Condition','Sequence') @('s72','S255','I2') @('Action') @(
        "CostInitialize`t`t800"
        "FileCost`t`t900"
        "CostFinalize`t`t1000"
        "InstallValidate`t`t1400"
        "InstallInitialize`t`t1500"
        "InstallAdminPackage`t`t3900"
        "InstallFiles`t`t4000"
        "InstallFinalize`t`t6600"
    )

    $stream = $installer.CreateRecord(2)
    $stream.GetType().InvokeMember('StringData', 'SetProperty', $null, $stream, @(1, 'payload.cab'))
    $stream.SetStream(2, (Join-Path $work 'payload.cab'))
    $view = $database.OpenView('INSERT INTO `_Streams` (`Name`, `Data`) VALUES (?, ?)')
    $view.Execute($stream)
    $view.Close()

    $summary = $database.SummaryInformation(12)
    $properties = @{
        2 = 'Installation Database'
        3 = $product
        4 = $manufacturer
        5 = 'Installer, MSI'
        7 = 'x64;1033'
        9 = $packageCode
        14 = 500
        15 = 10  # Compressed, per-user package without elevation.
        18 = 'Easy Move & Resize MSI builder'
        19 = 0
    }
    foreach ($property in $properties.GetEnumerator()) {
        $summary.GetType().InvokeMember('Property', 'SetProperty', $null, $summary, @($property.Key, $property.Value))
    }
    $summary.Persist()
    $database.Commit()
}
finally {
    foreach ($object in @($summary, $view, $stream, $database, $installer)) {
        if ($null -ne $object) {
            $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($object)
        }
    }
}

$artifact = Join-Path $dist $outputName
Copy-Item -LiteralPath $package -Destination $artifact -Force
Write-Output $artifact
