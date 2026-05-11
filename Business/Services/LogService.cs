using System;
using System.Configuration;
using System.IO;
using System.Reflection;
using System.Text;

namespace CPW.MainInstaller.Business.Services
{
    /// <summary>
    /// Serviço responsável pela lógica de logging MELHORADO
    /// Camada de Negócio (Business Layer)
    /// Suporta: sessões, integração de arquivos externos, estatísticas
    /// </summary>
    public class LogService
    {
        private readonly string _logDir;
        private string _osNumber;
        private DateTime _sessionStartTime;
        private int _installationCount = 0;
        private int _errorCount = 0;
        private string _sessionId = "";

        /// <summary>
        /// Construtor que inicializa o diretório de logs
        /// </summary>
        public LogService()
        {
            _logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
        }

        /// <summary>
        /// Define o número da OS atual para o log
        /// </summary>
        /// <param name="osNumber">Número da Ordem de Serviço</param>
        public void SetOSNumber(string osNumber)
        {
            _osNumber = osNumber;
        }

        /// <summary>
        /// Inicia uma nova sessão de log com cabeçalho informativo
        /// </summary>
        /// <param name="sessionType">Tipo de sessão (ex: "Instalação Padrão", "Coleta de Hardware")</param>
        /// <param name="machineType">Tipo de máquina: "Física" ou "Virtual (VMware)", etc. (opcional)</param>
        public void StartSession(string sessionType = "Sessão Geral", string machineType = null)
        {
            _sessionStartTime = DateTime.Now;
            _installationCount = 0;
            _errorCount = 0;
            _sessionId = Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();

            // Limpa/rotaciona o log para iniciar uma sessão nova e legível
            TryRotateCurrentLog();

            // Linha separadora
            Log("", "INFO");
            Log("================================================================", "INFO");
            Log($"=== NOVA SESSÃO: {sessionType.ToUpper()} ===", "INFO");
            Log("================================================================", "INFO");
            try
            {
                Version av = Assembly.GetExecutingAssembly().GetName().Version;
                string v = av != null ? av.ToString() : "desconhecida";
                Log($"Instalador: MainInstraller v{v}", "INFO");
            }
            catch
            {
                Log("Instalador: MainInstraller (versão não lida)", "INFO");
            }
            Log($"OS: {_osNumber}", "INFO");
            Log($"Máquina: {Environment.MachineName}", "INFO");
            if (!string.IsNullOrWhiteSpace(machineType))
                Log($"Tipo de máquina: {machineType}", "INFO");
            Log($"Usuário: {Environment.UserName}", "INFO");
            Log($"Sistema Operacional: {Environment.OSVersion}", "INFO");
            Log($"Arquitetura: {(Environment.Is64BitOperatingSystem ? "x64" : "x86")}", "INFO");
            Log($"Data/Hora Início: {_sessionStartTime:dd/MM/yyyy HH:mm:ss}", "INFO");
            Log($"SessionId: {_sessionId}", "INFO");
            Log("================================================================", "INFO");
            Log("", "INFO");
        }

        /// <summary>
        /// Finaliza a sessão com estatísticas
        /// </summary>
        public void EndSession()
        {
            TimeSpan duration = DateTime.Now - _sessionStartTime;

            Log("", "INFO");
            Log("================================================================", "INFO");
            Log("=== FIM DA SESSÃO ===", "INFO");
            Log("================================================================", "INFO");
            Log($"Instalações realizadas: {_installationCount}", "INFO");
            Log($"Erros encontrados: {_errorCount}", "INFO");
            Log($"Duração total: {FormatDuration(duration)}", "INFO");
            Log($"Data/Hora Fim: {DateTime.Now:dd/MM/yyyy HH:mm:ss}", "INFO");
            Log("================================================================", "INFO");
            Log("", "INFO");
        }

