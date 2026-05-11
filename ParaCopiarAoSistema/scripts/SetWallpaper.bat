@echo off
setlocal

:: Detecta versão do Windows
ver | findstr /i "6.1." >nul
if %errorlevel%==0 (
    goto win7
) else (
    goto win10plus
)

:win7
echo Configurando wallpaper para Windows 7...
:: Cria tarefa agendada para executar o script a cada 30 minutos
schtasks /create /tn "CompuwordWallpaper" /tr "powershell -ExecutionPolicy Bypass -File C:\Compuword\Scripts\SetWallpaper.ps1" /sc minute /mo 30 /ru SYSTEM /f
goto end

:win10plus
echo Configurando slideshow para Windows 10/11...
:: Define pasta de imagens
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers" /v SlideshowDirectoryPath /t REG_SZ /d "C:\Compuword\Arts" /f

:: Define estilo como Ajustar
reg add "HKCU\Control Panel\Desktop" /v WallpaperStyle /t REG_SZ /d 6 /f
reg add "HKCU\Control Panel\Desktop" /v TileWallpaper /t REG_SZ /d 0 /f

:: Ativa apresentação de slides
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers" /v SlideshowEnabled /t REG_DWORD /d 1 /f
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers" /v Shuffle /t REG_DWORD /d 1 /f
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers" /v Interval /t REG_DWORD /d 1800000 /f
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers" /v SlideshowEnabled /t REG_DWORD /d 1 /f
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers" /v Interval /t REG_DWORD /d 1800000 /f
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers" /v Shuffle /t REG_DWORD /d 1 /f
reg add "HKCU\Control Panel\Desktop" /v WallpaperStyle /t REG_SZ /d 6 /f
reg add "HKCU\Control Panel\Desktop" /v TileWallpaper /t REG_SZ /d 0 /f


:: Reinicia Explorer para aplicar
taskkill /f /im explorer.exe
start explorer.exe
goto end

:end
echo Wallpaper configurado com sucesso.
pause
