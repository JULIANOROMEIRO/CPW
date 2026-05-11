using System;
using System.Configuration;
using System.IO;

namespace CPW.MainInstaller.Business.Services
{
    /// <summary>
    /// Serviço responsável pela lógica de gerenciamento da Ordem de Serviço (OS)
    /// Camada de Negócio (Business Layer)
    /// </summary>
    public class OSService
    {
        /// <summary>Valor padrao criado pelo instalador - deve ser substituido pela OS real.</summary>
        public const string DefaultPlaceholder = "000000";

        private readonly string _osFilePath;
        private string _currentOS;

        /// <summary>Verifica se a OS e o placeholder padrao (deve solicitar a OS real).</summary>
        public bool IsDefaultPlaceholder(string osNumber)
        {
            return !string.IsNullOrEmpty(osNumber) && osNumber.Trim() == DefaultPlaceholder;
        }

        /// <summary>
        /// Construtor que inicializa o caminho do arquivo de OS
        /// </summary>
        public OSService()
        {
            _osFilePath = ConfigurationManager.AppSettings["OsFilePath"];
        }

        /// <summary>
        /// Obtém o número da OS atual
        /// </summary>
        /// <returns>Número da OS ou null se não estiver definida</returns>
        public string GetCurrentOS()
        {
            return _currentOS;
        }

        /// <summary>
        /// Tenta carregar a OS do arquivo. Se não existir, retorna false
        /// </summary>
        /// <returns>True se a OS foi carregada com sucesso</returns>
        public bool TryLoadOSFromFile()
        {
            try
            {
                if (File.Exists(_osFilePath))
                {
                    string osContent = File.ReadAllText(_osFilePath).Trim();
                    if (!string.IsNullOrEmpty(osContent))
                    {
                        _currentOS = osContent;
                        return true;
                    }
                }
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Define manualmente o número da OS e salva no arquivo
        /// </summary>
        /// <param name="osNumber">Número da OS</param>
        /// <returns>True se foi salvo com sucesso</returns>
        public bool SetOS(string osNumber)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(osNumber))
                {
                    return false;
                }

                _currentOS = osNumber.Trim();

                // Garante que o diretório existe
                string directory = Path.GetDirectoryName(_osFilePath);
                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                // Salva no arquivo
                File.WriteAllText(_osFilePath, _currentOS);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Valida se o número da OS está no formato correto (apenas números)
        /// </summary>
        /// <param name="osNumber">Número da OS a validar</param>
        /// <returns>True se o formato é válido</returns>
        public bool ValidateOSFormat(string osNumber)
        {
            if (string.IsNullOrWhiteSpace(osNumber))
            {
                return false;
            }

            // Verifica se contém apenas números
            foreach (char c in osNumber)
            {
                if (!char.IsDigit(c))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
