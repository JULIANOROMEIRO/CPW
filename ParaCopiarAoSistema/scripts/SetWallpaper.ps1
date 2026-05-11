# Caminho da pasta de imagens
$wallpaperFolder = "C:\Compuword\Arts"

# Ativa slideshow no registro
$regPath1 = "HKCU:\Control Panel\Personalization\Desktop Slideshow"
Set-ItemProperty -Path $regPath1 -Name Interval -Value 1800000
Set-ItemProperty -Path $regPath1 -Name Shuffle -Value 1

$regPath2 = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers"
Set-ItemProperty -Path $regPath2 -Name SlideshowSourceDirectoriesSet -Value 1
Set-ItemProperty -Path $regPath2 -Name BackgroundType -Value 2

# Converte caminho para formato PIDL (usando .NET)
Add-Type -AssemblyName System.Windows.Forms
$folderBrowser = New-Object System.Windows.Forms.FolderBrowserDialog
$folderBrowser.SelectedPath = $wallpaperFolder
$folderBrowser.ShowDialog() | Out-Null
$pidl = $folderBrowser.SelectedPath

# Aplica caminho convertido
Set-ItemProperty -Path $regPath2 -Name SlideshowDirectoryPath1 -Value $pidl

# Reinicia Explorer para aplicar
Stop-Process -Name explorer -Force
Start-Process explorer
