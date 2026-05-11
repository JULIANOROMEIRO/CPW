using CPW.MainInstaller.Data.Models;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Management;
using Microsoft.Win32;

namespace CPW.MainInstaller.Business.Services
{
    /// <summary>
    /// Serviço responsável pela coleta de informações de hardware
    /// Camada de Negócio (Business Layer)
    /// </summary>
    public class HardwareService
    {
        private readonly LogService _logService;
        private readonly SystemService _systemService;
        private readonly CPUZService _cpuzService;
        private string _osNumber;

        /// <summary>
        /// Construtor que inicializa as dependências
        /// </summary>
        /// <param name="logService">Serviço de log</param>
        /// <param name="systemService">Serviço de sistema</param>
        /// <param name="cpuzService">Serviço do CPU-Z</param>
        public HardwareService(LogService logService, SystemService systemService, CPUZService cpuzService)
        {
            _logService = logService;
            _systemService = systemService;
            _cpuzService = cpuzService;
        }

        /// <summary>
        /// Define o número da OS atual
        /// </summary>
        /// <param name="osNumber">Número da OS</param>
        public void SetOSNumber(string osNumber)
        {
            _osNumber = osNumber;
            _cpuzService.SetOSNumber(osNumber);
        }

        /// <summary>
        /// Coleta todas as informações de hardware do sistema
        /// </summary>
        /// <returns>Objeto HardwareInfo com as informações coletadas</returns>
        public HardwareInfo CollectHardwareInfo()
        {
            _logService.Log("=== INICIANDO COLETA DE HARDWARE ===", "INFO");

            HardwareInfo hardware = new HardwareInfo
            {
                OSNumber = _osNumber,
                Architecture = _systemService.GetArchitecture(),
                OperatingSystem = _systemService.GetOperatingSystemName(),
                CollectionDate = DateTime.Now
            };

            try
            {
                // Coleta informações de CPU
                hardware.Processor = GetProcessorInfo();
                _logService.Log($"Processador: {hardware.Processor}", "INFO");

                // Coleta informações de memória RAM
                hardware.MemoryGB = GetMemoryInfo();
                _logService.Log($"Memória RAM: {hardware.MemoryGB} GB", "INFO");

                // Coleta informações de disco
                hardware.DiskCapacityGB = GetDiskInfo();
                _logService.Log($"Capacidade do Disco: {hardware.DiskCapacityGB} GB", "INFO");

                // Coleta informações de GPU
                hardware.GPU = GetGPUInfo();
                _logService.Log($"GPU: {hardware.GPU}", "INFO");

                // Coleta informações de placa mãe
                hardware.Motherboard = GetMotherboardInfo();
                _logService.Log($"Placa Mãe: {hardware.Motherboard}", "INFO");

                _logService.Log("=== COLETA DE HARDWARE CONCLUÍDA ===", "SUCESSO");
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao coletar hardware: {ex.Message}", "ERRO");
            }

            return hardware;
        }

        /// <summary>
        /// Executa o CPU-Z usando o serviço inteligente
        /// Busca, baixa se necessário, e gera relatório integrado ao log
        /// </summary>
        /// <returns>True se executado com sucesso</returns>
        public bool RunCPUZ()
        {
            return _cpuzService.EnsureCPUZAndRun();
        }

        /// <summary>
        /// Executa o CPU-Z em modo interativo (abre a janela)
        /// </summary>
        /// <returns>True se executado</returns>
        public bool RunCPUZInteractive()
        {
            return _cpuzService.RunCPUZInteractive();
        }

        /// <summary>
        /// Retorna uma linha de resumo do último relatório CPU-Z (item 3.4) para exibir no card.
        /// </summary>
        public string GetCPUZReportSummaryLine()
        {
            return _cpuzService.GetCPUZReportSummaryLine();
        }

