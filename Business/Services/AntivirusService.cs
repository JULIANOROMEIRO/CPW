using System;
using System.Configuration;
using System.IO;

namespace CPW.MainInstaller.Business.Services
{
    /// <summary>
    /// Serviço responsável pela execução de antivírus
    /// Camada de Negócio (Business Layer)
    /// </summary>
    public class AntivirusService
    {
        private readonly LogService _logService;
        private readonly SystemService _systemService;
        private readonly string _serverScriptPath;
        private string _osNumber;

        /// <summary>
        /// Construtor que inicializa as dependências
        /// </summary>
        /// <param name="logService">Serviço de log</param>
        /// <param name="systemService">Serviço de sistema</param>
        public AntivirusService(LogService logService, SystemService systemService)
        {
            _logService = logService;
            _systemService = systemService;
            _serverScriptPath = ConfigurationManager.AppSettings["ServerScriptPath"];
        }

        /// <summary>
        /// Define o número da OS atual
        /// </summary>
        /// <param name="osNumber">Número da OS</param>
        public void SetOSNumber(string osNumber)
        {
            _osNumber = osNumber;
        }

        /// <summary>
        /// Executa uma varredura completa com o Windows Defender
        /// </summary>
        /// <returns>True se executado com sucesso</returns>
        public bool RunWindowsDefenderScan()
        {
            _logService.Log("=== INICIANDO VARREDURA DO WINDOWS DEFENDER ===", "INFO");

            try
            {
                // Caminho do Windows Defender
                string defenderPath = @"C:\Program Files\Windows Defender\MpCmdRun.exe";

                if (File.Exists(defenderPath))
                {
                    _logService.Log("Executando varredura completa do Windows Defender...", "INFO");
                    _logService.Log("AVISO: Esta operação pode demorar bastante tempo.", "AVISO");

                    bool success = ProcessRunner.ExecuteCommand(
                        defenderPath,
                        "-Scan -ScanType 2", // ScanType 2 = Full Scan
                        _osNumber
                    );

                    if (success)
                    {
                        _logService.Log("Varredura do Windows Defender concluída!", "SUCESSO");
                    }
                    else
                    {
                        _logService.Log("Falha na varredura do Windows Defender.", "ERRO");
                    }

                    return success;
                }
                else
                {
                    _logService.Log("Windows Defender não encontrado.", "AVISO");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao executar Windows Defender: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Executa uma varredura rápida com o Windows Defender
        /// </summary>
        /// <returns>True se executado com sucesso</returns>
        public bool RunWindowsDefenderQuickScan()
        {
            _logService.Log("=== INICIANDO VARREDURA RÁPIDA DO WINDOWS DEFENDER ===", "INFO");

            try
            {
                string defenderPath = @"C:\Program Files\Windows Defender\MpCmdRun.exe";

                if (File.Exists(defenderPath))
                {
                    _logService.Log("Executando varredura rápida do Windows Defender...", "INFO");

                    bool success = ProcessRunner.ExecuteCommand(
                        defenderPath,
                        "-Scan -ScanType 1", // ScanType 1 = Quick Scan
                        _osNumber
                    );

                    if (success)
                    {
                        _logService.Log("Varredura rápida concluída!", "SUCESSO");
                    }
                    else
                    {
                        _logService.Log("Falha na varredura rápida.", "ERRO");
                    }

                    return success;
                }
                else
                {
                    _logService.Log("Windows Defender não encontrado.", "AVISO");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao executar varredura rápida: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Executa um antivírus personalizado do servidor
        /// </summary>
        /// <returns>True se executado com sucesso</returns>
        public bool RunCustomAntivirus()
        {
            _logService.Log("=== EXECUTANDO ANTIVÍRUS PERSONALIZADO ===", "INFO");

            try
            {
                string antivirusPath = _systemService.FindFileInProgramas("Antivirus.exe", "comum") 
                    ?? Path.Combine(_serverScriptPath, "comum", "Antivirus.exe");

                if (File.Exists(antivirusPath))
                {
                    _logService.Log("Iniciando antivírus personalizado...", "INFO");

                    // Executa de forma assíncrona (não espera finalizar)
                    bool success = ProcessRunner.ExecuteCommand(
                        antivirusPath,
                        "",
                        _osNumber,
                        waitForExit: false
                    );

                    if (success)
                    {
                        _logService.Log("Antivírus personalizado iniciado com sucesso!", "SUCESSO");
                    }

                    return success;
                }
                else
                {
                    _logService.Log("Antivírus personalizado não encontrado.", "AVISO");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao executar antivírus personalizado: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Atualiza as definições do Windows Defender
        /// </summary>
        /// <returns>True se atualizado com sucesso</returns>
        public bool UpdateWindowsDefenderDefinitions()
        {
            _logService.Log("Atualizando definições do Windows Defender...", "INFO");

            try
            {
                string defenderPath = @"C:\Program Files\Windows Defender\MpCmdRun.exe";

                if (File.Exists(defenderPath))
                {
                    bool success = ProcessRunner.ExecuteCommand(
                        defenderPath,
                        "-SignatureUpdate",
                        _osNumber
                    );

                    if (success)
                    {
                        _logService.Log("Definições do Windows Defender atualizadas!", "SUCESSO");
                    }
                    else
                    {
                        _logService.Log("Falha ao atualizar definições.", "ERRO");
                    }

                    return success;
                }
                else
                {
                    _logService.Log("Windows Defender não encontrado.", "AVISO");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao atualizar definições: {ex.Message}", "ERRO");
                return false;
            }
        }
    }
}