        /// <summary>
        /// Registra uma mensagem no arquivo de log (MELHORADO)
        /// </summary>
        /// <param name="message">Mensagem a ser registrada</param>
        /// <param name="logType">Tipo do log (INFO, ERRO, AVISO, SUCESSO)</param>
        public void Log(string message, string logType = "INFO")
        {
            try
            {
                // Garante que o diretório de logs existe
                if (!Directory.Exists(_logDir))
                {
                    Directory.CreateDirectory(_logDir);
                }

                string logFilePath = Path.Combine(_logDir, $"{_osNumber}_InstallLog.txt");
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                string sid = string.IsNullOrWhiteSpace(_sessionId) ? "--------" : _sessionId;
                string logEntry = $"[{timestamp}] [{logType}] [{sid}] {message}{Environment.NewLine}";

                // APPEND = Continua o log existente
                File.AppendAllText(logFilePath, logEntry, Encoding.UTF8);

                // Incrementa contadores
                if (logType == "ERRO")
                {
                    _errorCount++;
                }
                else if (logType == "SUCESSO" && message.Contains("instalado"))
                {
                    _installationCount++;
                }
            }
            catch (Exception ex)
            {
                // Se não conseguir escrever no log, registra no Event Log do Windows
                System.Diagnostics.EventLog.WriteEntry("CPW Installer", 
                    $"Erro ao escrever log: {ex.Message}", 
                    System.Diagnostics.EventLogEntryType.Error);
            }
        }

        private void TryRotateCurrentLog()
        {
            try
            {
                if (!Directory.Exists(_logDir))
                    Directory.CreateDirectory(_logDir);

                string current = GetLogFilePath();
                if (!File.Exists(current))
                    return;

                // Move o log anterior para arquivo histórico (não perde informação).
                string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string archiveDir = Path.Combine(_logDir, "archive");
                Directory.CreateDirectory(archiveDir);
                string archived = Path.Combine(archiveDir, $"{_osNumber}_InstallLog_{ts}.txt");
                File.Move(current, archived);
            }
            catch
            {
                // best-effort: se não conseguir mover (arquivo em uso/permissão), mantém append
            }
        }

        public ILogSection BeginSection(string title)
        {
            return new LogSectionScope(this, title);
        }

        public interface ILogSection : IDisposable
        {
            bool Success { get; set; }
        }

        private sealed class LogSectionScope : ILogSection
        {
            private readonly LogService _log;
            private readonly string _title;
            private readonly DateTime _start;
            private bool _ended;

            public bool Success { get; set; } = true;

            public LogSectionScope(LogService log, string title)
            {
                _log = log;
                _title = string.IsNullOrWhiteSpace(title) ? "Seção" : title.Trim();
                _start = DateTime.Now;

                _log.Log("", "INFO");
                _log.Log("----------------------------------------------------------------", "INFO");
                _log.Log($">>> INÍCIO: {_title}", "INFO");
                _log.Log("----------------------------------------------------------------", "INFO");
            }

            public void Dispose()
            {
                if (_ended) return;
                _ended = true;
                TimeSpan d = DateTime.Now - _start;
                _log.Log("----------------------------------------------------------------", "INFO");
                _log.Log($"<<< FIM: {_title} | Resultado: {(Success ? "SUCESSO" : "ERRO")} | Duração: {_log.FormatDuration(d)}", Success ? "SUCESSO" : "ERRO");
                _log.Log("----------------------------------------------------------------", "INFO");
                _log.Log("", "INFO");
            }
        }

        /// <summary>
        /// Adiciona o conteúdo de um arquivo externo ao log principal
        /// Útil para integrar relatórios do CPU-Z, logs de instalação, etc.
        /// </summary>
        /// <param name="filePath">Caminho do arquivo externo</param>
        /// <param name="title">Título da seção (opcional)</param>
        /// <returns>True se integrado com sucesso</returns>
        public bool IntegrateExternalFile(string filePath, string title = null)
        {
            try
            {
                if (!File.Exists(filePath))
                {
                    Log($"Arquivo não encontrado para integração: {filePath}", "AVISO");
                    return false;
                }

                // Lê o conteúdo do arquivo externo
                string content = File.ReadAllText(filePath);

                // Adiciona cabeçalho
                Log("", "INFO");
                Log("┌─────────────────────────────────────────────────────────────────┐", "INFO");
                
                if (!string.IsNullOrEmpty(title))
                {
                    string paddedTitle = title.PadLeft((65 + title.Length) / 2).PadRight(65);
                    Log($"│{paddedTitle}│", "INFO");
                }
                else
                {
                    Log($"│  CONTEÚDO EXTERNO: {Path.GetFileName(filePath)}".PadRight(65) + "│", "INFO");
                }
                
                Log("└─────────────────────────────────────────────────────────────────┘", "INFO");
                Log("", "INFO");

                // Adiciona cada linha do conteúdo
                string[] lines = content.Split(new[] { Environment.NewLine, "\n" }, StringSplitOptions.None);
                foreach (string line in lines)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        Log(line.Trim(), "INFO");
                    }
                }

