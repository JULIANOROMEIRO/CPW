# Caminho do arquivo com o número da OS
$osFilePath = "C:\Compuword\logs\os.txt"
$osFilePath = "%LOGFILE%"

# Verifica se o arquivo existe
if (!(Test-Path $osFilePath)) {
    Write-Output "Arquivo com número da OS não encontrado."
    exit
}

# Lê o número da OS
$osNumber = Get-Content $osFilePath | Select-Object -First 1


$fabricante = Get-ItemPropertyValue -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name Manufacturer -ErrorAction SilentlyContinue
if ($fabricante -ne "Compuword Soluções") {
    # Executa a configuração
}

$logoPath = "C:\Compuword\Arts\logo.jpg"

Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name Manufacturer -Value "Compuword Soluções"
Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name SupportURL -Value "https://www.compuword.com.br"
Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name SupportPhone -Value "11 94003-6763"
Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name SupportEmail -Value "contato@compuword.com.br"
Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name Logo -Value $logoPath

Add-Content -Path "C:\Compuword\Logs\instalacao.log" -Value "$(Get-Date) - OEMInfo configurado com sucesso."

# Caminhos
$logoPath = "C:\Compuword\Arts\logo.jpg"
$localLogPath = "C:\Compuword\Logs\instalacao.log"
$networkLogPath = "\\fs.cpw.local\logs\$osNumber"

# Verifica se já foi configurado
$existingManufacturer = Get-ItemPropertyValue -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name Manufacturer -ErrorAction SilentlyContinue

if ($existingManufacturer -ne "Compuword Soluções") {
    # Grava informações OEM
    Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name Manufacturer -Value "Compuword Soluções"
    Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name SupportURL -Value "https://www.compuword.com.br"
    Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name SupportPhone -Value "11 94003-6763"
    Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name SupportEmail -Value "contato@compuword.com.br"
    Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" -Name Logo -Value $logoPath

    # Cria log local
    $timestamp = Get-Date -Format "yyyy-MM-dd HH:mm:ss"
    $logContent = "$timestamp - OEMInfo configurado com sucesso para $osNumber"
    Add-Content -Path $localLogPath -Value $logContent

    # Cria pasta no servidor e copia o log
    if (!(Test-Path $networkLogPath)) {
        New-Item -Path $networkLogPath -ItemType Directory -Force
    }
    Copy-Item -Path $localLogPath -Destination "$networkLogPath\instalacao.log" -Force
}
else {
    Write-Output "OEM já configurado. Nenhuma alteração feita."
}