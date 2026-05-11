using System;
using System.Configuration;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;
using System.Net.NetworkInformation;

namespace CPW.MainInstaller.Business.Services
{
    /// <summary>
    /// Enumeração dos tipos de instalação disponíveis
    /// </summary>
    public enum InstallationType
    {
        /// <summary>Programas padrões para uso geral</summary>
        Standard,
        
        /// <summary>Programas para desenvolvedores</summary>
        Developer,
        
        /// <summary>Programas para contabilidade</summary>
        Accounting
    }

    /// <summary>
    /// Serviço responsável pela lógica de instalação de aplicativos
    /// Camada de Negócio (Business Layer)
    /// </summary>
    public class InstallationService
    {
        private readonly string _serverScriptPath;
        private readonly string _serverFolderPath;
        private readonly string _serverFerramentasScriptsPath;
        private readonly string _localScriptDir;
        private readonly LogService _logService;
        private readonly SystemService _systemService;
        private readonly DownloadService _downloadService;
        private string _osNumber;
        private const string OemRegistryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation";
        private const string OemManufacturer = "Compuword Soluções";
        private const string OemSupportUrl = "https://www.compuword.com.br";
        private const string OemSupportPhone = "11 94003-6763";
        private const string OemSupportEmail = "contato@compuword.com.br";

        private class OemApplyResult
        {
            public bool Success { get; set; }
            public bool AlreadyConfigured { get; set; }
            public bool RegistryUpdated { get; set; }
            public bool LogoDefined { get; set; }
            public bool LocalLogWritten { get; set; }
            public bool NetworkLogWritten { get; set; }
            public string Message { get; set; }
            public string ActiveOsNumber { get; set; }
        }

