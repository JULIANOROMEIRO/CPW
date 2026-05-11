@echo off
SET ARCH=%1

REM === Instala apps com Chocolatey ===
choco install winrar -y --ignore-checksums
choco install googlechrome -y --ignore-checksums
choco install adobereader -y --ignore-checksums
choco install jre8 -y --ignore-checksums
choco install python3 -y --ignore-checksums
choco install git -y --ignore-checksums

REM === Exemplo de validação por arquitetura ===
IF "%ARCH%"=="x64" (
    echo Instalando software adicional para 64 bits...
    REM choco install algum-software-x64 -y
) ELSE (
    echo Sistema 32 bits detectado. Pulando software x64...
)