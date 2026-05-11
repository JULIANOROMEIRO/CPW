Get-AppxPackage -AllUsers | Where-Object {$_.Name -like "Microsoft.Office.Desktop*"} | Remove-AppxPackage -AllUsers
Get-WmiObject -Query "select * from Win32_Product where Name like 'Microsoft Office%'" | ForEach-Object { $_.Uninstall() }
Get-AppxProvisionedPackage -Online | Where-Object {$_.DisplayName -like "Microsoft.Office.Desktop*"} | Remove-AppxProvisionedPackage -Online
$office = Get-WmiObject -Query "SELECT * FROM Win32_Product WHERE Name LIKE '%Office%'"
$office | ForEach-Object { $_.Uninstall() }
Get-AppxPackage -AllUsers | Where-Object {$_.Name -eq "Microsoft.MSPaint" -or $_.Name -eq "Microsoft.Paint3D"} | Remove-AppxPackage -AllUsers
Get-AppxProvisionedPackage -Online | Where-Object {$_.DisplayName -eq "Microsoft.MSPaint" -or $_.DisplayName -eq "Microsoft.Paint3D"} | Remove-AppxProvisionedPackage -Online

$appsToRemove = @(
    "Microsoft.Windows.Photos",
    "Microsoft.ZuneMusic",
    "Microsoft.WindowsMaps",
    "Microsoft.Office.Desktop",
    "Microsoft.OutlookForWindows",
    "Microsoft.Microsoft3DViewer",
    "Microsoft.WindowsCalculator",
    "Microsoft.WindowsCalendar",
    "Microsoft.549981C3F5F10",  # Cortana
    "microsoft.windowscommunicationsapps", # Mail & Calendar
    "Microsoft.ZuneVideo",
    "Microsoft.MixedReality.Portal",
    "Microsoft.OneDrive",
    "Microsoft.Office.OneNote",
    "Microsoft.Paint3D",
    "Microsoft.SkypeApp",
    "Microsoft.MicrosoftSolitaireCollection",
    "Microsoft.SoundRecorder",
    "Microsoft.BingWeather",
    "Microsoft.XboxApp",
    "Microsoft.Xbox.TCUI",
    "Microsoft.XboxGameOverlay",
    "Microsoft.XboxGamingOverlay",
    "Microsoft.XboxIdentityProvider",
    "Microsoft.XboxSpeechToTextOverlay",
    "Microsoft.Media.Player"
)

foreach ($app in $appsToRemove) {
    Write-Host "Removendo $app..."
    Get-AppxPackage -Name $app -AllUsers | Remove-AppxPackage -ErrorAction SilentlyContinue
    Get-AppxProvisionedPackage -Online | Where-Object {$_.DisplayName -eq $app} | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue
}