        /// <summary>
        /// Construtor que inicializa os caminhos e dependências
        /// </summary>
        /// <param name="logService">Serviço de log</param>
        /// <param name="systemService">Serviço de sistema</param>
        /// <param name="downloadService">Download HTTP (site/pasta programas) para arte OEM opcional</param>
        public InstallationService(LogService logService, SystemService systemService, DownloadService downloadService = null)
        {
            _serverScriptPath = ConfigurationManager.AppSettings["ServerScriptPath"];
            _serverFolderPath = ConfigurationManager.AppSettings["ServerFolderPath"];
            _serverFerramentasScriptsPath = ConfigurationManager.AppSettings["ServerFerramentasScriptsPath"];
            if (string.IsNullOrWhiteSpace(_serverFerramentasScriptsPath) && !string.IsNullOrWhiteSpace(_serverFolderPath))
                _serverFerramentasScriptsPath = Path.Combine(_serverFolderPath, "ferramentas", "Scripts");
            _localScriptDir = ConfigurationManager.AppSettings["ScriptDir"];
            _logService = logService;
            _systemService = systemService;
            _downloadService = downloadService;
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
        /// Registra no log principal e em SoftwareInstalled_{OS}.txt cada produto concluído com código de saída 0.
        /// </summary>
        private void LogInstalledProduct(string displayName)
        {
            if (string.IsNullOrEmpty(_osNumber)) return;
            _logService.Log($"Instalado com sucesso: {displayName}", "SUCESSO");
            try
            {
                string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
                Directory.CreateDirectory(logDir);
                string path = Path.Combine(logDir, $"SoftwareInstalled_{_osNumber}.txt");
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{displayName}{Environment.NewLine}", Encoding.UTF8);
            }
            catch { }
        }

        private bool LogIfOk(bool success, string displayName)
        {
            if (success) LogInstalledProduct(displayName);
            return success;
        }

        private static string FileExistsHint(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "caminho vazio";
            try { return File.Exists(path) ? "ficheiro existe" : "ficheiro não encontrado"; }
            catch { return "não foi possível verificar"; }
        }

        private void LogExecutableInstallAttempt(string productLabel, string exePath, string arguments)
        {
            _logService.Log($"{productLabel}: executável \"{exePath}\" ({FileExistsHint(exePath)}) — argumentos: {arguments}", "INFO");
        }

        private void LogMsiexecInstallAttempt(string productLabel, string msiPath, string msiexecTailArgs)
        {
            _logService.Log($"{productLabel}: msiexec.exe /i \"{msiPath}\" {msiexecTailArgs} — MSI ({FileExistsHint(msiPath)})", "INFO");
        }

        private bool UseSoftwaresCompuwordFirst()
        {
            try
            {
                string raw = (ConfigurationManager.AppSettings["UseSoftwaresCompuwordFirst"] ?? "true").Trim();
                return raw.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
            catch { return true; }
        }

        private (string baseUrl, string localUrl, string user, string pass) GetSoftwaresCompuwordConfig()
        {
            string baseUrl = (ConfigurationManager.AppSettings["SoftwaresCompuword_BaseUrl"] ?? "").Trim();
            string localUrl = (ConfigurationManager.AppSettings["SoftwaresCompuword_LocalUrl"] ?? "").Trim();
            string user = (ConfigurationManager.AppSettings["SoftwaresCompuword_User"] ?? "").Trim();
            string pass = (ConfigurationManager.AppSettings["SoftwaresCompuword_Password"] ?? "").Trim();
            return (baseUrl, localUrl, user, pass);
        }

        private IEnumerable<string> EnumerateProgramasHttpBasesSiteFirst()
        {
            var cfg = GetSoftwaresCompuwordConfig();
            // Pedido: tentar primeiro o site externo "softwares.compuword.com.br/programas", depois fallback.
            if (!string.IsNullOrWhiteSpace(cfg.baseUrl))
                yield return cfg.baseUrl.TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(cfg.localUrl))
                yield return cfg.localUrl.TrimEnd('/');
        }

        private IEnumerable<string> EnumerateCandidateRelativePaths(string relativePathUnderProgramas)
        {
            string rel = (relativePathUnderProgramas ?? "").Trim().TrimStart('\\', '/');
            if (string.IsNullOrWhiteSpace(rel))
                yield break;

            // tenta variações comuns de pasta (case) — o listing mostra "SCRIPT/" no site
            yield return rel;
            yield return rel.Replace("script/", "SCRIPT/").Replace("script\\", "SCRIPT\\");
            yield return rel.Replace("script/", "Script/").Replace("script\\", "Script\\");
        }

        private string GetProgramasCacheDir()
        {
            string toolsDir = (ConfigurationManager.AppSettings["ToolsDir"] ?? @"C:\Compuword\Tools").Trim();
            if (string.IsNullOrWhiteSpace(toolsDir))
                toolsDir = Path.Combine(Path.GetTempPath(), "CompuwordTools");
            return Path.Combine(toolsDir, "Cache", "programas");
        }

        /// <summary>
        /// Resolve um executável sob /programas primeiro via HTTP (softwares.compuword...), depois via caminhos locais/UNC.
        /// Retorna um caminho local executável (cache) se baixou; caso contrário retorna o fallback se existir.
        /// </summary>
        private string ResolveProgramasExecutableSiteFirst(string relativePathUnderProgramas, string fallbackPath)
        {
            string rel = (relativePathUnderProgramas ?? "").Trim().TrimStart('\\', '/');
            string fallback = (fallbackPath ?? "").Trim();

            // Se já existe localmente/UNC, ok.
            if (!string.IsNullOrEmpty(fallback) && File.Exists(fallback))
                return fallback;

            if (!UseSoftwaresCompuwordFirst())
                return fallback;

            if (_downloadService == null)
                return fallback;

            if (string.IsNullOrWhiteSpace(rel))
                return fallback;

            var cfg = GetSoftwaresCompuwordConfig();
            string cacheRoot = GetProgramasCacheDir();

            foreach (string relCandidate in EnumerateCandidateRelativePaths(rel))
            {
                string destPath;
                try
                {
                    destPath = Path.Combine(cacheRoot, relCandidate.Replace('/', Path.DirectorySeparatorChar));
                }
                catch
                {
                    destPath = Path.Combine(cacheRoot, Path.GetFileName(relCandidate));
                }

                // Reaproveita cache se já foi baixado.
                if (File.Exists(destPath))
                {
                    _logService.Log($"Site Compuword: usando cache local do instalador: {destPath}", "INFO");
                    return destPath;
                }

                foreach (string baseUrl in EnumerateProgramasHttpBasesSiteFirst())
                {
                    string url = baseUrl.TrimEnd('/') + "/" + relCandidate.Replace("\\", "/");
                    try
                    {
                        if (!_downloadService.IsUrlAccessible(url, cfg.user, cfg.pass))
                            continue;

                        _logService.Log($"Site Compuword: baixando instalador: {url}", "INFO");
                        bool ok = _downloadService.DownloadFile(url, destPath, null, cfg.user, cfg.pass, null);
                        if (ok && File.Exists(destPath))
                            return destPath;
                    }
                    catch (Exception ex)
                    {
                        _logService.Log($"Site Compuword: falha ao baixar {url} — {ex.Message}", "AVISO");
                    }
                }
            }

            // Se não achou por caminho direto, varre o site inteiro pelo nome do arquivo.
            try
            {
                string fileName = Path.GetFileName(rel);
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    foreach (string baseUrl in EnumerateProgramasHttpBasesSiteFirst())
                    {
                        string foundUrl = _downloadService.ResolveCompuwordUrlByFileName(baseUrl, fileName, cfg.user, cfg.pass, maxDepth: 6);
                        if (string.IsNullOrWhiteSpace(foundUrl))
                            continue;

                        string destPath = Path.Combine(cacheRoot, fileName);
                        if (File.Exists(destPath))
                            return destPath;

                        _logService.Log($"Site Compuword: baixando instalador (busca no site): {foundUrl}", "INFO");
                        bool ok = _downloadService.DownloadFile(foundUrl, destPath, null, cfg.user, cfg.pass, null);
                        if (ok && File.Exists(destPath))
                            return destPath;
                    }
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Site Compuword: falha ao buscar no site por nome do arquivo — {ex.Message}", "AVISO");
            }

            return fallback;
        }

        /// <summary>
        /// Executa a instalação de acordo com o tipo selecionado
        /// </summary>
        /// <param name="type">Tipo de instalação</param>
        /// <returns>True se a instalação foi bem-sucedida</returns>
        public bool ExecuteInstallation(InstallationType type)
        {
            _logService.Log($"=== INICIANDO INSTALAÇÃO (pacote completo, não seletivo): {type} ===", "INFO");

            bool success = false;

            switch (type)
            {
                case InstallationType.Standard:
                    success = InstallStandardApps();
                    break;

                case InstallationType.Developer:
                    success = InstallDeveloperApps();
                    break;

                case InstallationType.Accounting:
                    success = InstallAccountingApps();
                    break;
            }

            if (success)
            {
                _logService.Log($"=== INSTALAÇÃO {type} CONCLUÍDA COM SUCESSO ===", "SUCESSO");
            }
            else
            {
                _logService.Log($"=== INSTALAÇÃO {type} CONCLUÍDA COM ERROS ===", "ERRO");
            }

            return success;
        }

        public bool ExecuteSelectiveInstallation(InstallationType type, IEnumerable<string> selectedKeys)
        {
            var selected = selectedKeys?
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(k => k.Trim().ToLowerInvariant())
                .Distinct()
                .ToList() ?? new List<string>();

            if (selected.Count == 0)
            {
                _logService.Log($"Nenhum item selecionado para instalação {type}.", "AVISO");
                return false;
            }

            _logService.Log($"=== INICIANDO INSTALAÇÃO SELETIVA: {type} ===", "INFO");
            _logService.Log($"Pacote selecionado — itens ({selected.Count}): {string.Join(", ", selected)}", "INFO");
            bool allSuccess = true;
            string commonPath = Path.Combine(_serverScriptPath, "comum");
            string archPath = Path.Combine(_serverScriptPath, _systemService.GetArchitecture());

            foreach (string key in selected)
            {
                bool currentSuccess = true;
                using (LogService.ILogSection sec = _logService.BeginSection($"Instalação seletiva: {type} / {key}"))
                {

                    switch (type)
                    {
                        case InstallationType.Standard:
                            currentSuccess = InstallStandardItemByKey(key, commonPath, archPath);
                            break;
                        case InstallationType.Developer:
                            currentSuccess = InstallDeveloperItemByKey(key, archPath);
                            break;
                        case InstallationType.Accounting:
                            currentSuccess = InstallAccountingItemByKey(key, commonPath);
                            break;
                    }

                    // marca resultado da seção
                    sec.Success = currentSuccess;
                }

                allSuccess &= currentSuccess;
            }

            _logService.Log(allSuccess
                ? $"Instalação seletiva {type} concluída com sucesso."
                : $"Instalação seletiva {type} concluída com falhas.",
                allSuccess ? "SUCESSO" : "ERRO");

            return allSuccess;
        }

        /// <summary>
        /// Instala os aplicativos padrões
        /// </summary>
        /// <returns>True se todos instalaram com sucesso</returns>
        private bool InstallStandardApps()
        {
            _logService.Log("Instalando aplicativos padrões...", "INFO");

            string commonPath = Path.Combine(_serverScriptPath, "comum");
            string archPath = Path.Combine(_serverScriptPath, _systemService.GetArchitecture());
            string arch = _systemService.GetArchitecture();

            bool allSuccess = true;

            // WinRAR
            _logService.Log("Instalando WinRAR...", "INFO");
            string winrarFallback = _systemService.FindFileInProgramas($"winrar-{arch}.exe", arch) ?? Path.Combine(archPath, $"winrar-{arch}.exe");
            string winrarPath = ResolveProgramasExecutableSiteFirst($"ferramentas/winrar-{arch}.exe", winrarFallback);
            if (ProcessRunner.ExecuteCommand(winrarPath, "/S", _osNumber)) LogInstalledProduct("WinRAR");
            else allSuccess = false;

            // Adobe Acrobat Reader
            _logService.Log("Instalando Adobe Acrobat Reader...", "INFO");
            string acrobatFallback = _systemService.FindFileInProgramas("AcroRdrDC1900820071_pt_BR.exe", "comum") ?? Path.Combine(commonPath, "AcroRdrDC1900820071_pt_BR.exe");
            string acrobatPath = ResolveProgramasExecutableSiteFirst("ferramentas/AcroRdrDC1900820071_pt_BR.exe", acrobatFallback);
            if (ProcessRunner.ExecuteCommand(acrobatPath, "/sALL /msi EULA_ACCEPT=YES", _osNumber)) LogInstalledProduct("Adobe Acrobat Reader");
            else allSuccess = false;

            // PowerShell 7
            _logService.Log("Instalando PowerShell 7...", "INFO");
            string psMsiFallback = _systemService.FindFileInProgramas($"PowerShell-7.2.0-win-{arch}.msi", arch) ?? Path.Combine(archPath, $"PowerShell-7.2.0-win-{arch}.msi");
            string psMsi = ResolveProgramasExecutableSiteFirst($"ferramentas/PowerShell-7.2.0-win-{arch}.msi", psMsiFallback);
            if (ProcessRunner.ExecuteCommand("msiexec.exe", $"/i \"{psMsi}\" /qn /norestart", _osNumber)) LogInstalledProduct("PowerShell 7");
            else allSuccess = false;

            // Google Chrome
            _logService.Log("Instalando Google Chrome...", "INFO");
            string chromeMsiFallback = _systemService.FindFileInProgramas($"ChromeSetup{arch}.msi", arch) ?? Path.Combine(archPath, $"ChromeSetup{arch}.msi");
            string chromeMsi = ResolveProgramasExecutableSiteFirst($"ferramentas/ChromeSetup{arch}.msi", chromeMsiFallback);
            if (ProcessRunner.ExecuteCommand("msiexec.exe", $"/i \"{chromeMsi}\" /qn /norestart", _osNumber)) LogInstalledProduct("Google Chrome");
            else allSuccess = false;

            // Microsoft Edge
            _logService.Log("Instalando Microsoft Edge...", "INFO");
            string edgeFallback = _systemService.FindFileInProgramas("MicrosoftEdgeSetup.exe", "comum") ?? Path.Combine(commonPath, "MicrosoftEdgeSetup.exe");
            string edgePath = ResolveProgramasExecutableSiteFirst("ferramentas/MicrosoftEdgeSetup.exe", edgeFallback);
            if (ProcessRunner.ExecuteCommand(edgePath, "/silent /install", _osNumber)) LogInstalledProduct("Microsoft Edge");
            else allSuccess = false;

            // Firefox (vários nomes de ficheiro no servidor)
            _logService.Log("Instalando Mozilla Firefox...", "INFO");
            string firefoxFallback = _systemService.FindFirefoxInstallerInProgramas(commonPath);
            string firefoxPath = ResolveProgramasExecutableSiteFirst("Firefox.exe", firefoxFallback);
            if (string.IsNullOrEmpty(firefoxPath))
            {
                _logService.Log("Firefox: instalador não encontrado em \\\\servidor\\...\\script\\comum nem Programas\\comum. Coloque Firefox Installer.exe, FirefoxInstaller.exe, Firefox Setup.exe ou um Firefox*.exe.", "ERRO");
                allSuccess = false;
            }
            else
            {
                _logService.Log($"Firefox: executando ficheiro \"{firefoxPath}\" (argumentos: -ms)", "INFO");
                if (ProcessRunner.ExecuteCommand(firefoxPath, "-ms", _osNumber)) LogInstalledProduct("Mozilla Firefox");
                else allSuccess = false;
            }

            // Visual C++ Runtime 110
            _logService.Log("Instalando Visual C++ Runtime 110...", "INFO");
            string vcpp110Fallback = _systemService.FindFileInProgramas("vc_uwpdesktop.110.exe", "comum") ?? Path.Combine(commonPath, "vc_uwpdesktop.110.exe");
            string vcpp110Path = ResolveProgramasExecutableSiteFirst(@"script/comum/vc_uwpdesktop.110.exe", vcpp110Fallback);
            if (ProcessRunner.ExecuteCommand(vcpp110Path, "/install /passive /norestart", _osNumber)) LogInstalledProduct("Visual C++ UWP Desktop Runtime 110");
            else allSuccess = false;

            // Visual C++ Runtime 120
            _logService.Log("Instalando Visual C++ Runtime 120...", "INFO");
            string vcpp120Fallback = _systemService.FindFileInProgramas("vc_uwpdesktop.120.exe", "comum") ?? Path.Combine(commonPath, "vc_uwpdesktop.120.exe");
            string vcpp120Path = ResolveProgramasExecutableSiteFirst(@"script/comum/vc_uwpdesktop.120.exe", vcpp120Fallback);
            if (ProcessRunner.ExecuteCommand(vcpp120Path, "/install /passive /norestart", _osNumber)) LogInstalledProduct("Visual C++ UWP Desktop Runtime 120");
            else allSuccess = false;

            // AnyDesk
            _logService.Log("Instalando AnyDesk...", "INFO");
            string anydeskFallback = _systemService.FindFileInProgramas("AnyDesk.exe", "comum") ?? Path.Combine(commonPath, "AnyDesk.exe");
            string anydeskPath = ResolveProgramasExecutableSiteFirst("ferramentas/AnyDesk.exe", anydeskFallback);
            if (ProcessRunner.ExecuteCommand(anydeskPath, "--install \"C:\\Program Files (x86)\\AnyDesk\" --start-with-win --create-desktop-icon", _osNumber)) LogInstalledProduct("AnyDesk");
            else allSuccess = false;

            // Copiar chave do WinRAR
            CopyWinRARKey(commonPath);

            _logService.Log("Instalação de aplicativos padrões finalizada.", "INFO");
            return allSuccess;
        }

        private bool InstallStandardItemByKey(string key, string commonPath, string archPath)
        {
            string arch = _systemService.GetArchitecture();
            switch (key)
            {
                case "winrar":
                    _logService.Log("Instalando WinRAR...", "INFO");
                    string winrarFallback = _systemService.FindFileInProgramas($"winrar-{arch}.exe", arch) ?? Path.Combine(archPath, $"winrar-{arch}.exe");
                    string winrarPath = ResolveProgramasExecutableSiteFirst($"ferramentas/winrar-{arch}.exe", winrarFallback);
                    bool winrarOk = ProcessRunner.ExecuteCommand(winrarPath, "/S", _osNumber);
                    if (winrarOk) { CopyWinRARKey(commonPath); LogInstalledProduct("WinRAR"); }
                    return winrarOk;

                case "acrobat":
                    _logService.Log("Instalando Adobe Acrobat Reader...", "INFO");
                    string acrobatFallback = _systemService.FindFileInProgramas("AcroRdrDC1900820071_pt_BR.exe", "comum") ?? Path.Combine(commonPath, "AcroRdrDC1900820071_pt_BR.exe");
                    string acrobatPath = ResolveProgramasExecutableSiteFirst("ferramentas/AcroRdrDC1900820071_pt_BR.exe", acrobatFallback);
                    return LogIfOk(ProcessRunner.ExecuteCommand(acrobatPath, "/sALL /msi EULA_ACCEPT=YES", _osNumber), "Adobe Acrobat Reader");

                case "powershell7":
                    _logService.Log("Instalando PowerShell 7...", "INFO");
                    string psMsiFallback = _systemService.FindFileInProgramas($"PowerShell-7.2.0-win-{arch}.msi", arch) ?? Path.Combine(archPath, $"PowerShell-7.2.0-win-{arch}.msi");
                    string psMsi = ResolveProgramasExecutableSiteFirst($"ferramentas/PowerShell-7.2.0-win-{arch}.msi", psMsiFallback);
                    return LogIfOk(ProcessRunner.ExecuteCommand("msiexec.exe", $"/i \"{psMsi}\" /qn /norestart", _osNumber), "PowerShell 7");

                case "chrome":
                    _logService.Log("Instalando Google Chrome...", "INFO");
                    string chromeMsiFallback = _systemService.FindFileInProgramas($"ChromeSetup{arch}.msi", arch) ?? Path.Combine(archPath, $"ChromeSetup{arch}.msi");
                    string chromeMsi = ResolveProgramasExecutableSiteFirst($"ferramentas/ChromeSetup{arch}.msi", chromeMsiFallback);
                    return LogIfOk(ProcessRunner.ExecuteCommand("msiexec.exe", $"/i \"{chromeMsi}\" /qn /norestart", _osNumber), "Google Chrome");

                case "edge":
                    _logService.Log("Instalando Microsoft Edge...", "INFO");
                    string edgeFallback = _systemService.FindFileInProgramas("MicrosoftEdgeSetup.exe", "comum") ?? Path.Combine(commonPath, "MicrosoftEdgeSetup.exe");
                    string edgePath = ResolveProgramasExecutableSiteFirst("ferramentas/MicrosoftEdgeSetup.exe", edgeFallback);
                    return LogIfOk(ProcessRunner.ExecuteCommand(edgePath, "/silent /install", _osNumber), "Microsoft Edge");

                case "firefox":
                    _logService.Log("Instalando Mozilla Firefox...", "INFO");
                    string firefoxFallbackSel = _systemService.FindFirefoxInstallerInProgramas(commonPath);
                    string firefoxPathSel = ResolveProgramasExecutableSiteFirst("Firefox.exe", firefoxFallbackSel);
                    if (string.IsNullOrEmpty(firefoxPathSel))
                    {
                        _logService.Log("Firefox: instalador não encontrado. Esperado em script\\comum ou Programas\\comum: Firefox Installer.exe, FirefoxInstaller.exe, Firefox Setup.exe ou Firefox*.exe", "ERRO");
                        return false;
                    }
                    _logService.Log($"Firefox: executando ficheiro \"{firefoxPathSel}\" (argumentos: -ms)", "INFO");
                    return LogIfOk(ProcessRunner.ExecuteCommand(firefoxPathSel, "-ms", _osNumber), "Mozilla Firefox");

                case "vcpp110":
                    _logService.Log("Instalando Visual C++ Runtime 110...", "INFO");
                    string vcpp110Fallback = _systemService.FindFileInProgramas("vc_uwpdesktop.110.exe", "comum") ?? Path.Combine(commonPath, "vc_uwpdesktop.110.exe");
                    string vcpp110Path = ResolveProgramasExecutableSiteFirst(@"script/comum/vc_uwpdesktop.110.exe", vcpp110Fallback);
                    return LogIfOk(ProcessRunner.ExecuteCommand(vcpp110Path, "/install /passive /norestart", _osNumber), "Visual C++ UWP Desktop Runtime 110");

                case "vcpp120":
                    _logService.Log("Instalando Visual C++ Runtime 120...", "INFO");
                    string vcpp120Fallback = _systemService.FindFileInProgramas("vc_uwpdesktop.120.exe", "comum") ?? Path.Combine(commonPath, "vc_uwpdesktop.120.exe");
                    string vcpp120Path = ResolveProgramasExecutableSiteFirst(@"script/comum/vc_uwpdesktop.120.exe", vcpp120Fallback);
                    return LogIfOk(ProcessRunner.ExecuteCommand(vcpp120Path, "/install /passive /norestart", _osNumber), "Visual C++ UWP Desktop Runtime 120");

                case "anydesk":
                    _logService.Log("Instalando AnyDesk...", "INFO");
                    string anydeskFallback = _systemService.FindFileInProgramas("AnyDesk.exe", "comum") ?? Path.Combine(commonPath, "AnyDesk.exe");
                    string anydeskPath = ResolveProgramasExecutableSiteFirst("ferramentas/AnyDesk.exe", anydeskFallback);
                    return LogIfOk(ProcessRunner.ExecuteCommand(anydeskPath, "--install \"C:\\Program Files (x86)\\AnyDesk\" --start-with-win --create-desktop-icon", _osNumber), "AnyDesk");
            }

            _logService.Log($"Item padrão desconhecido ignorado: {key}", "AVISO");
            return false;
        }

        /// <summary>
        /// Instala os aplicativos para desenvolvedores
        /// </summary>
        /// <returns>True se todos instalaram com sucesso</returns>
        private bool InstallDeveloperApps()
        {
            _logService.Log("Instalando aplicativos para desenvolvedores...", "INFO");

            string commonPath = Path.Combine(_serverScriptPath, "comum");
            string archPath = Path.Combine(_serverScriptPath, _systemService.GetArchitecture());
            string arch = _systemService.GetArchitecture();

            bool allSuccess = true;

            // Git
            _logService.Log("Instalando Git...", "INFO");
            string gitFallback = _systemService.FindFileInProgramas("Git-Setup.exe", arch) ?? Path.Combine(archPath, "Git-Setup.exe");
            string gitPath = ResolveProgramasExecutableSiteFirst("ferramentas/Git-Setup.exe", gitFallback);
            LogExecutableInstallAttempt("Git", gitPath, "/VERYSILENT /NORESTART");
            if (ProcessRunner.ExecuteCommand(gitPath, "/VERYSILENT /NORESTART", _osNumber)) LogInstalledProduct("Git");
            else allSuccess = false;

            // Visual Studio Code
            _logService.Log("Instalando Visual Studio Code...", "INFO");
            string vscodeFallback = _systemService.FindFileInProgramas("VSCodeSetup.exe", arch) ?? Path.Combine(archPath, "VSCodeSetup.exe");
            string vscodePath = ResolveProgramasExecutableSiteFirst("ferramentas/VSCodeSetup.exe", vscodeFallback);
            LogExecutableInstallAttempt("Visual Studio Code", vscodePath, "/VERYSILENT /NORESTART /MERGETASKS=!runcode");
            if (ProcessRunner.ExecuteCommand(vscodePath, "/VERYSILENT /NORESTART /MERGETASKS=!runcode", _osNumber)) LogInstalledProduct("Visual Studio Code");
            else allSuccess = false;

            // Node.js
            _logService.Log("Instalando Node.js...", "INFO");
            string nodeMsiFallback = _systemService.FindFileInProgramas("node.msi", arch) ?? Path.Combine(archPath, "node.msi");
            string nodeMsi = ResolveProgramasExecutableSiteFirst("ferramentas/node.msi", nodeMsiFallback);
            LogMsiexecInstallAttempt("Node.js", nodeMsi, "/qn /norestart");
            if (ProcessRunner.ExecuteCommand("msiexec.exe", $"/i \"{nodeMsi}\" /qn /norestart", _osNumber)) LogInstalledProduct("Node.js");
            else allSuccess = false;

            // Python
            _logService.Log("Instalando Python...", "INFO");
            string pythonFallback = _systemService.FindFileInProgramas("python-installer.exe", arch) ?? Path.Combine(archPath, "python-installer.exe");
            string pythonPath = ResolveProgramasExecutableSiteFirst("ferramentas/python-installer.exe", pythonFallback);
            LogExecutableInstallAttempt("Python", pythonPath, "/quiet InstallAllUsers=1 PrependPath=1");
            if (ProcessRunner.ExecuteCommand(pythonPath, "/quiet InstallAllUsers=1 PrependPath=1", _osNumber)) LogInstalledProduct("Python");
            else allSuccess = false;

            _logService.Log("Instalação de aplicativos para desenvolvedores finalizada.", "INFO");
            return allSuccess;
        }

        private bool InstallDeveloperItemByKey(string key, string archPath)
        {
            string arch = _systemService.GetArchitecture();
            switch (key)
            {
                case "git":
                    _logService.Log("Instalando Git...", "INFO");
                    string gitFallback = _systemService.FindFileInProgramas("Git-Setup.exe", arch) ?? Path.Combine(archPath, "Git-Setup.exe");
                    string gitPath = ResolveProgramasExecutableSiteFirst("ferramentas/Git-Setup.exe", gitFallback);
                    LogExecutableInstallAttempt("Git", gitPath, "/VERYSILENT /NORESTART");
                    return LogIfOk(ProcessRunner.ExecuteCommand(gitPath, "/VERYSILENT /NORESTART", _osNumber), "Git");

                case "vscode":
                    _logService.Log("Instalando Visual Studio Code...", "INFO");
                    string vscodeFallback = _systemService.FindFileInProgramas("VSCodeSetup.exe", arch) ?? Path.Combine(archPath, "VSCodeSetup.exe");
                    string vscodePath = ResolveProgramasExecutableSiteFirst("ferramentas/VSCodeSetup.exe", vscodeFallback);
                    LogExecutableInstallAttempt("Visual Studio Code", vscodePath, "/VERYSILENT /NORESTART /MERGETASKS=!runcode");
                    return LogIfOk(ProcessRunner.ExecuteCommand(vscodePath, "/VERYSILENT /NORESTART /MERGETASKS=!runcode", _osNumber), "Visual Studio Code");

                case "nodejs":
                    _logService.Log("Instalando Node.js...", "INFO");
                    string nodeMsiFallback = _systemService.FindFileInProgramas("node.msi", arch) ?? Path.Combine(archPath, "node.msi");
                    string nodeMsi = ResolveProgramasExecutableSiteFirst("ferramentas/node.msi", nodeMsiFallback);
                    LogMsiexecInstallAttempt("Node.js", nodeMsi, "/qn /norestart");
                    return LogIfOk(ProcessRunner.ExecuteCommand("msiexec.exe", $"/i \"{nodeMsi}\" /qn /norestart", _osNumber), "Node.js");

                case "python":
                    _logService.Log("Instalando Python...", "INFO");
                    string pythonFallback = _systemService.FindFileInProgramas("python-installer.exe", arch) ?? Path.Combine(archPath, "python-installer.exe");
                    string pythonPath = ResolveProgramasExecutableSiteFirst("ferramentas/python-installer.exe", pythonFallback);
                    LogExecutableInstallAttempt("Python", pythonPath, "/quiet InstallAllUsers=1 PrependPath=1");
                    return LogIfOk(ProcessRunner.ExecuteCommand(pythonPath, "/quiet InstallAllUsers=1 PrependPath=1", _osNumber), "Python");
            }

            _logService.Log($"Item de desenvolvedor desconhecido ignorado: {key}", "AVISO");
            return false;
        }

        /// <summary>
        /// Instala os aplicativos de contabilidade
        /// </summary>
        /// <returns>True se todos instalaram com sucesso</returns>
        private bool InstallAccountingApps()
        {
            _logService.Log("Instalando aplicativos de contabilidade...", "INFO");

            string commonPath = Path.Combine(_serverScriptPath, "comum");
            string archPath = Path.Combine(_serverScriptPath, _systemService.GetArchitecture());

            bool allSuccess = true;

            // Sistema contábil específico (exemplo)
            _logService.Log("Instalando Sistema Contábil...", "INFO");
            string sistemaFallback = _systemService.FindFileInProgramas("SistemaContabil-Setup.exe", "comum") ?? Path.Combine(commonPath, "SistemaContabil-Setup.exe");
            string sistemaPath = ResolveProgramasExecutableSiteFirst("ferramentas/SistemaContabil-Setup.exe", sistemaFallback);
            if (ProcessRunner.ExecuteCommand(sistemaPath, "/S", _osNumber)) LogInstalledProduct("Sistema Contábil");
            else allSuccess = false;

            // Certificado digital (exemplo)
            _logService.Log("Instalando drivers de certificado digital...", "INFO");
            string certFallback = _systemService.FindFileInProgramas("CertificadoDigital-Setup.exe", "comum") ?? Path.Combine(commonPath, "CertificadoDigital-Setup.exe");
            string certPath = ResolveProgramasExecutableSiteFirst("ferramentas/CertificadoDigital-Setup.exe", certFallback);
            if (ProcessRunner.ExecuteCommand(certPath, "/silent", _osNumber)) LogInstalledProduct("Certificado digital (drivers)");
            else allSuccess = false;

            _logService.Log("Instalação de aplicativos de contabilidade finalizada.", "INFO");
            return allSuccess;
        }

        private bool InstallAccountingItemByKey(string key, string commonPath)
        {
            switch (key)
            {
                case "sistema_contabil":
                    _logService.Log("Instalando Sistema Contábil...", "INFO");
                    string sistemaFallback = _systemService.FindFileInProgramas("SistemaContabil-Setup.exe", "comum") ?? Path.Combine(commonPath, "SistemaContabil-Setup.exe");
                    string sistemaPath = ResolveProgramasExecutableSiteFirst("ferramentas/SistemaContabil-Setup.exe", sistemaFallback);
                    return LogIfOk(ProcessRunner.ExecuteCommand(sistemaPath, "/S", _osNumber), "Sistema Contábil");

                case "certificado_digital":
                    _logService.Log("Instalando drivers de certificado digital...", "INFO");
                    string certFallback = _systemService.FindFileInProgramas("CertificadoDigital-Setup.exe", "comum") ?? Path.Combine(commonPath, "CertificadoDigital-Setup.exe");
                    string certPath = ResolveProgramasExecutableSiteFirst("ferramentas/CertificadoDigital-Setup.exe", certFallback);
                    return LogIfOk(ProcessRunner.ExecuteCommand(certPath, "/silent", _osNumber), "Certificado digital (drivers)");
            }

            _logService.Log($"Item de contabilidade desconhecido ignorado: {key}", "AVISO");
            return false;
        }

        /// <summary>
        /// Copia a chave de registro do WinRAR
        /// </summary>
        /// <param name="commonPath">Caminho da pasta comum</param>
        private void CopyWinRARKey(string commonPath)
        {
            string winrarKeySource = _systemService.FindFileInProgramas("rarreg.key", "comum") ?? Path.Combine(commonPath, "rarreg.key");
            string winrarKeyDest = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "WinRAR",
                "rarreg.key");

            if (File.Exists(winrarKeySource))
            {
                try
                {
                    File.Copy(winrarKeySource, winrarKeyDest, true);
                    _logService.Log("Chave de registro do WinRAR copiada com sucesso.", "SUCESSO");
                }
                catch (Exception ex)
                {
                    _logService.Log($"Falha ao copiar rarreg.key: {ex.Message}", "ERRO");
                }
            }
            else
            {
                _logService.Log("Arquivo rarreg.key não encontrado.", "AVISO");
            }
        }