                // Adiciona rodapé
                Log("", "INFO");
                Log("┌─────────────────────────────────────────────────────────────────┐", "INFO");
                Log("│                     FIM DO CONTEÚDO EXTERNO                     │", "INFO");
                Log("└─────────────────────────────────────────────────────────────────┘", "INFO");
                Log("", "INFO");

                return true;
            }
            catch (Exception ex)
            {
                Log($"Erro ao integrar arquivo externo: {ex.Message}", "ERRO");
                return false;
            }
        }

        /// <summary>
        /// Adiciona um separador visual no log
        /// </summary>
        /// <param name="title">Título do separador (opcional)</param>
        public void LogSeparator(string title = null)
        {
            Log("", "INFO");
            if (!string.IsNullOrEmpty(title))
            {
                Log($"=== {title.ToUpper()} ===", "INFO");
            }
            else
            {
                Log("================================================================", "INFO");
            }
        }

        /// <summary>
        /// Registra informações detalhadas de uma instalação
        /// </summary>
        /// <param name="programName">Nome do programa</param>
        /// <param name="version">Versão (opcional)</param>
        /// <param name="success">Se foi instalado com sucesso</param>
        /// <param name="message">Mensagem adicional</param>
        public void LogInstallation(string programName, string version, bool success, string message = null)
        {
            if (success)
            {
                string msg = $"{programName}";
                if (!string.IsNullOrEmpty(version))
                {
                    msg += $" (v{version})";
                }
                msg += " instalado com sucesso!";
                
                if (!string.IsNullOrEmpty(message))
                {
                    msg += $" - {message}";
                }
                
                Log(msg, "SUCESSO");
            }
            else
            {
                string msg = $"Falha ao instalar {programName}";
                if (!string.IsNullOrEmpty(message))
                {
                    msg += $" - {message}";
                }
                
                Log(msg, "ERRO");
            }
        }

        /// <summary>
        /// Obtém o caminho completo do arquivo de log atual
        /// </summary>
        /// <returns>Caminho do arquivo de log</returns>
        public string GetLogFilePath()
        {
            return Path.Combine(_logDir, $"{_osNumber}_InstallLog.txt");
        }

        /// <summary>
        /// Pasta onde ficam os logs (ex.: C:\Compuword\Logs), mesma base do InstallLog.
        /// </summary>
        public string GetLogDirectory()
        {
            return _logDir;
        }

        /// <summary>
        /// Lê todo o conteúdo do log atual
        /// </summary>
        /// <returns>Conteúdo do arquivo de log ou mensagem de erro</returns>
        public string ReadLog()
        {
            try
            {
                string logFilePath = GetLogFilePath();
                if (File.Exists(logFilePath))
                {
                    return File.ReadAllText(logFilePath, Encoding.UTF8);
                }
                return "Arquivo de log não encontrado.";
            }
            catch (Exception ex)
            {
                return $"Erro ao ler o log: {ex.Message}";
            }
        }

        /// <summary>
        /// Formata uma duração em formato legível
        /// </summary>
        /// <param name="duration">TimeSpan da duração</param>
        /// <returns>String formatada</returns>
        private string FormatDuration(TimeSpan duration)
        {
            if (duration.TotalHours >= 1)
            {
                return $"{(int)duration.TotalHours} horas, {duration.Minutes} minutos e {duration.Seconds} segundos";
            }
            else if (duration.TotalMinutes >= 1)
            {
                return $"{(int)duration.TotalMinutes} minutos e {duration.Seconds} segundos";
            }
            else
            {
                return $"{duration.Seconds} segundos";
            }
        }

        /// <summary>
        /// Obtém estatísticas da sessão atual
        /// </summary>
        /// <returns>String com as estatísticas</returns>
        public string GetSessionStats()
        {
            TimeSpan duration = DateTime.Now - _sessionStartTime;
            return $"Instalações: {_installationCount} | Erros: {_errorCount} | Duração: {FormatDuration(duration)}";
        }
    }
}