        /// <summary>
        /// Obtém informações do processador usando WMI
        /// </summary>
        /// <returns>Nome do processador</returns>
        private string GetProcessorInfo()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        return obj["Name"]?.ToString() ?? "Desconhecido";
                    }
                }
            }
            catch (Exception)
            {
                return "Erro ao coletar";
            }

            return "Desconhecido";
        }

        /// <summary>
        /// Obtém informações de memória RAM usando WMI
        /// </summary>
        /// <returns>Capacidade total em GB</returns>
        private int GetMemoryInfo()
        {
            try
            {
                long totalMemoryBytes = 0;

                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Capacity FROM Win32_PhysicalMemory"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        totalMemoryBytes += Convert.ToInt64(obj["Capacity"]);
                    }
                }

                // Converte de bytes para GB
                return (int)(totalMemoryBytes / (1024 * 1024 * 1024));
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>
        /// Obtém informações de disco rígido usando WMI
        /// </summary>
        /// <returns>Capacidade total em GB</returns>
        private int GetDiskInfo()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Size FROM Win32_DiskDrive"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        long sizeBytes = Convert.ToInt64(obj["Size"]);
                        // Retorna o tamanho do primeiro disco encontrado
                        return (int)(sizeBytes / (1024 * 1024 * 1024));
                    }
                }
            }
            catch (Exception)
            {
                return 0;
            }

            return 0;
        }

        /// <summary>
        /// Obtém informações da GPU usando WMI
        /// </summary>
        /// <returns>Nome da GPU</returns>
        private string GetGPUInfo()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        return obj["Name"]?.ToString() ?? "Desconhecido";
                    }
                }
            }
            catch (Exception)
            {
                return "Erro ao coletar";
            }

            return "Desconhecido";
        }

        /// <summary>
        /// Obtém informações da placa mãe usando WMI
        /// </summary>
        /// <returns>Nome da placa mãe</returns>
        private string GetMotherboardInfo()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Product, Manufacturer FROM Win32_BaseBoard"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string manufacturer = obj["Manufacturer"]?.ToString() ?? "";
                        string product = obj["Product"]?.ToString() ?? "";
                        return $"{manufacturer} {product}".Trim();
                    }
                }
            }
            catch (Exception)
            {
                return "Erro ao coletar";
            }

            return "Desconhecido";
        }

        // ---------- Números de série e identificador de instalação (itens 1.8, 1.9, 1.10) ----------

        /// <summary>
        /// Retorna lista de módulos de RAM com slot, capacidade, velocidade e número de série.
        /// </summary>
        public List<MemorySlotInfo> GetMemorySlotsWithSerials()
        {
            var list = new List<MemorySlotInfo>();
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT DeviceLocator, Capacity, Speed, SerialNumber, Manufacturer, PartNumber FROM Win32_PhysicalMemory"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        long capacityBytes = obj["Capacity"] != null ? Convert.ToInt64(obj["Capacity"]) : 0;
                        list.Add(new MemorySlotInfo
                        {
                            Slot = obj["DeviceLocator"]?.ToString()?.Trim() ?? "N/A",
                            CapacityMB = capacityBytes / (1024 * 1024),
                            SpeedMHz = obj["Speed"] != null ? Convert.ToUInt32(obj["Speed"]) : 0,
                            SerialNumber = obj["SerialNumber"]?.ToString()?.Trim() ?? "",
                            Manufacturer = obj["Manufacturer"]?.ToString()?.Trim() ?? "",
                            PartNumber = obj["PartNumber"]?.ToString()?.Trim() ?? ""
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao coletar slots de memória: {ex.Message}", "ERRO");
            }
            return list;
        }

        /// <summary>
        /// Identificador estável da instalação (MachineGuid + identificador do disco do SO).
        /// </summary>
        public string GetInstallationId()
        {
            string machineGuid = "";
            try
            {
                using (var rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                {
                    machineGuid = rk?.GetValue("MachineGuid")?.ToString()?.Trim() ?? "";
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao ler MachineGuid: {ex.Message}", "ERRO");
            }
            string diskId = "";
            try
            {
                string systemDrive = Environment.GetFolderPath(Environment.SpecialFolder.System).Substring(0, 2);
                using (var searcher = new ManagementObjectSearcher("SELECT SerialNumber, Model FROM Win32_DiskDrive"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string serial = obj["SerialNumber"]?.ToString()?.Trim() ?? "";
                        string model = obj["Model"]?.ToString()?.Trim() ?? "";
                        if (!string.IsNullOrEmpty(serial)) { diskId = $"{model}_{serial}"; break; }
                    }
                }
                if (string.IsNullOrEmpty(diskId)) diskId = systemDrive;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao obter disco SO: {ex.Message}", "ERRO");
            }
            return $"{machineGuid}_{(diskId ?? "").Replace(" ", "_")}";
        }

        /// <summary>
        /// MachineGuid do Windows (registro), até 64 caracteres — enviado à CPW API em /atendimentos/iniciar.
        /// </summary>
        public string GetWindowsMachineGuidOrEmpty()
        {
            try
            {
                using (var rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                {
                    string g = rk?.GetValue("MachineGuid")?.ToString()?.Trim() ?? "";
                    return g.Length <= 64 ? g : g.Substring(0, 64);
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao ler MachineGuid (API): {ex.Message}", "ERRO");
                return "";
            }
        }

        /// <summary>
        /// Serial da BIOS (WMI), até 128 caracteres — opcional para /atendimentos/iniciar.
        /// </summary>
        public string GetBiosSerialOrEmpty()
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_BIOS"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string sn = obj["SerialNumber"]?.ToString()?.Trim() ?? "";
                        if (string.IsNullOrEmpty(sn)) continue;
                        return sn.Length <= 128 ? sn : sn.Substring(0, 128);
                    }
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao ler serial BIOS (API): {ex.Message}", "ERRO");
            }
            return "";
        }

        /// <summary>
        /// Serial do chassis (WMI), até 128 caracteres — opcional para /atendimentos/iniciar.
        /// </summary>
        public string GetChassisSerialOrEmpty()
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_SystemEnclosure"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string sn = obj["SerialNumber"]?.ToString()?.Trim() ?? "";
                        if (string.IsNullOrEmpty(sn)) continue;
                        return sn.Length <= 128 ? sn : sn.Substring(0, 128);
                    }
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao ler serial chassis (API): {ex.Message}", "ERRO");
            }
            return "";
        }

        /// <summary>
        /// Coleta snapshot completo de números de série e identificadores (CPU, RAM, discos, GPU, rede).
        /// </summary>
        public HardwareSerialsInfo CollectHardwareSerialsInfo()
        {
            var info = new HardwareSerialsInfo
            {
                OSNumber = _osNumber,
                CollectedAt = DateTime.Now,
                InstallationId = GetInstallationId(),
                MemorySlots = GetMemorySlotsWithSerials()
            };

            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name, ProcessorId FROM Win32_Processor"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        info.ProcessorName = obj["Name"]?.ToString()?.Trim() ?? "";
                        info.ProcessorId = obj["ProcessorId"]?.ToString()?.Trim() ?? "";
                        break;
                    }
                }
            }
            catch (Exception ex) { _logService.Log($"Erro CPU serial: {ex.Message}", "ERRO"); }

            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Model, SerialNumber FROM Win32_DiskDrive"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string model = obj["Model"]?.ToString()?.Trim() ?? "";
                        string serial = obj["SerialNumber"]?.ToString()?.Trim() ?? "";
                        info.Disks.Add((model, serial));
                    }
                }
            }
            catch (Exception ex) { _logService.Log($"Erro discos: {ex.Message}", "ERRO"); }

            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_VideoController"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string name = obj["Name"]?.ToString()?.Trim() ?? "";
                        string pnp = obj["PNPDeviceID"]?.ToString()?.Trim() ?? "";
                        info.GPUs.Add((name, pnp));
                    }
                }
            }
            catch (Exception ex) { _logService.Log($"Erro GPU: {ex.Message}", "ERRO"); }

            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name, MACAddress FROM Win32_NetworkAdapter WHERE PhysicalAdapter=TRUE AND MACAddress IS NOT NULL"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string name = obj["Name"]?.ToString()?.Trim() ?? "";
                        string mac = obj["MACAddress"]?.ToString()?.Trim() ?? "";
                        if (!string.IsNullOrEmpty(mac)) info.NetworkAdapters.Add((name, mac));
                    }
                }
            }
            catch (Exception ex) { _logService.Log($"Erro rede: {ex.Message}", "ERRO"); }

            return info;
        }

        /// <summary>
        /// Grava log de memórias por execução (data/hora, OS, usuário, slots com série).
        /// Retorna o caminho do arquivo de log atual (por OS).
        /// </summary>
        public string LogMemorySlotsToFile()
        {
            string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
            Directory.CreateDirectory(logDir);
            string filePath = Path.Combine(logDir, $"MemoryLog_{_osNumber ?? "sem_os"}.txt");
            var slots = GetMemorySlotsWithSerials();
            string user = Environment.UserName;
            string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{_osNumber ?? "sem_os"}\t{user}\tSlots={slots.Count}";
            try
            {
                File.AppendAllText(filePath, line + Environment.NewLine);
                foreach (var s in slots)
                    File.AppendAllText(filePath, $"\tSlot={s.Slot}\tCapacityMB={s.CapacityMB}\tSpeedMHz={s.SpeedMHz}\tSerial={s.SerialNumber}\tManufacturer={s.Manufacturer}" + Environment.NewLine);
                File.AppendAllText(filePath, "---" + Environment.NewLine);
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao gravar log de memórias: {ex.Message}", "ERRO");
            }
            return filePath;
        }

        /// <summary>
        /// Retorna o caminho do arquivo de log de memórias para a OS atual (para visualização/comparação).
        /// </summary>
        public string GetMemoryLogFilePath()
        {
            string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
            return Path.Combine(logDir, $"MemoryLog_{_osNumber ?? "sem_os"}.txt");
        }

        /// <summary>
        /// Grava snapshot de hardware (identificador, séries, RAM, discos, rede) em arquivo texto para histórico.
        /// </summary>
        public string SaveHardwareSerialsSnapshotToFile()
        {
            string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
            Directory.CreateDirectory(logDir);
            string filePath = Path.Combine(logDir, $"HardwareSerials_{_osNumber ?? "sem_os"}_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            try
            {
                var info = CollectHardwareSerialsInfo();
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"InstallationId={info.InstallationId}");
                sb.AppendLine($"OSNumber={info.OSNumber}");
                sb.AppendLine($"CollectedAt={info.CollectedAt:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"Processor={info.ProcessorName} | Id={info.ProcessorId}");
                sb.AppendLine("MemorySlots:");
                foreach (var m in info.MemorySlots)
                    sb.AppendLine($"  {m.Slot}: {m.CapacityMB}MB {m.SpeedMHz}MHz Série={m.SerialNumber}");
                sb.AppendLine("Disks:");
                foreach (var d in info.Disks)
                    sb.AppendLine($"  {d.Model} | {d.Serial}");
                sb.AppendLine("NetworkAdapters:");
                foreach (var n in info.NetworkAdapters)
                    sb.AppendLine($"  {n.Name}: {n.MacAddress}");
                File.WriteAllText(filePath, sb.ToString(), System.Text.Encoding.UTF8);
                return filePath;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao gravar snapshot de hardware: {ex.Message}", "ERRO");
                return null;
            }
        }
    }
}