        /// <summary>
        /// Configura OEM e papel de parede
        /// </summary>
        /// <returns>True se configurado com sucesso</returns>
        public bool ConfigureOEMAndWallpaper()
        {
            _logService.Log("Configurando OEM e Wallpaper...", "INFO");
            EnsureLocalArtAssets();

            OemApplyResult oemResult = ConfigureOemInformationFromApplication();
            bool allSuccess = oemResult.Success;
            _logService.Log(
                $"Resumo OEM nativo => Success:{oemResult.Success}, " +
                $"AlreadyConfigured:{oemResult.AlreadyConfigured}, RegistryUpdated:{oemResult.RegistryUpdated}, " +
                $"LogoDefined:{oemResult.LogoDefined}, LocalLog:{oemResult.LocalLogWritten}, " +
                $"NetworkLog:{oemResult.NetworkLogWritten}, OS:{oemResult.ActiveOsNumber}.",
                oemResult.Success ? "INFO" : "AVISO");

            bool wallpaperSuccess = ConfigureWallpaperFromApplication();
            if (!wallpaperSuccess)
            {
                allSuccess = false;
            }

            // Legado opcional (desligado por padrão) para ambientes que ainda dependem de scripts antigos.
            if (ShouldRunLegacyOemScripts())
            {
                _logService.Log("Modo legado de script OEM/Wallpaper habilitado. Executando scripts adicionais...", "AVISO");

                // OEM legado (não-interativo normalmente)
                string oemScriptPath = ResolveScriptPath("OEMSetup.ps1") ?? ResolveScriptPath("OEMSetup.bat");
                if (!string.IsNullOrEmpty(oemScriptPath))
                {
                    bool oemSuccess = oemScriptPath.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                        ? ProcessRunner.ExecuteCommand("powershell.exe", $"-ExecutionPolicy Bypass -File \"{oemScriptPath}\"", _osNumber)
                        : ProcessRunner.ExecuteCommand(oemScriptPath, "", _osNumber);

                    if (!oemSuccess)
                        allSuccess = false;
                }
                else
                {
                    _logService.Log("Script OEMSetup.ps1/.bat não encontrado no modo legado.", "AVISO");
                }
            }

            _logService.Log("Configuração de OEM e Wallpaper finalizada.", "INFO");
            return allSuccess;
        }

