using System;

namespace CPW.MainInstaller.Data.Models
{
    /// <summary>
    /// Modelo que representa informações de hardware coletadas
    /// </summary>
    public class HardwareInfo
    {
        /// <summary>
        /// Número da Ordem de Serviço
        /// </summary>
        public string OSNumber { get; set; }

        /// <summary>
        /// Processador (CPU)
        /// </summary>
        public string Processor { get; set; }

        /// <summary>
        /// Memória RAM em GB
        /// </summary>
        public int MemoryGB { get; set; }

        /// <summary>
        /// Capacidade do disco rígido em GB
        /// </summary>
        public int DiskCapacityGB { get; set; }

        /// <summary>
        /// Placa de vídeo (GPU)
        /// </summary>
        public string GPU { get; set; }

        /// <summary>
        /// Sistema operacional
        /// </summary>
        public string OperatingSystem { get; set; }

        /// <summary>
        /// Arquitetura (x86 ou x64)
        /// </summary>
        public string Architecture { get; set; }

        /// <summary>
        /// Placa mãe
        /// </summary>
        public string Motherboard { get; set; }

        /// <summary>
        /// Data da coleta
        /// </summary>
        public DateTime CollectionDate { get; set; }
    }
}
