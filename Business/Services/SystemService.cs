using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace CPW.MainInstaller.Business.Services
{
    /// <summary>
    /// Serviço responsável pela detecção e gerenciamento de informações do sistema
    /// Camada de Negócio (Business Layer)
    /// </summary>
    public class SystemService
    {
        private string _architecture;

        /// <summary>
        /// Construtor que detecta automaticamente a arquitetura do sistema
        /// </summary>
        public SystemService()
        {
            DetectArchitecture();
        }

        /// <summary>
        /// Detecta se o sistema é 32 bits (x86) ou 64 bits (x64)
        /// </summary>
        private void DetectArchitecture()
        {
            // Verifica se a pasta SysWOW64 existe (só existe em sistemas 64 bits)
            string windowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string sysWow64Path = Path.Combine(windowsFolder, "SysWOW64");

            _architecture = Directory.Exists(sysWow64Path) ? "x64" : "x86";
        }

        /// <summary>
        /// Retorna a arquitetura do sistema
        /// </summary>
        /// <returns>String "x64" ou "x86"</returns>
        public string GetArchitecture()
        {
            return _architecture;
        }

        /// <summary>
        /// Verifica se o sistema é 64 bits
        /// </summary>
        /// <returns>True se for 64 bits</returns>
        public bool Is64Bit()
        {
            return _architecture == "x64";
        }

        /// <summary>
        /// Obtém o nome do sistema operacional
        /// </summary>
        /// <returns>Nome do SO (ex: "Windows 10")</returns>
        public string GetOperatingSystemName()
        {
            try
            {
                return Environment.OSVersion.VersionString;
            }
            catch (Exception)
            {
                return "Desconhecido";
            }
        }

        /// <summary>
        /// Obtém o nome da máquina
        /// </summary>
        /// <returns>Nome da máquina</returns>
        public string GetMachineName()
        {
            try
            {
                return Environment.MachineName;
            }
            catch (Exception)
            {
                return "Desconhecido";
            }
        }

        /// <summary>
        /// Verifica se o sistema operacional é Windows 7
        /// </summary>
        /// <returns>True se for Windows 7</returns>
        public bool IsWindows7()
        {
            try
            {
                var version = Environment.OSVersion.Version;
                // Windows 7 é version 6.1
                return version.Major == 6 && version.Minor == 1;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Verifica se o sistema operacional é Windows 10 ou superior
        /// </summary>
        /// <returns>True se for Windows 10+</returns>
        public bool IsWindows10OrNewer()
        {
            try
            {
                var version = Environment.OSVersion.Version;
                // Windows 10 é version 10.0 ou superior
                return version.Major >= 10;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Detecta se o sistema é máquina virtual ou física.
        /// Usa Win32_ComputerSystem (Manufacturer + Model) - método padrão do Windows.
        /// </summary>
        /// <param name="label">Label amigável: "Física", "Virtual (VMware)", "Virtual (Hyper-V)", etc.</param>
        /// <returns>True se for VM</returns>
        public bool IsVirtualMachine(out string label)
        {
            label = "Física";
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string manufacturer = (obj["Manufacturer"]?.ToString() ?? "").Trim();
                        string model = (obj["Model"]?.ToString() ?? "").Trim();
                        string combined = $"{manufacturer} {model}".ToUpperInvariant();

                        if (combined.IndexOf("VMWARE", StringComparison.Ordinal) >= 0)
                        {
                            label = "Virtual (VMware)";
                            return true;
                        }
                        if (combined.IndexOf("VIRTUALBOX", StringComparison.Ordinal) >= 0 || combined.IndexOf("INNOTEK", StringComparison.Ordinal) >= 0)
                        {
                            label = "Virtual (VirtualBox)";
                            return true;
                        }
                        if ((manufacturer.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0) && (model.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            label = "Virtual (Hyper-V)";
                            return true;
                        }
                        if (combined.IndexOf("QEMU", StringComparison.Ordinal) >= 0)
                        {
                            label = "Virtual (QEMU/KVM)";
                            return true;
                        }
                        if (combined.IndexOf("XEN", StringComparison.Ordinal) >= 0)
                        {
                            label = "Virtual (Xen)";
                            return true;
                        }
                        if (combined.IndexOf("VBOX", StringComparison.Ordinal) >= 0)
                        {
                            label = "Virtual (VirtualBox)";
                            return true;
                        }
                        if (model.IndexOf("Virtual Machine", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            label = "Virtual (Outro)";
                            return true;
                        }
                    }
                }
            }
            catch (Exception)
            {
                label = "Física (indeterminado)";
            }
            return false;
        }

        /// <summary>
        /// Valida horário local; se estiver incorreto, tenta sincronizar com servidor e fallback local.
        /// </summary>
        public TimeValidationResult ValidateAndSyncDateTime()
        {
            TimeValidationResult result = new TimeValidationResult
            {
                LocalTimeBefore = DateTime.Now
            };

            string serverHost = GetConfiguredServerHost();
            result.ReferenceServer = string.IsNullOrWhiteSpace(serverHost) ? "Não configurado" : serverHost;

            bool hasServerOffset = TryGetServerOffsetSeconds(serverHost, out double offsetSeconds, out string serverDetail);
            result.ServerOffsetSeconds = hasServerOffset ? (double?)offsetSeconds : null;

            if (hasServerOffset && Math.Abs(offsetSeconds) <= 120)
            {
                result.IsValid = true;
                result.Message = $"Horário local válido. Diferença para servidor '{serverHost}': {offsetSeconds:F2}s.";
                return FinalizeResult(result);
            }

            if (hasServerOffset)
            {
                bool serverSyncSuccess = TrySyncWithServer(serverHost, out string syncDetail);
                result.SyncAttempted = true;
                result.SyncSource = "Servidor";

                if (serverSyncSuccess)
                {
                    bool recheckOk = TryGetServerOffsetSeconds(serverHost, out double recheckedOffset, out _);
                    if (recheckOk && Math.Abs(recheckedOffset) <= 120)
                    {
                        result.IsValid = true;
                        result.Corrected = true;
                        result.ServerOffsetSeconds = recheckedOffset;
                        result.Message = $"Horário corrigido via servidor '{serverHost}'. Diferença final: {recheckedOffset:F2}s.";
                        return FinalizeResult(result);
                    }
                }

                result.SyncDetail = syncDetail;
                return TryLocalFallback(result, $"Falha na sincronização com servidor '{serverHost}'.");
            }

            if (IsLocalTimeObviouslyInvalid())
            {
                return TryLocalFallback(result, $"Não foi possível consultar o servidor ({serverDetail}).");
            }

            result.IsValid = true;
            result.Message = $"Horário local mantido. Servidor de tempo indisponível ({serverDetail}).";
            return FinalizeResult(result);
        }

        private TimeValidationResult TryLocalFallback(TimeValidationResult result, string reason)
        {
            bool localSyncSuccess = TrySyncLocalTime(out string localDetail);
            result.SyncAttempted = true;
            result.SyncSource = "Local";
            result.SyncDetail = localDetail;

            if (localSyncSuccess && !IsLocalTimeObviouslyInvalid())
            {
                result.IsValid = true;
                result.Corrected = true;
                result.Message = $"{reason} Horário ajustado por sincronização local.";
                return FinalizeResult(result);
            }

            result.IsValid = false;
            result.Message = $"{reason} Não foi possível corrigir automaticamente data/hora ({localDetail}).";
            return FinalizeResult(result);
        }

        private TimeValidationResult FinalizeResult(TimeValidationResult result)
        {
            result.LocalTimeAfter = DateTime.Now;
            return result;
        }

        private bool IsLocalTimeObviouslyInvalid()
        {
            DateTime now = DateTime.Now;
            return now.Year < 2022 || now.Year > DateTime.UtcNow.AddYears(1).Year;
        }

        /// <summary>
        /// Retorna host do servidor configurado no App.config.
        /// </summary>
        public string GetConfiguredServerHost()
        {
            string configuredAddress = ConfigurationManager.AppSettings["ServerAddress"];
            if (string.IsNullOrWhiteSpace(configuredAddress))
                return null;

            string trimmed = configuredAddress.Trim();
            trimmed = trimmed.TrimStart('\\').TrimStart('/');

            int slashIndex = trimmed.IndexOfAny(new[] { '\\', '/' });
            if (slashIndex > 0)
                trimmed = trimmed.Substring(0, slashIndex);

            return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
        }

        /// <summary>
        /// Garante timezone configurado (operação segura e idempotente).
        /// Compara com expectedTimeZoneId (ex: "E. South America Standard Time").
        /// Alterar timezone exige permissão de administrador; se falhar, o detalhe indica o motivo.
        /// </summary>
        public bool EnsureTimeZone(string expectedTimeZoneId, out string detail)
        {
            detail = string.Empty;

            if (string.IsNullOrWhiteSpace(expectedTimeZoneId))
            {
                detail = "Timezone esperado não informado.";
                return false;
            }

            bool currentOk = ExecuteCommandWithOutput("tzutil.exe", "/g", out string currentOut, out string currentErr, 8000);
            string currentZone = string.IsNullOrWhiteSpace(currentOut) ? string.Empty : currentOut.Trim();

            if (!currentOk)
            {
                detail = string.IsNullOrWhiteSpace(currentErr)
                    ? "Não foi possível ler o timezone atual (tzutil /g). Verifique se o comando está disponível."
                    : $"Não foi possível ler o timezone atual. Erro: {currentErr.Trim()}";
                return false;
            }

            if (string.Equals(currentZone, expectedTimeZoneId, StringComparison.OrdinalIgnoreCase))
            {
                detail = $"Timezone já está correto: {currentZone}.";
                return true;
            }

            bool setOk = ExecuteCommandWithOutput("tzutil.exe", $"/s \"{expectedTimeZoneId}\"", out string setOut, out string setErr, 8000);
            bool recheckOk = ExecuteCommandWithOutput("tzutil.exe", "/g", out string recheckOut, out string recheckErr, 8000);
            string finalZone = string.IsNullOrWhiteSpace(recheckOut) ? currentZone : recheckOut.Trim();

            if (setOk && recheckOk && string.Equals(finalZone, expectedTimeZoneId, StringComparison.OrdinalIgnoreCase))
            {
                detail = $"Timezone ajustado para {finalZone}.";
                return true;
            }

            string errMsg = $"{currentErr} {setErr} {recheckErr}".Trim();
            if (string.IsNullOrEmpty(finalZone)) finalZone = currentZone;
            detail = string.IsNullOrEmpty(finalZone)
                ? $"Esperado: {expectedTimeZoneId}. Falha ao alterar. {errMsg}"
                : $"Atual: {finalZone}. Esperado: {expectedTimeZoneId}. Falha ao alterar (pode exigir execução como administrador). {errMsg}";
            return false;
        }

        /// <summary>
        /// Testa servidor principal e fallback por IP para uso no startup.
        /// Usa: ServerAddress, ServerFallbackIp, ServerPingTimeoutMs do App.config.
        /// </summary>
        public bool TryResolveStartupServer(out string serverUsed, out string detail)
        {
            var logLines = new System.Collections.Generic.List<string>();
            string configured = GetConfiguredServerHost();
            string fallback = ConfigurationManager.AppSettings["ServerFallbackIp"] ?? "10.254.254.2";
            int timeoutMs = 3000;
            if (int.TryParse(ConfigurationManager.AppSettings["ServerPingTimeoutMs"], out int configuredTimeout) && configuredTimeout > 0)
                timeoutMs = Math.Min(configuredTimeout, 30000);

            logLines.Add($"[1] Tentativa ping em '{configured}' (timeout {timeoutMs}ms)...");
            string pingDetail1 = string.IsNullOrWhiteSpace(configured) ? "Host não configurado." : "";
            if (!string.IsNullOrWhiteSpace(configured) && IsHostReachable(configured, timeoutMs, out pingDetail1))
            {
                serverUsed = configured;
                detail = string.Join(" ", logLines) + " " + pingDetail1 + " [OK]";
                return true;
            }
            logLines.Add($"  -> {pingDetail1}");

            logLines.Add($"[2] Tentativa ping em '{fallback}' (timeout {timeoutMs}ms)...");
            string pingDetail2 = string.IsNullOrWhiteSpace(fallback) ? "Fallback não configurado." : "";
            if (!string.IsNullOrWhiteSpace(fallback) && IsHostReachable(fallback, timeoutMs, out pingDetail2))
            {
                serverUsed = fallback;
                detail = string.Join(" ", logLines) + " " + pingDetail2 + " [OK]";
                return true;
            }
            logLines.Add($"  -> {pingDetail2}");

            string uncPath = GetServerFolderPath();
            string uncDetail = "";
            string user = ConfigurationManager.AppSettings["NetworkUser"] ?? "";
            bool hasCreds = !string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(ConfigurationManager.AppSettings["NetworkPassword"]);
            logLines.Add($"[3] Tentativa acesso UNC '{uncPath}' (credenciais: {(hasCreds ? $"usuário '{user}'" : "não configuradas")})...");
            if (!string.IsNullOrWhiteSpace(uncPath) && TryAccessUncWithCredentials(uncPath, out uncDetail))
            {
                serverUsed = configured ?? fallback;
                detail = string.Join(" ", logLines) + " " + uncDetail + " [OK]";
                return true;
            }
            logLines.Add($"  -> {uncDetail}");

            serverUsed = configured ?? fallback;
            detail = string.Join(" ", logLines) + " Servidor indisponível.";
            return false;
        }

        /// <summary>
        /// Retorna o caminho da pasta do servidor para abrir (ServerFolderPath ou derivado de ServerAddress).
        /// </summary>
        public string GetServerFolderPath()
        {
            string path = ConfigurationManager.AppSettings["ServerFolderPath"];
            if (!string.IsNullOrWhiteSpace(path)) return path.Trim();
            string server = ConfigurationManager.AppSettings["ServerAddress"];
            if (string.IsNullOrWhiteSpace(server)) return null;
            return server.Trim().TrimEnd('\\') + "\\Programas";
        }

        /// <summary>
        /// Localiza um arquivo na pasta Programas. Procura primeiro em script\subpasta,
        /// depois em programas\subpasta, e por fim recursivamente em toda a pasta Programas.
        /// </summary>
        /// <param name="fileName">Nome do arquivo (ex: winrar-x64.exe)</param>
        /// <param name="preferredSubpaths">Subpastas prioritárias (ex: "x64", "comum"). Tenta script e programas.</param>
        /// <returns>Caminho completo ou null se não encontrado</returns>
        public string FindFileInProgramas(string fileName, params string[] preferredSubpaths)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;

            string scriptPath = (ConfigurationManager.AppSettings["ServerScriptPath"] ?? "").Trim();
            string folderPath = GetServerFolderPath() ?? "";

            var toTry = new List<string>();
            string arch = GetArchitecture();

            if (preferredSubpaths != null && preferredSubpaths.Length > 0)
            {
                foreach (string sub in preferredSubpaths)
                {
                    if (string.IsNullOrWhiteSpace(sub)) continue;
                    if (!string.IsNullOrEmpty(scriptPath))
                        toTry.Add(Path.Combine(scriptPath, sub.Trim(), fileName));
                    if (!string.IsNullOrEmpty(folderPath))
                        toTry.Add(Path.Combine(folderPath, sub.Trim(), fileName));
                }
            }

            if (!string.IsNullOrEmpty(scriptPath))
                toTry.Add(Path.Combine(scriptPath, fileName));
            if (!string.IsNullOrEmpty(folderPath))
                toTry.Add(Path.Combine(folderPath, fileName));

            foreach (string p in toTry)
            {
                try { if (File.Exists(p)) return p; } catch { }
            }

            string basePath = !string.IsNullOrEmpty(folderPath) ? folderPath : scriptPath;
            if (!string.IsNullOrEmpty(basePath))
            {
                try
                {
                    if (Directory.Exists(basePath))
                    {
                        string[] found = Directory.GetFiles(basePath, fileName, SearchOption.AllDirectories);
                        if (found != null && found.Length > 0) return found[0];
                    }
                }
                catch { }
            }
            return null;
        }

        /// <summary>
        /// Localiza o executável do Firefox na pasta Programas (vários nomes usados em servidores).
        /// Ordem: nomes exatos em comum → Firefox*.exe em comum → busca recursiva Firefox*.exe em Programas.
        /// </summary>
        public string FindFirefoxInstallerInProgramas(string fallbackCommonUncPath)
        {
            string[] exactNames =
            {
                "Firefox Installer.exe",
                "FirefoxInstaller.exe",
                "Firefox Setup.exe"
            };
            foreach (string name in exactNames)
            {
                string p = FindFileInProgramas(name, "comum");
                if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
                if (!string.IsNullOrEmpty(fallbackCommonUncPath))
                {
                    string fp = Path.Combine(fallbackCommonUncPath, name);
                    if (File.Exists(fp)) return fp;
                }
            }

            string scriptPath = (ConfigurationManager.AppSettings["ServerScriptPath"] ?? "").Trim();
            string folderPath = GetServerFolderPath() ?? "";
            foreach (string comumDir in new[]
                     {
                         string.IsNullOrEmpty(scriptPath) ? null : Path.Combine(scriptPath, "comum"),
                         string.IsNullOrEmpty(folderPath) ? null : Path.Combine(folderPath, "comum")
                     })
            {
                if (string.IsNullOrEmpty(comumDir) || !Directory.Exists(comumDir)) continue;
                try
                {
                    foreach (string pattern in new[] { "Firefox*.exe", "firefox*.exe" })
                    {
                        string[] files = Directory.GetFiles(comumDir, pattern, SearchOption.TopDirectoryOnly);
                        if (files != null && files.Length > 0)
                        {
                            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                            return files[0];
                        }
                    }
                }
                catch { }
            }

            if (!string.IsNullOrEmpty(folderPath) && Directory.Exists(folderPath))
            {
                try
                {
                    string[] found = Directory.GetFiles(folderPath, "Firefox*.exe", SearchOption.AllDirectories);
                    if (found != null && found.Length > 0)
                    {
                        Array.Sort(found, StringComparer.OrdinalIgnoreCase);
                        return found[0];
                    }
                }
                catch { }
            }

            return null;
        }

        /// <summary>
        /// Tenta acessar o caminho UNC usando credenciais do App.config (NetworkUser, NetworkPassword, NetworkDomain).
        /// Executa net use para estabelecer a conexão antes de verificar.
        /// </summary>
        public bool TryAccessUncWithCredentials(string uncPath, out string detail)
        {
            detail = string.Empty;
            if (string.IsNullOrWhiteSpace(uncPath) || !uncPath.StartsWith("\\\\"))
                return false;

            string user = ConfigurationManager.AppSettings["NetworkUser"];
            string pwd = ConfigurationManager.AppSettings["NetworkPassword"];
            string domain = ConfigurationManager.AppSettings["NetworkDomain"] ?? "";
            domain = domain.Trim().TrimStart('@');
            string fullUser = string.IsNullOrEmpty(domain) ? user : $"{user}@{domain}";

            try
            {
                string rootUnc = uncPath.Substring(0, uncPath.IndexOf('\\', 2) >= 0 ? uncPath.IndexOf('\\', 2) : uncPath.Length);
                if (rootUnc.Length < 3) rootUnc = uncPath;

                bool netOk = ExecuteCommandWithOutput("net", $"use \"{rootUnc}\" /user:{fullUser} \"{pwd}\"", out string netOut, out string netErr, 8000);
                if (!netOk && (netErr.Contains("1219") || netErr.Contains("already")))
                    netOk = true;

                if (Directory.Exists(uncPath))
                {
                    detail = $"Acesso UNC OK: {uncPath}";
                    return true;
                }

                if (Directory.Exists(rootUnc))
                {
                    detail = $"Acesso UNC OK: {rootUnc}";
                    return true;
                }

                string errMsg = string.IsNullOrWhiteSpace(netErr) ? "Acesso negado ao caminho UNC" : netErr.Trim();
                if (!string.IsNullOrWhiteSpace(netOut)) errMsg = $"{errMsg} [saída net use: {netOut.Trim()}]";
                detail = errMsg;
                return false;
            }
            catch (Exception ex)
            {
                detail = $"Erro ao acessar UNC: {ex.Message}";
                return false;
            }
        }

        private bool IsHostReachable(string host, int timeoutMs, out string detail)
        {
            detail = string.Empty;

            if (string.IsNullOrWhiteSpace(host))
            {
                detail = "Host vazio.";
                return false;
            }

            try
            {
                using (Ping ping = new Ping())
                {
                    PingReply reply = ping.Send(host, timeoutMs);
                    bool ok = reply != null && reply.Status == IPStatus.Success;
                    detail = ok
                        ? $"Ping OK em {host} ({reply.RoundtripTime}ms)."
                        : $"Ping falhou em {host} ({reply?.Status.ToString() ?? "sem resposta"}).";
                    return ok;
                }
            }
            catch (Exception ex)
            {
                detail = $"Erro no ping para {host}: {ex.Message}";
                return false;
            }
        }

        private bool TryGetServerOffsetSeconds(string serverHost, out double offsetSeconds, out string detail)
        {
            offsetSeconds = 0;
            detail = "Servidor não configurado";

            if (string.IsNullOrWhiteSpace(serverHost))
                return false;

            bool commandOk = ExecuteCommandWithOutput(
                "w32tm.exe",
                $"/stripchart /computer:{serverHost} /samples:1 /dataonly",
                out string output,
                out string error);

            string combined = $"{output} {error}";
            Match match = Regex.Match(combined, @"([+-]?\d+[\.,]?\d*)s", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                detail = string.IsNullOrWhiteSpace(combined)
                    ? "Sem retorno ao consultar offset"
                    : combined.Trim();
                return false;
            }

            string numeric = match.Groups[1].Value.Replace(',', '.');
            if (!double.TryParse(numeric, NumberStyles.Float, CultureInfo.InvariantCulture, out offsetSeconds))
            {
                detail = "Não foi possível converter offset de tempo";
                return false;
            }

            detail = $"Offset encontrado: {offsetSeconds:F2}s";
            return commandOk || Math.Abs(offsetSeconds) >= 0;
        }

        private bool TrySyncWithServer(string serverHost, out string detail)
        {
            bool configOk = ExecuteCommandWithOutput(
                "w32tm.exe",
                $"/config /manualpeerlist:\"{serverHost},0x9\" /syncfromflags:manual /update",
                out string configOut,
                out string configErr);

            bool resyncOk = ExecuteCommandWithOutput(
                "w32tm.exe",
                "/resync /rediscover",
                out string syncOut,
                out string syncErr);

            detail = $"{configOut} {configErr} {syncOut} {syncErr}".Trim();
            return configOk && resyncOk;
        }

        private bool TrySyncLocalTime(out string detail)
        {
            bool rediscoverOk = ExecuteCommandWithOutput(
                "w32tm.exe",
                "/resync /rediscover",
                out string out1,
                out string err1);

            if (rediscoverOk)
            {
                detail = $"{out1} {err1}".Trim();
                return true;
            }

            bool configPeerOk = ExecuteCommandWithOutput(
                "w32tm.exe",
                "/config /manualpeerlist:\"time.windows.com,0x9 pool.ntp.org,0x9\" /syncfromflags:manual /update",
                out string out2,
                out string err2);

            bool resyncOk = ExecuteCommandWithOutput(
                "w32tm.exe",
                "/resync",
                out string out3,
                out string err3);

            detail = $"{out1} {err1} {out2} {err2} {out3} {err3}".Trim();
            return configPeerOk && resyncOk;
        }

        private bool ExecuteCommandWithOutput(
            string command,
            string arguments,
            out string stdOut,
            out string stdErr,
            int timeoutMs = 30000)
        {
            stdOut = string.Empty;
            stdErr = string.Empty;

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
                    if (!process.WaitForExit(timeoutMs))
                    {
                        try { process.Kill(); } catch { }
                        stdErr = "Comando expirou por timeout.";
                        return false;
                    }

                    stdOut = process.StandardOutput.ReadToEnd();
                    stdErr = process.StandardError.ReadToEnd();
                    return process.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                stdErr = ex.Message;
                return false;
            }
        }
    }

    /// <summary>
    /// Resultado da validação/sincronização de data e hora.
    /// </summary>
    public class TimeValidationResult
    {
        public bool IsValid { get; set; }
        public bool Corrected { get; set; }
        public bool SyncAttempted { get; set; }
        public string SyncSource { get; set; }
        public string ReferenceServer { get; set; }
        public double? ServerOffsetSeconds { get; set; }
        public DateTime LocalTimeBefore { get; set; }
        public DateTime LocalTimeAfter { get; set; }
        public string SyncDetail { get; set; }
        public string Message { get; set; }
    }
}
