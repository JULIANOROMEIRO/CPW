@echo off
setlocal

REM === Define informa��es OEM ===
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" /v Manufacturer /t REG_SZ /d "Compuword Solu��es" /f
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" /v SupportURL /t REG_SZ /d "https://www.compuword.com.br" /f
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" /v SupportPhone /t REG_SZ /d "11 94003-6763" /f
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" /v SupportEmail /t REG_SZ /d "contato@compuword.com.br" /f
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation" /v Logo /t REG_SZ /d "C:\Compuword\Arts\logo.jpg" /f

REM === Agenda tarefa para trocar papel de parede a cada 30 minutos ===
schtasks /create /tn "CompuwordWallpaper" /tr "powershell.exe -ExecutionPolicy Bypass -File C:\Compuword\Script\SetWallpaper.ps1" /sc minute /mo 30 /ru SYSTEM /f

echo Instala��o OEM e agendamento conclu�dos com sucesso.