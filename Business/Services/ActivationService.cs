using System;
using System.Configuration;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace CPW.MainInstaller.Business.Services
{
    /// <summary>
    /// Serviço responsável pela ativação do Windows e Office
    /// Camada de Negócio (Business Layer)
    /// </summary>
    public class ActivationService
    {
        private readonly LogService _logService;
        private readonly SystemService _systemService;
        private readonly string _serverScriptPath;
        private readonly string _serverFolderPath;
        private readonly string _serverFerramentasScriptsPath;
        private readonly string _localScriptDir;
        private string _osNumber;

        /// <summary>
        /// Construtor que inicializa as dependências
        /// </summary>
        /// <param name="logService">Serviço de log</param>
        /// <param name="systemService">Serviço de sistema</param>
        public ActivationService(LogService logService, SystemService systemService)
        {
            _logService = logService;
            _systemService = systemService;
            _serverScriptPath = ConfigurationManager.AppSettings["ServerScriptPath"];
            _serverFolderPath = ConfigurationManager.AppSettings["ServerFolderPath"];
            _serverFerramentasScriptsPath = ConfigurationManager.AppSettings["ServerFerramentasScriptsPath"];
            if (string.IsNullOrWhiteSpace(_serverFerramentasScriptsPath) && !string.IsNullOrWhiteSpace(_serverFolderPath))
                _serverFerramentasScriptsPath = Path.Combine(_serverFolderPath, "ferramentas", "Scripts");
            _localScriptDir = ConfigurationManager.AppSettings["ScriptDir"];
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
        /// Ativa o Windows usando scripts do servidor
        /// </summary>
        /// <returns>True se ativado com sucesso</returns>
        public bool ActivateWindows()
        {
            _logService.Log("=== INICIANDO ATIVAÇÃO DO WINDOWS ===", "INFO");

            try
            {
                string activationScriptPath = _systemService.FindFileInProgramas("ActivateWindows.bat", "comum") 
                    ?? Path.Combine(_serverScriptPath, "comum", "ActivateWindows.bat");

                _logService.Log($"Ativar Windows (Servidor): tentando executável \"{activationScriptPath}\" (cmd.exe / script .bat)", "INFO");

                if (File.Exists(activationScriptPath))
                {
                    bool success = ProcessRunner.ExecuteCommand(activationScriptPath, "", _osNumber);

                    if (success)
                    {
                        _logService.Log("Windows ativado com sucesso!", "SUCESSO");
                    }
                    else
                    {
                        _logService.Log($"Ativar Windows (Servidor): FALHA — o processo terminou com erro. Executável tentado: \"{activationScriptPath}\"", "ERRO");
                    }

                    return success;
                }
                else
                {
                    _logService.Log($"Ativar Windows (Servidor): FALHA — ActivateWindows.bat não encontrado. Caminho esperado: \"{activationScriptPath}\"", "ERRO");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao ativar Windows: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Ativa o Microsoft Office usando scripts do servidor
        /// </summary>
        /// <returns>True se ativado com sucesso</returns>
        public bool ActivateOffice()
        {
            _logService.Log("=== INICIANDO ATIVAÇÃO DO OFFICE ===", "INFO");

            try
            {
                string activationScriptPath = _systemService.FindFileInProgramas("ActivateOffice.bat", "comum") 
                    ?? Path.Combine(_serverScriptPath, "comum", "ActivateOffice.bat");

                _logService.Log($"Ativar Office (Servidor): tentando executável \"{activationScriptPath}\" (script .bat)", "INFO");

                if (File.Exists(activationScriptPath))
                {
                    bool success = ProcessRunner.ExecuteCommand(activationScriptPath, "", _osNumber);

                    if (success)
                    {
                        _logService.Log("Office ativado com sucesso!", "SUCESSO");
                    }
                    else
                    {
                        _logService.Log($"Ativar Office (Servidor): FALHA — o processo terminou com erro. Executável tentado: \"{activationScriptPath}\"", "ERRO");
                    }

                    return success;
                }
                else
                {
                    _logService.Log($"Ativar Office (Servidor): FALHA — ActivateOffice.bat não encontrado. Caminho esperado: \"{activationScriptPath}\"", "ERRO");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao ativar Office: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Verifica o status de ativação do Windows
        /// </summary>
        /// <returns>String com o status de ativação</returns>
        public string CheckWindowsActivationStatus()
        {
            _logService.Log("Verificar Status de Ativação: executando cscript.exe //NoLogo slmgr.vbs /xpr", "INFO");

            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = "cscript.exe",
                    Arguments = "//NoLogo \"C:\\Windows\\System32\\slmgr.vbs\" /xpr",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };

                using (Process process = Process.Start(startInfo))
                {
                    string output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit();

                    if (process.ExitCode != 0)
                        _logService.Log($"Verificar Status de Ativação: cscript terminou com código {process.ExitCode}.", "AVISO");
                    _logService.Log($"Status de ativação: {output}", "INFO");
                    return output;
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Verificar Status de Ativação: FALHA — cscript.exe / slmgr.vbs — {ex.Message}", "ERRO");
                return "Erro ao verificar";
            }
        }

        /// <summary>
        /// Abre o menu de opções de ativação para o usuário escolher
        /// </summary>
        /// <param name="activationType">Tipo de ativação (Windows ou Office)</param>
        /// <returns>True se a operação foi realizada</returns>
        public bool ShowActivationOptions(string activationType)
        {
            _logService.Log($"Exibindo opções de ativação para: {activationType}", "INFO");

            // Esta função será chamada pela camada de apresentação
            // que irá mostrar um diálogo para o usuário escolher
            return true;
        }

        /// <summary>
        /// Ativa Windows/Office via script local de ativação em Ferramentas\Scripts.
        /// Lança em janela separada (interativo) para não travar a UI.
        /// </summary>
        public bool ActivateViaLocalToolkit()
        {
            _logService.Log("=== INICIANDO ATIVAÇÃO VIA TOOLKIT LOCAL (interativo) ===", "INFO");

            string batScript = ResolveScriptPath("ativaw10-w11.bat");
            if (!string.IsNullOrEmpty(batScript))
            {
                _logService.Log($"Menu MAS (interativo): a abrir \"{batScript}\" em janela separada.", "INFO");
                if (ProcessRunner.LaunchInteractive(batScript, "", _osNumber, Path.GetDirectoryName(batScript)))
                    return true;
                _logService.Log($"Menu MAS (interativo): FALHA ao iniciar o processo para \"{batScript}\".", "ERRO");
                return false;
            }

            string psScript = ResolveScriptPath("ativacao.ps1");
            if (!string.IsNullOrEmpty(psScript))
            {
                _logService.Log($"Menu MAS (interativo): a abrir powershell.exe -File \"{psScript}\" em janela separada.", "INFO");
                if (ProcessRunner.LaunchInteractive(
                    "powershell.exe",
                    $"-NoProfile -ExecutionPolicy Bypass -File \"{psScript}\"",
                    _osNumber,
                    Path.GetDirectoryName(psScript)))
                    return true;
                _logService.Log($"Menu MAS (interativo): FALHA ao iniciar PowerShell com \"{psScript}\".", "ERRO");
                return false;
            }

            _logService.Log("Menu MAS (interativo): FALHA — nenhum script local (ativaw10-w11.bat ou ativacao.ps1) encontrado nas pastas Scripts/Ferramentas.", "ERRO");
            return false;
        }

        /// <summary>
        /// Ativa Windows Enterprise usando script KMS local.
        /// Lança em janela separada (tem pause no final).
        /// </summary>
        public bool ActivateWindowsEnterpriseKmsLocal()
        {
            _logService.Log("=== INICIANDO ATIVAÇÃO WINDOWS ENTERPRISE (KMS LOCAL) ===", "INFO");

            string kmsScript = ResolveScriptPath("activateW10 Enterprise com servidor de ativação local.bat");
            if (string.IsNullOrEmpty(kmsScript))
            {
                _logService.Log("KMS Local: FALHA — script \"activateW10 Enterprise com servidor de ativação local.bat\" não encontrado.", "ERRO");
                return false;
            }

            _logService.Log($"KMS Local: a abrir interativo \"{kmsScript}\".", "INFO");
            if (!ProcessRunner.LaunchInteractive(kmsScript, "", _osNumber, Path.GetDirectoryName(kmsScript)))
            {
                _logService.Log($"KMS Local: FALHA ao iniciar processo para \"{kmsScript}\".", "ERRO");
                return false;
            }
            return true;
        }

        /// <summary>
        /// Ativa Windows via HWID (Microsoft Activation Scripts - opção 1).
        /// Execução automática, sem menu interativo.
        /// </summary>
        public bool ActivateWindowsHWID()
        {
            _logService.Log("=== ATIVAÇÃO WINDOWS HWID (automática) ===", "INFO");
            string psCmd = "& ([ScriptBlock]::Create((irm https://get.activated.win))) /HWID";
            return RunMasCommand(psCmd, "HWID - Ativar Windows (automático)", "/HWID");
        }

        /// <summary>
        /// Ativa Office via Ohook (Microsoft Activation Scripts - opção 2).
        /// </summary>
        public bool ActivateOfficeOhook()
        {
            _logService.Log("=== ATIVAÇÃO OFFICE OHOOK (automática) ===", "INFO");
            string psCmd = "& ([ScriptBlock]::Create((irm https://get.activated.win))) /Ohook";
            return RunMasCommand(psCmd, "Ohook - Ativar Office (automático)", "/Ohook");
        }

        /// <summary>
        /// Ativa Windows e Office via Online KMS (Microsoft Activation Scripts - opção 4).
        /// </summary>
        public bool ActivateOnlineKMS()
        {
            _logService.Log("=== ATIVAÇÃO ONLINE KMS - WINDOWS E OFFICE (automática) ===", "INFO");
            string psCmd = "& ([ScriptBlock]::Create((irm https://get.activated.win))) /K-WindowsOffice";
            return RunMasCommand(psCmd, "Online KMS - Windows + Office (automático)", "/K-WindowsOffice");
        }

        /// <summary>
        /// Ativa via TSforge - Windows, Office e ESU (opção 3).
        /// </summary>
        public bool ActivateTSforge()
        {
            _logService.Log("=== ATIVAÇÃO TSFORGE (automática) ===", "INFO");
            string psCmd = "& ([ScriptBlock]::Create((irm https://get.activated.win))) /Z-WindowsESUOffice";
            return RunMasCommand(psCmd, "TSforge - Windows + Office + ESU (automático)", "/Z-WindowsESUOffice");
        }

        private bool RunMasCommand(string powershellCommand, string operationLabel, string masSwitchHint)
        {
            string args = $"-NoProfile -ExecutionPolicy Bypass -Command '{powershellCommand}'";
            _logService.Log($"{operationLabel}: executável powershell.exe — MAS remoto get.activated.win (opção {masSwitchHint}). Saída detalhada: {_osNumber}_InstallLog.txt", "INFO");
            try
            {
                bool ok = ProcessRunner.ExecuteCommand(
                    "powershell.exe",
                    args,
                    _osNumber,
                    waitForExit: true);
                if (!ok)
                    _logService.Log($"{operationLabel}: FALHA — powershell.exe terminou com código de erro ou falha ao iniciar. Comando: powershell.exe (script MAS inline).", "ERRO");
                return ok;
            }
            catch (Exception ex)
            {
                _logService.Log($"{operationLabel}: exceção ao executar powershell.exe (MAS) — {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Descobre o host de licenciamento/KMS via script local.
        /// </summary>
        public string DiscoverKmsHost()
        {
            _logService.Log("Descobrir Host de Licenciamento: procurando script .bat local...", "INFO");

            string scriptPath = ResolveScriptPath("Descobre Host de licenciamento.bat");
            if (string.IsNullOrEmpty(scriptPath))
            {
                _logService.Log("Descobrir Host KMS: FALHA — \"Descobre Host de licenciamento.bat\" não encontrado.", "ERRO");
                return "Script não encontrado.";
            }

            _logService.Log($"Descobrir Host KMS: executando \"{scriptPath}\"", "INFO");
            return ExecuteCommandWithOutput(scriptPath, "");
        }

        /// <summary>
        /// Recupera chave do Windows a partir de script local.
        /// </summary>
        public string GetWindowsProductKey()
        {
            _logService.Log("Recuperando chave do Windows...", "INFO");

            string psScript = ResolveScriptPath("Recupera_Chave_Windows.ps1");
            if (string.IsNullOrEmpty(psScript))
            {
                psScript = ResolveScriptPath("WindowsKey.ps1");
            }

            if (string.IsNullOrEmpty(psScript))
            {
                _logService.Log("Recuperar Chave do Windows: FALHA — Recupera_Chave_Windows.ps1 / WindowsKey.ps1 não encontrado.", "ERRO");
                return "Script não encontrado.";
            }

            _logService.Log($"Recuperar Chave do Windows: executando powershell.exe -File \"{psScript}\"", "INFO");
            return ExecuteCommandWithOutput(
                "powershell.exe",
                $"-ExecutionPolicy Bypass -File \"{psScript}\"");
        }

        private string ExecuteCommandWithOutput(string command, string arguments)
        {
            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = command,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process process = Process.Start(startInfo))
                {
                    string output = process.StandardOutput.ReadToEnd();
                    string error = process.StandardError.ReadToEnd();
                    process.WaitForExit();

                    if (process.ExitCode != 0)
                        _logService.Log($"Comando falhou (código {process.ExitCode}): \"{command}\" {arguments}", "ERRO");

                    string combined = string.IsNullOrWhiteSpace(output) ? error : output;
                    if (string.IsNullOrWhiteSpace(combined))
                    {
                        combined = process.ExitCode == 0
                            ? "Comando executado sem saída textual."
                            : "Comando executado sem saída textual e com erro.";
                    }

                    _logService.Log($"Saída do comando '{Path.GetFileName(command)}': {combined}", "INFO");
                    return combined.Trim();
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao executar \"{command}\" {arguments}: {ex.Message}", "ERRO");
                return $"Erro: {ex.Message}";
            }
        }

        private string ResolveScriptPath(string scriptName)
        {
            List<string> checkedPaths = new List<string>();
            foreach (string scriptsDir in GetScriptDirectories())
            {
                foreach (string variant in GetScriptFileNameVariants(scriptName))
                {
                    string candidate = Path.Combine(scriptsDir, variant);
                    checkedPaths.Add(candidate);
                    if (File.Exists(candidate))
                    {
                        _logService.Log($"Script localizado: {candidate}", "INFO");
                        return candidate;
                    }
                }
            }

            _logService.Log(
                $"Script não encontrado ({scriptName}). Caminhos verificados: {string.Join(" | ", checkedPaths)}",
                "AVISO");
            return null;
        }

        /// <summary>
        /// Aceita ativaw10-w11.bat ou ficheiro sem extensão (ativaw10-w11) como no servidor.
        /// </summary>
        private static IEnumerable<string> GetScriptFileNameVariants(string scriptName)
        {
            yield return scriptName;
            if (scriptName.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            {
                string noExt = Path.GetFileNameWithoutExtension(scriptName);
                if (!string.IsNullOrEmpty(noExt) && !string.Equals(noExt, scriptName, StringComparison.OrdinalIgnoreCase))
                    yield return noExt;
            }
        }

        private IEnumerable<string> GetScriptDirectories()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string currentDir = Environment.CurrentDirectory;
            HashSet<string> unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string dir in GetNetworkAndStandardScriptRoots())
            {
                if (string.IsNullOrWhiteSpace(dir))
                    continue;
                string full = NormalizePath(dir);
                if (!string.IsNullOrEmpty(full) && unique.Add(full))
                    yield return full;
            }

            foreach (string dir in new[]
            {
                Path.Combine(_localScriptDir ?? string.Empty, "Scripts"),
                _localScriptDir ?? string.Empty,
                Path.Combine(Path.GetDirectoryName(_localScriptDir ?? string.Empty) ?? string.Empty, "Scripts"),
                Path.Combine(baseDir, "Scripts"),
                Path.Combine(Environment.CurrentDirectory, "Ferramentas", "Scripts")
            })
            {
                if (string.IsNullOrWhiteSpace(dir))
                    continue;

                string full = NormalizePath(dir);
                if (!string.IsNullOrEmpty(full) && unique.Add(full))
                    yield return full;
            }

            foreach (string root in EnumerateParentDirectories(baseDir, 8))
            {
                string toolsScripts = Path.Combine(root, "Ferramentas", "Scripts");
                string plainScripts = Path.Combine(root, "Scripts");

                string normalizedTools = NormalizePath(toolsScripts);
                if (!string.IsNullOrEmpty(normalizedTools) && unique.Add(normalizedTools))
                    yield return normalizedTools;

                string normalizedPlain = NormalizePath(plainScripts);
                if (!string.IsNullOrEmpty(normalizedPlain) && unique.Add(normalizedPlain))
                    yield return normalizedPlain;
            }

            foreach (string root in EnumerateParentDirectories(currentDir, 8))
            {
                string toolsScripts = Path.Combine(root, "Ferramentas", "Scripts");
                string plainScripts = Path.Combine(root, "Scripts");

                string normalizedTools = NormalizePath(toolsScripts);
                if (!string.IsNullOrEmpty(normalizedTools) && unique.Add(normalizedTools))
                    yield return normalizedTools;

                string normalizedPlain = NormalizePath(plainScripts);
                if (!string.IsNullOrEmpty(normalizedPlain) && unique.Add(normalizedPlain))
                    yield return normalizedPlain;
            }
        }

        /// <summary>
        /// Rede: \\fs.cpw.local\Programas\ferramentas\Scripts (e espelho local opcional).
        /// </summary>
        private IEnumerable<string> GetNetworkAndStandardScriptRoots()
        {
            if (!string.IsNullOrWhiteSpace(_serverFerramentasScriptsPath))
                yield return _serverFerramentasScriptsPath;
            if (!string.IsNullOrWhiteSpace(_serverFolderPath))
                yield return Path.Combine(_serverFolderPath, "ferramentas", "Scripts");
            string siblingFerramentas = TryGetFerramentasScriptsSiblingOfServerScriptPath(_serverScriptPath);
            if (!string.IsNullOrEmpty(siblingFerramentas))
                yield return siblingFerramentas;
            yield return @"C:\Compuword\Ferramentas\Scripts";
        }

        private static string TryGetFerramentasScriptsSiblingOfServerScriptPath(string serverScriptPath)
        {
            if (string.IsNullOrWhiteSpace(serverScriptPath))
                return null;
            try
            {
                string trimmed = serverScriptPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string parent = Path.GetDirectoryName(trimmed);
                return string.IsNullOrEmpty(parent) ? null : Path.Combine(parent, "ferramentas", "Scripts");
            }
            catch
            {
                return null;
            }
        }

        private IEnumerable<string> EnumerateParentDirectories(string startPath, int maxLevels)
        {
            if (string.IsNullOrWhiteSpace(startPath))
                yield break;

            DirectoryInfo dir;
            try
            {
                dir = new DirectoryInfo(startPath);
            }
            catch
            {
                yield break;
            }

            for (int i = 0; i <= maxLevels && dir != null; i++)
            {
                yield return dir.FullName;
                dir = dir.Parent;
            }
        }

        private string NormalizePath(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && path.StartsWith(@"\\", StringComparison.Ordinal))
                    return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return Path.GetFullPath(path);
            }
            catch
            {
                return null;
            }
        }
    }
}
