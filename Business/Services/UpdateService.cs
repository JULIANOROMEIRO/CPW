using System;
using System.Configuration;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
namespace CPW.MainInstaller.Business.Services
{
    /// <summary>
    /// Serviço responsável por atualização e manutenção do Windows
    /// Camada de Negócio (Business Layer)
    /// </summary>
    public class UpdateService
    {
        private readonly LogService _logService;
        private readonly SystemService _systemService;
        private readonly string _serverScriptPath;
        private readonly string _localScriptDir;
        private string _osNumber;

        /// <summary>
        /// Construtor que inicializa as dependências
        /// </summary>
        /// <param name="logService">Serviço de log</param>
        /// <param name="systemService">Serviço de sistema</param>
        public UpdateService(LogService logService, SystemService systemService)
        {
            _logService = logService;
            _systemService = systemService;
            _serverScriptPath = ConfigurationManager.AppSettings["ServerScriptPath"];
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
        /// Atualiza o Windows 7 com pacotes essenciais
        /// </summary>
        /// <returns>True se atualizado com sucesso</returns>
        public bool UpdateWindows7()
        {
            _logService.Log("=== INICIANDO ATUALIZAÇÃO DO WINDOWS 7 ===", "INFO");

            if (!_systemService.IsWindows7())
            {
                _logService.Log("Sistema não é Windows 7. Atualização não necessária.", "AVISO");
                return false;
            }

            try
            {
                string updateScriptPath = _systemService.FindFileInProgramas("UpdateWin7.bat", "comum") 
                    ?? Path.Combine(_serverScriptPath, "comum", "UpdateWin7.bat");

                if (File.Exists(updateScriptPath))
                {
                    _logService.Log("Executando script de atualização do Windows 7...", "INFO");
                    bool success = ProcessRunner.ExecuteCommand(updateScriptPath, "", _osNumber);

                    if (success)
                    {
                        _logService.Log("Windows 7 atualizado com sucesso!", "SUCESSO");
                    }
                    else
                    {
                        _logService.Log("Falha ao atualizar Windows 7.", "ERRO");
                    }

                    return success;
                }
                else
                {
                    _logService.Log("Script de atualização não encontrado.", "AVISO");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao atualizar Windows 7: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Instala o PowerShell 7 no sistema
        /// </summary>
        /// <returns>True se instalado com sucesso</returns>
        public bool InstallPowerShell7()
        {
            _logService.Log("Instalando PowerShell 7...", "INFO");

            try
            {
                string arch = _systemService.GetArchitecture();
                string fileName = $"PowerShell-7.2.0-win-{arch}.msi";

                // 1) Site-first (HTTP) — o arquivo existe em /programas/ferramentas/ conforme listing.
                // Tenta URL direta e depois busca inteligente por nome semelhante/versão.
                string psInstallerPath = null;
                try
                {
                    var dl = new DownloadService(_logService);
                    string user = (ConfigurationManager.AppSettings["SoftwaresCompuword_User"] ?? "").Trim();
                    string pass = (ConfigurationManager.AppSettings["SoftwaresCompuword_Password"] ?? "").Trim();

                    string localBase = (ConfigurationManager.AppSettings["SoftwaresCompuword_LocalUrl"] ?? "").Trim();
                    string baseBase = (ConfigurationManager.AppSettings["SoftwaresCompuword_BaseUrl"] ?? "").Trim();
                    string serverAddress = (ConfigurationManager.AppSettings["ServerAddress"] ?? "").Trim();
                    localBase = DownloadService.NormalizeLocalProgramasHttpUrl(localBase, serverAddress);

                    // ordem: local (rede) -> externo
                    foreach (string programasBase in new[] { localBase, baseBase }.Where(s => !string.IsNullOrWhiteSpace(s)))
                    {
                        string b = programasBase.TrimEnd('/');
                        // URLs diretas prováveis
                        foreach (string rel in new[]
                                 {
                                     "ferramentas/" + fileName,
                                     "Ferramentas/" + fileName,
                                     "ferramentas/" + fileName.Replace(".msi", "-win-x64.msi"),
                                     "ferramentas/" + fileName.Replace(".msi", "-win-x86.msi")
                                 })
                        {
                            string url = b + "/" + rel;
                            if (!dl.IsUrlAccessible(url, user, pass))
                                continue;

                            string tempRoot = (ConfigurationManager.AppSettings["TempDir"] ?? "").Trim();
                            if (string.IsNullOrWhiteSpace(tempRoot)) tempRoot = Path.Combine(Path.GetTempPath(), "Compuword");
                            Directory.CreateDirectory(tempRoot);
                            string dest = Path.Combine(tempRoot, fileName);
                            _logService.Log($"Site Compuword: baixando PowerShell 7: {url}", "INFO");
                            if (dl.DownloadFile(url, dest, null, user, pass, null) && File.Exists(dest))
                            {
                                psInstallerPath = dest;
                                break;
                            }
                        }
                        if (!string.IsNullOrEmpty(psInstallerPath)) break;

                        // Busca inteligente por nome (zip/msi/exe; versão mais nova) dentro do site.
                        string foundUrl = dl.ResolveCompuwordUrlByFileName(b, fileName, user, pass, maxDepth: 6);
                        if (!string.IsNullOrWhiteSpace(foundUrl))
                        {
                            string tempRoot = (ConfigurationManager.AppSettings["TempDir"] ?? "").Trim();
                            if (string.IsNullOrWhiteSpace(tempRoot)) tempRoot = Path.Combine(Path.GetTempPath(), "Compuword");
                            Directory.CreateDirectory(tempRoot);
                            string dest = Path.Combine(tempRoot, Path.GetFileName(foundUrl));
                            _logService.Log($"Site Compuword: baixando PowerShell 7 (busca no site): {foundUrl}", "INFO");
                            if (dl.DownloadFile(foundUrl, dest, null, user, pass, null) && File.Exists(dest))
                            {
                                psInstallerPath = dest;
                                break;
                            }
                        }
                    }
                }
                catch (Exception exSite)
                {
                    _logService.Log($"Site Compuword: falha ao resolver/baixar PowerShell 7 — {exSite.Message}", "AVISO");
                }

                // 2) Fallback UNC (servidor)
                if (string.IsNullOrEmpty(psInstallerPath))
                {
                    psInstallerPath =
                        _systemService.FindFileInProgramas(fileName, arch, "ferramentas", "Ferramentas", "tools", "comum")
                        ?? Path.Combine(_serverScriptPath, arch, fileName);
                }

                if (File.Exists(psInstallerPath))
                {
                    bool success = ProcessRunner.ExecuteCommand(
                        "msiexec.exe",
                        $"/i \"{psInstallerPath}\" /qn /norestart",
                        _osNumber
                    );

                    if (success)
                    {
                        _logService.Log("PowerShell 7 instalado com sucesso!", "SUCESSO");
                    }
                    else
                    {
                        _logService.Log("Falha ao instalar PowerShell 7.", "ERRO");
                    }

                    return success;
                }
                else
                {
                    _logService.Log($"Instalador do PowerShell 7 não encontrado. Esperado: {fileName}", "AVISO");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao instalar PowerShell 7: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Executa o Windows Update
        /// </summary>
        /// <returns>True se executado com sucesso</returns>
        public bool RunWindowsUpdate()
        {
            _logService.Log("Iniciando Windows Update...", "INFO");

            try
            {
                // Usa o UsoClient para iniciar o Windows Update (Windows 10+)
                if (_systemService.IsWindows10OrNewer())
                {
                    bool success = ProcessRunner.ExecuteCommand(
                        "UsoClient.exe",
                        "StartScan",
                        _osNumber
                    );

                    if (success)
                    {
                        _logService.Log("Windows Update iniciado com sucesso!", "SUCESSO");
                    }

                    return success;
                }
                else
                {
                    _logService.Log("Windows Update automático não disponível para esta versão.", "AVISO");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao iniciar Windows Update: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Executa script de reparo para erro Windows Update 0x800700d.
        /// </summary>
        public bool RepairWindowsUpdate()
        {
            _logService.Log("=== REPARO WINDOWS UPDATE (0x800700d) ===", "INFO");
            return ExecuteLocalScript("Reparo0x800700d.cmd");
        }

        /// <summary>
        /// Aponta o cliente para servidor WSUS corporativo via script.
        /// </summary>
        public bool ConfigureWsusServer()
        {
            _logService.Log("=== CONFIGURANDO WSUS CORPORATIVO ===", "INFO");
            return ExecuteLocalScript("wsus_aponta_servidor.bat");
        }

        /// <summary>
        /// Limpa temporários e caches.
        /// </summary>
        public bool RunTempCleanup()
        {
            _logService.Log("=== EXECUTANDO LIMPEZA DE TEMPORÁRIOS ===", "INFO");
            return RunIntegratedTempCleanup();
        }

        /// <summary>
        /// Limpeza completa de ambiente (script legado).
        /// </summary>
        public bool RunDeepCleanup()
        {
            _logService.Log("=== EXECUTANDO LIMPEZA COMPLETA ===", "INFO");
            return RunIntegratedDeepCleanup();
        }

        private bool RunIntegratedDeepCleanup()
        {
            bool hadCriticalError = false;
            int actions = 0;

            try
            {
                _logService.Log("Executando limpeza integrada (sem script externo)...", "INFO");

                // Limpeza de dados do IE/WinINET.
                foreach (string clearCode in new[] { "8", "2", "16", "32" })
                {
                    ProcessRunner.ExecuteCommand("RunDll32.exe", $"InetCpl.cpl,ClearMyTracksByProcess {clearCode}", _osNumber);
                    actions++;
                }

                // Limpeza de temporários essenciais.
                TryResetDirectory(Path.GetTempPath(), "TEMP do usuário");
                TryResetDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"), "TEMP do Windows");
                TryDeleteDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Temp"), "LocalLow\\Temp");
                actions += 3;

                // Finaliza processos listados no script (best effort).
                string[] processNames = new[]
                {
                    "ProtectService","UPDATE~1","bobrowser","SaveSenseLive","sport_competitor_helper_service",
                    "SmartWebHelper","PicexaSvc","protectwindowsmanager","UninstallManager","Uninstall",
                    "autoupdate","bo1","ccj01","execute","hr","hr511","hrtp","scad","scex","scud","sd",
                    "ntsvc","cmdl","netservice","dcl","dclr","dclr64","uninst","CmdShell","loader32",
                    "loader64","updater","EZ Software Updater","Kikblaster","NavRight","Service8119",
                    "Service8609","ExtTag","gamesdesktop_widget","predm","Oefyr","Besboahn","Conjimaani",
                    "csrcc","dr_inst","epirlyseuwo","epirlyseuwo64","GahapyGavfa","Itogpu","nfregdrv32",
                    "Oefyr64","prc","rmvall","wrapper","browser","LaunchBrowser","LaunchBrowser_ie",
                    "LaunchBrowser_sb","shortcut","GoogleCrashHandler","GoogleCrashHandler64","GoogleUpdate",
                    "GoogleUpdateBroker","GoogleUpdateComRegisterShell64","GoogleUpdateOnDemand","GoogleUpdateSetup",
                    "GoogleUpdateWebPlugin","Yeaplayermd","wsasvc","CrashReport","CrashUL","InstallHelper",
                    "Report","ScreenShotServ","ScreenSnapshot","PhotoViewer","crossbrowse","utility","utils",
                    "prompt","SoftConfigTest","TomorrowGames","SSFK","SFKEX64","SFKEX"
                };
                foreach (string processName in processNames.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    TryKillProcess(processName);
                    actions++;
                }

                // Remoção de pastas alvo (best effort).
                string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

                string[] directoriesToDelete =
                {
                    Path.Combine(programData, "windowsmangerprotect"),
                    Path.Combine(programData, "Ask"),
                    Path.Combine(programData, "IePluginService"),
                    Path.Combine(programData, "IePluginServices"),
                    Path.Combine(programData, "SaveSenseLive"),
                    Path.Combine(programData, "IHProtectUpDate"),
                    Path.Combine(programData, "BonanzaDealsLive"),
                    Path.Combine(programData, "Baidu Security"),
                    Path.Combine(programData, "baidu"),
                    Path.Combine(programData, "Babylon"),
                    Path.Combine(programData, "ExtTag"),
                    Path.Combine(programData, "Kikblaster"),
                    Path.Combine(programData, "NavRight"),
                    Path.Combine(programData, "Service8119"),
                    Path.Combine(programData, "Service8609"),
                    Path.Combine(programData, "Browser"),
                    Path.Combine(programData, "TomorrowGames"),

                    Path.Combine(programFiles, "AnyProtectEx"),
                    Path.Combine(programFiles, "Xtab"),
                    Path.Combine(programFiles, "ver3BlockAndSurf"),
                    Path.Combine(programFiles, "Baidu Security"),
                    Path.Combine(programFiles, "CrossBrowse-1.4V14.04"),
                    Path.Combine(programFiles, "globalUpdate"),
                    Path.Combine(programFiles, "Max Computer Cleaner"),
                    Path.Combine(programFiles, "SaveSenseLive"),
                    Path.Combine(programFiles, "Sport Competitor"),
                    Path.Combine(programFiles, "Picexa"),
                    Path.Combine(programFiles, "PC Faster"),
                    Path.Combine(programFiles, "MiuiTab"),
                    Path.Combine(programFiles, "BonanzaDeals"),
                    Path.Combine(programFiles, "BonanzaDealsLive"),
                    Path.Combine(programFiles, "DealPly"),
                    Path.Combine(programFiles, "IminentToolbar"),
                    Path.Combine(programFiles, "suptab"),
                    Path.Combine(programFiles, "SearchProtect661350"),
                    Path.Combine(programFiles, "predm"),
                    Path.Combine(programFiles, "Optimizer Pro"),
                    Path.Combine(programFiles, "EZ Software Updater"),
                    Path.Combine(programFiles, "SavingsBull"),
                    Path.Combine(programFiles, "GUPlayer"),
                    Path.Combine(programFiles, "DailyPCClean"),
                    Path.Combine(programFiles, "speed browser"),
                    Path.Combine(programFiles, "Yeaplayer"),
                    Path.Combine(programFiles, "ScreenSnapshotTool"),
                    Path.Combine(programFiles, "Crossbrowse"),
                    Path.Combine(programFiles, "GoHD"),
                    Path.Combine(programFiles, "SFK"),

                    Path.Combine(programFilesX86, "AnyProtectEx"),
                    Path.Combine(programFilesX86, "Xtab"),
                    Path.Combine(programFilesX86, "ver3BlockAndSurf"),
                    Path.Combine(programFilesX86, "Baidu Security"),
                    Path.Combine(programFilesX86, "CrossBrowse-1.4V14.04"),
                    Path.Combine(programFilesX86, "globalUpdate"),
                    Path.Combine(programFilesX86, "Max Computer Cleaner"),
                    Path.Combine(programFilesX86, "SaveSenseLive"),
                    Path.Combine(programFilesX86, "Sport Competitor"),
                    Path.Combine(programFilesX86, "Picexa"),
                    Path.Combine(programFilesX86, "PC Faster"),
                    Path.Combine(programFilesX86, "MiuiTab"),
                    Path.Combine(programFilesX86, "BonanzaDeals"),
                    Path.Combine(programFilesX86, "BonanzaDealsLive"),
                    Path.Combine(programFilesX86, "DealPly"),
                    Path.Combine(programFilesX86, "IminentToolbar"),
                    Path.Combine(programFilesX86, "suptab"),
                    Path.Combine(programFilesX86, "SearchProtect661350"),
                    Path.Combine(programFilesX86, "predm"),
                    Path.Combine(programFilesX86, "Optimizer Pro"),
                    Path.Combine(programFilesX86, "EZ Software Updater"),
                    Path.Combine(programFilesX86, "SavingsBull"),
                    Path.Combine(programFilesX86, "GUPlayer"),

                    Path.Combine(appData, "DealPly"),
                    Path.Combine(appData, "DSite"),
                    Path.Combine(appData, "BoBrowser"),
                    Path.Combine(appData, "webssearches"),
                    Path.Combine(appData, "AnyProtectEx"),
                    Path.Combine(appData, "Baidu Security"),
                    Path.Combine(appData, "Baidu"),
                    Path.Combine(appData, "Systweak"),
                    Path.Combine(appData, "ntsvc"),
                    Path.Combine(appData, "Picexa Viewer"),
                    Path.Combine(appData, "NetService"),

                    Path.Combine(localAppData, "SmartWeb"),
                    Path.Combine(localAppData, "BoBrowser"),
                    Path.Combine(localAppData, "globalUpdate"),
                    Path.Combine(localAppData, "Birds365"),
                    Path.Combine(localAppData, "EmieBrowserModeList"),
                    Path.Combine(localAppData, "EmieSiteList"),
                    Path.Combine(localAppData, "EmieUserList"),
                    Path.Combine(localAppData, "Google", "Chrome", "User Data", "Default", "Cache")
                };

                foreach (string dir in directoriesToDelete.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    TryDeleteDirectory(dir, dir);
                    actions++;
                }

                _logService.Log($"Limpeza integrada finalizada. Ações processadas: {actions}.", "SUCESSO");
            }
            catch (Exception ex)
            {
                hadCriticalError = true;
                _logService.Log($"Falha crítica durante limpeza integrada: {ex.Message}", "ERRO");
            }

            return !hadCriticalError;
        }

        private bool RunIntegratedTempCleanup()
        {
            try
            {
                _logService.Log("Executando limpeza de temporários integrada (sem script externo)...", "INFO");

                // Limpeza de tracks de navegação legado (IE/WinINET).
                foreach (string clearCode in new[] { "8", "2", "16", "32" })
                {
                    ProcessRunner.ExecuteCommand("RunDll32.exe", $"InetCpl.cpl,ClearMyTracksByProcess {clearCode}", _osNumber);
                }

                // Pastas temporárias do usuário e do Windows.
                TryResetDirectory(Path.GetTempPath(), "TEMP do usuário");
                TryResetDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"), "TEMP do Windows");
                TryDeleteDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Temp"), "LocalLow\\Temp");

                _logService.Log("Limpeza de temporários concluída com sucesso.", "SUCESSO");
                return true;
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha na limpeza de temporários integrada: {ex.Message}", "ERRO");
                return false;
            }
        }

        private void TryKillProcess(string processName)
        {
            if (string.IsNullOrWhiteSpace(processName))
                return;

            try
            {
                foreach (Process process in Process.GetProcessesByName(processName))
                {
                    try
                    {
                        process.Kill();
                        _logService.Log($"Processo finalizado: {process.ProcessName}", "INFO");
                    }
                    catch
                    {
                        _logService.Log($"Não foi possível finalizar o processo: {process.ProcessName}", "AVISO");
                    }
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha ao consultar processo '{processName}': {ex.Message}", "AVISO");
            }
        }

        private void TryDeleteDirectory(string directoryPath, string label)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
                    return;

                Directory.Delete(directoryPath, true);
                _logService.Log($"Pasta removida: {label}", "INFO");
            }
            catch (Exception ex)
            {
                _logService.Log($"Não foi possível remover pasta '{label}': {ex.Message}", "AVISO");
            }
        }

        private void TryResetDirectory(string directoryPath, string label)
        {
            try
            {
                if (Directory.Exists(directoryPath))
                {
                    foreach (string file in Directory.GetFiles(directoryPath))
                    {
                        try { File.Delete(file); } catch { }
                    }

                    foreach (string sub in Directory.GetDirectories(directoryPath))
                    {
                        try { Directory.Delete(sub, true); } catch { }
                    }
                }
                else
                {
                    Directory.CreateDirectory(directoryPath);
                }

                _logService.Log($"Limpeza aplicada em: {label}", "INFO");
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha ao limpar '{label}': {ex.Message}", "AVISO");
            }
        }

        private bool ExecuteLocalScript(string scriptName)
        {
            string scriptPath = ResolveScriptPath(scriptName);
            if (string.IsNullOrEmpty(scriptPath))
            {
                _logService.Log($"Script não encontrado: {scriptName}", "ERRO");
                return false;
            }

            return ProcessRunner.ExecuteCommand(scriptPath, "", _osNumber);
        }

        private string ResolveScriptPath(string scriptName)
        {
            List<string> checkedPaths = new List<string>();
            foreach (string scriptsDir in GetScriptDirectories())
            {
                string candidate = Path.Combine(scriptsDir, scriptName);
                checkedPaths.Add(candidate);
                if (File.Exists(candidate))
                {
                    _logService.Log($"Script localizado: {candidate}", "INFO");
                    return candidate;
                }
            }

            _logService.Log(
                $"Script não encontrado ({scriptName}). Caminhos verificados: {string.Join(" | ", checkedPaths)}",
                "AVISO");
            return null;
        }

        private IEnumerable<string> GetScriptDirectories()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string currentDir = Environment.CurrentDirectory;
            HashSet<string> unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                return Path.GetFullPath(path);
            }
            catch
            {
                return null;
            }
        }
    }
}
