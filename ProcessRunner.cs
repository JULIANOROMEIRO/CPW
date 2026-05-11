using System;
using System.Configuration;
using System.Diagnostics;
using System.IO;

namespace CPW.MainInstaller
{
    // Classe para executar comandos e gerenciar o log
    public static class ProcessRunner
    {
        private static readonly string LogDir = ConfigurationManager.AppSettings["LogDir"];

        /// <summary>
        /// Função central para executar qualquer comando do sistema (msiexec, choco, .exe, .bat)
        /// </summary>
        public static bool ExecuteCommand(string command, string arguments, string osNumber, bool waitForExit = true)
        {
            string logFilePath = Path.Combine(LogDir, $"{osNumber}_InstallLog.txt");
            string fullCommand = $"{command} {arguments}".Trim();

            LogMessage(logFilePath, $"[EXEC] Tentando executar: {fullCommand}");

            try
            {
                if (!string.IsNullOrEmpty(command) && command.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    && command.IndexOf('\\') >= 0 && !File.Exists(command))
                {
                    LogMessage(logFilePath, $"[ERRO] Ficheiro do instalador não existe (caminho inválido ou rede indisponível): {command}");
                    return false;
                }

                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = command,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process process = new Process { StartInfo = startInfo })
                {
                    process.Start();

                    if (waitForExit)
                    {
                        // Captura e loga a saída e erro em tempo real
                        string output = process.StandardOutput.ReadToEnd();
                        string error = process.StandardError.ReadToEnd();

                        process.WaitForExit();

                        if (!string.IsNullOrEmpty(output))
                            LogMessage(logFilePath, $"[STDOUT] {output.Trim()}");
                        if (!string.IsNullOrEmpty(error))
                            LogMessage(logFilePath, $"[STDERR] {error.Trim()}");

                        // O sucesso é verificado pelo código de saída
                        if (process.ExitCode == 0)
                        {
                            LogMessage(logFilePath, $"[SUCESSO] Comando concluído. Código de Saída: {process.ExitCode}");
                            return true;
                        }
                        else
                        {
                            LogMessage(logFilePath, $"[FALHA] Comando falhou! Código de Saída: {process.ExitCode}");
                            return false;
                        }
                    }
                    // Se não for para esperar, considere que a execução foi iniciada com sucesso
                    return true;
                }
            }
            catch (Exception ex)
            {
                LogMessage(logFilePath, $"[ERRO FATAL] Falha ao iniciar o processo: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Lança um processo interativo em janela separada, sem bloquear a UI.
        /// Use para scripts que exigem interação do usuário (ex: Microsoft Activation Scripts).
        /// </summary>
        public static bool LaunchInteractive(string command, string arguments, string osNumber, string workingDirectory = null)
        {
            string logFilePath = Path.Combine(LogDir, $"{osNumber}_InstallLog.txt");
            LogMessage(logFilePath, $"[EXEC] Lançando processo interativo (sem esperar): {command} {arguments}".Trim());

            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = command,
                    Arguments = arguments,
                    UseShellExecute = true,
                    CreateNoWindow = false
                };
                if (!string.IsNullOrEmpty(workingDirectory))
                    startInfo.WorkingDirectory = workingDirectory;

                Process.Start(startInfo);
                LogMessage(logFilePath, "[INFO] Processo interativo iniciado em janela separada.");
                return true;
            }
            catch (Exception ex)
            {
                LogMessage(logFilePath, $"[ERRO FATAL] Falha ao iniciar processo interativo: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Método auxiliar de log
        /// </summary>
        private static void LogMessage(string logFilePath, string message)
        {
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            string logDirectory = Path.GetDirectoryName(logFilePath);

            if (!Directory.Exists(logDirectory))
            {
                Directory.CreateDirectory(logDirectory);
            }

            File.AppendAllText(logFilePath, $"{timestamp} - {message}{Environment.NewLine}");
        }
    }
}