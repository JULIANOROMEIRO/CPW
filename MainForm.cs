using CPW.MainInstaller.Business.Services;
using CPW.MainInstaller.Data.Models;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CPW.MainInstaller
{
    /// <summary>
    /// Formulário principal da aplicação - Camada de Apresentação (Presentation Layer)
    /// Este formulário é responsável apenas pela interface gráfica e interação com o usuário.
    /// Toda a lógica de negócio está nas classes de serviço (Business Layer).
    /// </summary>
    public partial class MainForm : Form
    {
        // =====================================
        // SERVIÇOS DA CAMADA DE NEGÓCIO
        // =====================================
        private readonly LogService _logService;
        private readonly OSService _osService;
        private readonly SystemService _systemService;
        private readonly DownloadService _downloadService;
        private readonly InstallationService _installationService;
        private readonly HardwareService _hardwareService;
        private readonly ActivationService _activationService;
        private readonly UpdateService _updateService;
        private readonly AntivirusService _antivirusService;
        private readonly CpwApiClient _cpwApiClient;
        private readonly CpwSyncService _cpwSync;

        /// <summary>
        /// Indica se a coleta automática de hardware (CPU-Z) já foi executada nesta sessão.
        /// Só roda automaticamente uma vez; novas execuções apenas pelo botão "Coletar Hardware".
        /// </summary>
        private bool _autoHardwareCollectionAlreadyRun;
        /// <summary>
        /// Indica se a leitura automática de memórias já foi executada nesta sessão.
        /// </summary>
        private bool _autoMemoryReadAlreadyRun;
        private Panel _progressTrackPanel;
        private Panel _progressFillPanel;
        private Label _progressStatusLabel;
        private Label _progressPercentLabel;
        private Label _progressResultIconLabel;
        private Panel _startupProcessTrackPanel;
        private Panel _startupProcessFillPanel;
        private Label _startupProcessStatusLabel;
        private Label _startupProcessPercentLabel;
        private Panel _downloadStatusTrackPanel;
        private Panel _downloadStatusFillPanel;
        private Label _downloadStatusLabel;
        private Label _downloadStatusPercentLabel;
        private int _workflowProgress;
        private bool _startupTimezoneOk;
        private string _startupTimezoneName = "";
        private bool _startupApiOk;
        private string _startupApiDetail = "";
        private string _startupMachineTypeLabel = "Física";
        private const string StartupOptionsFilePath = @"C:\Compuword\startup-options.ini";
        private const string StartupTaskPrepareCompuword = "prepare_compuword";
        private const string StartupTaskConfigureOemWallpaper = "configure_oem_wallpaper";
        private const string StartupTaskValidateEnvironment = "validate_environment";
        private const string StartupTaskValidateDateTime = "validate_datetime";
        private const string StartupTaskInstallStandardApps = "install_standard_apps";
        private const string StartupTaskAutoHardware = "auto_hardware";
        private static readonly string[] AllStartupTasks =
        {
            StartupTaskPrepareCompuword,
            StartupTaskConfigureOemWallpaper,
            StartupTaskValidateEnvironment,
            StartupTaskValidateDateTime,
            StartupTaskInstallStandardApps,
            StartupTaskAutoHardware
        };
        private Dictionary<string, bool> _startupOptions;
        /// <summary>Quais aplicativos do pacote padrão instalar quando a tarefa de startup estiver ativa.</summary>
        private Dictionary<string, bool> _startupStandardAppSelection;
        private List<string> _startupTaskOrder;
        private Dictionary<string, DateTime> _startupTaskLastRunDates;
        private HashSet<string> _startupTaskForceRunToday;
        private readonly Dictionary<string, string> _startupTaskRuntimeStatus = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private const int MaxWorkflowProgress = 100;

        private static readonly string AppVersionDisplay =
            Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0.0";

        private enum TaskFinalStatus
        {
            Success,
            Error,
            Warning
        }

        /// <summary>
        /// Modo visual da barra de status de download/localização.
        /// </summary>
        private enum DownloadStatusDisplay
        {
            Idle,       // Cinza - nenhum download
            Local,      // Verde - ferramenta encontrada na pasta, sem download
            Downloading // Azul - download em andamento
        }

        private sealed class StartupTaskOptionItem
        {
            public string Key { get; set; }
            public string Label { get; set; }
            public override string ToString() => Label;
        }

        private sealed class ActionOptionItem
        {
            public string Key { get; set; }
            public string Label { get; set; }
            public override string ToString() => Label;
        }

        private sealed class ActionSelectionResult
        {
            public HashSet<string> SelectedActions { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> SelectedDefaultApps { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> SelectedInstallApps { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        // =====================================
        // CONSTRUTOR E INICIALIZAÇÃO
        // =====================================
        /// <summary>
        /// Construtor do formulário principal
        /// Inicializa todos os serviços da camada de negócio
        /// </summary>
        public MainForm()
        {
            // Inicializa o designer do formulário
            InitializeComponent();

            // Inicializa os serviços da camada de negócio
            _logService = new LogService();
            _logService.SetOSNumber("startup");
            _osService = new OSService();
            _systemService = new SystemService();
            
            // Serviços de infraestrutura
            _downloadService = new DownloadService(_logService);
            CPUZService cpuzService = new CPUZService(_logService, _downloadService, _systemService);
            
            // Serviços de negócio
            _installationService = new InstallationService(_logService, _systemService, _downloadService);
            _hardwareService = new HardwareService(_logService, _systemService, cpuzService);
            _activationService = new ActivationService(_logService, _systemService);
            _updateService = new UpdateService(_logService, _systemService);
            _antivirusService = new AntivirusService(_logService, _systemService);
            _cpwApiClient = new CpwApiClient();
            _cpwSync = new CpwSyncService(
                _cpwApiClient,
                () => _osService.GetCurrentOS(),
                () => _hardwareService.GetInstallationId(),
                _hardwareService,
                _logService
            );
            LoadStartupConfiguration();
            InitializeStartupRuntimeStatuses();

            // Registra o evento de carregamento do formulário
            this.Load += MainForm_Load;
            this.FormClosing += (s, e) =>
            {
                try { _logService.EndSession(); } catch { }
                _cpwSync.TryFinalizeInBackground();
            };
        }

        /// <summary>
        /// Evento executado quando o formulário é carregado
        /// Gerencia a lógica de entrada da OS e configuração da interface
        /// EXECUTA COLETA DE HARDWARE AUTOMATICAMENTE
        /// </summary>
        private void MainForm_Load(object sender, EventArgs e)
        {
            // Oculta o formulário até que a OS seja carregada
            this.Visible = false;

            // Tenta carregar a OS e configurar a interface
            if (CheckAndLoadOS())
            {
                ValidateStartupEnvironment();
                SetupInterface();
                this.Visible = true;
                UpdateStartupProcessProgress(2, "Interface carregada. Preparando rotinas de inicialização...");
                _cpwSync.TryStartInBackground();
                ExecuteConfiguredStartupWorkflow();
                // Regra do projeto: sempre registrar leitura de memórias ao abrir o sistema.
                ExecuteAutoMemoryRead();
            }
        }

        /// <summary>
        /// Executa validações seguras no início sem bloquear a aplicação.
        /// </summary>
        private void ValidateStartupEnvironment()
        {
            try
            {
                string expectedTimeZone = System.Configuration.ConfigurationManager.AppSettings["DefaultTimeZoneId"];
                if (string.IsNullOrWhiteSpace(expectedTimeZone))
                    expectedTimeZone = "E. South America Standard Time";
                bool timezoneOk = _systemService.EnsureTimeZone(
                    expectedTimeZone.Trim(),
                    out string timezoneDetail);
                _startupTimezoneOk = timezoneOk;
                _startupTimezoneName = timezoneOk ? GetFriendlyTimezoneName(expectedTimeZone.Trim()) : "";
                _logService.Log(
                    $"Validação de timezone: {timezoneDetail}",
                    timezoneOk ? "INFO" : "AVISO");

                TryStartupApiHealth();

                _logService.Log(
                    $"Tipo de máquina: {_startupMachineTypeLabel}",
                    "INFO");
            }
            catch (Exception ex)
            {
                _startupTimezoneOk = false;
                _startupTimezoneName = "";
                _startupApiOk = false;
                _startupApiDetail = "";
                _startupMachineTypeLabel = "Física";
                _logService.Log($"Falha no pré-check de startup: {ex.Message}", "ERRO");
            }
        }

        private static string GetFriendlyTimezoneName(string timeZoneId)
        {
            if (string.IsNullOrWhiteSpace(timeZoneId)) return "";
            if (timeZoneId.IndexOf("E. South America", StringComparison.OrdinalIgnoreCase) >= 0) return "Brasília (GMT-3)";
            if (timeZoneId.IndexOf("Central Brazilian", StringComparison.OrdinalIgnoreCase) >= 0) return "Cuiabá (GMT-4)";
            if (timeZoneId.IndexOf("SA Pacific", StringComparison.OrdinalIgnoreCase) >= 0) return "Bogotá (GMT-5)";
            if (timeZoneId.Equals("UTC", StringComparison.OrdinalIgnoreCase)) return "UTC";
            return timeZoneId.Length > 25 ? timeZoneId.Substring(0, 22) + "..." : timeZoneId;
        }

        /// <summary>
        /// Status Online/Offline com base em GET /health na CPW API (ApiBaseUrl), não no compartilhamento SMB.
        /// </summary>
        private void TryStartupApiHealth()
        {
            _startupApiOk = false;
            _startupApiDetail = "";
            try
            {
                if (!_cpwApiClient.IsEnabled())
                {
                    _startupApiDetail = "API desligada (EnableCpwApiSync=false)";
                    _logService.Log("CPW API: integração desabilitada no App.config.", "AVISO");
                    return;
                }
                string json = _cpwApiClient.GetAsync("/health", CancellationToken.None).ConfigureAwait(false).GetAwaiter().GetResult();
                _startupApiOk = json != null && json.IndexOf("healthy", StringComparison.OrdinalIgnoreCase) >= 0;
                _startupApiDetail = _cpwApiClient.GetBaseUrl();
                _logService.Log(
                    $"CPW API ({_startupApiDetail}): {(_startupApiOk ? "Online (healthy)" : "Offline ou resposta inesperada")}",
                    _startupApiOk ? "INFO" : "AVISO");
            }
            catch (Exception ex)
            {
                _startupApiOk = false;
                _startupApiDetail = ex.Message;
                _logService.Log($"CPW API no startup: Offline — {ex.Message}", "AVISO");
            }
        }

        /// <summary>
        /// Garante estrutura local C:\Compuword e copia automaticamente arquivos ausentes
        /// a partir do pacote (pasta Compuword ao lado do executável ou em pastas pai).
        /// </summary>
        private void EnsureCompuwordBaseAndArtAssets()
        {
            try
            {
                string targetRoot = @"C:\Compuword";
                EnsureCompuwordTargetStructure(targetRoot);
                SyncCpuZFromApplicationTools(targetRoot);
                CopyArtFromApplicationFolder(targetRoot);

                string sourceRoot = ResolveCompuwordPackageRoot();
                if (string.IsNullOrEmpty(sourceRoot))
                {
                    _logService.Log("Pasta de pacote 'Compuword' não encontrada. Estrutura local criada sem cópia de arquivos.", "AVISO");
                    return;
                }

                string normalizedSource = Path.GetFullPath(sourceRoot).TrimEnd('\\');
                string normalizedTarget = Path.GetFullPath(targetRoot).TrimEnd('\\');
                if (string.Equals(normalizedSource, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                {
                    _logService.Log("Pacote de origem já está em C:\\Compuword. Não há cópia pendente.", "INFO");
                    return;
                }

                int createdDirs;
                int copiedFiles = CopyMissingFilesFromPackage(sourceRoot, targetRoot, out createdDirs);
                _logService.Log(
                    $"Bootstrap C:\\Compuword concluído. Origem: {sourceRoot}. Pastas criadas: {createdDirs}. Arquivos copiados: {copiedFiles}.",
                    copiedFiles > 0 ? "SUCESSO" : "INFO");
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha ao preparar estrutura automática de C:\\Compuword no startup: {ex.Message}", "AVISO");
            }
        }

        private void SyncCpuZFromApplicationTools(string targetRoot)
        {
            try
            {
                string sourceCpuZDir = ResolveApplicationCpuZSourceDirectory();
                if (string.IsNullOrWhiteSpace(sourceCpuZDir))
                {
                    _logService.Log("CPU-Z não encontrado em Ferramentas para sincronização local.", "AVISO");
                    return;
                }

                string targetCpuZDir = Path.Combine(targetRoot, "Tools", "CPU-Z");
                Directory.CreateDirectory(targetCpuZDir);

                int createdDirs;
                int copiedFiles = CopyMissingFilesFromDirectory(sourceCpuZDir, targetCpuZDir, out createdDirs);

                // Se o executável não existir no destino, força cópia com sobrescrita do arquivo principal.
                string srcExe = ResolvePreferredCpuZExecutable(sourceCpuZDir);
                if (!string.IsNullOrWhiteSpace(srcExe))
                {
                    string dstExe = Path.Combine(targetCpuZDir, Path.GetFileName(srcExe));
                    if (!File.Exists(dstExe))
                    {
                        File.Copy(srcExe, dstExe, true);
                        copiedFiles++;
                    }
                }

                _logService.Log(
                    $"Sincronização do CPU-Z aplicada. Origem: {sourceCpuZDir}. Destino: {targetCpuZDir}. Pastas criadas: {createdDirs}. Arquivos copiados: {copiedFiles}.",
                    copiedFiles > 0 ? "SUCESSO" : "INFO");
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha na sincronização automática do CPU-Z: {ex.Message}", "AVISO");
            }
        }

        private string ResolveApplicationCpuZSourceDirectory()
        {
            foreach (string toolsRoot in GetFerramentasRootCandidates())
            {
                if (string.IsNullOrWhiteSpace(toolsRoot) || !Directory.Exists(toolsRoot))
                    continue;

                string preferredExe = ResolvePreferredCpuZExecutable(toolsRoot);
                if (!string.IsNullOrWhiteSpace(preferredExe))
                {
                    return Path.GetDirectoryName(preferredExe);
                }
            }

            return null;
        }

        private string ResolvePreferredCpuZExecutable(string rootPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
                    return null;

                string[] executables = Directory.GetFiles(rootPath, "cpuz*.exe", SearchOption.AllDirectories);
                if (executables.Length == 0)
                    return null;

                if (_systemService.Is64Bit())
                {
                    string x64 = executables.FirstOrDefault(f => f.IndexOf("x64", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!string.IsNullOrWhiteSpace(x64)) return x64;
                }
                else
                {
                    string x32 = executables.FirstOrDefault(f => f.IndexOf("x32", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!string.IsNullOrWhiteSpace(x32)) return x32;
                }

                string generic = executables.FirstOrDefault(f => Path.GetFileName(f).Equals("cpuz.exe", StringComparison.OrdinalIgnoreCase));
                return generic ?? executables[0];
            }
            catch
            {
                return null;
            }
        }

        private IEnumerable<string> GetFerramentasRootCandidates()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string currentDir = Environment.CurrentDirectory;

            var yielded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string candidate in new[]
            {
                Path.Combine(currentDir, "Ferramentas"),
                Path.Combine(baseDir, "Ferramentas"),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Ferramentas")),
                Path.GetFullPath(Path.Combine(currentDir, @"..\..\..\..\Ferramentas"))
            })
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                if (yielded.Add(candidate)) yield return candidate;
            }

            foreach (string root in EnumerateParentDirectories(baseDir, 10))
            {
                string candidate = Path.Combine(root, "Ferramentas");
                if (yielded.Add(candidate)) yield return candidate;
            }

            foreach (string root in EnumerateParentDirectories(currentDir, 10))
            {
                string candidate = Path.Combine(root, "Ferramentas");
                if (yielded.Add(candidate)) yield return candidate;
            }
        }

        private void CopyArtFromApplicationFolder(string targetRoot)
        {
            try
            {
                string sourceArt = ResolveApplicationArtSourceDirectory();
                if (string.IsNullOrEmpty(sourceArt))
                {
                    _logService.Log("Pasta de origem MainInstraller\\Art não encontrada para cópia automática.", "AVISO");
                    return;
                }

                string targetArt = Path.Combine(targetRoot, "Art");
                string targetArts = Path.Combine(targetRoot, "Arts");
                Directory.CreateDirectory(targetArt);
                Directory.CreateDirectory(targetArts);

                int createdArtDirs;
                int copiedArtFiles = CopyMissingFilesFromDirectory(sourceArt, targetArt, out createdArtDirs);
                int createdArtsDirs;
                int copiedArtsFiles = CopyMissingFilesFromDirectory(sourceArt, targetArts, out createdArtsDirs);

                int totalCopied = copiedArtFiles + copiedArtsFiles;
                int totalDirs = createdArtDirs + createdArtsDirs;
                _logService.Log(
                    $"Cópia automática de Art aplicada. Origem: {sourceArt}. Pastas criadas: {totalDirs}. Arquivos copiados: {totalCopied}.",
                    totalCopied > 0 ? "SUCESSO" : "INFO");
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha na cópia automática de MainInstraller\\Art: {ex.Message}", "AVISO");
            }
        }

        private string ResolveApplicationArtSourceDirectory()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string currentDir = Environment.CurrentDirectory;

            foreach (string candidate in new[]
            {
                Path.Combine(baseDir, "Art"),
                Path.Combine(baseDir, "MainInstraller", "Art"),
                Path.Combine(currentDir, "Art"),
                Path.Combine(currentDir, "MainInstraller", "Art")
            })
            {
                if (Directory.Exists(candidate))
                    return candidate;
            }

            foreach (string root in EnumerateParentDirectories(baseDir, 10))
            {
                string candidate = Path.Combine(root, "MainInstraller", "Art");
                if (Directory.Exists(candidate))
                    return candidate;
            }

            foreach (string root in EnumerateParentDirectories(currentDir, 10))
            {
                string candidate = Path.Combine(root, "MainInstraller", "Art");
                if (Directory.Exists(candidate))
                    return candidate;
            }

            return null;
        }

        private void EnsureCompuwordTargetStructure(string targetRoot)
        {
            Directory.CreateDirectory(targetRoot);
            foreach (string relative in new[]
            {
                "Art",
                "Arts",
                "Logs",
                "Reports",
                "Tools",
                "Script",
                "Temp"
            })
            {
                Directory.CreateDirectory(Path.Combine(targetRoot, relative));
            }
        }

        private string ResolveCompuwordPackageRoot()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string currentDir = Environment.CurrentDirectory;

            foreach (string candidate in new[]
            {
                Path.Combine(baseDir, "Compuword"),
                Path.Combine(currentDir, "Compuword")
            })
            {
                if (Directory.Exists(candidate))
                    return candidate;
            }

            foreach (string root in EnumerateParentDirectories(baseDir, 8))
            {
                string candidate = Path.Combine(root, "CPW_MainInstaller_Executavel", "Compuword");
                if (Directory.Exists(candidate))
                    return candidate;
            }

            foreach (string root in EnumerateParentDirectories(currentDir, 8))
            {
                string candidate = Path.Combine(root, "CPW_MainInstaller_Executavel", "Compuword");
                if (Directory.Exists(candidate))
                    return candidate;
            }

            return null;
        }

        private int CopyMissingFilesFromPackage(string sourceRoot, string targetRoot, out int createdDirectories)
        {
            createdDirectories = 0;
            int copiedFiles = 0;

            foreach (string sourceDir in Directory.GetDirectories(sourceRoot, "*", SearchOption.AllDirectories))
            {
                string relative = sourceDir.Substring(sourceRoot.Length).TrimStart('\\');
                string targetDir = Path.Combine(targetRoot, relative);
                if (!Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                    createdDirectories++;
                }
            }

            foreach (string sourceFile in Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories))
            {
                string relative = sourceFile.Substring(sourceRoot.Length).TrimStart('\\');
                string targetFile = Path.Combine(targetRoot, relative);
                string targetDir = Path.GetDirectoryName(targetFile);

                if (!string.IsNullOrWhiteSpace(targetDir) && !Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                    createdDirectories++;
                }

                if (!File.Exists(targetFile))
                {
                    File.Copy(sourceFile, targetFile, false);
                    copiedFiles++;
                }
            }

            return copiedFiles;
        }

        private int CopyMissingFilesFromDirectory(string sourceRoot, string targetRoot, out int createdDirectories)
        {
            createdDirectories = 0;
            int copiedFiles = 0;

            if (string.IsNullOrWhiteSpace(sourceRoot) || !Directory.Exists(sourceRoot))
                return copiedFiles;

            foreach (string sourceDir in Directory.GetDirectories(sourceRoot, "*", SearchOption.AllDirectories))
            {
                string relative = sourceDir.Substring(sourceRoot.Length).TrimStart('\\');
                string targetDir = Path.Combine(targetRoot, relative);
                if (!Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                    createdDirectories++;
                }
            }

            foreach (string sourceFile in Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories))
            {
                string relative = sourceFile.Substring(sourceRoot.Length).TrimStart('\\');
                string targetFile = Path.Combine(targetRoot, relative);
                string targetDir = Path.GetDirectoryName(targetFile);

                if (!string.IsNullOrWhiteSpace(targetDir) && !Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                    createdDirectories++;
                }

                if (!File.Exists(targetFile))
                {
                    File.Copy(sourceFile, targetFile, false);
                    copiedFiles++;
                }
            }

            return copiedFiles;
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

        /// <summary>
        /// Valida a data/hora local no startup com correção via servidor/fallback local.
        /// </summary>
        private void ValidateStartupDateTime()
        {
            try
            {
                TimeValidationResult timeCheck = _systemService.ValidateAndSyncDateTime();

                _logService.Log($"Validação de data/hora: {timeCheck.Message}", timeCheck.IsValid ? "INFO" : "ERRO");

                if (!timeCheck.IsValid)
                {
                    MessageBox.Show(
                        "Não foi possível validar/corrigir automaticamente a data e hora da máquina.\n" +
                        "Verifique o relógio do sistema antes de continuar.\n\n" +
                        $"Detalhes: {timeCheck.Message}",
                        "Atenção - Data/Hora",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning
                    );
                    return;
                }

                if (timeCheck.Corrected)
                {
                    MessageBox.Show(
                        "A data/hora local foi ajustada automaticamente antes da inicialização do sistema.",
                        "Data/Hora ajustada",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information
                    );
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha inesperada na validação de data/hora: {ex.Message}", "ERRO");
            }
        }

        private void ExecuteConfiguredStartupWorkflow()
        {
            if (_startupTaskOrder == null || _startupTaskOrder.Count == 0)
                _startupTaskOrder = GetDefaultStartupTaskOrder();

            var orderedTasks = _startupTaskOrder
                .Where(t => AllStartupTasks.Contains(t, StringComparer.OrdinalIgnoreCase))
                .ToList();

            if (orderedTasks.Count == 0)
            {
                UpdateStartupProcessProgress(100, "Nenhuma tarefa configurada para inicialização.", Color.FromArgb(227, 170, 34));
                return;
            }

            System.Threading.Tasks.Task.Run(() =>
            {
                int total = orderedTasks.Count;

                for (int i = 0; i < orderedTasks.Count; i++)
                {
                    string taskKey = orderedTasks[i];
                    int basePercent = Math.Max(1, (int)Math.Round((i * 100.0) / total));

                    if (!IsStartupTaskEnabled(taskKey))
                    {
                        SetStartupTaskRuntimeStatus(taskKey, "Desabilitado");
                        UpdateStartupProcessProgress(basePercent, $"{GetStartupTaskDisplayName(taskKey)}: desabilitado.");
                        continue;
                    }

                    if (!ShouldRunStartupTaskToday(taskKey, out string skipReason))
                    {
                        SetStartupTaskRuntimeStatus(taskKey, "Pulado (já executado hoje)");
                        UpdateStartupProcessProgress(basePercent, $"{GetStartupTaskDisplayName(taskKey)}: {skipReason}", Color.FromArgb(227, 170, 34));
                        continue;
                    }

                    try
                    {
                        SetStartupTaskRuntimeStatus(taskKey, "Rodando");
                        UpdateStartupProcessProgress(basePercent, $"Executando: {GetStartupTaskDisplayName(taskKey)}...");

                        RunStartupTask(taskKey);
                        MarkStartupTaskExecutedToday(taskKey);

                        SetStartupTaskRuntimeStatus(taskKey, "Concluído");
                        int completedPercent = Math.Max(basePercent, (int)Math.Round(((i + 1) * 100.0) / total));
                        UpdateStartupProcessProgress(completedPercent, $"{GetStartupTaskDisplayName(taskKey)} concluído.", Color.FromArgb(29, 150, 96));
                    }
                    catch (Exception ex)
                    {
                        SetStartupTaskRuntimeStatus(taskKey, "Falha");
                        UpdateStartupProcessProgress(100, $"{GetStartupTaskDisplayName(taskKey)} falhou: {ex.Message}", Color.FromArgb(195, 59, 59));
                        _logService.Log($"Startup: falha em '{GetStartupTaskDisplayName(taskKey)}': {ex.Message}", "ERRO");
                        return;
                    }
                }

                UpdateStartupProcessProgress(100, "Fluxo de inicialização finalizado.", Color.FromArgb(29, 150, 96));
            });
        }

        private void RunStartupTask(string taskKey)
        {
            if (string.Equals(taskKey, StartupTaskPrepareCompuword, StringComparison.OrdinalIgnoreCase))
            {
                EnsureCompuwordBaseAndArtAssets();
                return;
            }

            if (string.Equals(taskKey, StartupTaskConfigureOemWallpaper, StringComparison.OrdinalIgnoreCase))
            {
                bool success = _installationService.ConfigureOEMAndWallpaper();
                if (!success)
                    throw new InvalidOperationException("Não foi possível concluir a configuração de OEM/Wallpaper.");
                return;
            }

            if (string.Equals(taskKey, StartupTaskValidateEnvironment, StringComparison.OrdinalIgnoreCase))
            {
                ValidateStartupEnvironment();
                return;
            }

            if (string.Equals(taskKey, StartupTaskValidateDateTime, StringComparison.OrdinalIgnoreCase))
            {
                if (InvokeRequired)
                    Invoke((System.Windows.Forms.MethodInvoker)ValidateStartupDateTime);
                else
                    ValidateStartupDateTime();
                return;
            }

            if (string.Equals(taskKey, StartupTaskInstallStandardApps, StringComparison.OrdinalIgnoreCase))
            {
                var sel = _startupStandardAppSelection ?? GetDefaultStartupStandardAppSelection();
                List<string> keys = sel.Where(kv => kv.Value).Select(kv => kv.Key).ToList();
                if (keys.Count == 0)
                {
                    _logService.Log("Startup: instalação de programas padrões — nenhum aplicativo selecionado; tarefa ignorada.", "AVISO");
                    return;
                }

                _installationService.SetOSNumber(_osService.GetCurrentOS());
                CpwRunSync(
                    () => _cpwSync.SendInteracaoAsync("startup_install", "iniciado", "Instalação de programas padrões (startup) iniciada", CancellationToken.None),
                    "startup_install início");
                bool ok = _installationService.ExecuteSelectiveInstallation(InstallationType.Standard, keys);
                if (!ok)
                    throw new InvalidOperationException(
                        "A instalação de programas padrões no startup terminou com falhas. Verifique o log e o acesso ao servidor de instaladores.");
                foreach (string k in keys)
                {
                    CpwRunSync(
                        () => _cpwSync.SendInstalacaoAsync(k, k, true, null, CancellationToken.None),
                        "instalação " + k);
                }
                SyncInventarioToApi();
                return;
            }

            if (string.Equals(taskKey, StartupTaskAutoHardware, StringComparison.OrdinalIgnoreCase))
            {
                ExecuteAutoHardwareCollection();
            }
        }

        /// <summary>Aguarda conclusão de uma chamada async à CPW API (evita descartar Task e perder persistência).</summary>
        private void CpwRunSync(Func<Task> work, string logLabel = null)
        {
            if (_cpwSync == null || !_cpwSync.IsEnabled())
                return;
            try
            {
                work().ConfigureAwait(false).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                string prefix = string.IsNullOrWhiteSpace(logLabel) ? "CPW API" : "CPW API / " + logLabel;
                _logService.Log($"{prefix}: {ex.Message}", "ERRO");
                _logService.Log($"{prefix} (detalhe completo):\r\n{ex}", "ERRO");
            }
        }

        /// <summary>Relatório hardware + CPU-Z + interação final + inventário (sem evento de "início").</summary>
        private void CpwHardwareSendApis(bool cpuzSuccess, HardwareInfo hardware, string okEndMessage, string failEndMessage)
        {
            if (_cpwSync == null || !_cpwSync.IsEnabled())
                return;
            var ct = CancellationToken.None;
            CpwRunSync(
                () => _cpwSync.SendRelatorioHardwareAsync(
                    hardware?.Processor,
                    hardware?.MemoryGB,
                    hardware?.DiskCapacityGB,
                    hardware?.GPU,
                    hardware?.OperatingSystem,
                    hardware?.Architecture,
                    hardware?.Motherboard,
                    ct),
                "relatório hardware");
            if (cpuzSuccess)
            {
                try
                {
                    string reportsDir = ConfigurationManager.AppSettings["ReportsDir"] ?? @"C:\Compuword\Reports";
                    string path = Path.Combine(reportsDir, $"OS_{_osService.GetCurrentOS() ?? "sem_os"}_CPUZ.txt");
                    if (File.Exists(path))
                        CpwRunSync(() => _cpwSync.SendRelatorioCpuzAsync(path, ct), "relatório CPU-Z");
                }
                catch (Exception ex)
                {
                    _logService.Log($"CPW API / relatório CPU-Z (caminho): {ex.Message}", "AVISO");
                }
            }
            CpwRunSync(
                () => _cpwSync.SendInteracaoAsync(
                    "hardware",
                    cpuzSuccess ? "sucesso" : "falha",
                    cpuzSuccess ? okEndMessage : failEndMessage,
                    ct),
                "hardware conclusão");
            try
            {
                SyncInventarioToApi();
            }
            catch (Exception ex)
            {
                _logService.Log($"CPW API / inventário: {ex.Message}", "AVISO");
            }
        }

        /// <summary>
        /// Executa a coleta de hardware automaticamente ao iniciar o sistema.
        /// Roda só UMA VEZ por sessão; para rodar de novo, use o botão "Coletar Hardware".
        /// </summary>
        private void ExecuteAutoHardwareCollection()
        {
            if (_autoHardwareCollectionAlreadyRun)
                return;

            _autoHardwareCollectionAlreadyRun = true;

            try
            {
                _logService.LogSeparator("COLETA AUTOMÁTICA DE HARDWARE NO STARTUP (ÚNICA VEZ)");
                _logService.Log("Iniciando coleta automática de hardware (execução única nesta sessão)...", "INFO");
                CpwRunSync(
                    () => _cpwSync.SendInteracaoAsync(
                        "hardware",
                        "iniciado",
                        "Coleta automática de hardware iniciada",
                        CancellationToken.None),
                    "hardware início (auto)");

                // Coleta informações via WMI
                HardwareInfo hardware = _hardwareService.CollectHardwareInfo();
                // Garante registro de memórias na abertura (arquivo local + API).
                ExecuteAutoMemoryRead();

                // Executa CPU-Z e gera relatório
                bool cpuzSuccess = _hardwareService.RunCPUZ();

                CpwHardwareSendApis(
                    cpuzSuccess,
                    hardware,
                    "Coleta automática de hardware concluída",
                    "Coleta automática concluída com avisos");

                if (cpuzSuccess)
                {
                    _logService.Log("Coleta automática de hardware concluída com sucesso!", "SUCESSO");
                }
                else
                {
                    _logService.Log("Coleta automática concluída com avisos. Verifique o log.", "AVISO");
                }

                _logService.Log(
                    "Dados de hardware / CPU-Z: enviados via CPW API (SQL Server) se EnableCpwApiSync=true — veja log acima.",
                    "INFO");
                _logService.LogSeparator();

                if (cpuzSuccess)
                {
                    SetStartupTaskRuntimeStatus(StartupTaskAutoHardware, "Concluído");
                }
                else
                {
                    SetStartupTaskRuntimeStatus(StartupTaskAutoHardware, "Concluído com aviso");
                }

                if (InvokeRequired)
                {
                    Invoke((System.Windows.Forms.MethodInvoker)delegate
                    {
                        this.Text = $"Compuword Installer v{AppVersionDisplay} - OS: {_osService.GetCurrentOS()} - Hardware coletado ✓";
                    });
                }
                else
                {
                    this.Text = $"Compuword Installer v{AppVersionDisplay} - OS: {_osService.GetCurrentOS()} - Hardware coletado ✓";
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro na coleta automática: {ex.Message}", "ERRO");
                CpwRunSync(
                    () => _cpwSync.SendInteracaoAsync("hardware", "falha", "Exceção: " + ex.Message, CancellationToken.None),
                    "hardware exceção");
                SetStartupTaskRuntimeStatus(StartupTaskAutoHardware, "Falha");
                throw;
            }
        }

        private void ExecuteAutoMemoryRead()
        {
            if (_autoMemoryReadAlreadyRun)
                return;

            _autoMemoryReadAlreadyRun = true;
            try
            {
                string path = _hardwareService.LogMemorySlotsToFile();
                _logService.Log($"Leitura automática de memórias registrada: {path}", "INFO");
                CpwRunSync(() => _cpwSync.SendRelatorioMemoriaAsync(CancellationToken.None), "memórias início automático");
            }
            catch (Exception ex)
            {
                _logService.Log($"Leitura automática de memórias (startup): {ex.Message}", "AVISO");
            }
        }

        private static string ToProdutoCodigo(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName)) return "UNKNOWN";
            var sb = new System.Text.StringBuilder();
            foreach (char c in displayName.Trim().ToUpperInvariant())
            {
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                    if (sb.Length >= 64) break;
                }
            }
            return sb.Length == 0 ? "UNKNOWN" : sb.ToString();
        }

        private void SyncInventarioToApi()
        {
            try
            {
                int? maquinaId = _cpwSync.GetMaquinaId();
                if (maquinaId == null || maquinaId.Value <= 0) return;

                var itens = new List<CpwSyncService.InventarioItem>();
                var dedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                {
                    foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    {
                        try
                        {
                            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(UninstallRegistryPath))
                            {
                                if (baseKey == null) continue;
                                foreach (string name in baseKey.GetSubKeyNames())
                                {
                                    try
                                    {
                                        using (RegistryKey k = baseKey.OpenSubKey(name))
                                        {
                                            if (k == null) continue;
                                            object dn = k.GetValue("DisplayName");
                                            if (dn == null || string.IsNullOrWhiteSpace(dn.ToString())) continue;
                                            string displayName = dn.ToString();
                                            string version = k.GetValue("DisplayVersion")?.ToString() ?? "";
                                            string key = displayName + "\x1F" + version;
                                            if (dedupe.Contains(key)) continue;
                                            dedupe.Add(key);

                                            itens.Add(new CpwSyncService.InventarioItem
                                            {
                                                produto_codigo = ToProdutoCodigo(displayName),
                                                produto_nome_exibicao = displayName,
                                                versao_detetada = string.IsNullOrWhiteSpace(version) ? null : version,
                                                fonte = "registry"
                                            });
                                        }
                                    }
                                    catch { }
                                }
                            }
                        }
                        catch { }
                    }
                }

                _ = _cpwSync.UpsertInventarioAsync(maquinaId.Value, itens, System.Threading.CancellationToken.None);
            }
            catch { }
        }

        // =====================================
        // GERENCIAMENTO DE ORDEM DE SERVIÇO (OS)
        // =====================================
        /// <summary>
        /// Verifica se existe uma OS salva ou solicita ao usuário.
        /// Se o arquivo tiver o valor padrao (000000), desconsidera e pede a OS real.
        /// </summary>
        /// <returns>True se a OS foi carregada com sucesso</returns>
        private bool CheckAndLoadOS()
        {
            bool loaded = _osService.TryLoadOSFromFile();
            string osNumber = _osService.GetCurrentOS();

            // Se nao carregou ou e o placeholder padrao do instalador, solicita a OS real
            if (!loaded || _osService.IsDefaultPlaceholder(osNumber))
            {
                _cpwSync.ClearAtendimentoClienteAssociacao();
                OsEntryResult entry = InputHelper.ShowOsEntryDialog();
                if (entry == null)
                {
                    Application.Exit();
                    return false;
                }
                string entered = entry.OsNumber;
                if (string.IsNullOrWhiteSpace(entered) || !_osService.ValidateOSFormat(entered))
                {
                    MessageBox.Show(
                        "Número da OS inválido ou não informado. O instalador será encerrado.",
                        "OS não informada",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning
                    );
                    Application.Exit();
                    return false;
                }
                if (!_osService.SetOS(entered))
                {
                    MessageBox.Show("Erro ao salvar o número da OS.", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    Application.Exit();
                    return false;
                }
                _cpwSync.SetAtendimentoClienteAssociacao(entry.ClienteNome, entry.ClienteDocumento);
                osNumber = entered;
            }
            else
            {
                _cpwSync.ClearAtendimentoClienteAssociacao();
            }

            _logService.SetOSNumber(osNumber);

            // Detecta tipo de máquina (física/virtual) para o cabeçalho do log e card
            _systemService.IsVirtualMachine(out string machineTypeLabel);
            _startupMachineTypeLabel = machineTypeLabel ?? "Física";

            // Inicia uma nova sessão de log com cabeçalho
            _logService.StartSession("Sistema Inicializado", machineTypeLabel);
            _logService.Log($"OS '{osNumber}' carregada.", "INFO");

            // Define o número da OS em todos os serviços
            SetOSNumberInAllServices(osNumber);
            return true;
        }

        /// <summary>
        /// Define o número da OS em todos os serviços
        /// </summary>
        /// <param name="osNumber">Número da OS</param>
        private void SetOSNumberInAllServices(string osNumber)
        {
            _installationService.SetOSNumber(osNumber);
            _hardwareService.SetOSNumber(osNumber);
            _activationService.SetOSNumber(osNumber);
            _updateService.SetOSNumber(osNumber);
            _antivirusService.SetOSNumber(osNumber);
        }

        // =====================================
        // CONSTRUÇÃO DA INTERFACE DO MENU
        // =====================================
        /// <summary>
        /// Configura a interface do usuário com todos os botões do menu
        /// </summary>
        private void SetupInterface()
        {
            this.SuspendLayout();

            // Limpa possíveis controles anteriores
            this.Controls.Clear();

            // Configuração geral do formulário (igual ao bruno\CPW)
            this.Text = $"Compuword Installer v{AppVersionDisplay} - OS: {_osService.GetCurrentOS()} - Arquitetura: {_systemService.GetArchitecture()}";
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = UiTheme.AppBackground;
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.MaximizeBox = true;
            this.MinimumSize = new Size(1000, 650);
            this.Size = new Size(1150, 700);
            this.WindowState = FormWindowState.Maximized;
            this.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);

            // ===============================
            // CABEÇALHO SUPERIOR (igual ao bruno\CPW\MainInstraller)
            // ===============================
            Panel headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 90,
                BackColor = UiTheme.HeaderBackground,
                Padding = new Padding(20, 15, 20, 10)
            };
            this.Controls.Add(headerPanel);

            Label lblTitle = new Label
            {
                AutoSize = true,
                Text = $"Compuword - Workstation Installer  v{AppVersionDisplay}",
                ForeColor = UiTheme.HeaderTextPrimary,
                Font = UiTheme.FontTitle(20F),
                Location = new Point(20, 15)
            };
            headerPanel.Controls.Add(lblTitle);

            Label lblSubtitle = new Label
            {
                AutoSize = true,
                Text = $"OS: {_osService.GetCurrentOS()}   |   Arquitetura: {_systemService.GetArchitecture()}   |   Máquina: {Environment.MachineName}",
                ForeColor = UiTheme.HeaderTextSecondary,
                Font = UiTheme.FontBody(10F),
                Location = new Point(22, 55)
            };
            headerPanel.Controls.Add(lblSubtitle);

            // ===============================
            // PAINEL DIREITO (STATUS) - layout igual ao bruno\CPW
            // ===============================
            Panel statusPanel = new Panel
            {
                Dock = DockStyle.Right,
                Width = 300,
                BackColor = UiTheme.StatusPanelBackground,
                Padding = new Padding(18, 20, 18, 20)
            };

            Label lblStatusTitle = new Label
            {
                AutoSize = true,
                Text = "Status da Sessão",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontSection(12F),
                Location = new Point(10, 0)
            };
            statusPanel.Controls.Add(lblStatusTitle);

            FlowLayoutPanel statusFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(0, 14, 0, 0)
            };
            statusPanel.Controls.Add(statusFlow);

            Panel osCard = CreateStatusCard(
                "Ordem de Serviço",
                _osService.GetCurrentOS(),
                SystemIcons.Information.ToBitmap(),
                async (s, e) =>
                {
                    try
                    {
                        string currentOs = _osService.GetCurrentOS() ?? "";
                        OsEntryResult entry = InputHelper.ShowOsEntryDialog();
                        if (entry == null) return;
                        await _cpwSync.AssociarClienteOsAsync(
                                currentOs,
                                entry.ClienteNome,
                                entry.ClienteDocumento,
                                CancellationToken.None
                            )
                            .ConfigureAwait(true);
                        MessageBox.Show("Cliente associado à OS com sucesso (API).", "Cliente", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Falha ao associar cliente: " + ex.Message, "Cliente", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            );
            var osCardToolTip = new ToolTip();
            osCardToolTip.SetToolTip(osCard, "Clique para associar cliente à OS na CPW API.");
            statusFlow.Controls.Add(osCard);
            statusFlow.Controls.Add(CreateStatusCard("Arquitetura", _systemService.GetArchitecture(), SystemIcons.Application.ToBitmap()));
            statusFlow.Controls.Add(CreateStatusCard("Computador", Environment.MachineName, SystemIcons.WinLogo.ToBitmap()));
            statusFlow.Controls.Add(CreateStatusCard("Ambiente", "Pronto para instalação", SystemIcons.Shield.ToBitmap()));
            string timezoneValue = _startupTimezoneOk
                ? (string.IsNullOrEmpty(_startupTimezoneName) ? "Validado" : $"Validado ({_startupTimezoneName})")
                : "Não validado";
            statusFlow.Controls.Add(CreateStatusCard(
                "Timezone",
                timezoneValue,
                _startupTimezoneOk ? SystemIcons.Information.ToBitmap() : SystemIcons.Warning.ToBitmap()));
            statusFlow.Controls.Add(CreateStatusCard(
                "Máquina",
                _startupMachineTypeLabel,
                SystemIcons.Application.ToBitmap()));
            Panel apiCard = CreateStatusCard(
                "API",
                _startupApiOk ? "Online" : "Offline",
                _startupApiOk ? SystemIcons.Application.ToBitmap() : SystemIcons.Warning.ToBitmap(),
                (s, e) => OpenCpwApiDocs());
            var apiCardToolTip = new ToolTip();
            apiCardToolTip.SetToolTip(apiCard,
                "Status do GET /health na CPW API (ApiBaseUrl).\r\n" +
                (string.IsNullOrWhiteSpace(_startupApiDetail) ? "" : _startupApiDetail + "\r\n") +
                "Clique para abrir a documentação (/docs) no navegador.");
            statusFlow.Controls.Add(apiCard);
            this.Controls.Add(statusPanel);

            // ===============================
            // PAINEL ESQUERDO (MENU) - layout igual ao bruno\CPW
            // ===============================
            Panel menuPanel = new Panel
            {
                Dock = DockStyle.Left,
                Width = 300,
                BackColor = UiTheme.NavPanelBackground,
                Padding = new Padding(16, 20, 16, 20)
            };

            Label lblMenuTitle = new Label
            {
                AutoSize = true,
                Text = "Menu de Instalação",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontSection(12F),
                Location = new Point(10, 0)
            };
            menuPanel.Controls.Add(lblMenuTitle);

            // Rodapé do menu: ações rápidas (realocadas do topo do painel central)
            var quickActions = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 98,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(0, 8, 0, 0),
                BackColor = UiTheme.NavPanelBackground
            };
            quickActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            quickActions.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F)); // linha botões rápidos
            quickActions.RowStyles.Add(new RowStyle(SizeType.Absolute, 8F));  // espaço visual
            quickActions.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F)); // botão sair (mais fino)
            menuPanel.Controls.Add(quickActions);

            var quickActionsTop = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                Margin = new Padding(0),
                BackColor = UiTheme.NavPanelBackground
            };
            quickActionsTop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            quickActionsTop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            quickActionsTop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            quickActionsTop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            quickActionsTop.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            quickActions.Controls.Add(quickActionsTop, 0, 0);
            quickActions.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.NavPanelBackground, Margin = new Padding(0) }, 0, 1);

            TableLayoutPanel menuLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 1,
                RowCount = 10,
                Padding = new Padding(0, 14, 0, 0),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            for (int i = 0; i < 10; i++)
                menuLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));

            // Scroll do menu: se a tela for baixa (ou itens aumentarem), mostra barra de rolagem.
            var menuScroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = UiTheme.NavPanelBackground
            };
            menuScroll.Controls.Add(menuLayout);
            menuPanel.Controls.Add(menuScroll);
            menuLayout.Width = menuScroll.ClientSize.Width;
            menuScroll.Resize += (s, e) =>
            {
                // mantém a largura do layout alinhada com o painel, evitando corte horizontal
                menuLayout.Width = menuScroll.ClientSize.Width;
            };

            Button btnStandardApps = CreateMenuButton(
                "1. Programas Padrões",
                SystemIcons.Application.ToBitmap());
            btnStandardApps.Click += BtnStandardApps_Click;
            menuLayout.Controls.Add(btnStandardApps, 0, 0);

            Button btnDevApps = CreateMenuButton(
                "2. Programas para Desenvolvedor",
                SystemIcons.Shield.ToBitmap());
            btnDevApps.Click += BtnDevApps_Click;
            menuLayout.Controls.Add(btnDevApps, 0, 1);

            Button btnConfigureOEM = CreateMenuButton(
                "3. Configurar OEM / Wallpaper",
                SystemIcons.Information.ToBitmap());
            btnConfigureOEM.Click += BtnConfigureOEM_Click;
            menuLayout.Controls.Add(btnConfigureOEM, 0, 2);

            Button btnCollectHardware = CreateMenuButton(
                "4. Coletar Hardware (CPU-Z)",
                SystemIcons.Asterisk.ToBitmap());
            btnCollectHardware.Click += BtnCollectHardware_Click;
            menuLayout.Controls.Add(btnCollectHardware, 0, 3);

            Button btnActivation = CreateMenuButton(
                "5. Opções de Ativação",
                SystemIcons.Question.ToBitmap());
            btnActivation.Click += BtnActivation_Click;
            menuLayout.Controls.Add(btnActivation, 0, 4);

            Button btnUploadLogs = CreateMenuButton(
                "6. Sincronizar log com a API",
                SystemIcons.Warning.ToBitmap());
            btnUploadLogs.Click += BtnUploadLogs_Click;
            menuLayout.Controls.Add(btnUploadLogs, 0, 5);

            Button btnUpdateWin7 = CreateMenuButton(
                "7. Atualizar Windows / PowerShell",
                SystemIcons.Information.ToBitmap());
            btnUpdateWin7.Click += BtnUpdateWin7_Click;
            menuLayout.Controls.Add(btnUpdateWin7, 0, 6);

            Button btnRunAntivirus = CreateMenuButton(
                "8. Executar Antivirus",
                SystemIcons.Shield.ToBitmap());
            btnRunAntivirus.Click += BtnRunAntivirus_Click;
            menuLayout.Controls.Add(btnRunAntivirus, 0, 7);

            Button btnViewLog = CreateMenuButton(
                "9. Ver Log",
                SystemIcons.Application.ToBitmap());
            btnViewLog.Click += BtnViewLog_Click;
            menuLayout.Controls.Add(btnViewLog, 0, 8);

            Button btnTools = CreateMenuButton(
                "10. Ferramentas e Scripts",
                SystemIcons.Application.ToBitmap());
            btnTools.Click += BtnTools_Click;
            menuLayout.Controls.Add(btnTools, 0, 9);

            this.Controls.Add(menuPanel);

            // ===============================
            // PAINEL PRINCIPAL (CENTRO) - layout igual ao bruno\CPW
            // ===============================
            Panel contentPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.AppBackground,
                Padding = new Padding(25)
            };
            this.Controls.Add(contentPanel);
            contentPanel.BringToFront();

            Label lblWelcome = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 80,
                Text = "Bem-vindo ao painel de instalação da Compuword.\nSelecione uma opção ao lado para executar uma tarefa.",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontBody(13F)
            };
            contentPanel.Controls.Add(lblWelcome);

            // Botão Abrir Ferramentas (igual ao de configurações iniciais)
            Button btnOpenTools = new Button
            {
                Width = 42,
                Height = 34,
                Text = "\u2692",
                Font = new Font("Segoe UI Semibold", 13F, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            UiTheme.StyleToolbarIconButton(btnOpenTools);
            btnOpenTools.Click += (s, e) => ShowDashboardCardsForm();

            // App.config (servidor, rede, banco, site) — acesso rápido no painel central
            Font fontAppConfigIcon;
            try
            {
                fontAppConfigIcon = new Font("Segoe MDL2 Assets", 12F, FontStyle.Bold);
            }
            catch
            {
                fontAppConfigIcon = new Font("Segoe UI Semibold", 10F, FontStyle.Bold);
            }
            // Ícone MDL2 "Página" (documento) — distinto da engrenagem de inicialização
            Button btnAppConfigQuick = new Button
            {
                Width = 42,
                Height = 34,
                Text = "\uE8FD",
                Font = fontAppConfigIcon,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            UiTheme.StyleToolbarIconButton(btnAppConfigQuick);
            btnAppConfigQuick.Click += BtnAppSettings_Click;

            // Botão Configurações iniciais
            Button btnStartupOptions = new Button
            {
                Width = 42,
                Height = 34,
                Text = "\u2699",
                Font = new Font("Segoe UI Semibold", 13F, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            UiTheme.StyleToolbarIconButton(btnStartupOptions);
            btnStartupOptions.Click += (s, e) => ShowStartupOptionsDialog();

            // Botão "Acompanhamento" (plus - não interfere no fluxo existente)
            Button btnFollowUp = new Button
            {
                Width = 42,
                Height = 34,
                Text = "\u25B6",
                Font = new Font("Segoe UI Semibold", 12F, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            UiTheme.StyleToolbarIconButton(btnFollowUp);
            btnFollowUp.Click += (s, e) => ShowFollowUpPanel();

            // Botão Sair junto das ações rápidas (mesma linha)
            var btnExit = CreateMenuButton("", SystemIcons.Error.ToBitmap(), destructive: true);
            btnExit.Width = 56;
            btnExit.Height = 28;
            btnExit.Margin = new Padding(0);
            btnExit.Padding = new Padding(0);
            btnExit.TextAlign = ContentAlignment.MiddleCenter;
            btnExit.ImageAlign = ContentAlignment.MiddleCenter;
            btnExit.TextImageRelation = TextImageRelation.Overlay;
            btnExit.Click += (s, e) => Application.Exit();

            var startupToolTip = new ToolTip();
            startupToolTip.SetToolTip(btnStartupOptions, "Configurar funções de inicialização");
            startupToolTip.SetToolTip(btnAppConfigQuick, "Configurar App.config (servidor, rede, banco, site, pastas)");
            startupToolTip.SetToolTip(btnOpenTools, "Abrir Ferramentas (Inventário, Rede, Boot, etc.)");
            startupToolTip.SetToolTip(btnFollowUp, "Acompanhar atendimento (API CPW)");
            startupToolTip.SetToolTip(btnExit, "Sair");

            // Agora ficam no menu (ações rápidas)
            btnFollowUp.Width = btnOpenTools.Width = btnAppConfigQuick.Width = btnStartupOptions.Width = 56;
            btnFollowUp.Height = btnOpenTools.Height = btnAppConfigQuick.Height = btnStartupOptions.Height = 36;
            btnFollowUp.Dock = btnOpenTools.Dock = btnAppConfigQuick.Dock = btnStartupOptions.Dock = DockStyle.Fill;
            btnFollowUp.Margin = btnOpenTools.Margin = btnAppConfigQuick.Margin = btnStartupOptions.Margin = new Padding(6, 0, 6, 0);
            quickActionsTop.Controls.Add(btnFollowUp, 0, 0);
            quickActionsTop.Controls.Add(btnOpenTools, 1, 0);
            quickActionsTop.Controls.Add(btnAppConfigQuick, 2, 0);
            quickActionsTop.Controls.Add(btnStartupOptions, 3, 0);

            // 2ª linha: botão Sair ocupando toda a largura
            btnExit.Dock = DockStyle.Fill;
            quickActions.Controls.Add(btnExit, 0, 2);

            const int progressCardMaxWidth = 520;
            const int progressCardMargin = 16;
            Panel progressCard = new Panel
            {
                Size = new Size(progressCardMaxWidth, 280),
                BackColor = UiTheme.CardBackground,
                BorderStyle = BorderStyle.FixedSingle
            };
            contentPanel.Controls.Add(progressCard);

            int contentW = progressCardMaxWidth - 40;

            Label lblProgressTitle = new Label
            {
                AutoSize = false,
                Left = 16,
                Top = 14,
                Height = 22,
                Text = "Progresso da tarefa atual (ações do menu)",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontBodyBold(10F)
            };
            progressCard.Controls.Add(lblProgressTitle);

            _progressStatusLabel = new Label
            {
                AutoSize = false,
                Left = 16,
                Top = 42,
                Width = 280,
                Height = 20,
                Text = "Aguardando execucao de tarefas...",
                ForeColor = UiTheme.TextSecondary,
                Font = UiTheme.FontBody(9F),
                AutoEllipsis = true
            };
            progressCard.Controls.Add(_progressStatusLabel);

            _progressResultIconLabel = new Label
            {
                AutoSize = false,
                Left = progressCardMaxWidth - 72,
                Top = 40,
                Width = 24,
                Height = 22,
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "...",
                ForeColor = UiTheme.TextSecondary,
                Font = UiTheme.FontBodyBold(10F)
            };
            progressCard.Controls.Add(_progressResultIconLabel);

            _progressPercentLabel = new Label
            {
                AutoSize = false,
                Left = progressCardMaxWidth - 46,
                Top = 42,
                Width = 42,
                Height = 20,
                TextAlign = ContentAlignment.MiddleRight,
                Text = "0%",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontBodyBold(9.5F)
            };
            progressCard.Controls.Add(_progressPercentLabel);

            _progressTrackPanel = new Panel
            {
                Left = 16,
                Top = 68,
                Width = contentW,
                Height = 20,
                BackColor = UiTheme.ProgressTrack
            };
            progressCard.Controls.Add(_progressTrackPanel);

            _progressFillPanel = new Panel
            {
                Left = 0,
                Top = 0,
                Width = 0,
                Height = 20,
                BackColor = UiTheme.ProgressFill
            };
            _progressTrackPanel.Controls.Add(_progressFillPanel);

            Label lblProgressScale = new Label
            {
                AutoSize = false,
                Left = 16,
                Top = 90,
                Width = contentW,
                Height = 16,
                Text = "0%  25%  50%  75%  100%",
                ForeColor = UiTheme.TextSecondary,
                Font = UiTheme.FontBody(7.5F),
                TextAlign = ContentAlignment.MiddleCenter
            };
            progressCard.Controls.Add(lblProgressScale);

            Label lblStartupTitle = new Label
            {
                AutoSize = false,
                Left = 16,
                Top = 114,
                Width = contentW,
                Height = 20,
                Text = "Processos automáticos (ao abrir o instalador)",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontBodyBold(9F)
            };
            progressCard.Controls.Add(lblStartupTitle);

            _startupProcessStatusLabel = new Label
            {
                AutoSize = false,
                Left = 16,
                Top = 136,
                Width = 280,
                Height = 20,
                Text = "Aguardando início automático...",
                ForeColor = UiTheme.TextSecondary,
                Font = UiTheme.FontBody(8.5F),
                AutoEllipsis = true
            };
            progressCard.Controls.Add(_startupProcessStatusLabel);

            _startupProcessPercentLabel = new Label
            {
                AutoSize = false,
                Left = progressCardMaxWidth - 46,
                Top = 136,
                Width = 42,
                Height = 20,
                TextAlign = ContentAlignment.MiddleRight,
                Text = "0%",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontBodyBold(9.5F)
            };
            progressCard.Controls.Add(_startupProcessPercentLabel);

            _startupProcessTrackPanel = new Panel
            {
                Left = 16,
                Top = 158,
                Width = contentW,
                Height = 18,
                BackColor = UiTheme.ProgressTrack
            };
            progressCard.Controls.Add(_startupProcessTrackPanel);

            _startupProcessFillPanel = new Panel
            {
                Left = 0,
                Top = 0,
                Width = 0,
                Height = 18,
                BackColor = UiTheme.ProgressFill
            };
            _startupProcessTrackPanel.Controls.Add(_startupProcessFillPanel);

            Label lblStartupScale = new Label
            {
                AutoSize = false,
                Left = 16,
                Top = 178,
                Width = contentW,
                Height = 16,
                Text = "0%  25%  50%  75%  100%",
                ForeColor = UiTheme.TextSecondary,
                Font = UiTheme.FontBody(7.5F),
                TextAlign = ContentAlignment.MiddleCenter
            };
            progressCard.Controls.Add(lblStartupScale);

            Label lblDownloadStatusTitle = new Label
            {
                AutoSize = false,
                Left = 16,
                Top = 200,
                Width = contentW,
                Height = 18,
                Text = "Status de download / localização",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontBodyBold(9F)
            };
            progressCard.Controls.Add(lblDownloadStatusTitle);

            _downloadStatusLabel = new Label
            {
                AutoSize = false,
                Left = 16,
                Top = 220,
                Width = 280,
                Height = 18,
                Text = "Nenhum download em andamento",
                ForeColor = UiTheme.TextSecondary,
                Font = UiTheme.FontBody(8.5F),
                AutoEllipsis = true
            };
            progressCard.Controls.Add(_downloadStatusLabel);

            _downloadStatusPercentLabel = new Label
            {
                AutoSize = false,
                Left = progressCardMaxWidth - 46,
                Top = 220,
                Width = 42,
                Height = 18,
                TextAlign = ContentAlignment.MiddleRight,
                Text = "—",
                ForeColor = UiTheme.TextSecondary,
                Font = UiTheme.FontBodyBold(9F)
            };
            progressCard.Controls.Add(_downloadStatusPercentLabel);

            _downloadStatusTrackPanel = new Panel
            {
                Left = 16,
                Top = 240,
                Width = contentW,
                Height = 16,
                BackColor = UiTheme.ProgressTrack
            };
            progressCard.Controls.Add(_downloadStatusTrackPanel);

            _downloadStatusFillPanel = new Panel
            {
                Left = 0,
                Top = 0,
                Width = 0,
                Height = 16,
                BackColor = UiTheme.UseDarkTheme ? Color.FromArgb(60, 70, 85) : Color.FromArgb(180, 190, 200)
            };
            _downloadStatusTrackPanel.Controls.Add(_downloadStatusFillPanel);

            Action centerProgressCard = () =>
            {
                int availWidth = contentPanel.ClientSize.Width - (progressCardMargin * 2);
                // Garantir que o card fique APENAS na coluna do meio (nunca ultrapassar o painel central)
                int cardWidth = Math.Min(progressCardMaxWidth, Math.Min(availWidth, Math.Max(280, availWidth)));
                progressCard.Width = cardWidth;
                int contentWidth = cardWidth - 40;
                _progressTrackPanel.Width = contentWidth;
                _startupProcessTrackPanel.Width = contentWidth;
                _downloadStatusTrackPanel.Width = contentWidth;
                lblProgressScale.Width = contentWidth;
                lblStartupTitle.Width = contentWidth;
                lblStartupScale.Width = contentWidth;
                lblDownloadStatusTitle.Width = contentWidth;
                _progressStatusLabel.Width = Math.Max(200, contentWidth - 90);
                _startupProcessStatusLabel.Width = Math.Max(200, contentWidth - 90);
                _downloadStatusLabel.Width = Math.Max(200, contentWidth - 90);
                _progressResultIconLabel.Left = cardWidth - 72;
                _progressPercentLabel.Left = cardWidth - 46;
                _startupProcessPercentLabel.Left = cardWidth - 46;
                _downloadStatusPercentLabel.Left = cardWidth - 46;
                lblProgressTitle.Width = contentWidth;
                int x = Math.Max(progressCardMargin, (contentPanel.ClientSize.Width - progressCard.Width) / 2);
                int y = Math.Max(80, (contentPanel.ClientSize.Height - progressCard.Height) / 2);
                progressCard.Location = new Point(x, y);
            };

            centerProgressCard();
            contentPanel.Resize += (s, e) => centerProgressCard();
            UpdateWorkflowProgress(0, "Aguardando execucao de tarefas...");
            UpdateStartupProcessProgress(0, "Aguardando início automático...");
            UpdateDownloadStatus(0, "Nenhum download em andamento", DownloadStatusDisplay.Idle);

            Label lblHint = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Bottom,
                Height = 40,
                Text = "Dica: acompanhe os detalhes da execução pelo arquivo de log gerado em C:\\Compuword\\Logs.",
                ForeColor = UiTheme.TextSecondary,
                Font = new Font("Segoe UI", 9F, FontStyle.Italic),
                TextAlign = ContentAlignment.MiddleLeft
            };
            contentPanel.Controls.Add(lblHint);

            // Log de memórias por execução
            try
            {
                _hardwareService.LogMemorySlotsToFile();
            }
            catch { /* não bloquear a interface */ }

            this.ResumeLayout();
        }

        private void ShowFollowUpPanel()
        {
            try
            {
                string os = _osService.GetCurrentOS();
                string installationId = "";
                try
                {
                    installationId = _hardwareService.GetInstallationId();
                }
                catch
                {
                    installationId = "";
                }

                using (var f = new FollowUpForm(_cpwApiClient, os, installationId, () => _cpwSync.GetSessaoId(), _cpwSync))
                {
                    f.ShowDialog(this);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Não foi possível abrir o acompanhamento.\r\n\r\n" + ex.Message, "Acompanhamento", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>
        /// Cria um botão do menu lateral (estilo unificado; "Sair" em destaque vermelho).
        /// </summary>
        private Button CreateMenuButton(string text, Image icon, bool destructive = false)
        {
            var button = new Button
            {
                Text = text,
                Image = icon
            };
            UiTheme.StyleNavMenuButton(button, destructive);
            return button;
        }

        /// <summary>
        /// Abre um formulário com lista de ferramentas (layout igual ao Opções de Ativação).
        /// </summary>
        private void ShowDashboardCardsForm()
        {
            using (Form toolsForm = new Form())
            {
                UiTheme.ApplyModalShell(toolsForm);
                toolsForm.Text = "Ferramentas do Sistema";
                toolsForm.Size = new Size(480, 440);
                toolsForm.FormBorderStyle = FormBorderStyle.FixedDialog;
                toolsForm.StartPosition = FormStartPosition.CenterParent;
                toolsForm.MaximizeBox = false;
                toolsForm.MinimizeBox = false;

                var layout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    Padding = new Padding(16, 14, 16, 12),
                    AutoScroll = true
                };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

                Button btnHardware = CreateDialogOptionButton("Inventário de Hardware");
                Button btnStorage = CreateDialogOptionButton("Armazenamento e Backup");
                Button btnNetwork = CreateDialogOptionButton("Rede");
                Button btnMaintenance = CreateDialogOptionButton("Manutenção do Windows");
                Button btnBoot = CreateDialogOptionButton("Boot e Recuperação");
                Button btnReports = CreateDialogOptionButton("Relatórios e Checklist");
                Button btnProcessos = CreateDialogOptionButton("Processos da OS (obrigatórios/feitos)");

                btnHardware.Click += (s, ev) => { toolsForm.Close(); HardwareTile_Click(s, ev); };
                btnStorage.Click += (s, ev) => { toolsForm.Close(); StorageTile_Click(s, ev); };
                btnNetwork.Click += (s, ev) => { toolsForm.Close(); NetworkTile_Click(s, ev); };
                btnMaintenance.Click += (s, ev) => { toolsForm.Close(); MaintenanceTile_Click(s, ev); };
                btnBoot.Click += (s, ev) => { toolsForm.Close(); BootTile_Click(s, ev); };
                btnReports.Click += (s, ev) => { toolsForm.Close(); ReportsTile_Click(s, ev); };
                btnProcessos.Click += (s, ev) =>
                {
                    toolsForm.Close();
                    using (var f = new ProcessosOsForm(_cpwSync, () => _osService.GetCurrentOS()))
                        f.ShowDialog(this);
                };

                int row = 0;
                foreach (Button b in new[] { btnHardware, btnStorage, btnNetwork, btnMaintenance, btnBoot, btnReports, btnProcessos })
                {
                    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    b.Dock = DockStyle.Fill;
                    layout.Controls.Add(b, 0, row++);
                }

                toolsForm.Controls.Add(layout);
                toolsForm.ShowDialog(this);
            }
        }

        // =====================================
        // HANDLERS DOS CARDS DO DASHBOARD
        // =====================================

        private void HardwareTile_Click(object sender, EventArgs e)
        {
            RecordCardActionToday("Inventario");
            BtnCollectHardware_Click(sender, e);
        }

        private void StorageTile_Click(object sender, EventArgs e)
        {
            RecordCardActionToday("Armazenamento");
            ShowStorageAndBackupDialog();
        }

        private void NetworkTile_Click(object sender, EventArgs e)
        {
            RecordCardActionToday("Rede");
            ShowNetworkToolsDialog();
        }

        private void MaintenanceTile_Click(object sender, EventArgs e)
        {
            RecordCardActionToday("Manutencao");
            ShowMaintenanceToolsDialog();
        }

        private void BootTile_Click(object sender, EventArgs e)
        {
            RecordCardActionToday("Boot");
            ShowBootRepairWizard();
        }

        private void ReportsTile_Click(object sender, EventArgs e)
        {
            RecordCardActionToday("Relatorios");
            ShowReportsAndChecklistDialog();
        }

        /// <summary>
        /// Registra que o card foi usado hoje (para exibir "Executado hoje").
        /// </summary>
        private void RecordCardActionToday(string cardId)
        {
            try
            {
                string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
                string os = _osService.GetCurrentOS() ?? "sem_os";
                string file = Path.Combine(logDir, $"DashboardActions_{os}_{DateTime.Now:yyyyMMdd}.txt");
                var lines = File.Exists(file) ? new HashSet<string>(File.ReadAllLines(file)) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (lines.Add(cardId))
                    File.AppendAllText(file, cardId + Environment.NewLine);
            }
            catch { }
        }

        /// <summary>
        /// Verifica se o card foi executado hoje (arquivo DashboardActions_{OS}_{data}.txt).
        /// </summary>
        private bool WasCardExecutedToday(string cardId)
        {
            try
            {
                string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
                string os = _osService.GetCurrentOS() ?? "sem_os";
                string file = Path.Combine(logDir, $"DashboardActions_{os}_{DateTime.Now:yyyyMMdd}.txt");
                if (!File.Exists(file)) return false;
                return File.ReadAllLines(file).Any(l => string.Equals(l.Trim(), cardId, StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }

        // =====================================
        // DIÁLOGOS DE FERRAMENTAS DO DASHBOARD
        // =====================================

        private void ShowStorageAndBackupDialog()
        {
            Form dialog = new Form
            {
                Width = 640,
                Height = 420,
                Text = "Armazenamento e Backup",
                StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false
            };

            DataGridView grid = new DataGridView
            {
                Dock = DockStyle.Top,
                Height = 260,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            grid.Columns.Add("Drive", "Unidade");
            grid.Columns.Add("Label", "Rótulo");
            grid.Columns.Add("Total", "Tamanho (GB)");
            grid.Columns.Add("Used", "Usado (GB)");
            grid.Columns.Add("Free", "Livre (GB)");
            grid.Columns.Add("Percent", "Uso (%)");

            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                    continue;

                long total = drive.TotalSize;
                long free = drive.TotalFreeSpace;
                long used = total - free;
                double totalGb = total / (1024.0 * 1024 * 1024.0);
                double usedGb = used / (1024.0 * 1024 * 1024.0);
                double freeGb = free / (1024.0 * 1024 * 1024.0);
                double percent = total > 0 ? (used * 100.0 / total) : 0;

                grid.Rows.Add(
                    drive.Name,
                    drive.VolumeLabel,
                    totalGb.ToString("F1"),
                    usedGb.ToString("F1"),
                    freeGb.ToString("F1"),
                    percent.ToString("F1"));
            }

            Button btnDisk2Vhd = new Button
            {
                Text = "Abrir Disk2VHD (Backup)",
                Width = 220,
                Height = 32,
                Left = 20,
                Top = 280
            };
            btnDisk2Vhd.Click += (s, e) =>
            {
                StartTaskProgress("Backup com Disk2VHD");
                UpdateWorkflowProgress(20, "Procurando Disk2VHD...");

                // Em x64, priorizar disk2vhd64.exe para evitar erro "Error launching 64-bit version"
                // (o disk2vhd.exe 32-bit tenta lançar o 64-bit e falha se não encontrar no mesmo diretório)
                string[] paths = _systemService.Is64Bit()
                    ? new[] { @"Disk2VHD\disk2vhd64.exe", @"Disk2VHD\disk2vhd.exe", @"disk2vhd64.exe", @"disk2vhd.exe" }
                    : new[] { @"Disk2VHD\disk2vhd.exe", @"disk2vhd.exe" };
                bool launched = LaunchUtilityFromFerramentas(paths, out string launchedPath);

                if (launched)
                {
                    UpdateDownloadStatus(100, "Localizado na pasta - processo concluído sem download", DownloadStatusDisplay.Local);
                    CompleteTaskProgress(TaskFinalStatus.Success, "Disk2VHD aberto");
                    _logService.Log($"Disk2VHD executado a partir de: {launchedPath}", "INFO");
                }
                else
                {
                    CompleteTaskProgress(TaskFinalStatus.Error, "Disk2VHD não encontrado");
                    ShowToolNotFoundWithDownloadOption(
                        "Disk2VHD",
                        "https://learn.microsoft.com/pt-br/sysinternals/downloads/disk2vhd",
                        canAutoDownload: true,
                        "Disk2VHD_DownloadURL",
                        "Disk2VHD",
                        _systemService.Is64Bit()
                            ? new[] { @"Disk2VHD\disk2vhd64.exe", @"Disk2VHD\disk2vhd.exe", @"disk2vhd64.exe", @"disk2vhd.exe" }
                            : new[] { @"Disk2VHD\disk2vhd.exe", @"disk2vhd.exe" });
                }
            };

            Button btnClose = new Button
            {
                Text = "Fechar",
                Width = 100,
                Height = 32,
                Left = dialog.ClientSize.Width - 120,
                Top = 280,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            btnClose.Click += (s, e) => dialog.Close();

            dialog.Controls.Add(grid);
            dialog.Controls.Add(btnDisk2Vhd);
            dialog.Controls.Add(btnClose);
            dialog.ShowDialog();
        }

        private void ShowNetworkToolsDialog()
        {
            string osNumber = _osService.GetCurrentOS() ?? "sem_os";
            Form dialog = new Form
            {
                Width = 480,
                Height = 480,
                Text = "Ferramentas de Rede",
                StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false
            };
            int y = 20;
            Button btnRenewIp = new Button { Text = "Renovar IP (release / renew / flushdns)", Left = 20, Top = y, Width = 420, Height = 36 };
            btnRenewIp.Click += (s, e) =>
            {
                dialog.Close();
                StartTaskProgress("Renovar IP");
                bool r1 = ProcessRunner.ExecuteCommand("ipconfig", "/release", osNumber);
                bool r2 = ProcessRunner.ExecuteCommand("ipconfig", "/renew", osNumber);
                bool r3 = ProcessRunner.ExecuteCommand("ipconfig", "/flushdns", osNumber);
                CompleteTaskProgress(r1 && r2 && r3 ? TaskFinalStatus.Success : TaskFinalStatus.Warning, "Renovar IP concluído");
                MessageBox.Show("Comandos executados. Verifique o log em C:\\Compuword\\Logs.", "Rede", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            y += 48;
            Button btnResetAdapt = new Button { Text = "Reset de adaptadores (ipconfig /all + netsh)", Left = 20, Top = y, Width = 420, Height = 36 };
            btnResetAdapt.Click += (s, e) =>
            {
                dialog.Close();
                StartTaskProgress("Reset adaptadores");
                string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
                Directory.CreateDirectory(logDir);
                string ipAllPath = Path.Combine(logDir, $"{osNumber}_ipconfig_all.txt");
                ProcessRunner.ExecuteCommand("ipconfig", "/all", osNumber);
                if (File.Exists(Path.Combine(logDir, $"{osNumber}_InstallLog.txt")))
                    File.WriteAllText(ipAllPath, File.ReadAllText(Path.Combine(logDir, $"{osNumber}_InstallLog.txt")));
                ProcessRunner.ExecuteCommand("netsh", "winsock reset C:\\Compuword\\winsocklog.txt", osNumber);
                ProcessRunner.ExecuteCommand("netsh", "int ip reset", osNumber);
                ProcessRunner.ExecuteCommand("ipconfig", "/flushdns", osNumber);
                CompleteTaskProgress(TaskFinalStatus.Success, "Reset concluído. Reinicie se necessário.");
                MessageBox.Show("Reset executado. ipconfig /all foi registrado no log. Reinicie o PC se precisar.", "Rede", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            y += 48;
            string[] ipScannerPaths = { @"Advanced_IP_Scanner_2.5.3850.exe", @"IPScan\Advanced_IP_Scanner_2.5.3850.exe", @"Advanced IP Scanner.exe" };
            Button btnIpScanner = new Button { Text = "Abrir Advanced IP Scanner", Left = 20, Top = y, Width = 420, Height = 36 };
            btnIpScanner.Click += (s, ev) =>
            {
                StartTaskProgress("Advanced IP Scanner");
                bool launched = LaunchUtilityFromFerramentas(ipScannerPaths, out string _);
                if (launched) UpdateDownloadStatus(100, "Localizado na pasta - processo concluído sem download", DownloadStatusDisplay.Local);
                CompleteTaskProgress(launched ? TaskFinalStatus.Success : TaskFinalStatus.Error, launched ? "Scanner aberto" : "Scanner não encontrado");
                if (!launched)
                {
                    string url = ConfigurationManager.AppSettings["AdvancedIPScanner_DownloadURL"] ?? "https://www.advanced-ip-scanner.com/br/";
                    ShowToolNotFoundWithDownloadOption("Advanced IP Scanner", url, canAutoDownload: false, null, null, null);
                }
            };
            y += 48;
            Button btnNetshCatalog = new Button { Text = "Netsh: winsock show catalog", Left = 20, Top = y, Width = 420, Height = 36 };
            btnNetshCatalog.Click += (s, e) =>
            {
                ProcessRunner.ExecuteCommand("netsh", "winsock show catalog", osNumber);
                MessageBox.Show("Saída registrada no log.", "Netsh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            y += 44;
            Button btnNetshAudit = new Button { Text = "Netsh: winsock audit trail", Left = 20, Top = y, Width = 420, Height = 36 };
            btnNetshAudit.Click += (s, e) =>
            {
                ProcessRunner.ExecuteCommand("netsh", "winsock audit trail", osNumber);
                MessageBox.Show("Saída registrada no log.", "Netsh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            y += 44;
            Button btnNetshAutotuning = new Button { Text = "Netsh: winsock set autotuning on", Left = 20, Top = y, Width = 420, Height = 36 };
            btnNetshAutotuning.Click += (s, e) =>
            {
                ProcessRunner.ExecuteCommand("netsh", "winsock set autotuning on", osNumber);
                MessageBox.Show("Saída registrada no log.", "Netsh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            y += 44;
            Button btnClose = new Button { Text = "Fechar", Left = 20, Top = y, Width = 100, Height = 32 };
            btnClose.Click += (s, e) => dialog.Close();
            dialog.Controls.Add(btnRenewIp);
            dialog.Controls.Add(btnResetAdapt);
            dialog.Controls.Add(btnIpScanner);
            dialog.Controls.Add(btnNetshCatalog);
            dialog.Controls.Add(btnNetshAudit);
            dialog.Controls.Add(btnNetshAutotuning);
            dialog.Controls.Add(btnClose);
            dialog.ShowDialog();
        }

        private void ShowMaintenanceToolsDialog()
        {
            string osNumber = _osService.GetCurrentOS() ?? "sem_os";
            Form dialog = new Form
            {
                Width = 480,
                Height = 340,
                Text = "Manutenção do Windows",
                StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false
            };
            int y = 20;
            string[] autorunsPaths = { @"Autoruns\Autoruns64.exe", @"Autoruns\Autoruns.exe", @"Autoruns.exe" };
            Button btnAutoruns = new Button { Text = "Abrir Autoruns", Left = 20, Top = y, Width = 420, Height = 36 };
            btnAutoruns.Click += (s, e) =>
            {
                bool launched = LaunchUtilityFromFerramentas(autorunsPaths, out string _);
                if (launched) UpdateDownloadStatus(100, "Localizado na pasta - processo concluído sem download", DownloadStatusDisplay.Local);
                if (!launched) ShowToolNotFoundWithDownloadOption("Autoruns", "https://learn.microsoft.com/pt-br/sysinternals/downloads/autoruns", true, "Autoruns_DownloadURL", "Autoruns", autorunsPaths);
            };
            y += 44;
            string[] procexpPaths = { @"Process Explorer\procexp64.exe", @"Process Explorer\procexp.exe", @"procexp64.exe" };
            Button btnProcExp = new Button { Text = "Abrir Process Explorer", Left = 20, Top = y, Width = 420, Height = 36 };
            btnProcExp.Click += (s, e) =>
            {
                bool launched = LaunchUtilityFromFerramentas(procexpPaths, out string _);
                if (launched) UpdateDownloadStatus(100, "Localizado na pasta - processo concluído sem download", DownloadStatusDisplay.Local);
                if (!launched) ShowToolNotFoundWithDownloadOption("Process Explorer", "https://learn.microsoft.com/pt-br/sysinternals/downloads/process-explorer", true, "ProcessExplorer_DownloadURL", "Process Explorer", procexpPaths);
            };
            y += 44;
            Button btnRepair = new Button { Text = "Reparos básicos (DISM + SFC + cleanmgr)", Left = 20, Top = y, Width = 420, Height = 36 };
            btnRepair.Click += (s, e) =>
            {
                dialog.Close();
                if (MessageBox.Show("DISM e SFC podem demorar vários minutos. Deseja continuar?", "Manutenção", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                StartTaskProgress("Reparos Windows");
                UpdateWorkflowProgress(15, "Executando DISM...");
                ProcessRunner.ExecuteCommand("dism", "/online /cleanup-image /restorehealth", osNumber);
                UpdateWorkflowProgress(50, "Executando SFC...");
                ProcessRunner.ExecuteCommand("sfc", "/scannow", osNumber);
                UpdateWorkflowProgress(85, "Abrindo Limpeza de disco...");
                ProcessRunner.ExecuteCommand("cleanmgr.exe", "/d C:", osNumber);
                CompleteTaskProgress(TaskFinalStatus.Success, "Reparos concluídos");
                MessageBox.Show("DISM, SFC e limpeza de disco foram executados. Verifique o log.", "Manutenção", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            y += 44;
            Button btnVideo4k = new Button { Text = "Teste de vídeo 4K (YouTube)", Left = 20, Top = y, Width = 420, Height = 36 };
            btnVideo4k.Click += (s, e) => Process.Start("https://youtu.be/g4aleWD-DG4");
            y += 44;
            Button btnVideoFhd = new Button { Text = "Teste de vídeo FHD (YouTube)", Left = 20, Top = y, Width = 420, Height = 36 };
            btnVideoFhd.Click += (s, e) => Process.Start("https://youtu.be/2KXJbjckeGM");
            y += 48;
            Button btnClose = new Button { Text = "Fechar", Left = 20, Top = y, Width = 100, Height = 32 };
            btnClose.Click += (s, ev) => dialog.Close();
            dialog.Controls.Add(btnAutoruns);
            dialog.Controls.Add(btnProcExp);
            dialog.Controls.Add(btnRepair);
            dialog.Controls.Add(btnVideo4k);
            dialog.Controls.Add(btnVideoFhd);
            dialog.Controls.Add(btnClose);
            dialog.ShowDialog();
        }

        private void ShowBootRepairWizard()
        {
            Form dialog = new Form
            {
                Width = 460,
                Height = 280,
                Text = "Reparo de Boot (bcdboot)",
                StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false
            };
            Label lblInfo = new Label { Left = 20, Top = 20, Width = 400, Height = 60, Text = "Detecte a letra da unidade do Windows (ex: C:) e a letra da partição de boot (ex: S:).\nExecute bcdboot apenas se souber o que está fazendo." };
            ComboBox cmbWin = new ComboBox { Left = 20, Top = 90, Width = 120 };
            foreach (DriveInfo d in DriveInfo.GetDrives().Where(x => x.IsReady && x.DriveType == DriveType.Fixed))
                cmbWin.Items.Add(d.Name.TrimEnd('\\'));
            if (cmbWin.Items.Count > 0) cmbWin.SelectedIndex = 0;
            ComboBox cmbBoot = new ComboBox { Left = 160, Top = 90, Width = 120 };
            foreach (DriveInfo d in DriveInfo.GetDrives().Where(x => x.IsReady))
                cmbBoot.Items.Add(d.Name.TrimEnd('\\'));
            if (cmbBoot.Items.Count > 0) cmbBoot.SelectedIndex = 0;
            Label l1 = new Label { Left = 20, Top = 70, Text = "Unidade Windows:" };
            Label l2 = new Label { Left = 160, Top = 70, Text = "Unidade Boot:" };
            Button btnRun = new Button { Text = "Executar bcdboot", Left = 20, Top = 140, Width = 180, Height = 32 };
            string osNumber = _osService.GetCurrentOS() ?? "sem_os";
            btnRun.Click += (s, e) =>
            {
                string winDrive = (cmbWin.SelectedItem ?? "C").ToString();
                string bootDrive = (cmbBoot.SelectedItem ?? "C").ToString();
                string args = $"{winDrive}:\\Windows /s {bootDrive}: /L pt-BR /f ALL";
                StartTaskProgress("Reparo de Boot");
                bool ok = ProcessRunner.ExecuteCommand("bcdboot", args, osNumber);
                CompleteTaskProgress(ok ? TaskFinalStatus.Success : TaskFinalStatus.Error, ok ? "bcdboot executado" : "Falha ao executar bcdboot");
                MessageBox.Show(ok ? "Comando bcdboot executado. Reinicie se necessário." : "Verifique os parâmetros e o log.", "Boot", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            };
            Button btnClose = new Button { Text = "Fechar", Left = 220, Top = 140, Width = 100, Height = 32 };
            btnClose.Click += (s, e) => dialog.Close();
            dialog.Controls.Add(lblInfo);
            dialog.Controls.Add(l1);
            dialog.Controls.Add(l2);
            dialog.Controls.Add(cmbWin);
            dialog.Controls.Add(cmbBoot);
            dialog.Controls.Add(btnRun);
            dialog.Controls.Add(btnClose);
            dialog.ShowDialog();
        }

        private void ShowReportsAndChecklistDialog()
        {
            Form dialog = new Form
            {
                Width = 620,
                Height = 640,
                Text = "Relatórios, CPU-Z e Checklist",
                StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false
            };
            int y = 20;
            Button btnCpuZ = new Button { Text = "Gerar relatório CPU-Z", Left = 20, Top = y, Width = 260, Height = 36 };
            btnCpuZ.Click += (s, e) =>
            {
                StartTaskProgress("Relatório CPU-Z");
                bool ok = _hardwareService.RunCPUZ();
                if (ok)
                {
                    string reportsDir = ConfigurationManager.AppSettings["ReportsDir"] ?? @"C:\Compuword\Reports";
                    string path = Path.Combine(reportsDir, $"OS_{_osService.GetCurrentOS() ?? "sem_os"}_CPUZ.txt");
                    if (File.Exists(path))
                        CpwRunSync(() => _cpwSync.SendRelatorioCpuzAsync(path, CancellationToken.None), "CPU-Z manual → API");
                }
                CompleteTaskProgress(ok ? TaskFinalStatus.Success : TaskFinalStatus.Error, ok ? "Relatório CPU-Z gerado" : "Falha ao gerar relatório");
                MessageBox.Show(ok ? "Relatório CPU-Z gerado em C:\\Compuword\\Reports." : "Verifique se o CPU-Z está em C:\\Compuword\\Tools\\CPU-Z.", "CPU-Z", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            };
            Button btnChecklist = new Button { Text = "Ver programas instalados (Checklist)", Left = 300, Top = y, Width = 280, Height = 36 };
            y += 44;
            Button btnMemLog = new Button { Text = "Registrar memórias nesta execução", Left = 20, Top = y, Width = 260, Height = 36 };
            btnMemLog.Click += (s, e) =>
            {
                string path = _hardwareService.LogMemorySlotsToFile();
                try
                {
                    CpwRunSync(() => _cpwSync.SendRelatorioMemoriaAsync(CancellationToken.None), "Memórias → API");
                }
                catch { }
                MessageBox.Show("Log de memórias registrado em:\n" + path, "Memórias", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            Button btnMemHist = new Button { Text = "Ver histórico de memórias", Left = 300, Top = y, Width = 280, Height = 36 };
            btnMemHist.Click += (s, e) =>
            {
                string path = _hardwareService.GetMemoryLogFilePath();
                if (System.IO.File.Exists(path))
                {
                    try
                    {
                        string content = System.IO.File.ReadAllText(path);
                        Form f = new Form { Width = 600, Height = 450, Text = "Histórico de memórias", StartPosition = FormStartPosition.CenterParent };
                        var tb = new TextBox { Multiline = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, ReadOnly = true, Font = new Font("Consolas", 9F) };
                        tb.Text = content;
                        f.Controls.Add(tb);
                        f.ShowDialog();
                    }
                    catch (Exception ex) { MessageBox.Show("Erro ao ler arquivo: " + ex.Message, "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                }
                else
                    MessageBox.Show("Nenhum histórico encontrado. Use \"Registrar memórias nesta execução\" primeiro.", "Memórias", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            y += 44;
            Button btnMemCompare = new Button { Text = "Comparar com última execução", Left = 20, Top = y, Width = 260, Height = 36 };
            btnMemCompare.Click += (s, e) => ShowMemoryCompareDialog();
            y += 44;
            Button btnAssocCliente = new Button { Text = "Associar cliente à OS (API)", Left = 300, Top = y - 44, Width = 280, Height = 36 };
            btnAssocCliente.Click += async (s, e) =>
            {
                try
                {
                    string currentOs = _osService.GetCurrentOS() ?? "";
                    // Usa o mesmo diálogo (OS obrigatório, mas aqui só usaremos os campos de cliente).
                    OsEntryResult entry = InputHelper.ShowOsEntryDialog();
                    if (entry == null) return;
                    await _cpwSync.AssociarClienteOsAsync(currentOs, entry.ClienteNome, entry.ClienteDocumento, CancellationToken.None)
                        .ConfigureAwait(true);
                    MessageBox.Show("Cliente associado à OS com sucesso (API).", "Cliente", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Falha ao associar cliente: " + ex.Message, "Cliente", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            Button btnFinalReport = new Button { Text = "Gerar relatório final (TXT)", Left = 20, Top = y, Width = 260, Height = 36 };
            btnFinalReport.Click += (s, e) =>
            {
                string path = GenerateFinalReport();
                if (!string.IsNullOrEmpty(path))
                    MessageBox.Show("Relatório final salvo em:\n" + path, "Relatório final", MessageBoxButtons.OK, MessageBoxIcon.Information);
                else
                    MessageBox.Show("Erro ao gerar relatório final.", "Relatório final", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            Button btnFinalReportHtml = new Button { Text = "Gerar relatório final (HTML)", Left = 300, Top = y, Width = 260, Height = 36 };
            btnFinalReportHtml.Click += (s, e) =>
            {
                string path = GenerateFinalReportHtml();
                if (!string.IsNullOrEmpty(path))
                    MessageBox.Show("Relatório final HTML salvo em:\n" + path, "Relatório final", MessageBoxButtons.OK, MessageBoxIcon.Information);
                else
                    MessageBox.Show("Erro ao gerar relatório final HTML.", "Relatório final", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            y += 44;
            Label lblFilter = new Label { Text = "Filtrar programas:", Left = 20, Top = y, Width = 120, Height = 22 };
            TextBox txtFilter = new TextBox { Left = 140, Top = y - 2, Width = 440, Height = 24 };
            y += 32;
            DataGridView grid = new DataGridView
            {
                Left = 20,
                Top = y,
                Width = 560,
                Height = 238,
                ReadOnly = false,
                AllowUserToAddRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            y += 248;
            var colRelevante = new DataGridViewCheckBoxColumn { Name = "Relevante", HeaderText = "Relevante", Width = 60 };
            grid.Columns.Add(colRelevante);
            grid.Columns.Add("DisplayName", "Programa");
            grid.Columns.Add("Version", "Versão");
            grid.Columns.Add("InstallDate", "Data instalação");
            grid.Columns.Add("Publisher", "Publicador");
            foreach (DataGridViewColumn col in grid.Columns)
                if (col.Name != "Relevante") col.ReadOnly = true;
            string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
            string osNumber = _osService.GetCurrentOS() ?? "sem_os";
            string relevantPath = Path.Combine(logDir, $"ChecklistRelevant_{osNumber}.txt");
            HashSet<string> LoadRelevantSet()
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (File.Exists(relevantPath))
                {
                    try { foreach (string line in File.ReadAllLines(relevantPath)) if (!string.IsNullOrWhiteSpace(line)) set.Add(line.Trim()); }
                    catch { }
                }
                return set;
            }
            void SaveRelevantSet()
            {
                try
                {
                    var names = new List<string>();
                    foreach (DataGridViewRow row in grid.Rows)
                    {
                        if (row.IsNewRow) continue;
                        object v = row.Cells["Relevante"].Value;
                        if (v is bool b && b)
                        {
                            string name = row.Cells["DisplayName"].Value?.ToString();
                            if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
                        }
                    }
                    Directory.CreateDirectory(logDir);
                    File.WriteAllLines(relevantPath, names, System.Text.Encoding.UTF8);
                }
                catch { }
            }
            void ApplyProgramFilter()
            {
                string f = (txtFilter.Text ?? "").Trim().ToLowerInvariant();
                foreach (DataGridViewRow row in grid.Rows)
                {
                    if (row.IsNewRow) continue;
                    bool show = string.IsNullOrEmpty(f) ||
                        (row.Cells["DisplayName"].Value?.ToString() ?? "").ToLowerInvariant().Contains(f) ||
                        (row.Cells["Publisher"].Value?.ToString() ?? "").ToLowerInvariant().Contains(f);
                    row.Visible = show;
                }
            }
            txtFilter.TextChanged += (s, e) => ApplyProgramFilter();
            btnChecklist.Click += (s, e) =>
            {
                grid.Rows.Clear();
                try
                {
                    var relevantSet = LoadRelevantSet();
                    var dedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    FillChecklistFromUninstallRegistry(grid, relevantSet, dedupe);
                    ApplyProgramFilter();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Erro ao ler registro: " + ex.Message, "Checklist", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            dialog.FormClosing += (s, ev) => SaveRelevantSet();
            Button btnClose = new Button { Text = "Fechar", Left = 20, Top = y, Width = 100, Height = 32 };
            btnClose.Click += (s, ev) => dialog.Close();
            dialog.Controls.Add(btnCpuZ);
            dialog.Controls.Add(btnChecklist);
            dialog.Controls.Add(btnMemLog);
            dialog.Controls.Add(btnMemHist);
            dialog.Controls.Add(btnMemCompare);
            dialog.Controls.Add(btnAssocCliente);
            dialog.Controls.Add(btnFinalReport);
            dialog.Controls.Add(btnFinalReportHtml);
            dialog.Controls.Add(lblFilter);
            dialog.Controls.Add(txtFilter);
            dialog.Controls.Add(grid);
            dialog.Controls.Add(btnClose);
            dialog.ShowDialog();
        }

        private void ShowMemoryCompareDialog()
        {
            var current = _hardwareService.GetMemorySlotsWithSerials();
            string path = _hardwareService.GetMemoryLogFilePath();
            var previous = new List<CPW.MainInstaller.Data.Models.MemorySlotInfo>();
            if (System.IO.File.Exists(path))
            {
                try
                {
                    string[] lines = System.IO.File.ReadAllLines(path);
                    for (int i = lines.Length - 1; i >= 0; i--)
                    {
                        if (lines[i].Trim() == "---")
                        {
                            for (int j = i - 1; j >= 0; j--)
                            {
                                string ln = lines[j];
                                if (ln.StartsWith("\tSlot="))
                                {
                                    var m = new CPW.MainInstaller.Data.Models.MemorySlotInfo();
                                    foreach (string part in ln.Split('\t'))
                                    {
                                        if (part.StartsWith("Slot=")) m.Slot = part.Substring(5).Trim();
                                        else if (part.StartsWith("CapacityMB=")) { long cap; if (long.TryParse(part.Substring(10), out cap)) m.CapacityMB = cap; }
                                        else if (part.StartsWith("SpeedMHz=")) { uint sp; if (uint.TryParse(part.Substring(9), out sp)) m.SpeedMHz = sp; }
                                        else if (part.StartsWith("Serial=")) m.SerialNumber = part.Substring(7).Trim();
                                    }
                                    previous.Insert(0, m);
                                }
                                else break;
                            }
                            break;
                        }
                    }
                }
                catch { }
            }
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== Última execução (log) ===");
            foreach (var p in previous)
                sb.AppendLine($"  {p.Slot}: {p.CapacityMB} MB, {p.SpeedMHz} MHz, Série: {p.SerialNumber}");
            sb.AppendLine();
            sb.AppendLine("=== Execução atual ===");
            foreach (var c in current)
                sb.AppendLine($"  {c.Slot}: {c.CapacityMB} MB, {c.SpeedMHz} MHz, Série: {c.SerialNumber}");
            sb.AppendLine();
            bool same = previous.Count == current.Count;
            if (same)
            {
                for (int i = 0; i < current.Count; i++)
                {
                    if (i >= previous.Count || previous[i].Slot != current[i].Slot || previous[i].SerialNumber != current[i].SerialNumber)
                    { same = false; break; }
                }
            }
            sb.AppendLine(same ? "Conclusão: configuração de memória igual à última execução." : "Conclusão: houve alteração (troca de módulo, posição ou quantidade).");
            Form f = new Form { Width = 520, Height = 400, Text = "Comparar memórias", StartPosition = FormStartPosition.CenterParent };
            var tb = new TextBox { Multiline = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, ReadOnly = true, Font = new Font("Consolas", 9F) };
            tb.Text = sb.ToString();
            f.Controls.Add(tb);
            f.ShowDialog();
        }

        /// <summary>
        /// Gera relatório final TXT (item 3.9): inventário de hardware (com séries/RAM), logs, programas instalados, referências CPU-Z.
        /// </summary>
        /// <returns>Caminho do arquivo gerado ou null em caso de erro.</returns>
        private string GenerateFinalReport()
        {
            string osNumber = _osService.GetCurrentOS() ?? "sem_os";
            string reportsDir = ConfigurationManager.AppSettings["ReportsDir"] ?? @"C:\Compuword\Reports";
            string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
            Directory.CreateDirectory(reportsDir);
            string fileName = $"RelatorioFinal_OS_{osNumber}_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
            string filePath = Path.Combine(reportsDir, fileName);
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("========== RELATÓRIO FINAL - COMPUWORD WORKSTATION INSTALLER ==========");
                sb.AppendLine($"Gerado em: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"OS: {osNumber} | Computador: {Environment.MachineName} | Usuário: {Environment.UserName}");
                sb.AppendLine();

                HardwareInfo basic = _hardwareService.CollectHardwareInfo();
                HardwareSerialsInfo serials = _hardwareService.CollectHardwareSerialsInfo();
                sb.AppendLine("--- 1. INVENTÁRIO DE HARDWARE (resumo) ---");
                sb.AppendLine($"Processador: {basic.Processor}");
                sb.AppendLine($"Memória total: {basic.MemoryGB} GB");
                sb.AppendLine($"Disco: {basic.DiskCapacityGB} GB | GPU: {basic.GPU}");
                sb.AppendLine($"Placa-mãe: {basic.Motherboard}");
                sb.AppendLine($"Identificador da instalação: {serials.InstallationId}");
                sb.AppendLine();
                sb.AppendLine("--- 2. MEMÓRIA RAM (slots e números de série) ---");
                foreach (var m in serials.MemorySlots)
                    sb.AppendLine($"  {m.Slot}: {m.CapacityMB} MB, {m.SpeedMHz} MHz, Série: {m.SerialNumber}, Fabricante: {m.Manufacturer}");
                sb.AppendLine();
                sb.AppendLine("--- 3. DISCOS (modelo e série) ---");
                foreach (var d in serials.Disks)
                    sb.AppendLine($"  {d.Model} | Série: {d.Serial}");
                sb.AppendLine();
                sb.AppendLine("--- 4. PLACAS DE REDE (MAC) ---");
                foreach (var n in serials.NetworkAdapters)
                    sb.AppendLine($"  {n.Name}: {n.MacAddress}");
                sb.AppendLine();
                sb.AppendLine("--- 5. LOGS E ARQUIVOS DE REFERÊNCIA ---");
                sb.AppendLine($"Log de instalação: {Path.Combine(logDir, osNumber + "_InstallLog.txt")}");
                sb.AppendLine($"Auditoria CPU-Z (CSV, colunas + JSON na última coluna): {Path.Combine(logDir, osNumber + "_CPUZ_audit.csv")}");
                sb.AppendLine($"Auditoria CPU-Z (JSONL, uma linha JSON por execução): {Path.Combine(logDir, osNumber + "_CPUZ_audit.jsonl")}");
                sb.AppendLine($"Software instalado por esta sessão (resumo): {Path.Combine(logDir, "SoftwareInstalled_" + osNumber + ".txt")}");
                sb.AppendLine($"Log de memórias: {_hardwareService.GetMemoryLogFilePath()}");
                string registerPath = Path.Combine(logDir, "CPUZ_Reports_Register.txt");
                if (File.Exists(registerPath))
                {
                    foreach (string regLine in File.ReadAllLines(registerPath))
                    {
                        if (regLine.Contains(osNumber))
                        {
                            string[] parts = regLine.Split('\t');
                            sb.AppendLine("  Relatório CPU-Z: " + (parts.Length >= 3 ? parts[2] : regLine));
                        }
                    }
                }
                sb.AppendLine();
                sb.AppendLine("--- 6. PROGRAMAS INSTALADOS (registro) ---");
                var programs = new List<string>();
                var programDedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                CollectProgramsFromRegistry(programs, programDedupe);
                foreach (string p in programs)
                    sb.AppendLine("  " + p);
                sb.AppendLine();
                sb.AppendLine("========== FIM DO RELATÓRIO ==========");
                File.WriteAllText(filePath, sb.ToString(), System.Text.Encoding.UTF8);
                return filePath;
            }
            catch (Exception ex)
            {
                _logService?.Log($"Erro ao gerar relatório final: {ex.Message}", "ERRO");
                return null;
            }
        }

        private const string UninstallRegistryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        /// <summary>
        /// Lista desinstaladores em HKLM/HKCU com visão 64 e 32 bits (evita perder Chrome e outros MSI x64 quando o processo era WOW64).
        /// </summary>
        private static void FillChecklistFromUninstallRegistry(DataGridView grid, HashSet<string> relevantSet, HashSet<string> dedupe)
        {
            foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(UninstallRegistryPath))
                        {
                            if (baseKey == null) continue;
                            foreach (string name in baseKey.GetSubKeyNames())
                            {
                                try
                                {
                                    using (RegistryKey k = baseKey.OpenSubKey(name))
                                    {
                                        if (k == null) continue;
                                        object dn = k.GetValue("DisplayName");
                                        if (dn == null || string.IsNullOrWhiteSpace(dn.ToString())) continue;
                                        string displayName = dn.ToString();
                                        string version = k.GetValue("DisplayVersion")?.ToString() ?? "";
                                        string date = k.GetValue("InstallDate")?.ToString() ?? "";
                                        string pub = k.GetValue("Publisher")?.ToString() ?? "";
                                        string dedupeKey = displayName + "\x1F" + version;
                                        if (dedupe.Contains(dedupeKey)) continue;
                                        dedupe.Add(dedupeKey);
                                        bool relevant = relevantSet != null && relevantSet.Contains(displayName);
                                        grid.Rows.Add(relevant, displayName, version, date, pub);
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }
        }

        private static void CollectProgramsFromRegistry(List<string> outLines, HashSet<string> dedupe)
        {
            foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(UninstallRegistryPath))
                        {
                            if (baseKey == null) continue;
                            foreach (string name in baseKey.GetSubKeyNames())
                            {
                                try
                                {
                                    using (RegistryKey k = baseKey.OpenSubKey(name))
                                    {
                                        if (k == null) continue;
                                        object dn = k.GetValue("DisplayName");
                                        if (dn == null || string.IsNullOrWhiteSpace(dn.ToString())) continue;
                                        string displayName = dn.ToString();
                                        string version = k.GetValue("DisplayVersion")?.ToString() ?? "";
                                        string date = k.GetValue("InstallDate")?.ToString() ?? "";
                                        string pub = k.GetValue("Publisher")?.ToString() ?? "";
                                        string dedupeKey = displayName + "\x1F" + version;
                                        if (dedupe.Contains(dedupeKey)) continue;
                                        dedupe.Add(dedupeKey);
                                        outLines.Add($"{displayName}; Versão: {version}; Data: {date}; {pub}");
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }
        }

        /// <summary>
        /// Gera relatório final em HTML (mesmo conteúdo do TXT, formato HTML para visualização no navegador).
        /// </summary>
        private string GenerateFinalReportHtml()
        {
            string osNumber = _osService.GetCurrentOS() ?? "sem_os";
            string reportsDir = ConfigurationManager.AppSettings["ReportsDir"] ?? @"C:\Compuword\Reports";
            string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
            Directory.CreateDirectory(reportsDir);
            string fileName = $"RelatorioFinal_OS_{osNumber}_{DateTime.Now:yyyyMMdd_HHmmss}.html";
            string filePath = Path.Combine(reportsDir, fileName);
            try
            {
                HardwareInfo basic = _hardwareService.CollectHardwareInfo();
                HardwareSerialsInfo serials = _hardwareService.CollectHardwareSerialsInfo();
                var programs = new List<string>();
                var programDedupeHtml = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                CollectProgramsFromRegistry(programs, programDedupeHtml);

                var sb = new System.Text.StringBuilder();
                sb.AppendLine("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><title>Relatório Final - Compuword</title>");
                sb.AppendLine("<style>body{font-family:Segoe UI,Arial,sans-serif;margin:24px;background:#f5f7fa;}");
                sb.AppendLine("h1{color:#193a62;} h2{color:#2d5a87;margin-top:20px;} table{border-collapse:collapse;width:100%;margin-top:8px;}");
                sb.AppendLine("th,td{border:1px solid #ccc;padding:8px;text-align:left;} th{background:#193a62;color:#fff;}");
                sb.AppendLine(".meta{color:#555;margin-bottom:20px;} ul{margin:4px 0;} li{margin:4px 0;}</style></head><body>");
                sb.AppendLine("<h1>Relatório Final - Compuword Workstation Installer</h1>");
                sb.AppendLine($"<p class=\"meta\">Gerado em: {DateTime.Now:yyyy-MM-dd HH:mm:ss} | OS: {osNumber} | Computador: {Environment.MachineName} | Usuário: {Environment.UserName}</p>");

                Func<string, string> enc = s => string.IsNullOrEmpty(s) ? "" : s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
                sb.AppendLine("<h2>1. Inventário de Hardware (resumo)</h2><ul>");
                sb.AppendLine($"<li>Processador: {enc(basic.Processor)}</li>");
                sb.AppendLine($"<li>Memória total: {basic.MemoryGB} GB</li>");
                sb.AppendLine($"<li>Disco: {basic.DiskCapacityGB} GB | GPU: {enc(basic.GPU)}</li>");
                sb.AppendLine($"<li>Placa-mãe: {enc(basic.Motherboard)}</li>");
                sb.AppendLine($"<li>Identificador da instalação: {enc(serials.InstallationId)}</li></ul>");

                sb.AppendLine("<h2>2. Memória RAM (slots e números de série)</h2><table><tr><th>Slot</th><th>Capacidade (MB)</th><th>Velocidade (MHz)</th><th>Série</th><th>Fabricante</th></tr>");
                foreach (var m in serials.MemorySlots)
                    sb.AppendLine($"<tr><td>{enc(m.Slot)}</td><td>{m.CapacityMB}</td><td>{m.SpeedMHz}</td><td>{enc(m.SerialNumber)}</td><td>{enc(m.Manufacturer)}</td></tr>");
                sb.AppendLine("</table>");

                sb.AppendLine("<h2>3. Discos (modelo e série)</h2><table><tr><th>Modelo</th><th>Série</th></tr>");
                foreach (var d in serials.Disks)
                    sb.AppendLine($"<tr><td>{enc(d.Model)}</td><td>{enc(d.Serial)}</td></tr>");
                sb.AppendLine("</table>");

                sb.AppendLine("<h2>4. Placas de rede (MAC)</h2><ul>");
                foreach (var n in serials.NetworkAdapters)
                    sb.AppendLine($"<li>{enc(n.Name)}: {enc(n.MacAddress)}</li>");
                sb.AppendLine("</ul>");

                sb.AppendLine("<h2>5. Logs e arquivos de referência</h2><ul>");
                sb.AppendLine($"<li>Log de instalação: {enc(Path.Combine(logDir, osNumber + "_InstallLog.txt"))}</li>");
                sb.AppendLine($"<li>Auditoria CPU-Z (CSV + coluna json): {enc(Path.Combine(logDir, osNumber + "_CPUZ_audit.csv"))}</li>");
                sb.AppendLine($"<li>Auditoria CPU-Z (JSONL): {enc(Path.Combine(logDir, osNumber + "_CPUZ_audit.jsonl"))}</li>");
                sb.AppendLine($"<li>Log de memórias: {enc(_hardwareService.GetMemoryLogFilePath())}</li>");
                string registerPath = Path.Combine(logDir, "CPUZ_Reports_Register.txt");
                if (File.Exists(registerPath))
                {
                    foreach (string regLine in File.ReadAllLines(registerPath))
                    {
                        if (regLine.Contains(osNumber))
                        {
                            string[] parts = regLine.Split('\t');
                            sb.AppendLine("<li>Relatório CPU-Z: " + enc(parts.Length >= 3 ? parts[2] : regLine) + "</li>");
                        }
                    }
                }
                sb.AppendLine("</ul>");

                sb.AppendLine("<h2>6. Programas instalados (registro)</h2><table><tr><th>Programa / Versão / Data / Publicador</th></tr>");
                foreach (string p in programs)
                    sb.AppendLine($"<tr><td>{enc(p)}</td></tr>");
                sb.AppendLine("</table>");
                sb.AppendLine("<p><em>Fim do relatório.</em></p></body></html>");

                File.WriteAllText(filePath, sb.ToString(), System.Text.Encoding.UTF8);
                return filePath;
            }
            catch (Exception ex)
            {
                _logService?.Log($"Erro ao gerar relatório final HTML: {ex.Message}", "ERRO");
                return null;
            }
        }

        /// <summary>
        /// Cria um grupo de menu lateral com título e área interna para botões.
        /// </summary>
        private Panel CreateMenuGroupPanel(string title, out FlowLayoutPanel bodyPanel)
        {
            Panel groupPanel = new Panel
            {
                Width = 330,
                Height = 1, // altura será ajustada automaticamente pelo FlowLayoutPanel
                Margin = new Padding(0, 0, 0, 12),
                BackColor = Color.Transparent
            };

            Label lblGroupTitle = new Label
            {
                AutoSize = false,
                Text = title,
                ForeColor = Color.FromArgb(25, 58, 98),
                Font = new Font("Segoe UI Semibold", 10.5F, FontStyle.Bold),
                Left = 4,
                Top = 0,
                Width = 320,
                Height = 22
            };
            groupPanel.Controls.Add(lblGroupTitle);

            bodyPanel = new FlowLayoutPanel
            {
                Left = 0,
                Top = 24,
                Width = 330,
                Height = 1,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0),
                Padding = new Padding(0, 4, 0, 0)
            };
            groupPanel.Controls.Add(bodyPanel);
            groupPanel.AutoSize = true;
            groupPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            return groupPanel;
        }

        private void InitializeStartupRuntimeStatuses()
        {
            foreach (string task in AllStartupTasks)
            {
                if (!IsStartupTaskEnabled(task))
                {
                    _startupTaskRuntimeStatus[task] = "Desabilitado";
                }
                else if (HasTaskRunToday(task))
                {
                    _startupTaskRuntimeStatus[task] = "Já executado hoje";
                }
                else
                {
                    _startupTaskRuntimeStatus[task] = "Pendente";
                }
            }
        }

        private Dictionary<string, bool> GetDefaultStartupOptions()
        {
            return new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            {
                [StartupTaskPrepareCompuword] = true,
                [StartupTaskConfigureOemWallpaper] = true,
                [StartupTaskValidateEnvironment] = true,
                [StartupTaskValidateDateTime] = true,
                [StartupTaskInstallStandardApps] = false,
                [StartupTaskAutoHardware] = true
            };
        }

        private Dictionary<string, bool> GetDefaultStartupStandardAppSelection()
        {
            var d = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (ActionOptionItem item in GetStandardInstallTargets())
                d[item.Key] = true;
            return d;
        }

        private List<string> GetDefaultStartupTaskOrder()
        {
            return new List<string>(AllStartupTasks);
        }

        private void LoadStartupConfiguration()
        {
            _startupOptions = GetDefaultStartupOptions();
            _startupStandardAppSelection = GetDefaultStartupStandardAppSelection();
            _startupTaskOrder = GetDefaultStartupTaskOrder();
            _startupTaskLastRunDates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            _startupTaskForceRunToday = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (!File.Exists(StartupOptionsFilePath))
                    return;

                foreach (string rawLine in File.ReadAllLines(StartupOptionsFilePath))
                {
                    if (string.IsNullOrWhiteSpace(rawLine))
                        continue;

                    string trimmed = rawLine.Trim();
                    if (trimmed.StartsWith("#"))
                        continue;

                    if (!trimmed.Contains("="))
                        continue;

                    string[] parts = trimmed.Split(new[] { '=' }, 2);
                    if (parts.Length != 2) continue;

                    string key = parts[0].Trim();
                    string value = parts[1].Trim();

                    if (_startupOptions.ContainsKey(key))
                    {
                        _startupOptions[key] = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }

                    if (key.StartsWith("enabled.", StringComparison.OrdinalIgnoreCase))
                    {
                        string task = key.Substring("enabled.".Length);
                        if (_startupOptions.ContainsKey(task))
                            _startupOptions[task] = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }

                    if (string.Equals(key, "order", StringComparison.OrdinalIgnoreCase))
                    {
                        List<string> fileOrder = value
                            .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(v => v.Trim())
                            .Where(v => AllStartupTasks.Contains(v, StringComparer.OrdinalIgnoreCase))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        if (fileOrder.Count > 0)
                            _startupTaskOrder = NormalizeStartupTaskOrder(fileOrder);

                        continue;
                    }

                    if (key.StartsWith("last_run.", StringComparison.OrdinalIgnoreCase))
                    {
                        string task = key.Substring("last_run.".Length);
                        if (!AllStartupTasks.Contains(task, StringComparer.OrdinalIgnoreCase))
                            continue;

                        if (DateTime.TryParse(value, out DateTime parsedDate))
                            _startupTaskLastRunDates[task] = parsedDate.Date;

                        continue;
                    }

                    if (key.StartsWith("force_run.", StringComparison.OrdinalIgnoreCase))
                    {
                        string task = key.Substring("force_run.".Length);
                        if (!AllStartupTasks.Contains(task, StringComparer.OrdinalIgnoreCase))
                            continue;

                        bool force = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                        if (force)
                            _startupTaskForceRunToday.Add(task);
                        else
                            _startupTaskForceRunToday.Remove(task);
                        continue;
                    }

                    if (key.StartsWith("standard_app.", StringComparison.OrdinalIgnoreCase))
                    {
                        string appKey = key.Substring("standard_app.".Length);
                        if (_startupStandardAppSelection != null && _startupStandardAppSelection.ContainsKey(appKey))
                            _startupStandardAppSelection[appKey] = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha ao ler opções de inicialização: {ex.Message}", "AVISO");
            }
        }

        private void SaveStartupOptions()
        {
            try
            {
                string dir = Path.GetDirectoryName(StartupOptionsFilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);

                var lines = new List<string>
                {
                    "# startup-options.ini",
                    "# 1 = habilitado, 0 = desabilitado",
                    "# ordem é executada de cima para baixo",
                    $"order={string.Join(",", NormalizeStartupTaskOrder(_startupTaskOrder))}"
                };

                foreach (string item in AllStartupTasks)
                {
                    bool enabled = _startupOptions.ContainsKey(item) && _startupOptions[item];
                    lines.Add($"enabled.{item}={(enabled ? "1" : "0")}");

                    DateTime lastRunDate = _startupTaskLastRunDates.ContainsKey(item)
                        ? _startupTaskLastRunDates[item]
                        : DateTime.MinValue;
                    lines.Add($"last_run.{item}={(lastRunDate == DateTime.MinValue ? string.Empty : lastRunDate.ToString("yyyy-MM-dd"))}");

                    bool forceRun = _startupTaskForceRunToday.Contains(item);
                    lines.Add($"force_run.{item}={(forceRun ? "1" : "0")}");
                }

                if (_startupStandardAppSelection != null)
                {
                    lines.Add("# aplicativos do pacote padrão (quando install_standard_apps estiver ativo)");
                    foreach (var kv in _startupStandardAppSelection.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                        lines.Add($"standard_app.{kv.Key}={(kv.Value ? "1" : "0")}");
                }

                File.WriteAllLines(StartupOptionsFilePath, lines);
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha ao salvar opções de inicialização: {ex.Message}", "AVISO");
            }
        }

        private List<string> NormalizeStartupTaskOrder(IEnumerable<string> sourceOrder)
        {
            var normalized = new List<string>();

            if (sourceOrder != null)
            {
                foreach (string task in sourceOrder)
                {
                    if (AllStartupTasks.Contains(task, StringComparer.OrdinalIgnoreCase)
                        && !normalized.Contains(task, StringComparer.OrdinalIgnoreCase))
                    {
                        normalized.Add(task);
                    }
                }
            }

            foreach (string task in AllStartupTasks)
            {
                if (!normalized.Contains(task, StringComparer.OrdinalIgnoreCase))
                    normalized.Add(task);
            }

            return normalized;
        }

        private bool IsStartupTaskEnabled(string taskKey)
        {
            return _startupOptions != null
                && _startupOptions.ContainsKey(taskKey)
                && _startupOptions[taskKey];
        }

        private bool HasTaskRunToday(string taskKey)
        {
            if (_startupTaskLastRunDates == null || string.IsNullOrWhiteSpace(taskKey))
                return false;

            if (!_startupTaskLastRunDates.TryGetValue(taskKey, out DateTime lastRunDate))
                return false;

            return lastRunDate.Date == DateTime.Today;
        }

        private bool ShouldRunStartupTaskToday(string taskKey, out string reason)
        {
            reason = "execução permitida";

            if (!IsStartupTaskEnabled(taskKey))
            {
                reason = "desabilitado";
                return false;
            }

            if (_startupTaskForceRunToday != null && _startupTaskForceRunToday.Contains(taskKey))
            {
                reason = "execução solicitada manualmente";
                return true;
            }

            if (HasTaskRunToday(taskKey))
            {
                reason = "já executado hoje (aguardando solicitação manual)";
                return false;
            }

            return true;
        }

        private void MarkStartupTaskExecutedToday(string taskKey)
        {
            if (string.IsNullOrWhiteSpace(taskKey))
                return;

            _startupTaskLastRunDates[taskKey] = DateTime.Today;
            _startupTaskForceRunToday.Remove(taskKey);
            SaveStartupOptions();
        }

        private string GetStartupTaskDisplayName(string taskKey)
        {
            if (string.Equals(taskKey, StartupTaskPrepareCompuword, StringComparison.OrdinalIgnoreCase))
                return "Preparar estrutura local (C:\\Compuword)";
            if (string.Equals(taskKey, StartupTaskConfigureOemWallpaper, StringComparison.OrdinalIgnoreCase))
                return "Configurar OEM e Wallpaper";
            if (string.Equals(taskKey, StartupTaskValidateEnvironment, StringComparison.OrdinalIgnoreCase))
                return "Validar ambiente (timezone/servidor)";
            if (string.Equals(taskKey, StartupTaskValidateDateTime, StringComparison.OrdinalIgnoreCase))
                return "Validar data e hora";
            if (string.Equals(taskKey, StartupTaskInstallStandardApps, StringComparison.OrdinalIgnoreCase))
                return "Instalar programas padrões (seleção)";
            if (string.Equals(taskKey, StartupTaskAutoHardware, StringComparison.OrdinalIgnoreCase))
                return "Coleta automática de hardware (CPU-Z)";
            return taskKey;
        }

        private void SetStartupTaskRuntimeStatus(string taskKey, string status)
        {
            if (string.IsNullOrWhiteSpace(taskKey))
                return;

            _startupTaskRuntimeStatus[taskKey] = string.IsNullOrWhiteSpace(status) ? "Pendente" : status;
        }

        private List<string> BuildStartupStatusLines()
        {
            var orderedKeys = NormalizeStartupTaskOrder(_startupTaskOrder);

            var lines = new List<string>();
            foreach (string key in orderedKeys)
            {
                string state = _startupTaskRuntimeStatus.ContainsKey(key)
                    ? _startupTaskRuntimeStatus[key]
                    : (IsStartupTaskEnabled(key) ? (HasTaskRunToday(key) ? "Já executado hoje" : "Pendente") : "Desabilitado");
                lines.Add($"{GetStartupTaskDisplayName(key)} -> {state}");
            }

            return lines;
        }

        private void ShowStartupOptionsDialog()
        {
            Form dialog = new Form
            {
                Text = "Configurar Inicialização Automática",
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                Width = 760,
                Height = 780,
                BackColor = UiTheme.ModalBackground,
                Font = UiTheme.FontBody(),
                AutoScaleMode = AutoScaleMode.Dpi
            };

            Label title = new Label
            {
                Left = 16,
                Top = 14,
                Width = 720,
                Height = 28,
                Text = "Selecione o que inicia com o aplicativo",
                Font = new Font("Segoe UI Semibold", 12F, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary
            };
            dialog.Controls.Add(title);

            CheckedListBox checkedList = new CheckedListBox
            {
                Left = 16,
                Top = 52,
                Width = 720,
                Height = 100,
                CheckOnClick = true,
                Font = UiTheme.FontBody(9.5F),
                BackColor = UiTheme.CardBackground,
                ForeColor = UiTheme.TextPrimary
            };
            dialog.Controls.Add(checkedList);

            var taskKeys = NormalizeStartupTaskOrder(_startupTaskOrder);

            foreach (string key in taskKeys)
            {
                checkedList.Items.Add(new StartupTaskOptionItem
                {
                    Key = key,
                    Label = GetStartupTaskDisplayName(key)
                }, IsStartupTaskEnabled(key));
            }

            Label orderTitle = new Label
            {
                Left = 16,
                Top = 160,
                Width = 460,
                Height = 24,
                Text = "Ordem de execução no startup (de cima para baixo)",
                Font = new Font("Segoe UI Semibold", 10.5F, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary
            };
            dialog.Controls.Add(orderTitle);

            ListBox orderList = new ListBox
            {
                Left = 16,
                Top = 188,
                Width = 580,
                Height = 110,
                SelectionMode = SelectionMode.One,
                Font = UiTheme.FontBody(9.25F),
                BackColor = UiTheme.CardBackground,
                ForeColor = UiTheme.TextPrimary
            };
            foreach (string key in taskKeys)
            {
                orderList.Items.Add(new StartupTaskOptionItem
                {
                    Key = key,
                    Label = GetStartupTaskDisplayName(key)
                });
            }
            if (orderList.Items.Count > 0)
                orderList.SelectedIndex = 0;
            dialog.Controls.Add(orderList);

            Button btnMoveUp = new Button
            {
                Left = 610,
                Top = 188,
                Width = 126,
                Height = 30,
                Text = "Subir"
            };
            UiTheme.StyleSecondaryActionButton(btnMoveUp, width: 126, height: 30);
            btnMoveUp.Click += (s, e) =>
            {
                int idx = orderList.SelectedIndex;
                if (idx <= 0) return;
                object item = orderList.Items[idx];
                orderList.Items.RemoveAt(idx);
                orderList.Items.Insert(idx - 1, item);
                orderList.SelectedIndex = idx - 1;
            };
            dialog.Controls.Add(btnMoveUp);

            Button btnMoveDown = new Button
            {
                Left = 610,
                Top = 226,
                Width = 126,
                Height = 30,
                Text = "Descer"
            };
            UiTheme.StyleSecondaryActionButton(btnMoveDown, width: 126, height: 30);
            btnMoveDown.Click += (s, e) =>
            {
                int idx = orderList.SelectedIndex;
                if (idx < 0 || idx >= orderList.Items.Count - 1) return;
                object item = orderList.Items[idx];
                orderList.Items.RemoveAt(idx);
                orderList.Items.Insert(idx + 1, item);
                orderList.SelectedIndex = idx + 1;
            };
            dialog.Controls.Add(btnMoveDown);

            Button btnRequestToday = new Button
            {
                Left = 610,
                Top = 264,
                Width = 126,
                Height = 56,
                Text = "Solicitar\nexecução hoje"
            };
            UiTheme.StyleSecondaryActionButton(btnRequestToday, width: 126, height: 56);
            btnRequestToday.Click += (s, e) =>
            {
                int idx = orderList.SelectedIndex;
                if (idx < 0) return;
                StartupTaskOptionItem selected = orderList.Items[idx] as StartupTaskOptionItem;
                if (selected == null) return;

                _startupOptions[selected.Key] = true;
                for (int i = 0; i < checkedList.Items.Count; i++)
                {
                    StartupTaskOptionItem chkItem = checkedList.Items[i] as StartupTaskOptionItem;
                    if (chkItem != null && string.Equals(chkItem.Key, selected.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        checkedList.SetItemChecked(i, true);
                        break;
                    }
                }

                _startupTaskForceRunToday.Add(selected.Key);
                SetStartupTaskRuntimeStatus(selected.Key, "Solicitado para executar hoje");
                SaveStartupOptions();
                MessageBox.Show(
                    $"A tarefa '{selected.Label}' foi marcada para executar novamente hoje no próximo início.",
                    "Solicitação registrada",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            };
            dialog.Controls.Add(btnRequestToday);

            Label lblStdAppsTitle = new Label
            {
                Left = 16,
                Top = 308,
                Width = 720,
                Height = 36,
                Text = "Programas padrão a instalar no startup — marque quais aplicativos do pacote padrão instalar quando a opção \"Instalar programas padrões (seleção)\" estiver ativa na lista acima.",
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                ForeColor = UiTheme.TextSecondary
            };
            dialog.Controls.Add(lblStdAppsTitle);

            CheckedListBox stdAppsList = new CheckedListBox
            {
                Left = 16,
                Top = 348,
                Width = 720,
                Height = 120,
                CheckOnClick = true,
                Font = UiTheme.FontBody(9.25F),
                BackColor = UiTheme.CardBackground,
                ForeColor = UiTheme.TextPrimary
            };
            if (_startupStandardAppSelection == null)
                _startupStandardAppSelection = GetDefaultStartupStandardAppSelection();
            foreach (ActionOptionItem opt in GetStandardInstallTargets())
            {
                bool chk = _startupStandardAppSelection.TryGetValue(opt.Key, out bool v) && v;
                stdAppsList.Items.Add(new ActionOptionItem { Key = opt.Key, Label = opt.Label }, chk);
            }
            dialog.Controls.Add(stdAppsList);

            Label statusTitle = new Label
            {
                Left = 16,
                Top = 476,
                Width = 720,
                Height = 24,
                Text = "Status atual das funções",
                Font = new Font("Segoe UI Semibold", 10.5F, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary
            };
            dialog.Controls.Add(statusTitle);

            ListBox statusList = new ListBox
            {
                Left = 16,
                Top = 504,
                Width = 720,
                Height = 120,
                Font = UiTheme.FontBody(9.25F),
                BackColor = UiTheme.CardBackground,
                ForeColor = UiTheme.TextPrimary
            };
            dialog.Controls.Add(statusList);

            Action refreshStatus = () =>
            {
                statusList.Items.Clear();
                foreach (string line in BuildStartupStatusLines())
                    statusList.Items.Add(line);
            };
            refreshStatus();

            Button btnRefresh = new Button
            {
                Left = 16,
                Top = 632,
                Width = 110,
                Height = 28,
                Text = "Atualizar"
            };
            UiTheme.StyleSecondaryActionButton(btnRefresh, width: 110, height: 28);
            btnRefresh.Click += (s, e) => refreshStatus();
            dialog.Controls.Add(btnRefresh);

            Button btnSave = new Button
            {
                Left = 508,
                Top = 632,
                Width = 110,
                Height = 28,
                Text = "Salvar"
            };
            UiTheme.StylePrimaryActionButton(btnSave, width: 110, height: 28);
            btnSave.Click += (s, e) =>
            {
                for (int i = 0; i < checkedList.Items.Count; i++)
                {
                    StartupTaskOptionItem item = checkedList.Items[i] as StartupTaskOptionItem;
                    if (item == null) continue;

                    _startupOptions[item.Key] = checkedList.GetItemChecked(i);
                    if (!_startupOptions[item.Key])
                        SetStartupTaskRuntimeStatus(item.Key, "Desabilitado");
                    else if (string.Equals(_startupTaskRuntimeStatus[item.Key], "Desabilitado", StringComparison.OrdinalIgnoreCase))
                        SetStartupTaskRuntimeStatus(item.Key, "Pendente");
                }

                for (int i = 0; i < stdAppsList.Items.Count; i++)
                {
                    ActionOptionItem ai = stdAppsList.Items[i] as ActionOptionItem;
                    if (ai == null || _startupStandardAppSelection == null) continue;
                    _startupStandardAppSelection[ai.Key] = stdAppsList.GetItemChecked(i);
                }

                _startupTaskOrder = new List<string>();
                foreach (var obj in orderList.Items)
                {
                    StartupTaskOptionItem item = obj as StartupTaskOptionItem;
                    if (item != null)
                        _startupTaskOrder.Add(item.Key);
                }
                _startupTaskOrder = NormalizeStartupTaskOrder(_startupTaskOrder);

                SaveStartupOptions();
                _logService.Log("Configuração de inicialização automática atualizada pelo usuário.", "INFO");
                MessageBox.Show(
                    "Configuração salva com sucesso.\nA ordem e os itens selecionados serão aplicados no próximo início do aplicativo.",
                    "Inicialização",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                dialog.DialogResult = DialogResult.OK;
                dialog.Close();
            };
            dialog.Controls.Add(btnSave);

            Button btnCancel = new Button
            {
                Left = 626,
                Top = 632,
                Width = 110,
                Height = 28,
                Text = "Cancelar"
            };
            UiTheme.StyleSecondaryActionButton(btnCancel, width: 110, height: 28);
            btnCancel.Click += (s, e) => dialog.Close();
            dialog.Controls.Add(btnCancel);

            dialog.ShowDialog(this);
        }

        /// <summary>
        /// Atualiza o acompanhamento visual dos processos executados no startup.
        /// </summary>
        private void UpdateStartupProcessProgress(int value, string status, Color? fillColor = null)
        {
            if (IsDisposed)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke((System.Windows.Forms.MethodInvoker)(() =>
                        UpdateStartupProcessProgress(value, status, fillColor)));
                }
                catch
                {
                    // Ignora quando a UI já está em processo de fechamento.
                }
                return;
            }

            int normalized = Math.Max(0, Math.Min(100, value));

            if (_startupProcessTrackPanel != null && _startupProcessFillPanel != null)
            {
                int fillWidth = (_startupProcessTrackPanel.Width * normalized) / 100;
                _startupProcessFillPanel.Width = Math.Max(0, fillWidth);
                _startupProcessFillPanel.BackColor = fillColor ?? Color.FromArgb(31, 111, 235);
            }

            if (_startupProcessPercentLabel != null)
                _startupProcessPercentLabel.Text = $"{normalized}%";

            if (_startupProcessStatusLabel != null)
            {
                _startupProcessStatusLabel.Text = string.IsNullOrWhiteSpace(status)
                    ? "Aguardando início automático..."
                    : status;
                _startupProcessStatusLabel.ForeColor = fillColor.HasValue
                    ? fillColor.Value
                    : Color.FromArgb(87, 106, 130);
            }
        }

        /// <summary>
        /// Atualiza a barra de status de download/localização.
        /// </summary>
        /// <param name="value">Percentual (0-100).</param>
        /// <param name="status">Texto de status.</param>
        /// <param name="mode">Modo visual: Idle (cinza), Local (verde), Downloading (azul).</param>
        private void UpdateDownloadStatus(int value, string status, DownloadStatusDisplay mode)
        {
            if (IsDisposed)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke((MethodInvoker)(() => UpdateDownloadStatus(value, status, mode)));
                }
                catch { }
                return;
            }

            int normalized = Math.Max(0, Math.Min(100, value));

            if (_downloadStatusTrackPanel != null && _downloadStatusFillPanel != null)
            {
                int fillWidth = (_downloadStatusTrackPanel.Width * normalized) / 100;
                _downloadStatusFillPanel.Width = Math.Max(0, fillWidth);
                _downloadStatusFillPanel.BackColor = mode == DownloadStatusDisplay.Local
                    ? Color.FromArgb(29, 150, 96)
                    : mode == DownloadStatusDisplay.Downloading
                        ? Color.FromArgb(31, 111, 235)
                        : Color.FromArgb(180, 190, 200);
            }

            if (_downloadStatusPercentLabel != null)
                _downloadStatusPercentLabel.Text = mode == DownloadStatusDisplay.Idle ? "—" : $"{normalized}%";

            if (_downloadStatusLabel != null)
            {
                _downloadStatusLabel.Text = string.IsNullOrWhiteSpace(status)
                    ? "Nenhum download em andamento"
                    : status;
                _downloadStatusLabel.ForeColor = mode == DownloadStatusDisplay.Local
                    ? Color.FromArgb(24, 111, 73)
                    : mode == DownloadStatusDisplay.Downloading
                        ? Color.FromArgb(55, 86, 125)
                        : Color.FromArgb(114, 132, 154);
            }

            this.Refresh();
            Application.DoEvents();
        }

        /// <summary>
        /// Cria um card de status para a barra lateral.
        /// </summary>
        /// <param name="onClick">Se fornecido, o card torna-se clicável e abre a ação ao clicar.</param>
        private Panel CreateStatusCard(string title, string value, Image icon, EventHandler onClick = null)
        {
            Panel card = new Panel
            {
                Width = 264,
                Height = 92,
                Margin = new Padding(0, 0, 0, 10),
                BackColor = UiTheme.CardBackground,
                BorderStyle = BorderStyle.FixedSingle
            };

            PictureBox picture = new PictureBox
            {
                Image = icon,
                SizeMode = PictureBoxSizeMode.StretchImage,
                Left = 12,
                Top = 14,
                Width = 32,
                Height = 32
            };

            Label lblCardTitle = new Label
            {
                Text = title,
                ForeColor = UiTheme.TextSecondary,
                Font = UiTheme.FontBody(9F),
                Left = 54,
                Top = 14,
                Width = 198,
                Height = 18
            };

            Label lblCardValue = new Label
            {
                Text = value,
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontBodyBold(10.5F),
                Left = 54,
                Top = 36,
                Width = 198,
                Height = 42
            };

            card.Controls.Add(picture);
            card.Controls.Add(lblCardTitle);
            card.Controls.Add(lblCardValue);

            if (onClick != null)
            {
                card.Cursor = Cursors.Hand;
                card.Click += onClick;
                picture.Click += onClick;
                lblCardTitle.Click += onClick;
                lblCardValue.Click += onClick;
            }

            return card;
        }

        /// <summary>
        /// Abre a pasta do servidor no Explorer. Usa TryAccessUncWithCredentials (net use … /user:Script.cpw@cpw).
        /// </summary>
        private void OpenServerFolder()
        {
            string path = _systemService.GetServerFolderPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                MessageBox.Show("Pasta de rede não configurada.", "Compuword", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!_systemService.TryAccessUncWithCredentials(path, out string detail))
            {
                MessageBox.Show(
                    $"Não foi possível acessar a pasta de rede (SMB).\n\n{detail}\n\nVerifique se o compartilhamento está online e a rede está disponível.",
                    "Pasta de rede indisponível",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            try
            {
                Process.Start("explorer.exe", path);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Erro ao abrir pasta: {ex.Message}", "Compuword", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Abre a documentação Swagger da CPW API no navegador (ApiBaseUrl + /docs).
        /// </summary>
        private void OpenCpwApiDocs()
        {
            try
            {
                string baseUrl = (_cpwApiClient?.GetBaseUrl() ?? "http://127.0.0.1:8000").TrimEnd('/');
                Process.Start(baseUrl + "/docs");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Não foi possível abrir o navegador: " + ex.Message, "API", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>
        /// Cria um card grande de segmento (dashboard central) com acento colorido.
        /// </summary>
        /// <param name="accentColor">Cor da faixa lateral do card (opcional).</param>
        private Panel CreateSegmentCard(string title, string description, Image icon, EventHandler onClick = null, string summaryLine = null, bool executedToday = false, string actionButtonText = null, Color? accentColor = null)
        {
            bool hasSummary = !string.IsNullOrWhiteSpace(summaryLine);
            bool hasButton = !string.IsNullOrWhiteSpace(actionButtonText);
            Color accent = accentColor ?? Color.FromArgb(31, 111, 235);
            Panel card = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(2),
                BackColor = Color.White,
                Padding = new Padding(0),
                BorderStyle = BorderStyle.FixedSingle,
                MinimumSize = new Size(120, 58)
            };

            Panel accentBar = new Panel
            {
                Dock = DockStyle.Left,
                Width = 4,
                BackColor = accent
            };
            card.Controls.Add(accentBar);

            PictureBox picture = new PictureBox
            {
                Image = icon,
                SizeMode = PictureBoxSizeMode.StretchImage,
                Left = 8,
                Top = 2,
                Width = 18,
                Height = 18
            };

            const int leftMargin = 32;
            const int rightMargin = 58;

            Label lblSegmentTitle = new Label
            {
                Text = title,
                ForeColor = Color.FromArgb(25, 58, 98),
                BackColor = Color.White,
                Font = new Font("Segoe UI Semibold", 8.5F, FontStyle.Bold),
                Left = leftMargin,
                Top = 1,
                Height = 14,
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            Label lblSegmentDescription = new Label
            {
                Text = description,
                ForeColor = Color.FromArgb(87, 106, 130),
                BackColor = Color.White,
                Font = new Font("Segoe UI", 7F, FontStyle.Regular),
                Left = leftMargin,
                Top = 15,
                Height = 18,
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            void UpdateCardLabelWidths()
            {
                int w = Math.Max(100, card.ClientSize.Width - leftMargin - rightMargin);
                lblSegmentTitle.Width = w;
                lblSegmentDescription.Width = w;
            }
            card.Resize += (s, ev) => UpdateCardLabelWidths();
            UpdateCardLabelWidths();

            card.Controls.Add(picture);
            card.Controls.Add(lblSegmentTitle);
            card.Controls.Add(lblSegmentDescription);
            lblSegmentTitle.BringToFront();
            lblSegmentDescription.BringToFront();

            if (executedToday)
            {
                Label lblExecuted = new Label
                {
                    Text = "Executado hoje",
                    ForeColor = Color.FromArgb(48, 147, 114),
                    Font = new Font("Segoe UI", 7.5F, FontStyle.Regular),
                    AutoSize = true,
                    Anchor = AnchorStyles.Top | AnchorStyles.Right,
                    Top = 2
                };
                lblExecuted.Left = Math.Max(0, card.ClientSize.Width - 68);
                card.Resize += (s, ev) => { if (card.ClientSize.Width > 0) lblExecuted.Left = card.ClientSize.Width - 68; };
                card.Controls.Add(lblExecuted);
                if (onClick != null) lblExecuted.Click += onClick;
            }

            if (hasSummary)
            {
                Label lblSummary = new Label
                {
                    Text = summaryLine,
                    ForeColor = Color.FromArgb(100, 120, 140),
                    Font = new Font("Segoe UI", 7F, FontStyle.Regular),
                    Left = leftMargin,
                Top = 36,
                Height = 10,
                    AutoEllipsis = true,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
                };
                card.Resize += (s, ev) => { lblSummary.Width = Math.Max(100, card.ClientSize.Width - leftMargin - rightMargin); };
                lblSummary.Width = Math.Max(100, card.ClientSize.Width - leftMargin - rightMargin);
                card.Controls.Add(lblSummary);
                if (onClick != null)
                    lblSummary.Click += onClick;
            }

            if (hasButton && onClick != null)
            {
                Button btnOpen = new Button
                {
                    Text = actionButtonText,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = accent,
                    ForeColor = Color.White,
                    Font = new Font("Segoe UI", 7F),
                    Width = 50,
                    Height = 18,
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Right
                };
                btnOpen.FlatAppearance.BorderSize = 0;
                void PosButton() { btnOpen.Left = Math.Max(0, card.ClientSize.Width - 54); btnOpen.Top = Math.Max(0, card.ClientSize.Height - 20); }
                card.Resize += (s, ev) => PosButton();
                PosButton();
                btnOpen.Click += (s, ev) => onClick(s, ev);
                card.Controls.Add(btnOpen);
            }

            if (onClick != null)
            {
                card.Cursor = Cursors.Hand;
                card.Click += onClick;
                picture.Click += onClick;
                lblSegmentTitle.Click += onClick;
                lblSegmentDescription.Click += onClick;
            }

            return card;
        }

        // =====================================
        // EVENTOS DOS BOTÕES DO MENU
        // =====================================

        /// <summary>
        /// Evento: Instalar Programas Padrões
        /// </summary>
        private void BtnStandardApps_Click(object sender, EventArgs e)
        {
            var options = new List<ActionOptionItem>
            {
                new ActionOptionItem { Key = "install", Label = "Instalar pacote padrão" },
                new ActionOptionItem { Key = "oem", Label = "Configurar OEM / Wallpaper" },
                new ActionOptionItem { Key = "temp", Label = "Limpeza de temporários" },
                new ActionOptionItem { Key = "deep", Label = "Limpeza completa integrada" },
                new ActionOptionItem { Key = "remove-default", Label = "Remover apps padrão do Windows" }
            };

            ActionSelectionResult selected = ShowActionSelectionDialog(
                "Padrões - Instalar / Limpar",
                "Marque as ações que deseja executar nesta categoria.",
                options,
                new[] { "install", "oem" },
                GetStandardInstallTargets());

            if (selected == null || selected.SelectedActions.Count == 0)
            {
                CompleteTaskProgress(TaskFinalStatus.Warning, "Instalação Padrão cancelada");
                return;
            }

            StartTaskProgress("Instalação Padrão");
            int step = 0;
            int total = selected.SelectedActions.Count + 1;
            bool anySuccess = false;
            bool allSuccess = true;

            if (selected.SelectedActions.Contains("install"))
            {
                step++;
                UpdateWorkflowProgress((step * 100) / total, "Instalando pacote padrão...");
                CpwRunSync(
                    () => _cpwSync.SendInteracaoAsync("install_standard", "iniciado", "Instalação padrão iniciada", CancellationToken.None),
                    "install_standard início");
                bool ok = selected.SelectedInstallApps.Count > 0
                    ? _installationService.ExecuteSelectiveInstallation(InstallationType.Standard, selected.SelectedInstallApps)
                    : _installationService.ExecuteInstallation(InstallationType.Standard);
                anySuccess |= ok;
                allSuccess &= ok;
                if (selected.SelectedInstallApps.Count > 0)
                {
                    foreach (string k in selected.SelectedInstallApps)
                    {
                        CpwRunSync(
                            () => _cpwSync.SendInstalacaoAsync(k, k, ok, null, CancellationToken.None),
                            "instalação " + k);
                    }
                }
                CpwRunSync(
                    () => _cpwSync.SendInteracaoAsync(
                        "install_standard",
                        ok ? "sucesso" : "falha",
                        ok ? "Instalação padrão concluída" : "Instalação padrão concluída com falhas",
                        CancellationToken.None),
                    "install_standard fim");
                SyncInventarioToApi();
            }

            if (selected.SelectedActions.Contains("oem"))
            {
                step++;
                UpdateWorkflowProgress((step * 100) / total, "Aplicando OEM / Wallpaper...");
                bool ok = _installationService.ConfigureOEMAndWallpaper();
                anySuccess |= ok;
                allSuccess &= ok;
            }

            if (selected.SelectedActions.Contains("temp"))
            {
                step++;
                UpdateWorkflowProgress((step * 100) / total, "Executando limpeza de temporários...");
                bool ok = _updateService.RunTempCleanup();
                anySuccess |= ok;
                allSuccess &= ok;
            }

            if (selected.SelectedActions.Contains("deep"))
            {
                step++;
                UpdateWorkflowProgress((step * 100) / total, "Executando limpeza completa integrada...");
                bool ok = _updateService.RunDeepCleanup();
                anySuccess |= ok;
                allSuccess &= ok;
            }

            if (selected.SelectedActions.Contains("remove-default"))
            {
                step++;
                UpdateWorkflowProgress((step * 100) / total, "Removendo apps padrão do Windows...");
                bool ok = selected.SelectedDefaultApps.Count > 0
                    ? _installationService.RemoveSelectedDefaultWindowsApps(selected.SelectedDefaultApps)
                    : _installationService.RemoveDefaultWindowsApps();
                anySuccess |= ok;
                allSuccess &= ok;
            }

            UpdateWorkflowProgress(95, "Registrando resultado na CPW API...");
            if (_cpwSync.IsEnabled())
            {
                string outcome = allSuccess ? "Sucesso" : (anySuccess ? "Parcial" : "Falha");
                string st = allSuccess ? "sucesso" : (anySuccess ? "parcial" : "falha");
                CpwRunSync(
                    () => _cpwSync.SendInteracaoAsync("execucao_padrao", st, $"Instalação padrão — {outcome}", CancellationToken.None),
                    "execucao_padrao resumo");
            }

            if (allSuccess) ShowResult("Instalação Padrão", TaskFinalStatus.Success);
            else if (anySuccess) ShowResult("Instalação Padrão", TaskFinalStatus.Warning);
            else ShowResult("Instalação Padrão", TaskFinalStatus.Error);
        }

        /// <summary>
        /// Evento: Instalar Programas para Desenvolvedor
        /// </summary>
        private void BtnDevApps_Click(object sender, EventArgs e)
        {
            var options = new List<ActionOptionItem>
            {
                new ActionOptionItem { Key = "install", Label = "Instalar pacote de desenvolvimento" },
                new ActionOptionItem { Key = "temp", Label = "Limpeza de temporários" },
                new ActionOptionItem { Key = "deep", Label = "Limpeza completa integrada" },
                new ActionOptionItem { Key = "remove-default", Label = "Remover apps padrão do Windows" }
            };

            ActionSelectionResult selected = ShowActionSelectionDialog(
                "Desenvolvimento - Instalar / Limpar",
                "Marque as ações que deseja executar nesta categoria.",
                options,
                new[] { "install" },
                GetDeveloperInstallTargets());

            if (selected == null || selected.SelectedActions.Count == 0)
            {
                CompleteTaskProgress(TaskFinalStatus.Warning, "Instalação Desenvolvedor cancelada");
                return;
            }

            StartTaskProgress("Instalação Desenvolvedor");
            int step = 0;
            int total = selected.SelectedActions.Count + 1;
            bool anySuccess = false;
            bool allSuccess = true;

            if (selected.SelectedActions.Contains("install"))
            {
                step++;
                UpdateWorkflowProgress((step * 100) / total, "Instalando ferramentas de desenvolvedor...");
                CpwRunSync(
                    () => _cpwSync.SendInteracaoAsync("install_developer", "iniciado", "Instalação desenvolvedor iniciada", CancellationToken.None),
                    "install_developer início");
                bool ok = selected.SelectedInstallApps.Count > 0
                    ? _installationService.ExecuteSelectiveInstallation(InstallationType.Developer, selected.SelectedInstallApps)
                    : _installationService.ExecuteInstallation(InstallationType.Developer);
                anySuccess |= ok;
                allSuccess &= ok;
                if (selected.SelectedInstallApps.Count > 0)
                {
                    foreach (string k in selected.SelectedInstallApps)
                    {
                        CpwRunSync(
                            () => _cpwSync.SendInstalacaoAsync(k, k, ok, null, CancellationToken.None),
                            "instalação " + k);
                    }
                }
                CpwRunSync(
                    () => _cpwSync.SendInteracaoAsync(
                        "install_developer",
                        ok ? "sucesso" : "falha",
                        ok ? "Instalação desenvolvedor concluída" : "Instalação desenvolvedor concluída com falhas",
                        CancellationToken.None),
                    "install_developer fim");
                SyncInventarioToApi();
            }
            if (selected.SelectedActions.Contains("temp"))
            {
                step++;
                UpdateWorkflowProgress((step * 100) / total, "Executando limpeza de temporários...");
                bool ok = _updateService.RunTempCleanup();
                anySuccess |= ok;
                allSuccess &= ok;
            }
            if (selected.SelectedActions.Contains("deep"))
            {
                step++;
                UpdateWorkflowProgress((step * 100) / total, "Executando limpeza completa integrada...");
                bool ok = _updateService.RunDeepCleanup();
                anySuccess |= ok;
                allSuccess &= ok;
            }
            if (selected.SelectedActions.Contains("remove-default"))
            {
                step++;
                UpdateWorkflowProgress((step * 100) / total, "Removendo apps padrão do Windows...");
                bool ok = selected.SelectedDefaultApps.Count > 0
                    ? _installationService.RemoveSelectedDefaultWindowsApps(selected.SelectedDefaultApps)
                    : _installationService.RemoveDefaultWindowsApps();
                anySuccess |= ok;
                allSuccess &= ok;
            }

            UpdateWorkflowProgress(95, "Registrando resultado na CPW API...");
            if (_cpwSync.IsEnabled())
            {
                string outcome = allSuccess ? "Sucesso" : (anySuccess ? "Parcial" : "Falha");
                string st = allSuccess ? "sucesso" : (anySuccess ? "parcial" : "falha");
                CpwRunSync(
                    () => _cpwSync.SendInteracaoAsync("execucao_developer", st, $"Instalação desenvolvedor — {outcome}", CancellationToken.None),
                    "execucao_developer resumo");
            }
            if (allSuccess) ShowResult("Instalação Desenvolvedor", TaskFinalStatus.Success);
            else if (anySuccess) ShowResult("Instalação Desenvolvedor", TaskFinalStatus.Warning);
            else ShowResult("Instalação Desenvolvedor", TaskFinalStatus.Error);
        }

        /// <summary>
        /// Evento: Configurar OEM e Papel de Parede
        /// </summary>
        private void BtnConfigureOEM_Click(object sender, EventArgs e)
        {
            if (ConfirmAction("Deseja configurar OEM e Papel de Parede?"))
            {
                StartTaskProgress("Configuração OEM/Wallpaper");
                UpdateWorkflowProgress(30, "Aplicando identidade OEM...");
                bool success = _installationService.ConfigureOEMAndWallpaper();
                ShowResult("Configuração OEM/Wallpaper", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            }
            else
            {
                CompleteTaskProgress(TaskFinalStatus.Warning, "Configuração OEM/Wallpaper cancelada");
            }
        }

        /// <summary>
        /// Evento: Coletar Hardware
        /// </summary>
        private void BtnCollectHardware_Click(object sender, EventArgs e)
        {
            StartTaskProgress("Coleta de Hardware");
            UpdateWorkflowProgress(20, "Executando CPU-Z...");

            // Executa CPU-Z
            bool cpuzSuccess = _hardwareService.RunCPUZ();
            if (cpuzSuccess)
            {
                string reportsDir = ConfigurationManager.AppSettings["ReportsDir"] ?? @"C:\Compuword\Reports";
                string path = Path.Combine(reportsDir, $"OS_{_osService.GetCurrentOS() ?? "sem_os"}_CPUZ.txt");
                if (File.Exists(path))
                    CpwRunSync(() => _cpwSync.SendRelatorioCpuzAsync(path, CancellationToken.None), "CPU-Z → API (menu)");
            }

            UpdateWorkflowProgress(55, "Coletando informações de hardware...");

            // Coleta informações de hardware
            HardwareInfo hardware = _hardwareService.CollectHardwareInfo();
            _hardwareService.SaveHardwareSerialsSnapshotToFile();

            UpdateWorkflowProgress(72, "Enviando para CPW API (homologação)...");

            CpwRunSync(
                () => _cpwSync.SendInteracaoAsync(
                    "hardware",
                    "iniciado",
                    "Coleta manual de hardware (menu) iniciada",
                    CancellationToken.None),
                "hardware início (manual)");
            CpwHardwareSendApis(
                cpuzSuccess,
                hardware,
                "Coleta manual de hardware concluída (API)",
                "Coleta manual concluída com avisos (API)");

            UpdateWorkflowProgress(82, "Sincronizando com CPW API...");

            bool cpwApi = _cpwSync != null && _cpwSync.IsEnabled();

            // Mostra resumo
            string summary = $"Processador: {hardware.Processor}\n" +
                           $"Memória RAM: {hardware.MemoryGB} GB\n" +
                           $"Disco: {hardware.DiskCapacityGB} GB\n" +
                           $"GPU: {hardware.GPU}\n" +
                           $"Placa Mãe: {hardware.Motherboard}\n" +
                           $"Arquitetura: {hardware.Architecture}\n\n" +
                           $"CPW API → SQL Server: " +
                           (cpwApi ? "dados enviados na etapa anterior (relatorio_hardware / relatorio_cpuz). Veja Acompanhamento." : "desligada (EnableCpwApiSync=false).");

            MessageBox.Show(summary, "Hardware Coletado", MessageBoxButtons.OK, MessageBoxIcon.Information);

            if (cpuzSuccess)
            {
                CompleteTaskProgress(TaskFinalStatus.Success, "Coleta de hardware concluida");
            }
            else
            {
                CompleteTaskProgress(TaskFinalStatus.Warning, "Coleta de hardware concluida com avisos");
            }
        }

        /// <summary>
        /// Evento: Opções de Ativação
        /// </summary>
        private void BtnActivation_Click(object sender, EventArgs e)
        {
            using (Form activationDialog = new Form())
            {
                UiTheme.ApplyModalShell(activationDialog);
                activationDialog.Width = 480;
                activationDialog.Height = 560;
                activationDialog.Text = "Opções de Ativação";
                activationDialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                activationDialog.StartPosition = FormStartPosition.CenterParent;
                activationDialog.MaximizeBox = false;
                activationDialog.MinimizeBox = false;

                var layout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    Padding = new Padding(16, 14, 16, 12),
                    AutoScroll = true
                };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            Button btnToolkit = CreateDialogOptionButton("Abrir Menu MAS (interativo)");
            Button btnHwid = CreateDialogOptionButton("HWID - Ativar Windows (automático)");
            Button btnOhook = CreateDialogOptionButton("Ohook - Ativar Office (automático)");
            Button btnOnlineKms = CreateDialogOptionButton("Online KMS - Windows + Office (automático)");
            Button btnTsforge = CreateDialogOptionButton("TSforge - Windows + Office + ESU (automático)");
            Button btnWindows = CreateDialogOptionButton("Ativar Windows (Servidor)");
            Button btnOffice = CreateDialogOptionButton("Ativar Office (Servidor)");
            Button btnKmsLocal = CreateDialogOptionButton("Ativar Windows Enterprise (KMS Local)");
            Button btnDiscoverKms = CreateDialogOptionButton("Descobrir Host de Licenciamento");
            Button btnGetWindowsKey = CreateDialogOptionButton("Recuperar Chave do Windows");
            Button btnCheckStatus = CreateDialogOptionButton("Verificar Status de Ativação");

            btnToolkit.Click += (s, ev) =>
            {
                activationDialog.Close();
                StartTaskProgress("Ativação Toolkit Local");
                UpdateWorkflowProgress(35, "Abrindo menu interativo...");
                bool success = _activationService.ActivateViaLocalToolkit();
                if (!success)
                    _logService.Log("Ativação Menu MAS (interativo): falhou — nenhum script local encontrado (ativaw10-w11.bat ou ativacao.ps1 em Scripts/Ferramentas).", "ERRO");
                ShowResult("Ativação Toolkit Local", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnHwid.Click += (s, ev) => { activationDialog.Close(); RunActivationInBackground("HWID - Windows", () => _activationService.ActivateWindowsHWID()); };
            btnOhook.Click += (s, ev) => { activationDialog.Close(); RunActivationInBackground("Ohook - Office", () => _activationService.ActivateOfficeOhook()); };
            btnOnlineKms.Click += (s, ev) => { activationDialog.Close(); RunActivationInBackground("Online KMS", () => _activationService.ActivateOnlineKMS()); };
            btnTsforge.Click += (s, ev) => { activationDialog.Close(); RunActivationInBackground("TSforge", () => _activationService.ActivateTSforge()); };

            btnWindows.Click += (s, ev) =>
            {
                activationDialog.Close();
                StartTaskProgress("Ativação Windows");
                UpdateWorkflowProgress(35, "Executando rotina de ativação do Windows...");
                bool success = _activationService.ActivateWindows();
                if (!success)
                    _logService.Log("Ativar Windows (Servidor): falhou — ver log para caminho de ActivateWindows.bat e detalhes.", "ERRO");
                ShowResult("Ativação Windows", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnOffice.Click += (s, ev) =>
            {
                activationDialog.Close();
                StartTaskProgress("Ativação Office");
                UpdateWorkflowProgress(35, "Executando rotina de ativação do Office...");
                bool success = _activationService.ActivateOffice();
                if (!success)
                    _logService.Log("Ativar Office (Servidor): falhou — ver log para caminho de ActivateOffice.bat e detalhes.", "ERRO");
                ShowResult("Ativação Office", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnKmsLocal.Click += (s, ev) =>
            {
                activationDialog.Close();
                StartTaskProgress("Ativação Windows KMS Local");
                UpdateWorkflowProgress(35, "Executando script KMS local...");
                bool success = _activationService.ActivateWindowsEnterpriseKmsLocal();
                if (!success)
                    _logService.Log("Ativar Windows Enterprise (KMS Local): falhou — script .bat não encontrado ou não iniciou. Ver mensagens acima no log.", "ERRO");
                ShowResult("Ativação KMS Local", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnDiscoverKms.Click += (s, ev) =>
            {
                StartTaskProgress("Descoberta de Host KMS");
                UpdateWorkflowProgress(45, "Consultando host de licenciamento...");
                string hostResult = _activationService.DiscoverKmsHost();
                CompleteTaskProgress(TaskFinalStatus.Success, "Host KMS consultado");
                MessageBox.Show(hostResult, "Host de Licenciamento", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            btnGetWindowsKey.Click += (s, ev) =>
            {
                StartTaskProgress("Recuperação da Chave Windows");
                UpdateWorkflowProgress(45, "Executando script para ler chave...");
                string keyResult = _activationService.GetWindowsProductKey();
                CompleteTaskProgress(TaskFinalStatus.Success, "Chave do Windows consultada");
                MessageBox.Show(keyResult, "Chave do Windows", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            btnCheckStatus.Click += (s, ev) =>
            {
                StartTaskProgress("Verificação de Ativação");
                UpdateWorkflowProgress(40, "Consultando status de ativação...");
                string status = _activationService.CheckWindowsActivationStatus();
                CompleteTaskProgress(TaskFinalStatus.Success, "Status de ativação consultado");
                MessageBox.Show(status, "Status de Ativação", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

                int row = 0;
                foreach (Button b in new[]
                         {
                             btnToolkit, btnHwid, btnOhook, btnOnlineKms, btnTsforge, btnWindows, btnOffice, btnKmsLocal,
                             btnDiscoverKms, btnGetWindowsKey, btnCheckStatus
                         })
                {
                    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    b.Dock = DockStyle.Fill;
                    layout.Controls.Add(b, 0, row++);
                }

                activationDialog.Controls.Add(layout);
                activationDialog.ShowDialog(this);
            }
        }

        /// <summary>
        /// Executa ativação automática em background para não travar a UI.
        /// </summary>
        private void RunActivationInBackground(string label, Func<bool> activationFunc)
        {
            StartTaskProgress($"Ativação {label}");
            UpdateWorkflowProgress(20, $"Executando {label}...");
            string osLog = _osService.GetCurrentOS() ?? "sem_os";
            System.Threading.Tasks.Task.Run(() =>
            {
                bool success = false;
                Exception caught = null;
                try { success = activationFunc(); }
                catch (Exception ex) { caught = ex; }
                Action finish = () =>
                {
                    if (caught != null)
                        _logService.Log($"Ativação {label}: exceção — {caught.Message}", "ERRO");
                    else if (!success)
                        _logService.Log($"Ativação {label}: falhou (processo sem sucesso). Detalhe do comando: C:\\Compuword\\Logs\\{osLog}_InstallLog.txt", "ERRO");
                    string status = success ? $"{label} concluído" : $"{label} falhou";
                    CompleteTaskProgress(success ? TaskFinalStatus.Success : TaskFinalStatus.Error, status);
                };
                if (InvokeRequired)
                    BeginInvoke((MethodInvoker)(() => finish()));
                else
                    finish();
            });
        }

        /// <summary>
        /// Verifica a CPW API (GET /health) e registra no atendimento o caminho do log local.
        /// Não há mais upload para MySQL; eventos ficam na API/SQL Server via interações.
        /// </summary>
        private void BtnUploadLogs_Click(object sender, EventArgs e)
        {
            if (!ConfirmAction(
                "Deseja verificar a CPW API e registrar no atendimento o caminho do arquivo de log local?\r\n\r\n" +
                "O conteúdo completo do log permanece em disco; a sincronização com o banco é feita pela API (interações e demais envios já usados pelo instalador)."))
            {
                CompleteTaskProgress(TaskFinalStatus.Warning, "Sincronização de log cancelada");
                return;
            }

            StartTaskProgress("Sincronização com a API");
            UpdateWorkflowProgress(25, "Verificando CPW API...");

            if (!_cpwApiClient.IsEnabled())
            {
                CompleteTaskProgress(TaskFinalStatus.Warning, "CPW API desligada (EnableCpwApiSync=false)");
                MessageBox.Show(
                    "A sincronização com a CPW API está desligada em App.config (EnableCpwApiSync). Os logs permanecem apenas em disco.",
                    "CPW API",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            try
            {
                string health = _cpwApiClient.GetAsync("/health", CancellationToken.None).ConfigureAwait(false).GetAwaiter().GetResult();
                bool ok = health != null && health.IndexOf("healthy", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!ok)
                {
                    CompleteTaskProgress(TaskFinalStatus.Error, "API não respondeu como esperado");
                    MessageBox.Show(
                        "A CPW API não retornou status healthy.",
                        "CPW API",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }
            }
            catch (Exception ex)
            {
                CompleteTaskProgress(TaskFinalStatus.Error, "Falha ao contatar a CPW API");
                MessageBox.Show(
                    "Não foi possível contatar a CPW API:\n\n" + ex.Message,
                    "CPW API",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            UpdateWorkflowProgress(70, "Registrando interação na sessão...");
            string logPath = _logService.GetLogFilePath();
            string detail = File.Exists(logPath) ? " (arquivo encontrado)" : " (arquivo ainda não criado)";
            CpwRunSync(
                () => _cpwSync.SendInteracaoAsync("log_local", "info", "Log local: " + logPath + detail, CancellationToken.None),
                "log_local");
            ShowResult("Sincronização com a API (log local)", TaskFinalStatus.Success);
        }

        /// <summary>
        /// Evento: Atualizar Windows 7 / PowerShell
        /// </summary>
        private void BtnUpdateWin7_Click(object sender, EventArgs e)
        {
            using (Form updateDialog = new Form())
            {
                UiTheme.ApplyModalShell(updateDialog);
                updateDialog.Width = 460;
                updateDialog.Height = 420;
                updateDialog.Text = "Opções de Atualização";
                updateDialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                updateDialog.StartPosition = FormStartPosition.CenterParent;
                updateDialog.MaximizeBox = false;
                updateDialog.MinimizeBox = false;

                var layout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    Padding = new Padding(16, 14, 16, 12),
                    AutoScroll = true
                };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            Button btnWin7 = CreateDialogOptionButton("Atualizar Windows 7");
            Button btnPS7 = CreateDialogOptionButton("Instalar PowerShell 7");
            Button btnWinUpdate = CreateDialogOptionButton("Executar Windows Update");
            Button btnRepairWU = CreateDialogOptionButton("Reparo Windows Update (0x800700d)");
            Button btnWSUS = CreateDialogOptionButton("Apontar para WSUS Corporativo");
            Button btnCleanup = CreateDialogOptionButton("Limpeza de Temporários");
            Button btnDeepCleanup = CreateDialogOptionButton("Limpeza Completa Integrada");

            btnWin7.Click += (s, ev) =>
            {
                updateDialog.Close();
                StartTaskProgress("Atualização Windows 7");
                UpdateWorkflowProgress(35, "Aplicando atualizações para Windows 7...");
                bool success = _updateService.UpdateWindows7();
                ShowResult("Atualização Windows 7", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnPS7.Click += (s, ev) =>
            {
                updateDialog.Close();
                StartTaskProgress("Instalação PowerShell 7");
                UpdateWorkflowProgress(35, "Instalando PowerShell 7...");
                bool success = _updateService.InstallPowerShell7();
                ShowResult("Instalação PowerShell 7", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnWinUpdate.Click += (s, ev) =>
            {
                updateDialog.Close();
                StartTaskProgress("Windows Update");
                UpdateWorkflowProgress(35, "Executando Windows Update...");
                bool success = _updateService.RunWindowsUpdate();
                ShowResult("Windows Update", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnRepairWU.Click += (s, ev) =>
            {
                updateDialog.Close();
                StartTaskProgress("Reparo Windows Update");
                UpdateWorkflowProgress(35, "Executando script de reparo...");
                bool success = _updateService.RepairWindowsUpdate();
                ShowResult("Reparo Windows Update", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnWSUS.Click += (s, ev) =>
            {
                updateDialog.Close();
                StartTaskProgress("Configuração WSUS");
                UpdateWorkflowProgress(35, "Aplicando configuração de WSUS...");
                bool success = _updateService.ConfigureWsusServer();
                ShowResult("Configuração WSUS", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnCleanup.Click += (s, ev) =>
            {
                updateDialog.Close();
                StartTaskProgress("Limpeza de Temporários");
                UpdateWorkflowProgress(35, "Limpando temporários e cache...");
                bool success = _updateService.RunTempCleanup();
                ShowResult("Limpeza de Temporários", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnDeepCleanup.Click += (s, ev) =>
            {
                updateDialog.Close();
                StartTaskProgress("Limpeza Completa");
                UpdateWorkflowProgress(35, "Executando limpeza completa...");
                bool success = _updateService.RunDeepCleanup();
                ShowResult("Limpeza Completa", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

                int uRow = 0;
                foreach (Button b in new[] { btnWin7, btnPS7, btnWinUpdate, btnRepairWU, btnWSUS, btnCleanup, btnDeepCleanup })
                {
                    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    b.Dock = DockStyle.Fill;
                    layout.Controls.Add(b, 0, uRow++);
                }

                updateDialog.Controls.Add(layout);
                updateDialog.ShowDialog(this);
            }
        }

        /// <summary>
        /// Evento: Executar Antivirus
        /// </summary>
        private void BtnRunAntivirus_Click(object sender, EventArgs e)
        {
            using (Form antivirusDialog = new Form())
            {
                UiTheme.ApplyModalShell(antivirusDialog);
                antivirusDialog.Width = 400;
                antivirusDialog.Height = 300;
                antivirusDialog.Text = "Opções de Antivírus";
                antivirusDialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                antivirusDialog.StartPosition = FormStartPosition.CenterParent;
                antivirusDialog.MaximizeBox = false;
                antivirusDialog.MinimizeBox = false;

                var layout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    Padding = new Padding(16, 14, 16, 12),
                    AutoScroll = true
                };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            Button btnQuickScan = CreateDialogOptionButton("Varredura Rápida");
            Button btnFullScan = CreateDialogOptionButton("Varredura Completa");
            Button btnUpdate = CreateDialogOptionButton("Atualizar Definições");
            Button btnCustom = CreateDialogOptionButton("Antivírus Personalizado");

            btnQuickScan.Click += (s, ev) =>
            {
                antivirusDialog.Close();
                StartTaskProgress("Varredura Rápida");
                UpdateWorkflowProgress(35, "Executando varredura rápida...");
                bool success = _antivirusService.RunWindowsDefenderQuickScan();
                ShowResult("Varredura Rápida", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnFullScan.Click += (s, ev) =>
            {
                antivirusDialog.Close();
                MessageBox.Show("A varredura completa pode demorar bastante. Aguarde...", "Aviso", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                StartTaskProgress("Varredura Completa");
                UpdateWorkflowProgress(35, "Executando varredura completa...");
                bool success = _antivirusService.RunWindowsDefenderScan();
                ShowResult("Varredura Completa", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnUpdate.Click += (s, ev) =>
            {
                antivirusDialog.Close();
                StartTaskProgress("Atualização de Definições");
                UpdateWorkflowProgress(35, "Atualizando definições do antivírus...");
                bool success = _antivirusService.UpdateWindowsDefenderDefinitions();
                ShowResult("Atualização de Definições", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnCustom.Click += (s, ev) =>
            {
                antivirusDialog.Close();
                StartTaskProgress("Antivírus Personalizado");
                UpdateWorkflowProgress(35, "Executando rotina personalizada...");
                bool success = _antivirusService.RunCustomAntivirus();
                ShowResult("Antivírus Personalizado", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

                int aRow = 0;
                foreach (Button b in new[] { btnQuickScan, btnFullScan, btnUpdate, btnCustom })
                {
                    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    b.Dock = DockStyle.Fill;
                    layout.Controls.Add(b, 0, aRow++);
                }

                antivirusDialog.Controls.Add(layout);
                antivirusDialog.ShowDialog(this);
            }
        }

        /// <summary>
        /// Evento: Ver Log
        /// </summary>
        private void BtnViewLog_Click(object sender, EventArgs e)
        {
            StartTaskProgress("Visualização de Log");
            UpdateWorkflowProgress(45, "Lendo conteúdo do log...");
            string logContent = _logService.ReadLog();

            // Cria um formulário para exibir o log
            Form logForm = new Form()
            {
                Width = 800,
                Height = 600,
                Text = $"Log da OS: {_osService.GetCurrentOS()}",
                StartPosition = FormStartPosition.CenterScreen
            };

            TextBox txtLog = new TextBox()
            {
                Multiline = true,
                ScrollBars = ScrollBars.Both,
                Dock = DockStyle.Fill,
                ReadOnly = true,
                Text = logContent,
                Font = new System.Drawing.Font("Consolas", 9)
            };

            logForm.Controls.Add(txtLog);
            logForm.ShowDialog();
            CompleteTaskProgress(TaskFinalStatus.Success, "Log exibido");
        }

        /// <summary>
        /// Abre o editor de configurações (grava MainInstraller.exe.config).
        /// </summary>
        private void BtnAppSettings_Click(object sender, EventArgs e)
        {
            try
            {
                using (var f = new SettingsForm())
                {
                    if (f.ShowDialog(this) == DialogResult.OK)
                    {
                        MessageBox.Show(
                            "Configurações salvas com sucesso.\n\n" +
                            "Recomenda-se reiniciar o aplicativo para que todos os serviços passem a usar os novos valores.",
                            "Configurações",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Não foi possível abrir as configurações: " + ex.Message,
                    "Erro",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Evento: Ferramentas e scripts auxiliares
        /// </summary>
        private void BtnTools_Click(object sender, EventArgs e)
        {
            using (Form toolsDialog = new Form())
            {
                UiTheme.ApplyModalShell(toolsDialog);
                toolsDialog.Width = 480;
                toolsDialog.Height = 520;
                toolsDialog.Text = "Ferramentas e Scripts";
                toolsDialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                toolsDialog.StartPosition = FormStartPosition.CenterParent;
                toolsDialog.MaximizeBox = false;
                toolsDialog.MinimizeBox = false;

                var layout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    Padding = new Padding(16, 14, 16, 12),
                    AutoScroll = true
                };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

                Button btnInstallChoco = CreateDialogOptionButton("Instalar via Chocolatey (Scripts)");
                Button btnRemoveDefaultApps = CreateDialogOptionButton("Remover Apps Padrão do Windows");
                Button btnCpuZ = CreateDialogOptionButton("Abrir CPU-Z");
                Button btnGpuZ = CreateDialogOptionButton("Abrir GPU-Z");
                Button btnIpScanner = CreateDialogOptionButton("Abrir Advanced IP Scanner");
                Button btnCrystalDisk = CreateDialogOptionButton("Abrir CrystalDiskMark");
                Button btnHwInfo = CreateDialogOptionButton("Abrir HWMonitor / WindowsHW");
                Button btnDefraggler = CreateDialogOptionButton("Abrir Defraggler");
                Button btnTrid = CreateDialogOptionButton("Abrir TrID");
                Button btnProcessosOs = CreateDialogOptionButton("Processos da OS (obrigatórios/feitos)");

            btnInstallChoco.Click += (s, ev) =>
            {
                toolsDialog.Close();
                StartTaskProgress("Instalação via Chocolatey");
                UpdateWorkflowProgress(35, "Executando scripts do Chocolatey...");
                bool success = _installationService.InstallViaChocolatey();
                ShowResult("Instalação via Chocolatey", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnRemoveDefaultApps.Click += (s, ev) =>
            {
                toolsDialog.Close();
                StartTaskProgress("Remoção de Apps Padrão");
                UpdateWorkflowProgress(35, "Executando script de remoção de apps...");
                bool success = _installationService.RemoveDefaultWindowsApps();
                ShowResult("Remoção de Apps Padrão", success ? TaskFinalStatus.Success : TaskFinalStatus.Error);
            };

            btnCpuZ.Click += (s, ev) => LaunchCPUZWithSiteFallback();

            btnGpuZ.Click += (s, ev) => LaunchToolAndReport("GPU-Z", new[]
            {
                @"GPU-Z\GPU-Z.2.68.0.exe",
                @"GPU-Z\GPU-Z.exe",
                @"GPU-Z\TechPowerUp GPU-Z.exe",
                @"GPU-Z\GPU-Z_x64.exe"
            }, "GPUZ_DownloadURL");

            btnIpScanner.Click += (s, ev) => LaunchToolAndReport("Advanced IP Scanner", new[]
            {
                @"Advanced_IP_Scanner_2.5.3850.exe",
                @"IPScan\Advanced_IP_Scanner_2.5.3850.exe"
            }, "AdvancedIPScanner_DownloadURL");

            btnCrystalDisk.Click += (s, ev) => LaunchToolAndReport("CrystalDiskMark", new[]
            {
                @"CrystalDisk Mark\CrystalDiskMark9_0_1.exe"
            }, "CrystalDiskMark_DownloadURL");

            btnHwInfo.Click += (s, ev) => LaunchToolAndReport("HWMonitor", new[]
            {
                @"HWMonitor\hwmonitor_1.50\HWMonitor.exe",
                @"HWMonitor\hwmonitor_1.50\HWMonitor_x32.exe",
                @"HWMonitor\hwmonitor_1.50\HWMonitor_x64.exe",
                @"HWMonitor\HWMonitor.exe",
                @"HWMonitor\HWMonitor_x64.exe",
                @"HWMonitor\HWMonitorPro.exe",
                @"HW-INFO\WindowsHW.exe",
                @"WindowsHW\WindowsHW.exe"
            }, "HWMonitor_DownloadURL");

            btnDefraggler.Click += (s, ev) => LaunchToolAndReport("Defraggler", new[]
            {
                @"Defraggler\Defraggler64.exe",
                @"Defraggler\Defraggler.exe"
            }, "Defraggler_DownloadURL");

            btnTrid.Click += (s, ev) => LaunchToolAndReport("TrID", new[]
            {
                @"trid.exe"
            }, "TrID_DownloadURL");

            btnProcessosOs.Click += (s, ev) =>
            {
                toolsDialog.Close();
                using (var f = new ProcessosOsForm(_cpwSync, () => _osService.GetCurrentOS()))
                    f.ShowDialog(this);
            };

                int row = 0;
                void AddToolRow(Button b)
                {
                    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    b.Dock = DockStyle.Fill;
                    layout.Controls.Add(b, 0, row++);
                }

                AddToolRow(btnInstallChoco);
                AddToolRow(btnRemoveDefaultApps);
                AddToolRow(btnCpuZ);
                AddToolRow(btnGpuZ);
                AddToolRow(btnIpScanner);
                AddToolRow(btnCrystalDisk);
                AddToolRow(btnHwInfo);
                AddToolRow(btnDefraggler);
                AddToolRow(btnTrid);
                AddToolRow(btnProcessosOs);

                toolsDialog.Controls.Add(layout);
                toolsDialog.ShowDialog(this);
            }
        }

        // =====================================
        // MÉTODOS AUXILIARES
        // =====================================

        /// <summary>Botão padrão para listas em diálogos (layout responsivo).</summary>
        private Button CreateDialogOptionButton(string text)
        {
            var button = new Button { Text = text };
            UiTheme.StyleDialogListButton(button);
            return button;
        }


        /// <summary>
        /// Tenta abrir uma ferramenta. Se não encontrada e downloadUrlConfigKey informado, oferece abrir a página oficial.
        /// </summary>
        /// <param name="toolName">Nome da ferramenta</param>
        /// <param name="relativePaths">Caminhos relativos para buscar o executável</param>
        /// <param name="downloadUrlConfigKey">Chave do App.config com URL da página de download (ex: GPUZ_DownloadURL). Se null, mostra mensagem genérica.</param>
        /// <summary>
        /// Abre o CPU-Z. Se não encontrado localmente, tenta baixar do site (softwares.compuword.com.br ou CPUID).
        /// </summary>
        private void LaunchCPUZWithSiteFallback()
        {
            string[] cpuzPaths =
            {
                @"CPU-Z\cpu-z\cpuz_x64.exe", @"CPU-Z\cpu-z\cpuz_x32.exe",
                @"CPU-Z\cpuz_x64.exe", @"CPU-Z\cpuz_x32.exe", @"CPU-Z\cpuz.exe",
                @"Tools\CPU-Z\cpuz_x64.exe", @"Tools\CPU-Z\cpuz_x32.exe"
            };
            StartTaskProgress("Abrir CPU-Z");
            UpdateWorkflowProgress(20, "Procurando CPU-Z...");

            System.Threading.Tasks.Task.Run(() =>
            {
                bool launched = LaunchUtilityFromFerramentas(cpuzPaths, out string _);

                if (launched)
                {
                    if (InvokeRequired)
                        BeginInvoke((MethodInvoker)(() =>
                        {
                            UpdateDownloadStatus(100, "Localizado na pasta - processo concluído sem download", DownloadStatusDisplay.Local);
                            CompleteTaskProgress(TaskFinalStatus.Success, "CPU-Z iniciado");
                        }));
                    else
                    {
                        UpdateDownloadStatus(100, "Localizado na pasta - processo concluído sem download", DownloadStatusDisplay.Local);
                        CompleteTaskProgress(TaskFinalStatus.Success, "CPU-Z iniciado");
                    }
                    return;
                }

                if (InvokeRequired)
                    BeginInvoke((MethodInvoker)(() => UpdateDownloadStatus(0, "Tentando baixar do site...", DownloadStatusDisplay.Downloading)));
                else
                    UpdateDownloadStatus(0, "Tentando baixar do site...", DownloadStatusDisplay.Downloading);

                bool ok = _hardwareService.RunCPUZInteractive();

                Action finalize = () =>
                {
                    if (ok)
                    {
                        UpdateDownloadStatus(100, "Download concluído - ferramenta executada", DownloadStatusDisplay.Local);
                        CompleteTaskProgress(TaskFinalStatus.Success, "CPU-Z iniciado");
                    }
                    else
                    {
                        UpdateDownloadStatus(0, "Falha no download", DownloadStatusDisplay.Idle);
                        CompleteTaskProgress(TaskFinalStatus.Error, "CPU-Z não encontrado");
                        string url = ConfigurationManager.AppSettings["CPUZ_DownloadURL"] ?? "https://www.cpuid.com/softwares/cpu-z.html";
                        ShowToolNotFoundWithDownloadOption("CPU-Z", url, canAutoDownload: false, null, null, null);
                    }
                };

                if (InvokeRequired)
                    BeginInvoke((MethodInvoker)(() => finalize()));
                else
                    finalize();
            });
        }

        private void LaunchToolAndReport(string toolName, string[] relativePaths, string downloadUrlConfigKey = null)
        {
            StartTaskProgress($"Abrir {toolName}");
            UpdateWorkflowProgress(35, $"Localizando executável de {toolName}...");

            System.Threading.Tasks.Task.Run(() =>
            {
                bool launched = LaunchUtilityFromFerramentas(relativePaths, out string launchedPath);

                if (launched && toolName.Equals("HWMonitor", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        System.Threading.Thread.Sleep(3500);
                        TryCaptureHwMonitorDataToLog(launchedPath);
                    }
                    catch { }
                }

                Action finalize = () =>
                {
                    if (launched)
                    {
                        UpdateDownloadStatus(100, "Localizado na pasta - processo concluído sem download", DownloadStatusDisplay.Local);
                        CompleteTaskProgress(TaskFinalStatus.Success, $"{toolName} iniciado");
                    }
                    else
                    {
                        CompleteTaskProgress(TaskFinalStatus.Error, $"{toolName} não encontrado");
                        if (!string.IsNullOrEmpty(downloadUrlConfigKey))
                        {
                            string url = ConfigurationManager.AppSettings[downloadUrlConfigKey] ?? "";
                            ShowToolNotFoundWithDownloadOption(toolName, url, canAutoDownload: false, null, null, null);
                        }
                        else
                        {
                            MessageBox.Show(
                                $"Não foi possível localizar o executável de {toolName}.\nVerifique a pasta Ferramentas.",
                                "Executável não encontrado",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Warning);
                        }
                    }
                };

                if (InvokeRequired)
                    BeginInvoke((MethodInvoker)(() => finalize()));
                else
                    finalize();
            });
        }

        private bool LaunchUtilityFromFerramentas(string[] relativePaths, out string launchedPath)
        {
            launchedPath = string.Empty;
            var checkedPaths = new List<string>();

            foreach (string root in GetToolsRootDirectories())
            {
                foreach (string relativePath in relativePaths)
                {
                    string fullPath = Path.Combine(root, relativePath);
                    checkedPaths.Add(fullPath);
                    if (!File.Exists(fullPath))
                        continue;

                    try
                    {
                        ProcessStartInfo startInfo = new ProcessStartInfo
                        {
                            FileName = fullPath,
                            UseShellExecute = true
                        };

                        Process.Start(startInfo);
                        _logService.Log($"Ferramenta executada: {fullPath}", "INFO");
                        launchedPath = fullPath;
                        return true;
                    }
                    catch (Exception ex)
                    {
                        _logService.Log($"Falha ao abrir ferramenta '{fullPath}': {ex.Message}", "ERRO");
                    }
                }
            }

            _logService.Log(
                $"Ferramenta não encontrada. Caminhos verificados: {string.Join(" | ", checkedPaths.Distinct(StringComparer.OrdinalIgnoreCase))}",
                "AVISO");
            return false;
        }

        /// <summary>
        /// Tenta baixar uma ferramenta Sysinternals da internet, extrair e executar.
        /// </summary>
        /// <param name="toolName">Nome exibido (ex: Disk2VHD)</param>
        /// <param name="configKey">Chave do App.config com a URL (ex: Disk2VHD_DownloadURL)</param>
        /// <param name="extractSubfolder">Subpasta em C:\Compuword\Tools (ex: Disk2VHD)</param>
        /// <param name="relativePaths">Caminhos relativos para tentar após extração</param>
        /// <param name="progressCallback">Callback para atualizar barra de progresso durante o download (percentual, bytes, total)</param>
        /// <returns>True se baixou, extraiu e executou com sucesso</returns>
        private bool TryDownloadAndLaunchSysinternalsTool(string toolName, string configKey, string extractSubfolder, string[] relativePaths, Action<int, long, long> progressCallback = null)
        {
            string urlOriginal = ConfigurationManager.AppSettings[configKey];
            if (string.IsNullOrWhiteSpace(urlOriginal))
            {
                _logService.Log($"{toolName}: URL não configurada em {configKey}", "AVISO");
                return false;
            }

            string toolsBase = ConfigurationManager.AppSettings["ToolsDir"] ?? @"C:\Compuword\Tools";
            string extractPath = Path.Combine(toolsBase, extractSubfolder);
            string guid = Guid.NewGuid().ToString("N");
            string tempZip = Path.Combine(Path.GetTempPath(), $"cpw_{toolName.ToLowerInvariant().Replace(" ", "")}_{guid}.zip");
            string tempExe = Path.Combine(Path.GetTempPath(), $"cpw_{toolName.ToLowerInvariant().Replace(" ", "")}_{guid}.exe");

            bool downloadOk = false;
            string urlToUse = null;
            bool useCompuwordFirst = string.Equals(ConfigurationManager.AppSettings["UseSoftwaresCompuwordFirst"], "true", StringComparison.OrdinalIgnoreCase);
            string urlCompuword = useCompuwordFirst ? GetCompuwordSoftwaresUrl(configKey) : null;
            string user = ConfigurationManager.AppSettings["SoftwaresCompuword_User"];
            string pwd = ConfigurationManager.AppSettings["SoftwaresCompuword_Password"];

            if (!string.IsNullOrEmpty(urlCompuword) && !string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(pwd))
            {
                _logService.Log($"Tentando servidor Compuword (local/site): {urlCompuword}", "INFO");
                bool isExeUrl = urlCompuword.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                string destPath = isExeUrl ? tempExe : tempZip;
                downloadOk = _downloadService.DownloadFile(urlCompuword, destPath, null, user, pwd, progressCallback);
                if (downloadOk) urlToUse = urlCompuword;
            }

            if (!downloadOk)
            {
                _logService.Log($"Tentando fonte original: {urlOriginal}", "INFO");
                downloadOk = _downloadService.DownloadFile(urlOriginal, tempZip, null, null, null, progressCallback);
                if (downloadOk) urlToUse = urlOriginal;
            }

            try
            {
                bool isExeFile = (urlToUse != null && urlToUse.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) || (downloadOk && File.Exists(tempExe));
                string downloadedFile = isExeFile ? tempExe : tempZip;

                if (!downloadOk || !File.Exists(downloadedFile))
                {
                    _logService.Log($"Falha ao baixar {toolName}", "ERRO");
                    return false;
                }

                if (!Directory.Exists(extractPath))
                    Directory.CreateDirectory(extractPath);

                if (isExeFile)
                {
                    if (progressCallback != null && InvokeRequired)
                        BeginInvoke((MethodInvoker)(() => UpdateWorkflowProgress(85, "Preparando executável...")));
                    else if (progressCallback != null)
                        UpdateWorkflowProgress(85, "Preparando executável...");

                    string exeFileName = Path.GetFileName(new Uri(urlToUse ?? downloadedFile).LocalPath);
                    if (string.IsNullOrEmpty(exeFileName)) exeFileName = Path.GetFileName(downloadedFile);
                    string destExePath = Path.Combine(extractPath, exeFileName);
                    File.Copy(downloadedFile, destExePath, overwrite: true);
                    try { File.Delete(downloadedFile); } catch { }
                    _logService.Log($"{toolName} salvo em {destExePath}", "INFO");

                    try
                    {
                        Process.Start(new ProcessStartInfo { FileName = destExePath, UseShellExecute = true });
                        _logService.Log($"Ferramenta executada: {destExePath}", "INFO");
                        return true;
                    }
                    catch (Exception ex)
                    {
                        _logService.Log($"Falha ao abrir ferramenta '{destExePath}': {ex.Message}", "ERRO");
                        return false;
                    }
                }

                if (progressCallback != null && InvokeRequired)
                    BeginInvoke((MethodInvoker)(() => UpdateWorkflowProgress(85, "Extraindo arquivos...")));
                else if (progressCallback != null)
                    UpdateWorkflowProgress(85, "Extraindo arquivos...");

                using (ZipArchive archive = ZipFile.OpenRead(tempZip))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        string destPath = Path.Combine(extractPath, entry.Name);
                        string destDir = Path.GetDirectoryName(destPath);
                        if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                            Directory.CreateDirectory(destDir);
                        try { entry.ExtractToFile(destPath, overwrite: true); } catch { }
                    }
                }

                try { File.Delete(tempZip); } catch { }
                _logService.Log($"{toolName} extraído em {extractPath}", "INFO");

                return LaunchUtilityFromFerramentas(relativePaths, out string _);
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao baixar/extrair {toolName}: {ex.Message}", "ERRO");
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                try { if (File.Exists(tempExe)) File.Delete(tempExe); } catch { }
                return false;
            }
        }

        /// <summary>
        /// Retorna a URL do arquivo para download.
        /// Ordem: 1) Servidor local (fs), 2) Site externo softwares.compuword.com.br.
        /// Consulta Index of em cada base para descobrir o arquivo dinamicamente.
        /// </summary>
        private string GetCompuwordSoftwaresUrl(string configKey)
        {
            string user = ConfigurationManager.AppSettings["SoftwaresCompuword_User"];
            string pwd = ConfigurationManager.AppSettings["SoftwaresCompuword_Password"];
            string localUrl = DownloadService.NormalizeLocalProgramasHttpUrl(
                ConfigurationManager.AppSettings["SoftwaresCompuword_LocalUrl"],
                ConfigurationManager.AppSettings["ServerAddress"]);
            string baseUrl = ConfigurationManager.AppSettings["SoftwaresCompuword_BaseUrl"];

            // 1) Servidor local (HTTP /programas, nginx); 2) site externo HTTPS
            if (!string.IsNullOrWhiteSpace(localUrl))
            {
                string resolved = _downloadService.ResolveCompuwordUrlFromRoot(configKey, localUrl, user ?? "", pwd ?? "");
                if (!string.IsNullOrEmpty(resolved))
                {
                    _logService.Log($"Arquivo encontrado no servidor local: {resolved}", "INFO");
                    return resolved;
                }
                string path = GetFixedPathForConfigKey(configKey);
                if (!string.IsNullOrEmpty(path))
                {
                    string fixedUrl = localUrl.TrimEnd('/') + path;
                    if (_downloadService.IsUrlAccessible(fixedUrl, user, pwd)) return fixedUrl;
                }
            }

            // 2) Site externo
            if (string.IsNullOrWhiteSpace(baseUrl)) return null;
            string resolvedExternal = _downloadService.ResolveCompuwordUrlFromRoot(configKey, baseUrl, user ?? "", pwd ?? "");
            if (!string.IsNullOrEmpty(resolvedExternal)) return resolvedExternal;

            baseUrl = baseUrl.TrimEnd('/');
            string pathExternal = GetFixedPathForConfigKey(configKey);
            return string.IsNullOrEmpty(pathExternal) ? null : baseUrl + pathExternal;
        }

        private static string GetFixedPathForConfigKey(string configKey)
        {
            if (configKey == "Disk2VHD_DownloadURL") return "/sysinternals/Disk2vhd.zip";
            if (configKey == "Autoruns_DownloadURL") return "/sysinternals/Autoruns.zip";
            if (configKey == "ProcessExplorer_DownloadURL") return "/sysinternals/ProcessExplorer.zip";
            if (configKey == "CPUZ_DownloadURL") return "/cpu-z/cpu-z_2.10-en.zip";
            return null;
        }

        /// <summary>
        /// Exibe mensagem de ferramenta não encontrada com opção de baixar ou abrir página.
        /// </summary>
        private void ShowToolNotFoundWithDownloadOption(string toolName, string downloadPageUrl, bool canAutoDownload, string configKey, string extractSubfolder, string[] relativePaths)
        {
            string msg = $"Não foi possível localizar o {toolName}.\n\n";
            msg += $"Pasta esperada: C:\\Compuword\\Tools (ou C:\\Compuword\\Ferramentas)\n\n";
            msg += canAutoDownload
                ? "Deseja baixar automaticamente? (tenta primeiro o site Compuword, depois Microsoft/Sysinternals)"
                : "Deseja abrir a página de download no navegador?";

            DialogResult r = MessageBox.Show(msg, $"{toolName} não encontrado", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;

            if (canAutoDownload && !string.IsNullOrEmpty(configKey))
            {
                StartTaskProgress($"Baixando {toolName}...");
                UpdateWorkflowProgress(10, "Conectando...");
                UpdateDownloadStatus(0, "Conectando ao servidor...", DownloadStatusDisplay.Downloading);
                Action<int, long, long> onProgress = (pct, received, total) =>
                {
                    string status = total > 0
                        ? $"Baixando... {DownloadService.FormatBytes(received)} / {DownloadService.FormatBytes(total)} ({pct}%)"
                        : $"Baixando... {DownloadService.FormatBytes(received)}";
                    int workflowPct = 10 + (pct * 75 / 100);
                    if (InvokeRequired)
                        BeginInvoke((MethodInvoker)(() =>
                        {
                            UpdateWorkflowProgress(workflowPct, status);
                            UpdateDownloadStatus(pct, status, DownloadStatusDisplay.Downloading);
                        }));
                    else
                    {
                        UpdateWorkflowProgress(workflowPct, status);
                        UpdateDownloadStatus(pct, status, DownloadStatusDisplay.Downloading);
                    }
                };
                bool ok = TryDownloadAndLaunchSysinternalsTool(toolName, configKey, extractSubfolder, relativePaths, onProgress);
                if (ok)
                    UpdateDownloadStatus(100, "Download concluído - ferramenta extraída e executada", DownloadStatusDisplay.Local);
                else
                    UpdateDownloadStatus(0, "Falha no download", DownloadStatusDisplay.Idle);
                CompleteTaskProgress(ok ? TaskFinalStatus.Success : TaskFinalStatus.Error, ok ? $"{toolName} aberto" : "Falha no download");
                if (ok) return;
            }

            if (!string.IsNullOrWhiteSpace(downloadPageUrl))
            {
                try { Process.Start(downloadPageUrl); } catch { }
            }
        }

        private void TryCaptureHwMonitorDataToLog(string launchedExecutablePath)
        {
            if (string.IsNullOrWhiteSpace(launchedExecutablePath) || !File.Exists(launchedExecutablePath))
                return;

            try
            {
                FileVersionInfo version = FileVersionInfo.GetVersionInfo(launchedExecutablePath);
                string versionLabel = string.IsNullOrWhiteSpace(version.FileVersion)
                    ? "desconhecida"
                    : version.FileVersion;

                _logService.Log($"HWMonitor em execução: {Path.GetFileName(launchedExecutablePath)} (versão {versionLabel})", "INFO");

                string exeDirectory = Path.GetDirectoryName(launchedExecutablePath) ?? string.Empty;
                if (string.IsNullOrWhiteSpace(exeDirectory) || !Directory.Exists(exeDirectory))
                    return;

                string[] exportPatterns = { "*.txt", "*.csv", "*.log" };
                var exportFiles = exportPatterns
                    .SelectMany(pattern => Directory.GetFiles(exeDirectory, pattern, SearchOption.TopDirectoryOnly))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(filePath => new FileInfo(filePath))
                    .Where(fileInfo => fileInfo.Length > 0)
                    .OrderByDescending(fileInfo => fileInfo.LastWriteTimeUtc)
                    .Take(5)
                    .ToList();

                if (exportFiles.Count == 0)
                {
                    _logService.Log("HWMonitor aberto. Nenhum arquivo de exportação (.txt/.csv/.log) encontrado para integrar ao log.", "AVISO");
                    return;
                }

                FileInfo latest = exportFiles[0];
                _logService.Log($"Arquivo detectado para integração HWMonitor: {latest.FullName}", "INFO");

                var highlightLines = File.ReadLines(latest.FullName)
                    .Where(line =>
                        !string.IsNullOrWhiteSpace(line) &&
                        (line.IndexOf("temp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("cpu", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("gpu", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("fan", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("volt", StringComparison.OrdinalIgnoreCase) >= 0))
                    .Take(12)
                    .ToList();

                if (highlightLines.Count == 0)
                {
                    _logService.Log("Exportação do HWMonitor localizada, porém sem linhas relevantes de temperatura/sensores para destaque.", "AVISO");
                    return;
                }

                _logService.Log("Resumo HWMonitor (destaques):", "INFO");
                foreach (string line in highlightLines)
                {
                    _logService.Log($" - {line.Trim()}", "INFO");
                }

                try
                {
                    string highlightsText = string.Join(Environment.NewLine, highlightLines.Select(x => x.Trim()));
                    _ = _cpwSync.SendRelatorioHwMonitorAsync(latest.FullName, highlightsText, CancellationToken.None);
                }
                catch { }
            }
            catch (Exception ex)
            {
                _logService.Log($"Falha ao integrar dados do HWMonitor ao log: {ex.Message}", "ERRO");
            }
        }

        private IEnumerable<string> GetToolsRootDirectories()
        {
            string configuredToolsDir = ConfigurationManager.AppSettings["ToolsDir"];
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string currentDir = Environment.CurrentDirectory;

            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string candidate in new[]
            {
                configuredToolsDir ?? string.Empty,
                Path.Combine(currentDir, "Ferramentas"),
                Path.Combine(baseDir, "Ferramentas"),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\Ferramentas")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Ferramentas")),
                @"C:\Compuword\Ferramentas",
                @"C:\CPW\Ferramentas"
            })
            {
                if (string.IsNullOrWhiteSpace(candidate))
                    continue;

                string normalized;
                try { normalized = Path.GetFullPath(candidate); }
                catch { continue; }

                if (unique.Add(normalized))
                    yield return normalized;
            }

            foreach (string root in EnumerateParentDirectories(baseDir, 8))
            {
                string candidate = Path.Combine(root, "Ferramentas");
                if (unique.Add(candidate))
                    yield return candidate;
            }
        }

        /// <summary>
        /// Exibe uma caixa de confirmação
        /// </summary>
        /// <param name="message">Mensagem</param>
        /// <returns>True se o usuário confirmou</returns>
        private bool ConfirmAction(string message)
        {
            DialogResult result = MessageBox.Show(
                message,
                "Confirmação",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question
            );

            return result == DialogResult.Yes;
        }

        private ActionSelectionResult ShowActionSelectionDialog(
            string title,
            string subtitle,
            List<ActionOptionItem> options,
            IEnumerable<string> defaultSelectedKeys,
            List<ActionOptionItem> installTargets = null)
        {
            Form dialog = new Form
            {
                Width = 560,
                Height = 610,
                Text = title,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterScreen,
                MaximizeBox = false,
                MinimizeBox = false
            };

            Label lblSubtitle = new Label
            {
                Left = 16,
                Top = 12,
                Width = 510,
                Height = 36,
                Text = subtitle,
                Font = new Font("Segoe UI", 10F, FontStyle.Regular),
                ForeColor = Color.FromArgb(34, 55, 81)
            };
            dialog.Controls.Add(lblSubtitle);

            CheckedListBox checkedList = new CheckedListBox
            {
                Left = 16,
                Top = 58,
                Width = 510,
                Height = 170,
                CheckOnClick = true,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
            };
            dialog.Controls.Add(checkedList);

            HashSet<string> defaults = new HashSet<string>(
                defaultSelectedKeys ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);

            foreach (ActionOptionItem option in options)
            {
                bool isChecked = defaults.Contains(option.Key);
                checkedList.Items.Add(option, isChecked);
            }

            Label lblInstallDetails = new Label
            {
                Left = 16,
                Top = 236,
                Width = 510,
                Height = 18,
                Text = "Programas que serão instalados (marque abaixo):",
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                ForeColor = Color.FromArgb(64, 79, 101),
                Visible = false
            };
            dialog.Controls.Add(lblInstallDetails);

            CheckedListBox installAppsList = new CheckedListBox
            {
                Left = 16,
                Top = 258,
                Width = 510,
                Height = 120,
                CheckOnClick = true,
                Font = new Font("Segoe UI", 9.25F, FontStyle.Regular),
                Visible = false
            };
            foreach (ActionOptionItem app in installTargets ?? new List<ActionOptionItem>())
            {
                installAppsList.Items.Add(app, true);
            }
            dialog.Controls.Add(installAppsList);

            Label lblRemoveDetails = new Label
            {
                Left = 16,
                Top = 386,
                Width = 510,
                Height = 18,
                Text = "Itens padrão do Windows para remover (marque abaixo):",
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                ForeColor = Color.FromArgb(64, 79, 101),
                Visible = false
            };
            dialog.Controls.Add(lblRemoveDetails);

            CheckedListBox removeAppsList = new CheckedListBox
            {
                Left = 16,
                Top = 408,
                Width = 510,
                Height = 110,
                CheckOnClick = true,
                Font = new Font("Segoe UI", 9.25F, FontStyle.Regular),
                Visible = false
            };
            foreach (ActionOptionItem app in GetDefaultWindowsRemovalTargets())
            {
                removeAppsList.Items.Add(app, true);
            }
            dialog.Controls.Add(removeAppsList);

            Action refreshDetailsVisibility = () =>
            {
                bool installSelected = false;
                bool removeSelected = false;
                foreach (object item in checkedList.CheckedItems)
                {
                    if ((item as ActionOptionItem)?.Key == "install")
                    {
                        installSelected = true;
                    }
                    if ((item as ActionOptionItem)?.Key == "remove-default")
                    {
                        removeSelected = true;
                    }
                }

                bool hasInstallTargets = installAppsList.Items.Count > 0;
                lblInstallDetails.Visible = installSelected && hasInstallTargets;
                installAppsList.Visible = installSelected && hasInstallTargets;
                lblRemoveDetails.Visible = removeSelected;
                removeAppsList.Visible = removeSelected;
            };
            checkedList.ItemCheck += (s, e) =>
                dialog.BeginInvoke((MethodInvoker)(() => refreshDetailsVisibility()));
            refreshDetailsVisibility();

            ActionSelectionResult selected = null;

            Button btnRun = new Button
            {
                Text = "Executar",
                Left = 316,
                Top = 534,
                Width = 100,
                Height = 30,
                BackColor = Color.FromArgb(31, 111, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnRun.FlatAppearance.BorderSize = 0;
            btnRun.Click += (s, e) =>
            {
                selected = new ActionSelectionResult();
                foreach (object item in checkedList.CheckedItems)
                {
                    ActionOptionItem option = item as ActionOptionItem;
                    if (option != null)
                        selected.SelectedActions.Add(option.Key);
                }

                if (selected.SelectedActions.Contains("remove-default"))
                {
                    foreach (object item in removeAppsList.CheckedItems)
                    {
                        ActionOptionItem app = item as ActionOptionItem;
                        if (app != null)
                            selected.SelectedDefaultApps.Add(app.Key);
                    }
                }
                if (selected.SelectedActions.Contains("install"))
                {
                    foreach (object item in installAppsList.CheckedItems)
                    {
                        ActionOptionItem app = item as ActionOptionItem;
                        if (app != null)
                            selected.SelectedInstallApps.Add(app.Key);
                    }
                }
                dialog.DialogResult = DialogResult.OK;
                dialog.Close();
            };
            dialog.Controls.Add(btnRun);

            Button btnCancel = new Button
            {
                Text = "Cancelar",
                Left = 426,
                Top = 534,
                Width = 100,
                Height = 30
            };
            btnCancel.Click += (s, e) =>
            {
                dialog.DialogResult = DialogResult.Cancel;
                dialog.Close();
            };
            dialog.Controls.Add(btnCancel);

            dialog.ShowDialog();
            return selected;
        }

        private List<ActionOptionItem> GetDefaultWindowsRemovalTargets()
        {
            return new List<ActionOptionItem>
            {
                new ActionOptionItem { Key = "Microsoft.BingNews", Label = "Microsoft News" },
                new ActionOptionItem { Key = "Microsoft.BingWeather", Label = "Microsoft Weather" },
                new ActionOptionItem { Key = "Microsoft.GetHelp", Label = "Obter Ajuda (GetHelp)" },
                new ActionOptionItem { Key = "Microsoft.Getstarted", Label = "Dicas do Windows (Get Started)" },
                new ActionOptionItem { Key = "Microsoft.Microsoft3DViewer", Label = "3D Viewer" },
                new ActionOptionItem { Key = "Microsoft.MicrosoftOfficeHub", Label = "Office Hub" },
                new ActionOptionItem { Key = "Microsoft.MicrosoftSolitaireCollection", Label = "Microsoft Solitaire Collection" },
                new ActionOptionItem { Key = "Microsoft.People", Label = "Pessoas (People)" },
                new ActionOptionItem { Key = "Microsoft.SkypeApp", Label = "Skype App" },
                new ActionOptionItem { Key = "Microsoft.WindowsFeedbackHub", Label = "Feedback Hub" },
                new ActionOptionItem { Key = "Microsoft.XboxApp", Label = "Xbox App" },
                new ActionOptionItem { Key = "Microsoft.XboxGamingOverlay", Label = "Xbox Game Bar / Gaming Overlay" },
                new ActionOptionItem { Key = "Microsoft.XboxIdentityProvider", Label = "Xbox Identity Provider" },
                new ActionOptionItem { Key = "Microsoft.XboxSpeechToTextOverlay", Label = "Xbox Speech To Text Overlay" },
                new ActionOptionItem { Key = "Microsoft.YourPhone", Label = "Seu Telefone / Phone Link" },
                new ActionOptionItem { Key = "Microsoft.ZuneMusic", Label = "Groove Música (ZuneMusic)" },
                new ActionOptionItem { Key = "Microsoft.ZuneVideo", Label = "Filmes e TV (ZuneVideo)" },
                new ActionOptionItem { Key = "Microsoft.MixedReality.Portal", Label = "Mixed Reality Portal" }
            };
        }

        private List<ActionOptionItem> GetStandardInstallTargets()
        {
            return new List<ActionOptionItem>
            {
                new ActionOptionItem { Key = "winrar", Label = "WinRAR" },
                new ActionOptionItem { Key = "acrobat", Label = "Adobe Acrobat Reader" },
                new ActionOptionItem { Key = "powershell7", Label = "PowerShell 7" },
                new ActionOptionItem { Key = "chrome", Label = "Google Chrome" },
                new ActionOptionItem { Key = "edge", Label = "Microsoft Edge" },
                new ActionOptionItem { Key = "firefox", Label = "Firefox" },
                new ActionOptionItem { Key = "vcpp110", Label = "Visual C++ Runtime 110" },
                new ActionOptionItem { Key = "vcpp120", Label = "Visual C++ Runtime 120" },
                new ActionOptionItem { Key = "anydesk", Label = "AnyDesk" }
            };
        }

        private List<ActionOptionItem> GetDeveloperInstallTargets()
        {
            return new List<ActionOptionItem>
            {
                new ActionOptionItem { Key = "git", Label = "Git" },
                new ActionOptionItem { Key = "vscode", Label = "Visual Studio Code" },
                new ActionOptionItem { Key = "nodejs", Label = "Node.js" },
                new ActionOptionItem { Key = "python", Label = "Python" }
            };
        }

        /// <summary>
        /// Exibe o resultado de uma operação
        /// </summary>
        /// <param name="operation">Nome da operação</param>
        /// <param name="status">Status final da operação</param>
        private void ShowResult(string operation, TaskFinalStatus status)
        {
            if (status == TaskFinalStatus.Success)
            {
                _logService.Log($"{operation} concluída com sucesso (UI).", "SUCESSO");
                CompleteTaskProgress(TaskFinalStatus.Success, $"{operation} concluida com sucesso");
                MessageBox.Show(
                    $"{operation} concluída com sucesso!",
                    "Sucesso",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information
                );
            }
            else if (status == TaskFinalStatus.Warning)
            {
                _logService.Log($"{operation} concluída com avisos (UI).", "AVISO");
                CompleteTaskProgress(TaskFinalStatus.Warning, $"{operation} concluida com avisos");
                MessageBox.Show(
                    $"{operation} concluída com avisos. Verifique o log para detalhes.",
                    "Aviso",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );
            }
            else
            {
                _logService.Log($"{operation} concluída com erros (UI). Verificar logs detalhados da operação.", "ERRO");
                CompleteTaskProgress(TaskFinalStatus.Error, $"{operation} concluida com erros");
                MessageBox.Show(
                    $"{operation} concluída com erros. Verifique o log para detalhes.",
                    "Erro",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }

        /// <summary>
        /// Inicia o progresso para uma nova tarefa.
        /// </summary>
        private void StartTaskProgress(string taskName)
        {
            UpdateWorkflowProgress(5, $"Iniciando: {taskName}");
        }

        /// <summary>
        /// Finaliza o progresso da tarefa com estado visual.
        /// </summary>
        private void CompleteTaskProgress(TaskFinalStatus status, string message)
        {
            UpdateWorkflowProgress(100, message, status, true);
        }

        /// <summary>
        /// Atualiza a barra de progresso, o texto e o estado visual.
        /// </summary>
        private void UpdateWorkflowProgress(int value, string status, TaskFinalStatus? finalStatus = null, bool forceUiRefresh = true)
        {
            if (IsDisposed)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke((MethodInvoker)(() => UpdateWorkflowProgress(value, status, finalStatus, forceUiRefresh)));
                }
                catch { }
                return;
            }

            _workflowProgress = Math.Max(0, Math.Min(MaxWorkflowProgress, value));

            if (_progressTrackPanel != null && _progressFillPanel != null)
            {
                int fillWidth = (_progressTrackPanel.Width * _workflowProgress) / MaxWorkflowProgress;
                _progressFillPanel.Width = Math.Max(0, fillWidth);
            }

            if (_progressPercentLabel != null)
                _progressPercentLabel.Text = $"{_workflowProgress}%";

            if (_progressStatusLabel != null)
                _progressStatusLabel.Text = string.IsNullOrWhiteSpace(status)
                    ? "Aguardando execucao de tarefas..."
                    : status;

            if (finalStatus.HasValue)
            {
                ApplyFinalProgressVisual(finalStatus.Value);
            }
            else
            {
                ApplyRunningProgressVisual();
            }

            if (forceUiRefresh)
            {
                this.Refresh();
                Application.DoEvents();
            }
        }

        /// <summary>
        /// Estilo da barra durante execução.
        /// </summary>
        private void ApplyRunningProgressVisual()
        {
            if (_progressFillPanel != null)
                _progressFillPanel.BackColor = Color.FromArgb(31, 111, 235);

            if (_progressStatusLabel != null)
                _progressStatusLabel.ForeColor = Color.FromArgb(55, 86, 125);

            if (_progressResultIconLabel != null)
            {
                _progressResultIconLabel.Text = "...";
                _progressResultIconLabel.ForeColor = Color.FromArgb(55, 86, 125);
            }
        }

        /// <summary>
        /// Estilo final da barra conforme o resultado.
        /// </summary>
        private void ApplyFinalProgressVisual(TaskFinalStatus status)
        {
            if (_progressFillPanel == null || _progressStatusLabel == null || _progressResultIconLabel == null)
                return;

            if (status == TaskFinalStatus.Success)
            {
                _progressFillPanel.BackColor = Color.FromArgb(29, 150, 96);
                _progressStatusLabel.ForeColor = Color.FromArgb(24, 111, 73);
                _progressResultIconLabel.Text = "OK";
                _progressResultIconLabel.ForeColor = Color.FromArgb(24, 111, 73);
            }
            else if (status == TaskFinalStatus.Warning)
            {
                _progressFillPanel.BackColor = Color.FromArgb(227, 170, 34);
                _progressStatusLabel.ForeColor = Color.FromArgb(143, 101, 22);
                _progressResultIconLabel.Text = "!";
                _progressResultIconLabel.ForeColor = Color.FromArgb(143, 101, 22);
            }
            else
            {
                _progressFillPanel.BackColor = Color.FromArgb(195, 59, 59);
                _progressStatusLabel.ForeColor = Color.FromArgb(147, 36, 36);
                _progressResultIconLabel.Text = "X";
                _progressResultIconLabel.ForeColor = Color.FromArgb(147, 36, 36);
            }
        }

        
    }
}
