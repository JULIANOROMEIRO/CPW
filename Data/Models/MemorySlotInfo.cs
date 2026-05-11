using System;

namespace CPW.MainInstaller.Data.Models
{
    /// <summary>
    /// Informações de um slot de memória RAM (posição, capacidade, velocidade, número de série).
    /// </summary>
    public class MemorySlotInfo
    {
        /// <summary>Posição/slot (ex.: DIMM 0, Bank A).</summary>
        public string Slot { get; set; }

        /// <summary>Capacidade em MB.</summary>
        public long CapacityMB { get; set; }

        /// <summary>Velocidade em MHz (pode ser 0 se não reportado).</summary>
        public uint SpeedMHz { get; set; }

        /// <summary>Número de série do módulo (pode ser vazio em alguns sistemas).</summary>
        public string SerialNumber { get; set; }

        /// <summary>Fabricante (se disponível).</summary>
        public string Manufacturer { get; set; }

        /// <summary>Número de peça (PartNumber) se disponível.</summary>
        public string PartNumber { get; set; }
    }
}
