using System;
using System.Collections.Generic;

namespace CPW.MainInstaller.Data.Models
{
    /// <summary>
    /// Snapshot de números de série e identificadores de hardware (CPU, discos, GPU, rede).
    /// Usado para inventário detalhado e vínculo com a OS.
    /// </summary>
    public class HardwareSerialsInfo
    {
        /// <summary>Identificador estável da instalação (ex.: MachineGuid + disco SO).</summary>
        public string InstallationId { get; set; }

        /// <summary>Data/hora da coleta.</summary>
        public DateTime CollectedAt { get; set; }

        /// <summary>OS vinculada.</summary>
        public string OSNumber { get; set; }

        /// <summary>Módulos de RAM (slot, capacidade, velocidade, série).</summary>
        public List<MemorySlotInfo> MemorySlots { get; set; } = new List<MemorySlotInfo>();

        /// <summary>Processador: nome e identificador (ProcessorId WMI).</summary>
        public string ProcessorName { get; set; }

        public string ProcessorId { get; set; }

        /// <summary>Discos: modelo e número de série (trimado).</summary>
        public List<(string Model, string Serial)> Disks { get; set; } = new List<(string, string)>();

        /// <summary>Placas de vídeo: nome e PNP ID (serial não costuma vir via WMI).</summary>
        public List<(string Name, string PnpId)> GPUs { get; set; } = new List<(string, string)>();

        /// <summary>Adaptadores de rede físicos: nome e MAC.</summary>
        public List<(string Name, string MacAddress)> NetworkAdapters { get; set; } = new List<(string, string)>();
    }
}