        /// <summary>
        /// Configura wallpaper/slideshow no registro de forma nativa (rápida e sem travar Explorer).
        /// </summary>
        private bool ConfigureWallpaperFromApplication()
        {
            try
            {
                string artDir = ResolveWallpaperArtDirectory();
                if (string.IsNullOrEmpty(artDir))
                {
                    _logService.Log(
                        "Pasta de arte não encontrada (ou sem imagens) para wallpaper: C:\\Compuword\\Art ou C:\\Compuword\\Arts.",
                        "ERRO");
                    return false;
                }

                using (RegistryKey wallpapers = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers"))
                using (RegistryKey desktop = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
                {
                    if (wallpapers == null || desktop == null)
                    {
                        _logService.Log("Não foi possível abrir chaves de registro para configurar wallpaper.", "ERRO");
                        return false;
                    }

                    wallpapers.SetValue("SlideshowDirectoryPath", artDir, RegistryValueKind.String);
                    wallpapers.SetValue("SlideshowEnabled", 1, RegistryValueKind.DWord);
                    wallpapers.SetValue("Shuffle", 1, RegistryValueKind.DWord);
                    wallpapers.SetValue("Interval", 1800000, RegistryValueKind.DWord);

                    desktop.SetValue("WallpaperStyle", "6", RegistryValueKind.String);
                    desktop.SetValue("TileWallpaper", "0", RegistryValueKind.String);
                }

                _logService.Log("Wallpaper/slideshow configurado de forma nativa (sem reiniciar Explorer).", "SUCESSO");
                return true;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao configurar wallpaper nativamente: {ex.Message}", "ERRO");
                return false;
            }
        }

        private string ResolveWallpaperArtDirectory()
        {
            foreach (string candidate in new[]
            {
                @"C:\Compuword\Art",
                @"C:\Compuword\Arts"
            })
            {
                if (DirectoryHasAnyImage(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        private void EnsureLocalArtAssets()
        {
            try
            {
                string targetArtDir = @"C:\Compuword\Art";
                Directory.CreateDirectory(targetArtDir);
                _logService.Log("Pré-check de arte local iniciado para OEM/Wallpaper.", "INFO");

                if (DirectoryHasAnyImage(targetArtDir))
                {
                    _logService.Log("Arte local já disponível em C:\\Compuword\\Art. Cópia não necessária.", "INFO");
                    return;
                }

                List<string> checkedPaths;
                string sourceDir = ResolveArtSourceDirectoryForCopy(out checkedPaths);
                if (!string.IsNullOrEmpty(sourceDir))
                {
                    int copied = CopyImagesRecursively(sourceDir, targetArtDir);
                    if (copied > 0)
                    {
                        _logService.Log($"Imagens copiadas para C:\\Compuword\\Art a partir de {sourceDir}. Total: {copied}.", "SUCESSO");
                    }
                    else
                    {
                        _logService.Log($"Origem de arte encontrada ({sourceDir}), mas sem imagens válidas para copiar.", "AVISO");
                    }
                }

                if (!DirectoryHasAnyImage(targetArtDir))
                    TryDownloadArtFromSoftwaresCompuwordHttp(targetArtDir, checkedPaths);

                if (!DirectoryHasAnyImage(targetArtDir))
                {
                    _logService.Log(
                        $"Nenhuma origem de arte encontrada para C:\\Compuword\\Art (pastas locais e HTTP programas). Caminhos verificados: {string.Join(" | ", checkedPaths)}",
                        "AVISO");
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha ao garantir arte local em C:\\Compuword\\Art: {ex.Message}", "AVISO");
            }
        }

        /// <summary>
        /// Fallback HTTP: mesmas bases que SoftwaresCompuword_LocalUrl / SoftwaresCompuword_BaseUrl (Basic auth).
        /// Pasta relativa configurável (ex.: art) com zip conhecido ou listagem de imagens.
        /// </summary>
        private void TryDownloadArtFromSoftwaresCompuwordHttp(string targetArtDir, List<string> checkedPaths)
        {
            if (_downloadService == null)
                return;
            string flag = ConfigurationManager.AppSettings["SoftwaresCompuword_OemArtHttp"] ?? "true";
            if (string.Equals(flag, "false", StringComparison.OrdinalIgnoreCase))
                return;

            string user = (ConfigurationManager.AppSettings["SoftwaresCompuword_User"] ?? "").Trim();
            string pwd = (ConfigurationManager.AppSettings["SoftwaresCompuword_Password"] ?? "").Trim();
            string artPath = (ConfigurationManager.AppSettings["SoftwaresCompuword_OemArtPath"] ?? "art").Trim();

            string localRaw = ConfigurationManager.AppSettings["SoftwaresCompuword_LocalUrl"];
            string serverAddr = ConfigurationManager.AppSettings["ServerAddress"];
            string local = DownloadService.NormalizeLocalProgramasHttpUrl(localRaw, serverAddr);
            string external = (ConfigurationManager.AppSettings["SoftwaresCompuword_BaseUrl"] ?? "").Trim();

            bool preferLocal = string.Equals(
                ConfigurationManager.AppSettings["UseSoftwaresCompuwordFirst"] ?? "true",
                "true",
                StringComparison.OrdinalIgnoreCase);

            var bases = new List<string>();
            if (preferLocal)
            {
                if (!string.IsNullOrWhiteSpace(local)) bases.Add(local.Trim().TrimEnd('/'));
                if (!string.IsNullOrWhiteSpace(external)) bases.Add(external.Trim().TrimEnd('/'));
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(external)) bases.Add(external.Trim().TrimEnd('/'));
                if (!string.IsNullOrWhiteSpace(local)) bases.Add(local.Trim().TrimEnd('/'));
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string progBase in bases)
            {
                if (string.IsNullOrWhiteSpace(progBase) || !seen.Add(progBase))
                    continue;
                string httpFolder = progBase.TrimEnd('/') + "/" + artPath.Trim().Trim('/') + "/";
                checkedPaths?.Add(httpFolder + "(HTTP: zip ou listagem)");
                _logService.Log($"Arte OEM: tentando download HTTP em {httpFolder}", "INFO");
                int n = _downloadService.TryDownloadOemArtFromProgramasBase(progBase, artPath, targetArtDir, user, pwd, null);
                if (n > 0 && DirectoryHasAnyImage(targetArtDir))
                    return;
            }
        }

        private string ResolveArtSourceDirectoryForCopy(out List<string> checkedPaths)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string currentDir = Environment.CurrentDirectory;
            string scriptRoot = _serverScriptPath ?? string.Empty;
            checkedPaths = new List<string>();

            foreach (string candidate in new[]
            {
                Path.Combine(baseDir, "Compuword", "Arts"),
                Path.Combine(baseDir, "Compuword", "Art"),
                Path.Combine(baseDir, "Arts"),
                Path.Combine(baseDir, "Art"),
                Path.Combine(baseDir, "Ferramentas", "Arts"),
                Path.Combine(baseDir, "Ferramentas", "Art"),
                Path.Combine(currentDir, "Compuword", "Arts"),
                Path.Combine(currentDir, "Compuword", "Art"),
                Path.Combine(currentDir, "Ferramentas", "Arts"),
                Path.Combine(currentDir, "Ferramentas", "Art"),
                Path.Combine(scriptRoot, "Arts"),
                Path.Combine(scriptRoot, "Art"),
                Path.Combine(scriptRoot, "comum", "Arts"),
                Path.Combine(scriptRoot, "comum", "Art")
            })
            {
                checkedPaths.Add(candidate);
                if (DirectoryHasAnyImage(candidate, true))
                {
                    return candidate;
                }
            }

            foreach (string root in EnumerateParentDirectories(baseDir, 8))
            {
                string art = Path.Combine(root, "Ferramentas", "Art");
                string arts = Path.Combine(root, "Ferramentas", "Arts");
                checkedPaths.Add(art);
                checkedPaths.Add(arts);

                if (DirectoryHasAnyImage(art, true))
                    return art;
                if (DirectoryHasAnyImage(arts, true))
                    return arts;
            }

            return null;
        }

        private int CopyImagesRecursively(string sourceDir, string targetDir)
        {
            int copied = 0;
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
                return copied;

            foreach (string sourceFile in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                if (!IsImageFile(sourceFile))
                    continue;

                string fileName = Path.GetFileName(sourceFile);
                string destinationFile = Path.Combine(targetDir, fileName);
                try
                {
                    File.Copy(sourceFile, destinationFile, true);
                    copied++;
                }
                catch
                {
                    // Continua com os demais arquivos.
                }
            }

            return copied;
        }

        private bool ShouldRunLegacyOemScripts()
        {
            string raw = ConfigurationManager.AppSettings["EnableLegacyOemScripts"];
            return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Configura OEMInfo diretamente pelo aplicativo e gera logs locais/rede.
        /// </summary>
        private OemApplyResult ConfigureOemInformationFromApplication()
        {
            OemApplyResult result = new OemApplyResult
            {
                Success = false,
                ActiveOsNumber = ResolveActiveOsNumber()
            };

            try
            {
                string currentManufacturer = ReadOemRegistryValue("Manufacturer");
                if (string.Equals(currentManufacturer, OemManufacturer, StringComparison.OrdinalIgnoreCase))
                {
                    result.AlreadyConfigured = true;
                    result.Success = true;
                    result.Message = "OEM já configurado.";
                    _logService.Log("OEMInfo já configurado. Nenhuma alteração necessária.", "INFO");
                    return result;
                }

                string logoPath = ResolveLogoPath();
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, GetPreferredOemRegistryView()))
                using (RegistryKey key = baseKey.CreateSubKey(OemRegistryPath))
                {
                    if (key == null)
                    {
                        result.Message = "Falha ao abrir/criar chave de registro.";
                        _logService.Log("Não foi possível abrir/criar chave de OEMInformation no registro.", "ERRO");
                        return result;
                    }

                    key.SetValue("Manufacturer", OemManufacturer, RegistryValueKind.String);
                    key.SetValue("SupportURL", OemSupportUrl, RegistryValueKind.String);
                    key.SetValue("SupportPhone", OemSupportPhone, RegistryValueKind.String);
                    key.SetValue("SupportEmail", OemSupportEmail, RegistryValueKind.String);

                    if (!string.IsNullOrEmpty(logoPath))
                    {
                        key.SetValue("Logo", logoPath, RegistryValueKind.String);
                        result.LogoDefined = true;
                    }
                }
                result.RegistryUpdated = true;

                string localLogPath = Path.Combine(ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs", "instalacao.log");
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                string logLine = $"{timestamp} - OEMInfo configurado com sucesso para {result.ActiveOsNumber}";
                AppendLineToFile(localLogPath, logLine);
                result.LocalLogWritten = true;

                result.NetworkLogWritten = TryAppendNetworkLogLine(logLine, result.ActiveOsNumber);

                result.Success = true;
                result.Message = "OEM configurado nativamente com sucesso.";
                _logService.Log("OEMInfo configurado com sucesso via aplicativo.", "SUCESSO");
                return result;
            }
            catch (Exception ex)
            {
                result.Message = ex.Message;
                _logService.Log($"Erro ao configurar OEMInfo via aplicativo: {ex.Message}", "ERRO");
                return result;
            }
        }

        private string ReadOemRegistryValue(string valueName)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, GetPreferredOemRegistryView()))
                using (RegistryKey key = baseKey.OpenSubKey(OemRegistryPath))
                {
                    object value = key?.GetValue(valueName);
                    return value?.ToString();
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao ler valor OEM '{valueName}': {ex.Message}", "AVISO");
                return null;
            }
        }

        private string ResolveLogoPath()
        {
            foreach (string candidate in new[]
            {
                @"C:\Compuword\Art\logo.jpg",
                @"C:\Compuword\Arts\logo.jpg",
                @"C:\Compuword\Scripts\logo.jpg",
                @"C:\Compuword\Art\logo.png",
                @"C:\Compuword\Arts\logo.png",
                @"C:\Compuword\Scripts\logo.png"
            })
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            // Fallback: usa a primeira imagem disponível em Art/Arts para evitar OEM sem logo.
            string fallback = GetFirstImagePath(new[]
            {
                @"C:\Compuword\Arts",
                @"C:\Compuword\Art"
            });
            if (!string.IsNullOrEmpty(fallback))
            {
                return fallback;
            }

            _logService.Log("Logo OEM não encontrado em C:\\Compuword (Art, Arts ou Scripts).", "AVISO");
            return null;
        }

        private RegistryView GetPreferredOemRegistryView()
        {
            return Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
        }

        private bool DirectoryHasAnyImage(string directoryPath, bool recursive = false)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
                return false;

            SearchOption searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            foreach (string filePath in Directory.GetFiles(directoryPath, "*", searchOption))
            {
                if (IsImageFile(filePath))
                    return true;
            }

            return false;
        }

        private string GetFirstImagePath(IEnumerable<string> directories)
        {
            foreach (string directory in directories)
            {
                if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                    continue;

                foreach (string filePath in Directory.GetFiles(directory, "*", SearchOption.TopDirectoryOnly))
                {
                    if (IsImageFile(filePath))
                        return filePath;
                }
            }

            return null;
        }

        private bool IsImageFile(string filePath)
        {
            string ext = Path.GetExtension(filePath)?.ToLowerInvariant();
            switch (ext)
            {
                case ".jpg":
                case ".jpeg":
                case ".png":
                case ".bmp":
                case ".webp":
                    return true;
                default:
                    return false;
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

        private string ResolveActiveOsNumber()
        {
            if (!string.IsNullOrWhiteSpace(_osNumber))
            {
                return _osNumber;
            }

            try
            {
                string osFilePath = ConfigurationManager.AppSettings["OsFilePath"] ?? @"C:\Compuword\os.txt";
                if (!File.Exists(osFilePath))
                {
                    return "SEM_OS";
                }

                string os = File.ReadAllText(osFilePath).Trim();
                return string.IsNullOrWhiteSpace(os) ? "SEM_OS" : os;
            }
            catch
            {
                return "SEM_OS";
            }
        }

        private void AppendLineToFile(string filePath, string line)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.AppendAllText(filePath, line + Environment.NewLine);
        }

        private bool TryAppendNetworkLogLine(string logLine, string osNumber)
        {
            try
            {
                string serverAddress = ConfigurationManager.AppSettings["ServerAddress"] ?? @"\\fs.cpw.local";
                string serverHost = ExtractHostFromServerAddress(serverAddress);

                // Evita travamento em startup quando o servidor está indisponível.
                if (!string.IsNullOrWhiteSpace(serverHost) && !IsHostReachable(serverHost, 1000))
                {
                    _logService.Log($"Servidor de log indisponível no momento ({serverHost}). Sincronização de log em rede pulada.", "AVISO");
                    return false;
                }

                string networkFolder = Path.Combine(serverAddress, "logs", osNumber);
                string networkLogPath = Path.Combine(networkFolder, "instalacao.log");

                Directory.CreateDirectory(networkFolder);
                File.AppendAllText(networkLogPath, logLine + Environment.NewLine);
                _logService.Log($"Linha de log OEM enviada para rede: {networkLogPath}", "INFO");
                return true;
            }
            catch (Exception ex)
            {
                _logService.Log($"Não foi possível copiar log OEM para rede: {ex.Message}", "AVISO");
                return false;
            }
        }

        private string ExtractHostFromServerAddress(string serverAddress)
        {
            if (string.IsNullOrWhiteSpace(serverAddress))
                return null;

            string host = serverAddress.Trim().TrimStart('\\').TrimStart('/');
            int slashIndex = host.IndexOfAny(new[] { '\\', '/' });
            return slashIndex > 0 ? host.Substring(0, slashIndex) : host;
        }

        private bool IsHostReachable(string host, int timeoutMs)
        {
            try
            {
                using (Ping ping = new Ping())
                {
                    PingReply reply = ping.Send(host, timeoutMs);
                    return reply != null && reply.Status == IPStatus.Success;
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Instala aplicativos via scripts Chocolatey (Ferramentas\Scripts).
        /// </summary>
        public bool InstallViaChocolatey()
        {
            _logService.Log("=== INICIANDO INSTALAÇÃO VIA CHOCOLATEY ===", "INFO");

            string chocoInstall = ResolveScriptPath("1.Install Choco.cmd");
            string appsInstall = ResolveScriptPath("2.Install Apps.cmd");

            if (string.IsNullOrEmpty(chocoInstall) || string.IsNullOrEmpty(appsInstall))
            {
                _logService.Log("Scripts do Chocolatey não encontrados.", "ERRO");
                return false;
            }

            bool chocoSuccess = ProcessRunner.ExecuteCommand(chocoInstall, "", _osNumber);
            bool appsSuccess = chocoSuccess && ProcessRunner.ExecuteCommand(appsInstall, "", _osNumber);
            bool success = chocoSuccess && appsSuccess;

            _logService.Log(success
                ? "Instalação via Chocolatey concluída com sucesso."
                : "Instalação via Chocolatey concluída com erros.", success ? "SUCESSO" : "ERRO");

            return success;
        }

        /// <summary>
        /// Remove aplicativos padrão do Windows usando scripts de Ferramentas\Scripts.
        /// </summary>
        public bool RemoveDefaultWindowsApps()
        {
            _logService.Log("=== REMOVENDO APLICATIVOS PADRÃO DO WINDOWS ===", "INFO");

            string removeScript = ResolveScriptPath("RemoveDefaultApps.ps1");
            if (string.IsNullOrEmpty(removeScript))
            {
                removeScript = ResolveScriptPath("w10 Remover programas.ps1");
            }

            if (string.IsNullOrEmpty(removeScript))
            {
                _logService.Log("Script para remover apps padrão não encontrado.", "ERRO");
                return false;
            }

            bool success = ProcessRunner.ExecuteCommand(
                "powershell.exe",
                $"-ExecutionPolicy Bypass -File \"{removeScript}\"",
                _osNumber);

            _logService.Log(success
                ? "Remoção de aplicativos padrão concluída."
                : "Remoção de aplicativos padrão concluída com erros.",
                success ? "SUCESSO" : "ERRO");

            return success;
        }

        /// <summary>
        /// Remove apps padrão selecionados do Windows por padrão/pattern AppX.
        /// </summary>
        public bool RemoveSelectedDefaultWindowsApps(IEnumerable<string> appPatterns)
        {
            var patterns = appPatterns?
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList() ?? new List<string>();

            if (patterns.Count == 0)
            {
                _logService.Log("Nenhum app padrão selecionado para remoção.", "AVISO");
                return false;
            }

            _logService.Log("=== REMOÇÃO SELETIVA DE APLICATIVOS PADRÃO ===", "INFO");
            bool allSuccess = true;

            foreach (string pattern in patterns)
            {
                string command = string.Join(" ", new[]
                {
                    "$ErrorActionPreference='SilentlyContinue';",
                    $"Get-AppxPackage -AllUsers *{pattern}* | Remove-AppxPackage -AllUsers;",
                    $"Get-AppxProvisionedPackage -Online | Where-Object {{$_.DisplayName -like '*{pattern}*'}} | Remove-AppxProvisionedPackage -Online;"
                });

                bool success = ProcessRunner.ExecuteCommand(
                    "powershell.exe",
                    $"-NoProfile -ExecutionPolicy Bypass -Command \"{command}\"",
                    _osNumber);

                if (success)
                {
                    _logService.Log($"Remoção seletiva OK para padrão: {pattern}", "SUCESSO");
                }
                else
                {
                    _logService.Log($"Remoção seletiva com falha para padrão: {pattern}", "AVISO");
                    allSuccess = false;
                }
            }

            return allSuccess;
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
