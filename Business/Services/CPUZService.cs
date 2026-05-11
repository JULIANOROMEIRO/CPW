using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace CPW.MainInstaller.Business.Services
{
    /// <summary>
    /// Serviço responsável pelo gerenciamento completo do CPU-Z
    /// Camada de Negócio (Business Layer)
    /// - Busca inteligente em múltiplos locais
    /// - Download automático da internet
    /// - Instalação e extração
    /// - Geração de relatórios
    /// - Integração com logs
    /// </summary>
    public class CPUZService
    {
        /// <summary>
        /// Snapshot estruturado do mesmo conteúdo do "RESUMO CPU-Z (CONDENSADO)" + metadados.
        /// Gravado em CSV/JSONL ao lado do InstallLog para conferência e para alinhar com a API/DB.
        /// Contrato TDD (campos e nomes JSON): repositório ApiCpw — tests/fixtures/cpuz_audit_snapshot.json
        /// (última linha do {OS}_CPUZ_audit.jsonl enviada em audit_json para POST .../relatorios/cpuz).
        /// </summary>
        [DataContract]
        private sealed class CpuZAuditSnapshot
        {
            [DataMember(Order = 1)] public string captured_at { get; set; }
            [DataMember(Order = 2)] public string os_number { get; set; }
            [DataMember(Order = 3)] public string report_path { get; set; }
            [DataMember(Order = 4)] public long? report_size_bytes { get; set; }

            [DataMember(Order = 10)] public string cpuz_version { get; set; }
            [DataMember(Order = 11)] public string cpu_specification { get; set; }
            [DataMember(Order = 12)] public string cpu_name { get; set; }
            [DataMember(Order = 13)] public string cpu_display { get; set; }
            [DataMember(Order = 14)] public string cpu_cores { get; set; }
            [DataMember(Order = 15)] public string cpu_threads { get; set; }
            [DataMember(Order = 16)] public string core_speed { get; set; }
            [DataMember(Order = 17)] public string tdp_limit { get; set; }

            [DataMember(Order = 20)] public string[] temperatures { get; set; }

            [DataMember(Order = 30)] public string memory_type { get; set; }
            [DataMember(Order = 31)] public string memory_size { get; set; }
            [DataMember(Order = 32)] public string memory_channels { get; set; }
            [DataMember(Order = 33)] public string memory_frequency { get; set; }

            [DataMember(Order = 40)] public string disk_name { get; set; }
            [DataMember(Order = 41)] public string disk_capacity { get; set; }
            [DataMember(Order = 42)] public string disk_type { get; set; }

            [DataMember(Order = 50)] public string gpu_name { get; set; }
            [DataMember(Order = 51)] public string gpu_board_manufacturer { get; set; }
            [DataMember(Order = 52)] public string gpu_memory { get; set; }
            [DataMember(Order = 53)] public string gpu_driver { get; set; }

            [DataMember(Order = 60)] public string board_model { get; set; }
            [DataMember(Order = 61)] public string bios_vendor { get; set; }
        }

        private static readonly object CpuZRunLock = new object();
        private readonly LogService _logService;
        private readonly DownloadService _downloadService;
        private readonly SystemService _systemService;
        private readonly string _toolsDir;
        private readonly string _reportsDir;
        private readonly string _serverScriptPath;
        private string _osNumber;
        private string _cpuzExecutablePath;

        /// <summary>
        /// Construtor que inicializa as dependências
        /// </summary>
        /// <param name="logService">Serviço de log</param>
        /// <param name="downloadService">Serviço de download</param>
        /// <param name="systemService">Serviço de sistema</param>
        public CPUZService(LogService logService, DownloadService downloadService, SystemService systemService)
        {
            _logService = logService;
            _downloadService = downloadService;
            _systemService = systemService;
            // SEMPRE em C:\Compuword para segurança e permissões administrativas
            _toolsDir = ConfigurationManager.AppSettings["ToolsDir"] ?? @"C:\Compuword\Tools";
            _reportsDir = ConfigurationManager.AppSettings["ReportsDir"] ?? @"C:\Compuword\Reports";
            _serverScriptPath = ConfigurationManager.AppSettings["ServerScriptPath"];
            EnsureCompuwordDirectoriesExist();
        }

        /// <summary>
        /// Garante que as pastas C:\Compuword existem e têm permissão de escrita
        /// </summary>
        private void EnsureCompuwordDirectoriesExist()
        {
            try
            {
                string baseDir = @"C:\Compuword";
                if (!Directory.Exists(baseDir))
                {
                    Directory.CreateDirectory(baseDir);
                    _logService.Log($"Diretório base criado: {baseDir}", "INFO");
                }
                if (!Directory.Exists(_toolsDir))
                {
                    Directory.CreateDirectory(_toolsDir);
                    _logService.Log($"Diretório de ferramentas criado: {_toolsDir}", "INFO");
                }
                if (!Directory.Exists(_reportsDir))
                {
                    Directory.CreateDirectory(_reportsDir);
                    _logService.Log($"Diretório de relatórios criado: {_reportsDir}", "INFO");
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Aviso ao criar diretórios: {ex.Message}", "AVISO");
            }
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
        /// Busca, instala (se necessário) e executa o CPU-Z de forma inteligente.
        /// SEMPRE lê o relatório do CPU-Z e joga no log (toda vez que executar).
        /// </summary>
        /// <returns>True se executado com sucesso</returns>
        public bool EnsureCPUZAndRun()
        {
            lock (CpuZRunLock)
            {
                _logService.Log("=== INICIANDO PROCESSO DO CPU-Z ===", "INFO");

                // Etapa 0: Se já existir relatório da OS, LÊ E JOGA NO LOG (todas as vezes que ler)
                ReadAndIntegrateExistingReportToLog();

                // Etapa 1: Tentar localizar o CPU-Z (inclui C:\Compuword\Tools\CPU-Z)
                if (!LocateCPUZ())
                {
                    _logService.Log("CPU-Z não encontrado. Tentando obter...", "AVISO");

                    // Etapa 2: Tentar baixar e instalar (em C:\Compuword\Tools\CPU-Z)
                    if (!DownloadAndInstallCPUZ())
                    {
                        _logService.Log("Falha ao obter CPU-Z.", "ERRO");
                        _logService.Log("CPU-Z é obrigatório e não foi possível instalar/obter.", "ERRO");
                        _logService.Log("=== PROCESSO DO CPU-Z CONCLUÍDO COM FALHA ===", "ERRO");
                        return false;
                    }
                }

                // Etapa 3: Gerar relatório (CPU-Z ou WMI)
                if (!GenerateCPUZReport())
                {
                    _logService.Log("Falha ao gerar relatório pelo CPU-Z (fallback desativado).", "ERRO");
                    _logService.Log("=== PROCESSO DO CPU-Z CONCLUÍDO COM FALHA ===", "ERRO");
                    return false;
                }

                // Etapa 4: SEMPRE integrar relatório no log (todas as vezes que ler/gerar)
                IntegrateReportToLog();

                _logService.Log("=== PROCESSO DO CPU-Z CONCLUÍDO ===", "SUCESSO");
                return true;
            }
        }

        /// <summary>
        /// Se existir relatório do CPU-Z para esta OS, lê o arquivo e joga no log.
        /// Chamado toda vez que o processo inicia - garante que o log sempre tem o relatório.
        /// </summary>
        private void ReadAndIntegrateExistingReportToLog()
        {
            if (string.IsNullOrEmpty(_osNumber)) return;

            string reportPath = Path.Combine(_reportsDir, $"OS_{_osNumber}_CPUZ.txt");
            if (!File.Exists(reportPath)) return;

            _logService.Log("Relatório existente encontrado. Inserindo no log...", "INFO");
            IntegrateReportToLog(reportPath);
        }

        /// <summary>
        /// Tenta localizar o CPU-Z em múltiplos locais.
        /// Prioridade: C:\Compuword\Tools\CPU-Z (segurança administrativa), depois Program Files, rede.
        /// Aceita cpuz.exe, cpuz_x64.exe, cpuz_x32.exe.
        /// </summary>
        /// <returns>True se encontrou</returns>
        private bool LocateCPUZ()
        {
            _logService.Log("Procurando CPU-Z no sistema (C:\\Compuword\\Tools prioritário)...", "INFO");

            // 1) PRIORIDADE: C:\Compuword\Tools e subpastas (pasta com segurança administrativa)
            string cpuzFolder = Path.Combine(_toolsDir, "CPU-Z");
            if (Directory.Exists(cpuzFolder))
            {
                string[] exeFiles = Directory.GetFiles(cpuzFolder, "cpuz*.exe", SearchOption.TopDirectoryOnly);
                if (exeFiles.Length > 0)
                {
                    string targetExe = exeFiles.FirstOrDefault(f =>
                        (_systemService.Is64Bit() && (f.Contains("x64") || f.EndsWith("cpuz.exe", StringComparison.OrdinalIgnoreCase))) ||
                        (!_systemService.Is64Bit() && (f.Contains("x32") || f.EndsWith("cpuz.exe", StringComparison.OrdinalIgnoreCase)))
                    ) ?? exeFiles[0];
                    _cpuzExecutablePath = targetExe;
                    _logService.Log($"CPU-Z encontrado em C:\\Compuword: {_cpuzExecutablePath}", "SUCESSO");
                    return true;
                }
            }

            // Busca em toda a pasta Tools (inclui subpastas)
            try
            {
                string[] allExe = Directory.GetFiles(_toolsDir, "cpuz*.exe", SearchOption.AllDirectories);
                if (allExe.Length > 0)
                {
                    string targetExe = allExe.FirstOrDefault(f =>
                        (_systemService.Is64Bit() && f.Contains("x64")) || (!_systemService.Is64Bit() && f.Contains("x32"))
                    ) ?? allExe[0];
                    _cpuzExecutablePath = targetExe;
                    _logService.Log($"CPU-Z encontrado: {_cpuzExecutablePath}", "SUCESSO");
                    return true;
                }
            }
            catch { }

            // 2) Caminhos exatos clássicos
            string appBaseDir = AppDomain.CurrentDomain.BaseDirectory;
            string serverCpuz = _systemService.FindFileInProgramas(
                _systemService.Is64Bit() ? "cpuz_x64.exe" : "cpuz_x32.exe", "comum", "tools") 
                ?? _systemService.FindFileInProgramas("cpuz.exe", "comum", "tools");
            string[] possiblePaths = new string[]
            {
                serverCpuz,
                Path.Combine(_toolsDir, "cpuz.exe"),
                Path.Combine(_toolsDir, "CPU-Z", "cpuz.exe"),
                Path.Combine(appBaseDir, "Ferramentas", "cpuz.exe"),
                Path.Combine(appBaseDir, "Ferramentas", "CPU-Z", "cpuz.exe"),
                Path.Combine(appBaseDir, "Ferramentas", "CPU-Z", "cpuz_x64.exe"),
                Path.Combine(appBaseDir, "Ferramentas", "CPU-Z", "cpuz_x32.exe"),
                @"C:\Program Files\CPUID\CPU-Z\cpuz.exe",
                @"C:\Program Files (x86)\CPUID\CPU-Z\cpuz.exe",
                !string.IsNullOrEmpty(_serverScriptPath) ? Path.Combine(_serverScriptPath, "comum", "cpuz.exe") : null,
                !string.IsNullOrEmpty(_serverScriptPath) ? Path.Combine(_serverScriptPath, "tools", "cpuz.exe") : null
            };

            foreach (string path in possiblePaths)
            {
                if (string.IsNullOrEmpty(path)) continue;
                if (File.Exists(path))
                {
                    _cpuzExecutablePath = path;
                    _logService.Log($"CPU-Z encontrado: {path}", "SUCESSO");
                    return true;
                }
            }

            _logService.Log("CPU-Z não encontrado em nenhum local conhecido.", "AVISO");
            return false;
        }

        /// <summary>
        /// Testa URLs fixas (HEAD com Basic Auth) sem percorrer HTML "Index of" — evita 401 ruído do nginx em listagens.
        /// </summary>
        private string TryResolveCpuZByDirectHttpUrl(string programasBaseUrl, string user, string pwd)
        {
            if (string.IsNullOrWhiteSpace(programasBaseUrl)) return null;
            string b = programasBaseUrl.TrimEnd('/');
            string[] names = _systemService.Is64Bit()
                ? new[] { "cpuz_x64.exe", "cpuz.exe", "cpuz_x32.exe" }
                : new[] { "cpuz_x32.exe", "cpuz.exe", "cpuz_x64.exe" };
            string[] relDirs = new[]
            {
                "/ferramentas/CPU-Z/cpu-z/",
                "/ferramentas/CPU-Z/",
                "/ferramentas/cpu-z/cpu-z/",
            };
            foreach (string rel in relDirs)
            {
                foreach (string name in names)
                {
                    string url = b + rel + name;
                    if (_downloadService.IsUrlAccessible(url, user, pwd))
                    {
                        _logService.Log($"CPU-Z encontrado por URL direta (sem listar pastas): {url}", "INFO");
                        return url;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Baixa e instala o CPU-Z da internet em C:\Compuword\Tools\CPU-Z.
        /// Se a pasta já existir e tiver cpuz*.exe, REUTILIZA (não extrai de novo = evita erro "arquivo já existe").
        /// </summary>
        /// <returns>True se instalado ou já disponível com sucesso</returns>
        private bool DownloadAndInstallCPUZ()
        {
            string extractPath = Path.Combine(_toolsDir, "CPU-Z");

            try
            {
                // Se C:\Compuword\Tools\CPU-Z já existe, verifica se tem executável e REUTILIZA (não extrai de novo)
                if (Directory.Exists(extractPath))
                {
                    string[] existingExe = Directory.GetFiles(extractPath, "cpuz*.exe", SearchOption.TopDirectoryOnly);
                    if (existingExe.Length > 0)
                    {
                        string targetExe = existingExe.FirstOrDefault(f =>
                            (_systemService.Is64Bit() && (f.Contains("x64") || Path.GetFileName(f).Equals("cpuz.exe", StringComparison.OrdinalIgnoreCase))) ||
                            (!_systemService.Is64Bit() && (f.Contains("x32") || Path.GetFileName(f).Equals("cpuz.exe", StringComparison.OrdinalIgnoreCase)))
                        ) ?? existingExe[0];
                        _cpuzExecutablePath = targetExe;
                        _logService.Log($"CPU-Z já presente em C:\\Compuword. Usando: {_cpuzExecutablePath}", "SUCESSO");
                        return true;
                    }
                }

                _logService.Log("Tentando baixar CPU-Z da internet...", "INFO");

                string cpuzUrlOriginal = ConfigurationManager.AppSettings["CPUZ_DownloadURL"] 
                    ?? "https://download.cpuid.com/cpu-z/cpu-z_2.10-en.zip";
                bool downloadOk = false;
                string downloadedPath = null;
                bool useCompuwordFirst = string.Equals(ConfigurationManager.AppSettings["UseSoftwaresCompuwordFirst"], "true", StringComparison.OrdinalIgnoreCase);
                string localUrl = DownloadService.NormalizeLocalProgramasHttpUrl(
                    ConfigurationManager.AppSettings["SoftwaresCompuword_LocalUrl"],
                    ConfigurationManager.AppSettings["ServerAddress"]);
                string baseUrl = ConfigurationManager.AppSettings["SoftwaresCompuword_BaseUrl"];
                string user = ConfigurationManager.AppSettings["SoftwaresCompuword_User"];
                string pwd = ConfigurationManager.AppSettings["SoftwaresCompuword_Password"];

                // Ordem: 1) Servidor local (IP), 2) Site externo Compuword, 3) Fonte original
                if (useCompuwordFirst && (!string.IsNullOrWhiteSpace(localUrl) || !string.IsNullOrWhiteSpace(baseUrl)) && !string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(pwd))
                {
                    bool skipHttpListing = string.Equals(ConfigurationManager.AppSettings["SoftwaresCompuword_SkipDirectoryListing"], "true", StringComparison.OrdinalIgnoreCase);
                    string[] basesToTry = new[] { localUrl, baseUrl }.Where(u => !string.IsNullOrWhiteSpace(u)).ToArray();
                    foreach (string tryBase in basesToTry)
                    {
                        string urlCompuword = null;
                        if (!skipHttpListing)
                        {
                            urlCompuword = _downloadService.ResolveCompuwordUrlFromRoot("CPUZ_DownloadURL", tryBase, user, pwd);
                            if (string.IsNullOrEmpty(urlCompuword) && tryBase.TrimEnd('/').EndsWith("programas", StringComparison.OrdinalIgnoreCase))
                            {
                                string ferramentasBase = tryBase.TrimEnd('/') + "/ferramentas";
                                urlCompuword = _downloadService.ResolveCompuwordUrlFromRoot("CPUZ_DownloadURL", ferramentasBase, user, pwd);
                            }
                        }
                        if (string.IsNullOrEmpty(urlCompuword))
                            urlCompuword = TryResolveCpuZByDirectHttpUrl(tryBase, user, pwd);
                        if (string.IsNullOrEmpty(urlCompuword) && tryBase.TrimEnd('/').EndsWith("programas", StringComparison.OrdinalIgnoreCase))
                        {
                            string ferramentasBase = tryBase.TrimEnd('/') + "/ferramentas";
                            urlCompuword = TryResolveCpuZByDirectHttpUrl(ferramentasBase, user, pwd);
                        }
                        if (string.IsNullOrEmpty(urlCompuword))
                            urlCompuword = tryBase.TrimEnd('/') + "/cpu-z/cpu-z_2.10-en.zip";

                        _logService.Log($"Tentando: {urlCompuword}", "INFO");
                        bool isExe = urlCompuword.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                        string tempExt = isExe ? ".exe" : ".zip";
                        downloadedPath = Path.Combine(Path.GetTempPath(), "cpuz_download_" + Guid.NewGuid().ToString("N").Substring(0, 8) + tempExt);
                        downloadOk = _downloadService.DownloadFile(urlCompuword, downloadedPath, null, user, pwd);
                        if (downloadOk) break;
                    }
                }

                if (!downloadOk || string.IsNullOrEmpty(downloadedPath) || !File.Exists(downloadedPath))
                {
                    _logService.Log("Falha nos servidores Compuword. Tentando fonte original...", "AVISO");
                    downloadedPath = Path.Combine(Path.GetTempPath(), "cpuz_download_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".zip");
                    downloadOk = _downloadService.DownloadFile(cpuzUrlOriginal, downloadedPath);
                }

                if (!downloadOk || string.IsNullOrEmpty(downloadedPath) || !File.Exists(downloadedPath))
                {
                    _logService.Log("Falha ao baixar CPU-Z.", "ERRO");
                    return false;
                }

                if (!Directory.Exists(extractPath))
                    Directory.CreateDirectory(extractPath);

                bool isDownloadedExe = downloadedPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                if (isDownloadedExe)
                {
                    string destExe = Path.Combine(extractPath, Path.GetFileName(downloadedPath));
                    _logService.Log($"Copiando executável para: {extractPath}", "INFO");
                    File.Copy(downloadedPath, destExe, overwrite: true);
                    try { File.Delete(downloadedPath); } catch { }
                }
                else
                {
                    _logService.Log($"Extraindo para: {extractPath} (sobrescrevendo se existir)", "INFO");
                    ExtractZipOverwrite(downloadedPath, extractPath);
                    try { File.Delete(downloadedPath); } catch { }
                }

                string[] exeFiles = Directory.GetFiles(extractPath, "cpuz*.exe", SearchOption.AllDirectories);
                if (exeFiles.Length > 0)
                {
                    string targetExe = exeFiles.FirstOrDefault(f =>
                        (_systemService.Is64Bit() && f.Contains("x64")) ||
                        (!_systemService.Is64Bit() && f.Contains("x32"))
                    ) ?? exeFiles[0];
                    _cpuzExecutablePath = targetExe;
                    _logService.Log($"CPU-Z instalado com sucesso em C:\\Compuword: {_cpuzExecutablePath}", "SUCESSO");
                    return true;
                }

                _logService.Log("Executável do CPU-Z não encontrado no arquivo baixado.", "ERRO");
                return false;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao baixar/instalar CPU-Z: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Extrai um arquivo ZIP sobrescrevendo arquivos existentes.
        /// Evita o erro "O arquivo 'xxx' já existe" (normaliza caminho e usa overwrite).
        /// </summary>
        /// <param name="zipPath">Caminho do arquivo ZIP</param>
        /// <param name="extractPath">Pasta de destino (ex: C:\Compuword\Tools\CPU-Z)</param>
        private void ExtractZipOverwrite(string zipPath, string extractPath)
        {
            using (ZipArchive archive = ZipFile.OpenRead(zipPath))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        string dirPath = Path.Combine(extractPath, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                        if (!Directory.Exists(dirPath))
                            Directory.CreateDirectory(dirPath);
                        continue;
                    }

                    string fullName = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    string destPath = Path.Combine(extractPath, fullName);
                    string destDir = Path.GetDirectoryName(destPath);

                    if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);

                    try
                    {
                        entry.ExtractToFile(destPath, overwrite: true);
                    }
                    catch (IOException)
                    {
                        try
                        {
                            if (File.Exists(destPath))
                                File.Delete(destPath);
                            entry.ExtractToFile(destPath, overwrite: true);
                        }
                        catch (Exception ex)
                        {
                            _logService.Log($"Aviso ao extrair {entry.Name}: {ex.Message}", "AVISO");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Executa o CPU-Z e gera um relatório TXT
        /// CPU-Z é obrigatório: não usa fallback para WMI.
        /// </summary>
        /// <returns>True se gerou com sucesso</returns>
        private bool GenerateCPUZReport()
        {
            _logService.Log("Gerando relatório do CPU-Z...", "INFO");

            try
            {
                // Garante que o diretório de relatórios existe
                if (!Directory.Exists(_reportsDir))
                {
                    Directory.CreateDirectory(_reportsDir);
                }

                // Caminho do relatório
                string reportPath = Path.Combine(_reportsDir, $"OS_{_osNumber}_CPUZ.txt");

                // CPU-Z obrigatório: se falhar, retorna falso.
                bool cpuzSuccess = TryRunCPUZWithReport(reportPath);

                if (!cpuzSuccess)
                {
                    _logService.Log("CPU-Z não conseguiu gerar relatório e fallback está desativado.", "ERRO");
                    return false;
                }

                // Mesmo com relatório do CPU-Z, adiciona seção de temperatura por sensores WMI quando disponível.
                AppendTemperatureSection(reportPath);
                RegisterCPUZReportInFile(reportPath);
                return true;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao executar CPU-Z: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Registra no arquivo de índice: caminho do relatório, data/hora e OS (item 3.3).
        /// </summary>
        private void RegisterCPUZReportInFile(string reportPath)
        {
            try
            {
                string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
                Directory.CreateDirectory(logDir);
                string registerPath = Path.Combine(logDir, "CPUZ_Reports_Register.txt");
                string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{_osNumber ?? "sem_os"}\t{reportPath}";
                File.AppendAllText(registerPath, line + Environment.NewLine);
            }
            catch (Exception ex)
            {
                _logService.Log($"Aviso ao registrar relatório CPU-Z: {ex.Message}", "AVISO");
            }
        }

        /// <summary>
        /// Tenta executar o CPU-Z e gerar relatório (roda direto, sem pedir permissão/UAC).
        /// </summary>
        private bool TryRunCPUZWithReport(string reportPath)
        {
            try
            {
                _logService.Log("Executando CPU-Z...", "INFO");
                string exeDirectory = Path.GetDirectoryName(_cpuzExecutablePath) ?? _toolsDir;
                string reportFileName = Path.GetFileName(reportPath);
                string expectedLocalCpuZReportPath = Path.Combine(exeDirectory, reportFileName);

                try
                {
                    if (File.Exists(expectedLocalCpuZReportPath))
                        File.Delete(expectedLocalCpuZReportPath);
                }
                catch
                {
                    // Se não conseguir limpar arquivo anterior, segue tentativa de geração.
                }

                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = _cpuzExecutablePath,
                    Arguments = $"-txt={reportFileName}",
                    WorkingDirectory = exeDirectory,
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Normal,
                    CreateNoWindow = false
                };

                Process process = Process.Start(startInfo);
                if (process == null)
                {
                    _logService.Log("CPU-Z não foi iniciado.", "AVISO");
                    return false;
                }

                int timeoutSec = 30;
                string timeoutRaw = ConfigurationManager.AppSettings["CPUZ_ExecutionTimeout"];
                if (int.TryParse(timeoutRaw, out int parsedTimeout) && parsedTimeout > 0)
                {
                    timeoutSec = parsedTimeout;
                }

                bool exited = process.WaitForExit(timeoutSec * 1000);
                if (!exited)
                {
                    _logService.Log($"CPU-Z excedeu tempo limite de {timeoutSec}s ao gerar relatório.", "AVISO");
                    try { process.Kill(); } catch { }
                    return false;
                }

                if (!WaitForFileReady(expectedLocalCpuZReportPath, 15000))
                {
                    _logService.Log("Relatório do CPU-Z não estabilizou no tempo esperado.", "AVISO");
                }

                if (File.Exists(expectedLocalCpuZReportPath) && IsCpuZNativeReport(expectedLocalCpuZReportPath))
                {
                    string reportsDir = Path.GetDirectoryName(reportPath);
                    if (!string.IsNullOrWhiteSpace(reportsDir))
                        Directory.CreateDirectory(reportsDir);

                    File.Copy(expectedLocalCpuZReportPath, reportPath, true);
                    FileInfo fi = new FileInfo(reportPath);
                    _logService.Log($"Relatório do CPU-Z gerado com sucesso ({fi.Length} bytes).", "SUCESSO");
                    return true;
                }

                if (TryResolveCpuZGeneratedReport(reportPath, out string resolvedReportPath))
                {
                    FileInfo fi = new FileInfo(resolvedReportPath);
                    _logService.Log($"Relatório do CPU-Z gerado com sucesso ({fi.Length} bytes).", "SUCESSO");
                    return true;
                }

                _logService.Log("CPU-Z executado, mas o arquivo TXT não foi localizado.", "ERRO");
                return false;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao executar CPU-Z: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Inicia um processo normalmente (sem UAC, sem pedir autorização).
        /// Roda direto com as permissões do usuário atual.
        /// </summary>
        /// <param name="fileName">Caminho do executável</param>
        /// <param name="arguments">Argumentos de linha de comando (opcional)</param>
        /// <returns>True se o processo foi iniciado</returns>
        private bool RunProcess(string fileName, string arguments = "")
        {
            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Normal,
                    CreateNoWindow = false
                };

                Process p = Process.Start(startInfo);
                return p != null;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao iniciar processo: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Gera relatório usando WMI (Windows Management Instrumentation)
        /// Este método sempre funciona e não precisa de privilégios especiais
        /// </summary>
        private bool GenerateWMIReport(string reportPath)
        {
            try
            {
                _logService.Log("Gerando relatório usando WMI (Windows Management Instrumentation)...", "INFO");

                using (StreamWriter writer = new StreamWriter(reportPath, false, System.Text.Encoding.UTF8))
                {
                    writer.WriteLine("=".PadRight(70, '='));
                    writer.WriteLine("RELATÓRIO DE HARDWARE - GERADO VIA WMI");
                    writer.WriteLine($"OS: {_osNumber}");
                    writer.WriteLine($"Data/Hora: {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
                    writer.WriteLine("=".PadRight(70, '='));
                    writer.WriteLine();

                    // Processador
                    writer.WriteLine("PROCESSADOR:");
                    writer.WriteLine("-".PadRight(70, '-'));
                    var cpuInfo = GetProcessorInfoDetailed();
                    foreach (var line in cpuInfo)
                    {
                        writer.WriteLine($"  {line}");
                    }
                    writer.WriteLine();

                    // Memória
                    writer.WriteLine("MEMÓRIA:");
                    writer.WriteLine("-".PadRight(70, '-'));
                    var memInfo = GetMemoryInfoDetailed();
                    foreach (var line in memInfo)
                    {
                        writer.WriteLine($"  {line}");
                    }
                    writer.WriteLine();

                    // Placa Mãe
                    writer.WriteLine("PLACA MÃE:");
                    writer.WriteLine("-".PadRight(70, '-'));
                    var moboInfo = GetMotherboardInfoDetailed();
                    foreach (var line in moboInfo)
                    {
                        writer.WriteLine($"  {line}");
                    }
                    writer.WriteLine();

                    // GPU
                    writer.WriteLine("PLACA DE VÍDEO:");
                    writer.WriteLine("-".PadRight(70, '-'));
                    var gpuInfo = GetGPUInfoDetailed();
                    foreach (var line in gpuInfo)
                    {
                        writer.WriteLine($"  {line}");
                    }
                    writer.WriteLine();

                    // Discos
                    writer.WriteLine("DISCOS:");
                    writer.WriteLine("-".PadRight(70, '-'));
                    var diskInfo = GetDiskInfoDetailed();
                    foreach (var line in diskInfo)
                    {
                        writer.WriteLine($"  {line}");
                    }
                    writer.WriteLine();

                    // Temperaturas
                    writer.WriteLine("TEMPERATURAS:");
                    writer.WriteLine("-".PadRight(70, '-'));
                    var tempInfo = GetTemperatureInfoDetailed();
                    foreach (var line in tempInfo)
                    {
                        writer.WriteLine($"  {line}");
                    }
                    writer.WriteLine();

                    // Sistema Operacional
                    writer.WriteLine("SISTEMA OPERACIONAL:");
                    writer.WriteLine("-".PadRight(70, '-'));
                    writer.WriteLine($"  Nome: {_systemService.GetOperatingSystemName()}");
                    writer.WriteLine($"  Arquitetura: {_systemService.GetArchitecture()}");
                    writer.WriteLine($"  Máquina: {_systemService.GetMachineName()}");
                    writer.WriteLine();

                    writer.WriteLine("=".PadRight(70, '='));
                    writer.WriteLine("FIM DO RELATÓRIO");
                    writer.WriteLine("=".PadRight(70, '='));
                }

                _logService.Log($"Relatório WMI gerado com sucesso: {reportPath}", "SUCESSO");
                return true;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao gerar relatório WMI: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Anexa seção de temperaturas ao relatório existente.
        /// Útil quando o relatório principal veio do CPU-Z (que geralmente não inclui temperaturas).
        /// </summary>
        private void AppendTemperatureSection(string reportPath)
        {
            try
            {
                if (!File.Exists(reportPath))
                    return;

                var tempInfo = GetTemperatureInfoDetailed();
                using (StreamWriter writer = new StreamWriter(reportPath, true, System.Text.Encoding.UTF8))
                {
                    writer.WriteLine();
                    writer.WriteLine("TEMPERATURAS:");
                    writer.WriteLine("-".PadRight(70, '-'));
                    foreach (var line in tempInfo)
                    {
                        writer.WriteLine($"  {line}");
                    }
                    writer.WriteLine();
                }

                _logService.Log("Seção de temperaturas anexada ao relatório de hardware.", "INFO");
            }
            catch (Exception ex)
            {
                _logService.Log($"Não foi possível anexar temperatura ao relatório: {ex.Message}", "AVISO");
            }
        }

        private bool WaitForFileReady(string filePath, int maxWaitMs)
        {
            int elapsed = 0;
            long lastSize = -1;
            int stableCycles = 0;

            while (elapsed < maxWaitMs)
            {
                try
                {
                    if (File.Exists(filePath))
                    {
                        long size = new FileInfo(filePath).Length;
                        if (size > 0 && size == lastSize)
                        {
                            stableCycles++;
                            if (stableCycles >= 2)
                                return true;
                        }
                        else
                        {
                            stableCycles = 0;
                        }

                        lastSize = size;
                    }
                }
                catch
                {
                    // Ignora leitura concorrente e tenta de novo.
                }

                System.Threading.Thread.Sleep(500);
                elapsed += 500;
            }

            return File.Exists(filePath);
        }

        private bool TryResolveCpuZGeneratedReport(string targetReportPath, out string resolvedReportPath)
        {
            resolvedReportPath = null;

            try
            {
                if (File.Exists(targetReportPath) && IsCpuZNativeReport(targetReportPath))
                {
                    resolvedReportPath = targetReportPath;
                    return true;
                }

                var candidates = new System.Collections.Generic.List<string>();
                string exeDir = Path.GetDirectoryName(_cpuzExecutablePath) ?? string.Empty;
                string currentDir = Environment.CurrentDirectory;

                foreach (string dir in new[] { exeDir, currentDir, _reportsDir })
                {
                    if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                        continue;

                    foreach (string txtFile in Directory.GetFiles(dir, "*.txt", SearchOption.TopDirectoryOnly))
                    {
                        DateTime lastWrite = File.GetLastWriteTime(txtFile);
                        if ((DateTime.Now - lastWrite).TotalMinutes <= 5)
                        {
                            candidates.Add(txtFile);
                        }
                    }
                }

                string newestCpuZReport = candidates
                    .Where(IsCpuZNativeReport)
                    .OrderByDescending(File.GetLastWriteTime)
                    .FirstOrDefault();

                if (string.IsNullOrEmpty(newestCpuZReport))
                    return false;

                if (!string.Equals(newestCpuZReport, targetReportPath, StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(newestCpuZReport, targetReportPath, true);
                    _logService.Log($"Relatório CPU-Z localizado fora do caminho padrão e copiado: {newestCpuZReport}", "INFO");
                }

                resolvedReportPath = targetReportPath;
                return true;
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha ao resolver arquivo gerado pelo CPU-Z: {ex.Message}", "AVISO");
                return false;
            }
        }

        private bool IsCpuZNativeReport(string filePath)
        {
            try
            {
                if (!File.Exists(filePath))
                    return false;

                using (StreamReader reader = new StreamReader(filePath))
                {
                    char[] buffer = new char[4096];
                    int read = reader.Read(buffer, 0, buffer.Length);
                    if (read <= 0) return false;

                    string chunk = new string(buffer, 0, read);
                    return chunk.IndexOf("CPU-Z TXT Report", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Obtém informações detalhadas do processador
        /// </summary>
        private string[] GetProcessorInfoDetailed()
        {
            var info = new System.Collections.Generic.List<string>();
            try
            {
                using (var searcher = new System.Management.ManagementObjectSearcher("SELECT * FROM Win32_Processor"))
                {
                    foreach (System.Management.ManagementObject obj in searcher.Get())
                    {
                        info.Add($"Nome: {obj["Name"]}");
                        info.Add($"Fabricante: {obj["Manufacturer"]}");
                        info.Add($"Núcleos: {obj["NumberOfCores"]}");
                        info.Add($"Threads: {obj["NumberOfLogicalProcessors"]}");
                        info.Add($"Velocidade: {obj["MaxClockSpeed"]} MHz");
                        info.Add($"Socket: {obj["SocketDesignation"]}");
                        info.Add($"Arquitetura: {(obj["AddressWidth"]?.ToString() == "64" ? "x64" : "x86")}");
                    }
                }
            }
            catch { info.Add("Erro ao coletar informações do processador"); }
            return info.ToArray();
        }

        /// <summary>
        /// Obtém informações detalhadas da memória
        /// </summary>
        private string[] GetMemoryInfoDetailed()
        {
            var info = new System.Collections.Generic.List<string>();
            try
            {
                long totalMemoryBytes = 0;
                int moduleCount = 0;

                using (var searcher = new System.Management.ManagementObjectSearcher("SELECT * FROM Win32_PhysicalMemory"))
                {
                    foreach (System.Management.ManagementObject obj in searcher.Get())
                    {
                        moduleCount++;
                        long capacity = Convert.ToInt64(obj["Capacity"]);
                        totalMemoryBytes += capacity;
                        
                        info.Add($"Módulo {moduleCount}:");
                        info.Add($"  Capacidade: {capacity / (1024 * 1024 * 1024)} GB");
                        info.Add($"  Velocidade: {obj["Speed"]} MHz");
                        info.Add($"  Tipo: {obj["MemoryType"]}");
                        info.Add($"  Fabricante: {obj["Manufacturer"]}");
                    }
                }

                info.Insert(0, $"Total de Memória: {totalMemoryBytes / (1024 * 1024 * 1024)} GB");
                info.Insert(1, $"Módulos Instalados: {moduleCount}");
            }
            catch { info.Add("Erro ao coletar informações da memória"); }
            return info.ToArray();
        }

        /// <summary>
        /// Obtém informações detalhadas da placa mãe
        /// </summary>
        private string[] GetMotherboardInfoDetailed()
        {
            var info = new System.Collections.Generic.List<string>();
            try
            {
                using (var searcher = new System.Management.ManagementObjectSearcher("SELECT * FROM Win32_BaseBoard"))
                {
                    foreach (System.Management.ManagementObject obj in searcher.Get())
                    {
                        info.Add($"Fabricante: {obj["Manufacturer"]}");
                        info.Add($"Modelo: {obj["Product"]}");
                        info.Add($"Serial: {obj["SerialNumber"]}");
                    }
                }

                // BIOS
                using (var searcher = new System.Management.ManagementObjectSearcher("SELECT * FROM Win32_BIOS"))
                {
                    foreach (System.Management.ManagementObject obj in searcher.Get())
                    {
                        info.Add($"BIOS: {obj["Manufacturer"]} {obj["Version"]}");
                        info.Add($"Data BIOS: {obj["ReleaseDate"]}");
                    }
                }
            }
            catch { info.Add("Erro ao coletar informações da placa mãe"); }
            return info.ToArray();
        }

        /// <summary>
        /// Obtém informações detalhadas da GPU
        /// </summary>
        private string[] GetGPUInfoDetailed()
        {
            var info = new System.Collections.Generic.List<string>();
            try
            {
                using (var searcher = new System.Management.ManagementObjectSearcher("SELECT * FROM Win32_VideoController"))
                {
                    int gpuCount = 0;
                    foreach (System.Management.ManagementObject obj in searcher.Get())
                    {
                        gpuCount++;
                        info.Add($"GPU {gpuCount}: {obj["Name"]}");
                        info.Add($"  Memória: {Convert.ToInt64(obj["AdapterRAM"]) / (1024 * 1024)} MB");
                        info.Add($"  Driver: {obj["DriverVersion"]}");
                        info.Add($"  Resolução: {obj["CurrentHorizontalResolution"]}x{obj["CurrentVerticalResolution"]}");
                    }
                }
            }
            catch { info.Add("Erro ao coletar informações da GPU"); }
            return info.ToArray();
        }

        /// <summary>
        /// Obtém informações detalhadas dos discos
        /// </summary>
        private string[] GetDiskInfoDetailed()
        {
            var info = new System.Collections.Generic.List<string>();
            try
            {
                using (var searcher = new System.Management.ManagementObjectSearcher("SELECT * FROM Win32_DiskDrive"))
                {
                    int diskCount = 0;
                    foreach (System.Management.ManagementObject obj in searcher.Get())
                    {
                        diskCount++;
                        long size = Convert.ToInt64(obj["Size"]);
                        info.Add($"Disco {diskCount}: {obj["Caption"]}");
                        info.Add($"  Tamanho: {size / (1024 * 1024 * 1024)} GB");
                        info.Add($"  Interface: {obj["InterfaceType"]}");
                        info.Add($"  Serial: {obj["SerialNumber"]}");
                    }
                }
            }
            catch { info.Add("Erro ao coletar informações dos discos"); }
            return info.ToArray();
        }

        /// <summary>
        /// Tenta coletar temperatura por diferentes provedores disponíveis no Windows.
        /// </summary>
        private string[] GetTemperatureInfoDetailed()
        {
            var info = new System.Collections.Generic.List<string>();
            var unique = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1) ACPI (root\WMI) - mais comum em notebooks
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\WMI");
                scope.Connect();
                using (ManagementObjectSearcher searcher =
                    new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSAcpi_ThermalZoneTemperature")))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        object raw = obj["CurrentTemperature"];
                        if (raw == null) continue;

                        double kelvinX10 = Convert.ToDouble(raw);
                        double celsius = (kelvinX10 / 10.0) - 273.15;
                        if (celsius < -50 || celsius > 150) continue;

                        string zone = obj["InstanceName"]?.ToString() ?? "Zona ACPI";
                        string line = $"{zone}: {celsius:F1} °C (ACPI)";
                        if (unique.Add(line)) info.Add(line);
                    }
                }
            }
            catch { }

            // 2) OpenHardwareMonitor/LibreHardwareMonitor namespace (se estiver disponível na máquina)
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\OpenHardwareMonitor");
                scope.Connect();
                using (ManagementObjectSearcher searcher =
                    new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Name, Value, Identifier FROM Sensor WHERE SensorType='Temperature'")))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        object rawValue = obj["Value"];
                        if (rawValue == null) continue;

                        double celsius = Convert.ToDouble(rawValue);
                        if (celsius < -50 || celsius > 150) continue;

                        string name = obj["Name"]?.ToString() ?? "Sensor";
                        string line = $"{name}: {celsius:F1} °C (OpenHardwareMonitor)";
                        if (unique.Add(line)) info.Add(line);
                    }
                }
            }
            catch { }

            // 3) Classe Win32_TemperatureProbe (normalmente sem dados, mas mantido como fallback)
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Name, CurrentReading FROM Win32_TemperatureProbe"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        object reading = obj["CurrentReading"];
                        if (reading == null) continue;

                        string name = obj["Name"]?.ToString() ?? "TemperatureProbe";
                        string line = $"{name}: leitura bruta {reading} (Win32_TemperatureProbe)";
                        if (unique.Add(line)) info.Add(line);
                    }
                }
            }
            catch { }

            if (info.Count == 0)
            {
                info.Add("Temperatura indisponível neste equipamento (CPU-Z/WMI não expõem sensor).");
            }

            return info.ToArray();
        }

        /// <summary>
        /// Integra o relatório do CPU-Z no log principal (usa caminho padrão da OS atual).
        /// </summary>
        /// <returns>True se integrou com sucesso</returns>
        private bool IntegrateReportToLog()
        {
            string reportPath = Path.Combine(_reportsDir, $"OS_{_osNumber}_CPUZ.txt");
            return IntegrateReportToLog(reportPath);
        }

        /// <summary>
        /// Lê o arquivo de relatório e joga apenas um resumo condensado no log.
        /// Chamado todas as vezes que o relatório é lido (início e após gerar).
        /// </summary>
        /// <param name="reportPath">Caminho completo do arquivo de relatório (ex: C:\Compuword\Reports\OS_123456_CPUZ.txt)</param>
        /// <returns>True se integrou com sucesso</returns>
        private bool IntegrateReportToLog(string reportPath)
        {
            _logService.Log("Integrando relatório do CPU-Z no log principal...", "INFO");

            try
            {
                if (!File.Exists(reportPath))
                {
                    _logService.Log("Relatório do CPU-Z não encontrado para integração.", "AVISO");
                    return false;
                }

                string reportContent = File.ReadAllText(reportPath, Encoding.UTF8);
                LogCondensedCpuZSummary(reportPath, reportContent);
                _logService.Log("Relatório do CPU-Z integrado com sucesso no log!", "SUCESSO");
                return true;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao integrar relatório: {ex.Message}", "ERRO");
                return false;
            }
        }

        private void LogCondensedCpuZSummary(string reportPath, string reportContent)
        {
            if (string.IsNullOrWhiteSpace(reportContent))
                return;

            string[] lines = reportContent.Split(new[] { Environment.NewLine, "\n", "\r\n" }, StringSplitOptions.None);

            string version = ExtractFieldValue(lines, "CPU-Z version");
            string specification = ExtractFieldValue(lines, "Specification");
            string cpuName = ExtractFieldValue(lines, "Name");
            string cores = ExtractFieldValue(lines, "Number of cores");
            string threads = ExtractFieldValue(lines, "Number of threads");
            string coreSpeed = ExtractFieldValue(lines, "Core Speed");
            string tdp = ExtractFieldValue(lines, "TDP Limit");

            string boardModel = ExtractFieldValue(lines, "Mainboard Model");
            string biosVendor = ExtractFieldValue(lines, "BIOS Vendor");

            string memoryType = ExtractFieldValue(lines, "Memory Type");
            string memorySize = ExtractFieldValue(lines, "Memory Size");
            string memoryChannels = ExtractFieldValue(lines, "Channels");
            string memoryFrequency = ExtractFieldValue(lines, "Memory Frequency");

            string[] storageSection = ExtractSection(lines, "Storage", "USB Devices");
            string diskName = ExtractFieldValue(storageSection, "Name");
            string diskCapacity = ExtractFieldValue(storageSection, "Capacity");
            string diskType = ExtractFieldValue(storageSection, "Type");

            string[] graphicsSection = ExtractSection(lines, "Graphics", "AI Devices");
            string gpuName = ExtractFieldValue(graphicsSection, "Name");
            string gpuBoard = ExtractFieldValue(graphicsSection, "Board Manufacturer");
            string gpuMemory = ExtractFieldValue(graphicsSection, "Memory size");
            string gpuDriver = ExtractFieldValue(graphicsSection, "Driver version");
            var temperatureHighlights = ExtractTemperatureHighlights(lines);

            string cpuDisplay = !string.IsNullOrWhiteSpace(specification) ? specification : cpuName;

            long? reportBytes = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(reportPath) && File.Exists(reportPath))
                    reportBytes = new FileInfo(reportPath).Length;
            }
            catch
            {
                // ignore
            }

            var snap = new CpuZAuditSnapshot
            {
                captured_at = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                os_number = _osNumber,
                report_path = reportPath,
                report_size_bytes = reportBytes,
                cpuz_version = version,
                cpu_specification = specification,
                cpu_name = cpuName,
                cpu_display = cpuDisplay,
                cpu_cores = cores,
                cpu_threads = threads,
                core_speed = coreSpeed,
                tdp_limit = tdp,
                temperatures = temperatureHighlights.Count > 0 ? temperatureHighlights.ToArray() : null,
                memory_type = memoryType,
                memory_size = memorySize,
                memory_channels = memoryChannels,
                memory_frequency = memoryFrequency,
                disk_name = diskName,
                disk_capacity = diskCapacity,
                disk_type = diskType,
                gpu_name = gpuName,
                gpu_board_manufacturer = gpuBoard,
                gpu_memory = gpuMemory,
                gpu_driver = gpuDriver,
                board_model = boardModel,
                bios_vendor = ValueOrNA(biosVendor)
            };

            try
            {
                WriteCpuZAuditArtifacts(snap);
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha ao gravar auditoria CPU-Z (CSV/JSONL): {ex.Message}", "AVISO");
            }

            _logService.Log("", "INFO");
            _logService.Log("=== RESUMO CPU-Z (CONDENSADO) ===", "INFO");
            _logService.Log($"Versão CPU-Z: {ValueOrNA(version)}", "INFO");
            _logService.Log(
                $"CPU: {ValueOrNA(!string.IsNullOrWhiteSpace(specification) ? specification : cpuName)} | Cores: {ValueOrNA(cores)} | Threads: {ValueOrNA(threads)}",
                "INFO");
            _logService.Log($"Clock atual: {ValueOrNA(coreSpeed)} | TDP: {ValueOrNA(tdp)}", "INFO");
            if (temperatureHighlights.Count == 0)
            {
                _logService.Log("Temperatura: N/D", "AVISO");
            }
            else
            {
                _logService.Log($"Temperatura: {temperatureHighlights[0]}", "INFO");
                for (int i = 1; i < temperatureHighlights.Count && i < 4; i++)
                {
                    _logService.Log($"Temperatura (extra): {temperatureHighlights[i]}", "INFO");
                }
            }
            _logService.Log(
                $"Memória: {ValueOrNA(memorySize)} {ValueOrNA(memoryType)} | Canais: {ValueOrNA(memoryChannels)} | Freq: {ValueOrNA(memoryFrequency)}",
                "INFO");
            _logService.Log(
                $"Disco: {ValueOrNA(diskName)} | Capacidade: {ValueOrNA(diskCapacity)} | Tipo: {ValueOrNA(diskType)}",
                "INFO");
            _logService.Log(
                $"GPU: {ValueOrNA(gpuName)} | Fabricante: {ValueOrNA(gpuBoard)} | Memória: {ValueOrNA(gpuMemory)} | Driver: {ValueOrNA(gpuDriver)}",
                "INFO");
            _logService.Log($"Placa-mãe: {ValueOrNA(boardModel)} | BIOS: {ValueOrNA(biosVendor)}", "INFO");
            _logService.Log("=================================", "INFO");
            _logService.Log("", "INFO");
        }

        private static string SerializeSnapshotToJson(CpuZAuditSnapshot snap)
        {
            var ser = new DataContractJsonSerializer(typeof(CpuZAuditSnapshot));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, snap);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static string CsvEscape(string value)
        {
            if (value == null) return "";
            bool mustQuote = value.IndexOfAny(new[] { '"', ',', '\r', '\n', '\t' }) >= 0;
            string v = value.Replace("\"", "\"\"");
            if (mustQuote) return "\"" + v + "\"";
            return v;
        }

        /// <summary>
        /// Grava auditoria ao lado do InstallLog: CSV (colunas + coluna json) e JSONL (uma linha JSON por execução).
        /// </summary>
        private void WriteCpuZAuditArtifacts(CpuZAuditSnapshot snap)
        {
            if (snap == null || string.IsNullOrWhiteSpace(_osNumber))
                return;

            string logDir = _logService.GetLogDirectory();
            if (string.IsNullOrWhiteSpace(logDir))
                logDir = @"C:\Compuword\Logs";
            if (!Directory.Exists(logDir))
                Directory.CreateDirectory(logDir);

            string json = SerializeSnapshotToJson(snap);
            string baseName = $"{_osNumber}_CPUZ_audit";
            string csvPath = Path.Combine(logDir, baseName + ".csv");
            string jsonlPath = Path.Combine(logDir, baseName + ".jsonl");

            string tempsJoined = snap.temperatures != null && snap.temperatures.Length > 0
                ? string.Join(" | ", snap.temperatures)
                : "";

            bool csvExists = File.Exists(csvPath) && new FileInfo(csvPath).Length > 0;
            var utf8Bom = new UTF8Encoding(true);
            var utf8NoBom = new UTF8Encoding(false);

            if (!csvExists)
            {
                const string header =
                    "captured_at,os_number,report_path,report_size_bytes,cpuz_version,cpu_specification,cpu_name,cpu_display,cpu_cores,cpu_threads,core_speed,tdp_limit,temperatures,memory_type,memory_size,memory_channels,memory_frequency,disk_name,disk_capacity,disk_type,gpu_name,gpu_board_manufacturer,gpu_memory,gpu_driver,board_model,bios_vendor,json";
                File.WriteAllText(csvPath, header + Environment.NewLine, utf8Bom);
            }

            string row = string.Join(",",
                CsvEscape(snap.captured_at),
                CsvEscape(snap.os_number),
                CsvEscape(snap.report_path),
                snap.report_size_bytes.HasValue ? snap.report_size_bytes.Value.ToString() : "",
                CsvEscape(snap.cpuz_version),
                CsvEscape(snap.cpu_specification),
                CsvEscape(snap.cpu_name),
                CsvEscape(snap.cpu_display),
                CsvEscape(snap.cpu_cores),
                CsvEscape(snap.cpu_threads),
                CsvEscape(snap.core_speed),
                CsvEscape(snap.tdp_limit),
                CsvEscape(tempsJoined),
                CsvEscape(snap.memory_type),
                CsvEscape(snap.memory_size),
                CsvEscape(snap.memory_channels),
                CsvEscape(snap.memory_frequency),
                CsvEscape(snap.disk_name),
                CsvEscape(snap.disk_capacity),
                CsvEscape(snap.disk_type),
                CsvEscape(snap.gpu_name),
                CsvEscape(snap.gpu_board_manufacturer),
                CsvEscape(snap.gpu_memory),
                CsvEscape(snap.gpu_driver),
                CsvEscape(snap.board_model),
                CsvEscape(snap.bios_vendor),
                CsvEscape(json));

            File.AppendAllText(csvPath, row + Environment.NewLine, utf8NoBom);

            File.AppendAllText(jsonlPath, json.Trim() + Environment.NewLine, utf8NoBom);

            _logService.Log(
                $"Auditoria CPU-Z (mesma pasta do InstallLog): CSV={csvPath} | JSONL={jsonlPath}",
                "INFO");
        }

        private string ValueOrNA(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "N/D" : value.Trim();
        }

        private string ExtractFieldValue(string[] lines, string key)
        {
            if (lines == null || lines.Length == 0 || string.IsNullOrWhiteSpace(key))
                return null;

            string pattern = @"^\s*" + Regex.Escape(key) + @"\s+(.+)$";
            Regex regex = new Regex(pattern, RegexOptions.IgnoreCase);

            foreach (string rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine))
                    continue;

                Match match = regex.Match(rawLine);
                if (match.Success)
                {
                    return match.Groups[1].Value.Trim();
                }
            }

            return null;
        }

        private string[] ExtractSection(string[] lines, string sectionHeader, string nextSectionHeader)
        {
            if (lines == null || lines.Length == 0 || string.IsNullOrWhiteSpace(sectionHeader))
                return Array.Empty<string>();

            int start = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (string.Equals(lines[i]?.Trim(), sectionHeader, StringComparison.OrdinalIgnoreCase))
                {
                    start = i + 1;
                    break;
                }
            }

            if (start < 0)
                return Array.Empty<string>();

            int end = lines.Length;
            if (!string.IsNullOrWhiteSpace(nextSectionHeader))
            {
                for (int i = start; i < lines.Length; i++)
                {
                    if (string.Equals(lines[i]?.Trim(), nextSectionHeader, StringComparison.OrdinalIgnoreCase))
                    {
                        end = i;
                        break;
                    }
                }
            }

            return lines.Skip(start).Take(end - start).ToArray();
        }

        private System.Collections.Generic.List<string> ExtractTemperatureHighlights(string[] lines)
        {
            var highlights = new System.Collections.Generic.List<string>();
            var unique = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (lines == null || lines.Length == 0)
                return highlights;

            Regex tempRegex = new Regex(
                @"Temperature\s+\d+\s+([0-9]+(?:[.,][0-9]+)?)\s*degC.*\(([^)]+)\)",
                RegexOptions.IgnoreCase);
            Regex hwRegex = new Regex(
                @"Temperature\s+\d+\s+([0-9]+(?:[.,][0-9]+)?)\s*degC\s*\(([^)]+)\)",
                RegexOptions.IgnoreCase);
            Regex celsiusLineRegex = new Regex(
                @"^([^:]{2,80}):\s*([0-9]+(?:[.,][0-9]+)?)\s*°C\s*\(([^)]+)\)",
                RegexOptions.IgnoreCase);

            foreach (string rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine))
                    continue;

                string line = rawLine.Trim();

                // Formato condensado / debug (espelho ApiCpw tests/fixtures/sample_cpuz_txt_report.txt + map_audit na API):
                // "CPU Package: 44 °C", "CPU Max: 46 °C", "CPU Core #0: 41 °C" — normaliza para as mesmas
                // strings que core/cpuz_audit_mapper._parse_temperatures espera no audit_json.
                Match mPkg = Regex.Match(line, @"^\s*CPU\s+Package\s*:\s*([0-9]+(?:[.,][0-9]+)?)\s*°?\s*C", RegexOptions.IgnoreCase);
                if (mPkg.Success)
                {
                    string v = mPkg.Groups[1].Value.Replace(',', '.');
                    string normalized = "CPU CPU Package: " + v + " °C";
                    if (unique.Add(normalized))
                        highlights.Add(normalized);
                    continue;
                }
                Match mMax = Regex.Match(line, @"^\s*CPU\s+Max\s*:\s*([0-9]+(?:[.,][0-9]+)?)\s*°?\s*C", RegexOptions.IgnoreCase);
                if (mMax.Success)
                {
                    string v = mMax.Groups[1].Value.Replace(',', '.');
                    string normalized = "CPU CPU Max: " + v + " °C";
                    if (unique.Add(normalized))
                        highlights.Add(normalized);
                    continue;
                }
                Match mC0 = Regex.Match(line, @"^\s*CPU\s+Core\s*#\s*0\s*:\s*([0-9]+(?:[.,][0-9]+)?)\s*°?\s*C", RegexOptions.IgnoreCase);
                if (mC0.Success)
                {
                    string v = mC0.Groups[1].Value.Replace(',', '.');
                    string normalized = "CPU Core #0: " + v + " °C";
                    if (unique.Add(normalized))
                        highlights.Add(normalized);
                    continue;
                }
                Match mC1 = Regex.Match(line, @"^\s*CPU\s+Core\s*#\s*1\s*:\s*([0-9]+(?:[.,][0-9]+)?)\s*°?\s*C", RegexOptions.IgnoreCase);
                if (mC1.Success)
                {
                    string v = mC1.Groups[1].Value.Replace(',', '.');
                    string normalized = "CPU Core #1: " + v + " °C";
                    if (unique.Add(normalized))
                        highlights.Add(normalized);
                    continue;
                }

                // Destaca temperaturas do bloco de Processador (Package/Core/Cores Max).
                Match tempMatch = tempRegex.Match(line);
                if (tempMatch.Success)
                {
                    string value = tempMatch.Groups[1].Value;
                    string label = tempMatch.Groups[2].Value;
                    string normalized = $"CPU {label}: {value} °C";
                    if (unique.Add(normalized))
                        highlights.Add(normalized);
                    continue;
                }

                // Captura também temperaturas do bloco Hardware Monitors.
                Match hwMatch = hwRegex.Match(line);
                if (hwMatch.Success && line.IndexOf("Hardware monitor", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    string value = hwMatch.Groups[1].Value;
                    string label = hwMatch.Groups[2].Value;
                    string normalized = $"Monitor {label}: {value} °C";
                    if (unique.Add(normalized))
                        highlights.Add(normalized);
                    continue;
                }

                // Captura formato WMI/ACPI: "ACPI\...\THM0_0: 84,1 °C (ACPI)".
                Match celsiusMatch = celsiusLineRegex.Match(line);
                if (celsiusMatch.Success)
                {
                    string label = celsiusMatch.Groups[1].Value.Trim();
                    string value = celsiusMatch.Groups[2].Value.Trim();
                    string source = celsiusMatch.Groups[3].Value.Trim();
                    string normalized = $"{label}: {value} °C ({source})";
                    if (unique.Add(normalized))
                        highlights.Add(normalized);
                }
            }

            return highlights;
        }

        /// <summary>
        /// Retorna uma linha de resumo do último relatório CPU-Z (clock, temperatura, memória) para exibição no card (item 3.4).
        /// </summary>
        /// <returns>Ex.: "Clock: 3200 MHz | CPU Package: 45 °C | Mem: 16 GB" ou null se não houver relatório.</returns>
        public string GetCPUZReportSummaryLine()
        {
            try
            {
                string reportPath = Path.Combine(_reportsDir, $"OS_{_osNumber}_CPUZ.txt");
                if (!File.Exists(reportPath))
                    return null;
                string content = File.ReadAllText(reportPath, System.Text.Encoding.UTF8);
                string[] lines = content.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
                string coreSpeed = ExtractFieldValue(lines, "Core Speed");
                string memorySize = ExtractFieldValue(lines, "Memory Size");
                var temps = ExtractTemperatureHighlights(lines);
                string tempPart = temps.Count > 0 ? temps[0] : null;
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(coreSpeed)) parts.Add("Clock: " + coreSpeed.Trim());
                if (!string.IsNullOrWhiteSpace(tempPart)) parts.Add(tempPart);
                if (!string.IsNullOrWhiteSpace(memorySize)) parts.Add("Mem: " + memorySize.Trim());
                return parts.Count == 0 ? null : string.Join(" | ", parts);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Obtém o caminho do executável do CPU-Z (após localização)
        /// </summary>
        /// <returns>Caminho completo ou null se não encontrado</returns>
        public string GetCPUZPath()
        {
            return _cpuzExecutablePath;
        }

        /// <summary>
        /// Executa CPU-Z em modo interativo (abre a janela). Roda direto, sem pedir permissão.
        /// </summary>
        /// <returns>True se executado</returns>
        public bool RunCPUZInteractive()
        {
            if (string.IsNullOrEmpty(_cpuzExecutablePath) && !LocateCPUZ())
            {
                if (!DownloadAndInstallCPUZ())
                {
                    return false;
                }
            }

            try
            {
                _logService.Log("Executando CPU-Z em modo interativo...", "INFO");
                bool started = RunProcess(_cpuzExecutablePath, "");
                if (started)
                    _logService.Log("CPU-Z iniciado.", "SUCESSO");
                return started;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao executar CPU-Z: {ex.Message}", "ERRO");
                return false;
            }
        }
    }
}
