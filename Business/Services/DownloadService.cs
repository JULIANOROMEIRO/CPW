using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CPW.MainInstaller.Business.Services
{
    /// <summary>
    /// Serviço responsável por download de arquivos da internet
    /// Camada de Negócio (Business Layer)
    /// Suporta retry, validação de hash, e progress tracking
    /// </summary>
    public class DownloadService
    {
        private readonly LogService _logService;
        private readonly int _maxRetries = 3;

        /// <summary>
        /// Construtor que inicializa as dependências
        /// </summary>
        /// <param name="logService">Serviço de log</param>
        public DownloadService(LogService logService)
        {
            _logService = logService;
        }

        /// <summary>
        /// Converte UNC do servidor (ex.: \\fs.cpw.local) em URL HTTP para /programas (nginx).
        /// </summary>
        public static string DeriveHttpProgramasUrlFromServerAddress(string serverAddress)
        {
            if (string.IsNullOrWhiteSpace(serverAddress)) return null;
            string h = serverAddress.Trim().TrimStart('\\');
            int slash = h.IndexOf('\\');
            if (slash > 0) h = h.Substring(0, slash);
            return string.IsNullOrEmpty(h) ? null : "http://" + h + "/programas";
        }

        /// <summary>
        /// Alinha URL HTTP local ao FQDN do ServerAddress quando o config ainda usa host curto (ex.: http://fs/programas).
        /// </summary>
        public static string NormalizeLocalProgramasHttpUrl(string localUrl, string serverAddress)
        {
            string derived = DeriveHttpProgramasUrlFromServerAddress(serverAddress);
            if (string.IsNullOrWhiteSpace(localUrl))
                return derived ?? localUrl;
            string u = localUrl.Trim();
            if (u.StartsWith("http://fs/", StringComparison.OrdinalIgnoreCase) &&
                u.IndexOf(".cpw.local", StringComparison.OrdinalIgnoreCase) < 0 &&
                !string.IsNullOrEmpty(derived))
                return derived;
            return u;
        }

        private static void ApplyHttpBasicAuth(WebClient client, string username, string password)
        {
            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password)) return;
            string token = Convert.ToBase64String(Encoding.ASCII.GetBytes(username + ":" + password));
            client.Headers[HttpRequestHeader.Authorization] = "Basic " + token;
        }

        /// <summary>
        /// Baixa um arquivo da internet com retry automático.
        /// </summary>
        /// <param name="url">URL do arquivo a baixar</param>
        /// <param name="destinationPath">Caminho completo onde salvar o arquivo</param>
        /// <param name="expectedMD5">Hash MD5 esperado para validação (opcional)</param>
        /// <param name="username">Usuário para autenticação HTTP (opcional, ex: site Compuword)</param>
        /// <param name="password">Senha para autenticação HTTP (opcional)</param>
        /// <param name="progressCallback">Callback para atualização visual: (percentual, bytesRecebidos, totalBytes). Chamado em thread de background.</param>
        /// <returns>True se baixado com sucesso</returns>
        public bool DownloadFile(string url, string destinationPath, string expectedMD5 = null, string username = null, string password = null, Action<int, long, long> progressCallback = null)
        {
            _logService.Log($"Iniciando download de: {url}", "INFO");

            string directory = Path.GetDirectoryName(destinationPath);
            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
                _logService.Log($"Diretório criado: {directory}", "INFO");
            }

            for (int attempt = 1; attempt <= _maxRetries; attempt++)
            {
                try
                {
                    _logService.Log($"Tentativa {attempt} de {_maxRetries}...", "INFO");

                    using (WebClient client = new WebClient())
                    {
                        client.Headers.Add("User-Agent", "CPW-Installer/2.0");
                        if (!string.IsNullOrEmpty(username) && !string.IsNullOrEmpty(password))
                        {
                            client.Credentials = new NetworkCredential(username, password);
                            ApplyHttpBasicAuth(client, username, password);
                        }

                        client.DownloadProgressChanged += (s, e) =>
                        {
                            progressCallback?.Invoke(e.ProgressPercentage, e.BytesReceived, e.TotalBytesToReceive);
                            if (e.ProgressPercentage % 25 == 0)
                            {
                                _logService.Log($"Progresso: {e.ProgressPercentage}% ({FormatBytes(e.BytesReceived)} / {FormatBytes(e.TotalBytesToReceive)})", "INFO");
                            }
                        };

                        client.DownloadFile(url, destinationPath);
                    }

                    // Verifica se o arquivo foi criado
                    if (!File.Exists(destinationPath))
                    {
                        _logService.Log("Arquivo não foi criado após download.", "ERRO");
                        continue;
                    }

                    // Obtém informações do arquivo
                    FileInfo fileInfo = new FileInfo(destinationPath);
                    _logService.Log($"Download concluído! Tamanho: {FormatBytes(fileInfo.Length)}", "SUCESSO");

                    // Valida hash MD5 se fornecido
                    if (!string.IsNullOrEmpty(expectedMD5))
                    {
                        _logService.Log("Validando integridade do arquivo (MD5)...", "INFO");
                        string actualMD5 = CalculateMD5(destinationPath);

                        if (actualMD5.Equals(expectedMD5, StringComparison.OrdinalIgnoreCase))
                        {
                            _logService.Log("Hash MD5 válido! Arquivo íntegro.", "SUCESSO");
                        }
                        else
                        {
                            _logService.Log($"Hash MD5 inválido! Esperado: {expectedMD5}, Obtido: {actualMD5}", "ERRO");
                            File.Delete(destinationPath);
                            continue;
                        }
                    }

                    return true;
                }
                catch (WebException ex)
                {
                    _logService.Log($"Erro de rede na tentativa {attempt}: {ex.Message}", "ERRO");

                    if (ex.Status == WebExceptionStatus.Timeout)
                    {
                        _logService.Log("Timeout - Tentando novamente...", "AVISO");
                    }

                    if (attempt == _maxRetries)
                    {
                        _logService.Log("Número máximo de tentativas atingido.", "ERRO");
                        return false;
                    }

                    // Aguarda antes de tentar novamente (backoff exponencial)
                    int waitSeconds = attempt * 2;
                    _logService.Log($"Aguardando {waitSeconds} segundos antes de tentar novamente...", "AVISO");
                    System.Threading.Thread.Sleep(waitSeconds * 1000);
                }
                catch (Exception ex)
                {
                    _logService.Log($"Erro inesperado: {ex.Message}", "ERRO");
                    return false;
                }
            }

            return false;
        }

        /// <summary>
        /// Calcula o hash MD5 de um arquivo
        /// </summary>
        /// <param name="filePath">Caminho do arquivo</param>
        /// <returns>Hash MD5 em formato hexadecimal</returns>
        private string CalculateMD5(string filePath)
        {
            try
            {
                using (MD5 md5 = MD5.Create())
                {
                    using (FileStream stream = File.OpenRead(filePath))
                    {
                        byte[] hash = md5.ComputeHash(stream);
                        return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
                    }
                }
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao calcular MD5: {ex.Message}", "ERRO");
                return string.Empty;
            }
        }

        /// <summary>
        /// Formata bytes em formato legível (KB, MB, GB)
        /// </summary>
        /// <param name="bytes">Número de bytes</param>
        /// <returns>String formatada</returns>
        internal static string FormatBytes(long bytes)
        {
            string[] sizes = { "B", "KB", "MB", "GB", "TB" };
            double len = bytes;
            int order = 0;

            while (len >= 1024 && order < sizes.Length - 1)
            {
                order++;
                len = len / 1024;
            }

            return $"{len:0.##} {sizes[order]}";
        }

        /// <summary>
        /// Obtém o listing da raiz do site (Index of) com autenticação.
        /// Usado para descobrir dinamicamente os arquivos disponíveis em softwares.compuword.com.br.
        /// HttpWebRequest + PreAuthenticate + cabeçalho Basic evita 401 em nginx que o WebClient às vezes não envia na 1ª requisição.
        /// </summary>
        /// <param name="baseUrl">URL base (ex: https://softwares.compuword.com.br)</param>
        /// <param name="username">Usuário para autenticação</param>
        /// <param name="password">Senha para autenticação</param>
        /// <returns>HTML do Index of ou null em caso de erro</returns>
        public string FetchDirectoryListing(string baseUrl, string username, string password)
        {
            try
            {
                string url = baseUrl.TrimEnd('/') + "/";
                _logService.Log($"Consultando raiz do site: {url}", "INFO");

                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "GET";
                request.Timeout = 30000;
                request.UserAgent = "CPW-Installer/2.0";
                request.PreAuthenticate = true;
                if (!string.IsNullOrEmpty(username) && !string.IsNullOrEmpty(password))
                {
                    request.Credentials = new NetworkCredential(username, password);
                    ApplyHttpBasicAuthRequest(request, username, password);
                }

                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream()))
                {
                    return reader.ReadToEnd();
                }
            }
            catch (WebException ex)
            {
                _logService.Log($"Erro ao obter listing da raiz: {ex.Message}", "AVISO");
                return null;
            }
            catch (Exception ex)
            {
                _logService.Log($"Erro ao obter listing da raiz: {ex.Message}", "AVISO");
                return null;
            }
        }

        private static void ApplyHttpBasicAuthRequest(HttpWebRequest request, string username, string password)
        {
            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password)) return;
            string token = Convert.ToBase64String(Encoding.ASCII.GetBytes(username + ":" + password));
            request.Headers[HttpRequestHeader.Authorization] = "Basic " + token;
        }

        /// <summary>
        /// Resolve a URL de um arquivo no site Compuword a partir da raiz.
        /// Busca no Index of pelos nomes já usados no fluxo (Disk2VHD, Autoruns, Process Explorer, CPU-Z).
        /// </summary>
        /// <param name="configKey">Chave do config (ex: Disk2VHD_DownloadURL)</param>
        /// <param name="baseUrl">URL base do site</param>
        /// <param name="username">Usuário</param>
        /// <param name="password">Senha</param>
        /// <returns>URL completa do arquivo ou null se não encontrado</returns>
        public string ResolveCompuwordUrlFromRoot(string configKey, string baseUrl, string username, string password)
        {
            string[] searchPatterns = GetSearchPatternsForConfigKey(configKey);
            if (searchPatterns == null || searchPatterns.Length == 0) return null;

            string normalizedBase = baseUrl.TrimEnd('/');
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string found = SearchInListing(normalizedBase, "", searchPatterns, username, password, visited, 0, 3);
            return string.IsNullOrEmpty(found) ? null : found;
        }

        /// <summary>
        /// Busca recursivamente no "Index of" do site Compuword por um nome de arquivo específico (case-insensitive),
        /// retornando a URL completa quando encontrado. Útil para localizar instaladores que mudaram de pasta.
        /// </summary>
        public string ResolveCompuwordUrlByFileName(string baseUrl, string fileName, string username, string password, int maxDepth = 6)
        {
            if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(fileName))
                return null;
            string normalizedBase = baseUrl.TrimEnd('/');
            string target = fileName.Trim();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return SearchByFileName(normalizedBase, "", target, username, password, visited, 0, Math.Max(1, maxDepth));
        }

        private sealed class FileCandidate
        {
            public string Url;
            public string FileName;
            public int ExtPriority;
            public int Similarity;
            public Version Version;
            public int Depth;
        }

        private static string NormalizeToken(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s.Trim().ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static int GetExtPriority(string fileName)
        {
            string ext = (Path.GetExtension(fileName ?? "") ?? "").ToLowerInvariant();
            // Regra pedida: sempre tentar .zip primeiro; depois .exe; demais por último.
            if (ext == ".zip") return 3;
            if (ext == ".exe") return 2;
            if (ext == ".msi") return 1;
            return 0;
        }

        private static Version TryParseVersionFromFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;
            // Extrai padrões comuns: 7.2.0, 2.10, 1.2.3.4, etc.
            // Ex.: PowerShell-7.2.0-win-x64.msi / cpu-z_2.10-en.zip
            var m = Regex.Match(fileName, @"(?<!\d)(\d+(?:[._-]\d+){1,3})(?!\d)");
            if (!m.Success) return null;

            string raw = m.Groups[1].Value;
            string cleaned = raw.Replace('_', '.').Replace('-', '.');
            // Mantém apenas dígitos e pontos
            var sb = new StringBuilder(cleaned.Length);
            foreach (char c in cleaned)
                if ((c >= '0' && c <= '9') || c == '.') sb.Append(c);
            cleaned = sb.ToString().Trim('.');

            Version v;
            if (Version.TryParse(cleaned, out v)) return v;
            return null;
        }

        private static int ComputeSimilarity(string candidateFileName, string targetFileName, string targetToken)
        {
            if (string.IsNullOrWhiteSpace(candidateFileName)) return 0;
            if (!string.IsNullOrWhiteSpace(targetFileName) &&
                candidateFileName.Equals(targetFileName, StringComparison.OrdinalIgnoreCase))
                return 100; // match exato

            string candToken = NormalizeToken(Path.GetFileNameWithoutExtension(candidateFileName));
            if (!string.IsNullOrWhiteSpace(targetToken) && candToken == targetToken) return 80;
            if (!string.IsNullOrWhiteSpace(targetToken) && candToken.Contains(targetToken)) return 60;
            // fallback: contém parte do texto original (menos agressivo)
            if (!string.IsNullOrWhiteSpace(targetFileName) &&
                candidateFileName.IndexOf(Path.GetFileNameWithoutExtension(targetFileName), StringComparison.OrdinalIgnoreCase) >= 0)
                return 40;
            return 0;
        }

        private static bool IsBetterCandidate(FileCandidate a, FileCandidate b)
        {
            if (a == null) return false;
            if (b == null) return true;

            // 1) Similaridade primeiro (match exato ganha)
            if (a.Similarity != b.Similarity) return a.Similarity > b.Similarity;
            // 2) Extensão (zip > exe > msi > outros)
            if (a.ExtPriority != b.ExtPriority) return a.ExtPriority > b.ExtPriority;
            // 3) Versão (maior é melhor)
            Version av = a.Version ?? new Version(0, 0);
            Version bv = b.Version ?? new Version(0, 0);
            int vc = av.CompareTo(bv);
            if (vc != 0) return vc > 0;
            // 4) Menor profundidade (mais perto da raiz)
            if (a.Depth != b.Depth) return a.Depth < b.Depth;
            // 5) Desempate estável por nome
            return string.Compare(a.FileName ?? "", b.FileName ?? "", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private string SearchByFileName(string baseUrl, string currentPath, string targetFileName, string username, string password, HashSet<string> visited, int depth, int maxDepth)
        {
            if (depth > maxDepth) return null;

            string url = baseUrl.TrimEnd('/') + "/" + (currentPath ?? "").TrimStart('/');
            if (visited.Contains(url)) return null;
            visited.Add(url);

            string html = FetchDirectoryListing(url, username, password);
            if (string.IsNullOrEmpty(html)) return null;

            var entries = ParseIndexOfHtml(html);
            string targetToken = NormalizeToken(Path.GetFileNameWithoutExtension(targetFileName));
            FileCandidate best = null;
            foreach (var entry in entries)
            {
                string href = entry.Item1;
                string name = entry.Item2;
                bool isDir = entry.Item3;
                if (string.IsNullOrWhiteSpace(href) || href == ".." || href == ".") continue;
                string decodedName = Uri.UnescapeDataString(name ?? href).TrimEnd('/');

                string basePath = (currentPath ?? "").TrimEnd('/');
                string fullHref = string.IsNullOrEmpty(basePath) ? href : basePath + "/" + href;

                if (isDir)
                {
                    string subPath = fullHref.TrimEnd('/') + "/";
                    string found = SearchByFileName(baseUrl, subPath, targetFileName, username, password, visited, depth + 1, maxDepth);
                    // found pode ser o "melhor" do sub-árvore. Compara com o melhor atual.
                    if (!string.IsNullOrEmpty(found))
                    {
                        string fn = Path.GetFileName(found);
                        var cand = new FileCandidate
                        {
                            Url = found,
                            FileName = fn,
                            ExtPriority = GetExtPriority(fn),
                            Similarity = ComputeSimilarity(fn, targetFileName, targetToken),
                            Version = TryParseVersionFromFileName(fn),
                            Depth = depth + 1
                        };
                        if (IsBetterCandidate(cand, best)) best = cand;
                    }
                }
                else
                {
                    string fileOnly = Path.GetFileName(decodedName);
                    if (string.IsNullOrEmpty(fileOnly))
                        fileOnly = decodedName;

                    // Filtra para tipos relevantes (zip/exe/msi). Pedido: sempre tentar zip, nome semelhante e exe.
                    int extPri = GetExtPriority(fileOnly);
                    if (extPri <= 0) continue;

                    int sim = ComputeSimilarity(fileOnly, targetFileName, targetToken);
                    if (sim <= 0) continue;

                    string hrefClean = href.Split('?')[0].Trim();
                    string fullUrl = hrefClean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                     hrefClean.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                        ? hrefClean
                        : baseUrl.TrimEnd('/') + "/" + fullHref.TrimStart('/');

                    var cand = new FileCandidate
                    {
                        Url = fullUrl,
                        FileName = fileOnly,
                        ExtPriority = extPri,
                        Similarity = sim,
                        Version = TryParseVersionFromFileName(fileOnly),
                        Depth = depth
                    };
                    if (IsBetterCandidate(cand, best)) best = cand;
                }
            }
            if (best != null && !string.IsNullOrEmpty(best.Url))
            {
                string v = best.Version != null ? best.Version.ToString() : "n/d";
                _logService.Log($"Arquivo selecionado (busca inteligente): {best.Url} | sim={best.Similarity} | ext={best.ExtPriority} | ver={v}", "INFO");
                return best.Url;
            }
            return null;
        }

        private string[] GetSearchPatternsForConfigKey(string configKey)
        {
            if (configKey == "Disk2VHD_DownloadURL") return new[] { "disk2vhd", "Disk2vhd", "Disk2VHD" };
            if (configKey == "Autoruns_DownloadURL") return new[] { "autoruns", "Autoruns" };
            if (configKey == "ProcessExplorer_DownloadURL") return new[] { "processexplorer", "procexp", "ProcessExplorer" };
            if (configKey == "CPUZ_DownloadURL") return new[] { "cpu-z", "cpuz", "cpu_z" };
            return null;
        }

        private string SearchInListing(string baseUrl, string currentPath, string[] searchPatterns, string username, string password, HashSet<string> visited, int depth, int maxDepth)
        {
            if (depth > maxDepth) return null;

            string url = baseUrl.TrimEnd('/') + "/" + (currentPath ?? "").TrimStart('/');
            if (visited.Contains(url)) return null;
            visited.Add(url);

            string html = FetchDirectoryListing(url, username, password);
            if (string.IsNullOrEmpty(html)) return null;

            var entries = ParseIndexOfHtml(html);
            foreach (var entry in entries)
            {
                string href = entry.Item1;
                string name = entry.Item2;
                bool isDir = entry.Item3;
                if (string.IsNullOrWhiteSpace(href) || href == ".." || href == ".") continue;

                string decodedName = Uri.UnescapeDataString(name ?? href).TrimEnd('/');
                string basePath = (currentPath ?? "").TrimEnd('/');
                string fullHref = string.IsNullOrEmpty(basePath) ? href : basePath + "/" + href;

                if (isDir)
                {
                    string subPath = fullHref.TrimEnd('/') + "/";
                    string found = SearchInListing(baseUrl, subPath, searchPatterns, username, password, visited, depth + 1, maxDepth);
                    if (!string.IsNullOrEmpty(found)) return found;
                }
                else
                {
                    bool isZip = decodedName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                    bool isExe = decodedName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                    if (!isZip && !isExe) continue;

                    foreach (string pattern in searchPatterns)
                    {
                        if (decodedName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            string fullUrl = baseUrl.TrimEnd('/') + "/" + fullHref.TrimStart('/');
                            _logService.Log($"Arquivo encontrado na raiz do site: {fullUrl}", "INFO");
                            return fullUrl;
                        }
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Parseia HTML no formato Apache "Index of" e extrai links (href, nome, se é diretório).
        /// </summary>
        public List<Tuple<string, string, bool>> ParseIndexOfHtml(string html)
        {
            var result = new List<Tuple<string, string, bool>>();
            var regex = new Regex(@"<a\s+href=""([^""]+)""[^>]*>([^<]*)</a>", RegexOptions.IgnoreCase);
            foreach (Match m in regex.Matches(html))
            {
                string href = m.Groups[1].Value.Trim();
                string name = m.Groups[2].Value.Trim();
                bool isDir = href.EndsWith("/") || name.EndsWith("/");
                if (href.StartsWith("?") || href.StartsWith("#")) continue;
                result.Add(Tuple.Create(href, name, isDir));
            }
            return result;
        }

        private static bool IsImageFileName(string pathOrName)
        {
            string ext = Path.GetExtension(pathOrName)?.ToLowerInvariant();
            switch (ext)
            {
                case ".jpg":
                case ".jpeg":
                case ".png":
                case ".bmp":
                case ".webp":
                    return true;
                default:
                    return false;
            }
        }

        private static int CopyAllImagesFromDirectoryTree(string sourceRoot, string destDir)
        {
            if (string.IsNullOrWhiteSpace(sourceRoot) || !Directory.Exists(sourceRoot) ||
                string.IsNullOrWhiteSpace(destDir))
                return 0;
            Directory.CreateDirectory(destDir);
            int n = 0;
            foreach (string file in Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories))
            {
                if (!IsImageFileName(file))
                    continue;
                string name = Path.GetFileName(file);
                if (string.IsNullOrEmpty(name))
                    continue;
                string dest = Path.Combine(destDir, name);
                try
                {
                    File.Copy(file, dest, true);
                    n++;
                }
                catch
                {
                    // continua com os demais
                }
            }
            return n;
        }

        private int TryDownloadZipExtractImagesToDirectory(
            string zipUrl,
            string destDir,
            string username,
            string password,
            Action<int, long, long> progressCallback)
        {
            string tempZip = Path.Combine(Path.GetTempPath(), "cpw-oem-art-" + Guid.NewGuid().ToString("N") + ".zip");
            string tempExtract = Path.Combine(Path.GetTempPath(), "cpw-oem-art-extract-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempExtract);
                if (!DownloadFile(zipUrl, tempZip, null, username, password, progressCallback))
                    return 0;
                ZipFile.ExtractToDirectory(tempZip, tempExtract);
                int n = CopyAllImagesFromDirectoryTree(tempExtract, destDir);
                if (n > 0)
                    _logService.Log($"Arte OEM: extraídas {n} imagem(ns) do pacote {zipUrl}", "SUCESSO");
                return n;
            }
            catch (Exception ex)
            {
                _logService.Log($"Arte OEM: falha ao extrair {zipUrl} — {ex.Message}", "AVISO");
                return 0;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempZip))
                        File.Delete(tempZip);
                }
                catch { }
                try
                {
                    if (Directory.Exists(tempExtract))
                        Directory.Delete(tempExtract, true);
                }
                catch { }
            }
        }

        /// <summary>
        /// Obtém imagens OEM/wallpaper via HTTP a partir da base .../programas (mesmas URLs que SoftwaresCompuword_*).
        /// Ordem: tenta ZIPs conhecidos em &lt;base&gt;/&lt;artFolder&gt;/, depois lista "Index of" e baixa imagens na raiz dessa pasta.
        /// </summary>
        public int TryDownloadOemArtFromProgramasBase(
            string programasBaseUrl,
            string artFolderRelative,
            string destDir,
            string username,
            string password,
            Action<int, long, long> progressCallback = null)
        {
            if (string.IsNullOrWhiteSpace(programasBaseUrl) || string.IsNullOrWhiteSpace(destDir))
                return 0;
            string baseNorm = programasBaseUrl.Trim().TrimEnd('/');
            string rel = string.IsNullOrWhiteSpace(artFolderRelative) ? "art" : artFolderRelative.Trim().Trim('/');
            var folderCandidates = new List<string>();
            void AddFolderCandidate(string v)
            {
                if (string.IsNullOrWhiteSpace(v)) return;
                string n = v.Trim().Trim('/');
                if (n.Length == 0) return;
                foreach (string e in folderCandidates)
                    if (string.Equals(e, n, StringComparison.OrdinalIgnoreCase))
                        return;
                folderCandidates.Add(n);
            }
            AddFolderCandidate(rel);
            // Fallbacks comuns observados no servidor/site:
            AddFolderCandidate("art");
            AddFolderCandidate("Arts");
            AddFolderCandidate("PROGRAMAS");
            AddFolderCandidate("programas");

            Directory.CreateDirectory(destDir);

            foreach (string folderRel in folderCandidates)
            {
                string folderUrl = baseNorm + "/" + folderRel + "/";

                foreach (string zipName in new[]
                         {
                             "oem-art.zip", "oem_wallpaper.zip", "wallpaper-art.zip", "OemArt.zip", "art.zip", "Arts.zip", "arts.zip"
                         })
                {
                    string zipUrl = folderUrl + zipName;
                    if (!IsUrlAccessible(zipUrl, username, password))
                        continue;
                    int fromZip = TryDownloadZipExtractImagesToDirectory(zipUrl, destDir, username, password, progressCallback);
                    if (fromZip > 0)
                        return fromZip;
                }

                int direct = 0;
                foreach (string directName in new[] { "logo.jpg", "logo.png", "oem-logo.jpg", "wallpaper.jpg", "wallpaper.png" })
                {
                    string directUrl = folderUrl + directName;
                    if (!IsUrlAccessible(directUrl, username, password))
                        continue;
                    string destPath = Path.Combine(destDir, Path.GetFileName(directName));
                    if (DownloadFile(directUrl, destPath, null, username, password, progressCallback))
                        direct++;
                }
                if (direct > 0)
                {
                    _logService.Log($"Arte OEM: {direct} imagem(ns) baixada(s) por URL direta em {folderUrl}", "SUCESSO");
                    return direct;
                }

                string html = FetchDirectoryListing(folderUrl, username, password);
                if (string.IsNullOrWhiteSpace(html))
                {
                    _logService.Log($"Arte OEM: sem listagem HTTP (Index of) em {folderUrl} — zip e URLs diretas já tentados.", "INFO");
                    continue;
                }

                int downloaded = 0;
                foreach (Tuple<string, string, bool> entry in ParseIndexOfHtml(html))
                {
                    string href = entry.Item1;
                    string name = entry.Item2;
                    bool isDir = entry.Item3;
                    if (isDir || string.IsNullOrWhiteSpace(href))
                        continue;
                    if (href.IndexOf("..", StringComparison.Ordinal) >= 0)
                        continue;

                    string decoded = Uri.UnescapeDataString((name ?? href).Trim().TrimEnd('/'));
                    string hrefClean = href.Split('?')[0].Trim();
                    if (!IsImageFileName(decoded) && !IsImageFileName(hrefClean))
                        continue;

                    string fileName = Path.GetFileName(decoded);
                    if (string.IsNullOrEmpty(fileName))
                        fileName = Path.GetFileName(hrefClean);
                    if (string.IsNullOrEmpty(fileName) || fileName.IndexOf("..", StringComparison.Ordinal) >= 0)
                        continue;

                    string fileUrl;
                    if (hrefClean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        hrefClean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        fileUrl = hrefClean;
                    else
                        fileUrl = folderUrl + hrefClean.TrimStart('/');

                    string destPath = Path.Combine(destDir, fileName);
                    if (DownloadFile(fileUrl, destPath, null, username, password, progressCallback))
                        downloaded++;
                }

                if (downloaded > 0)
                {
                    _logService.Log($"Arte OEM: {downloaded} imagem(ns) baixada(s) de {folderUrl}", "SUCESSO");
                    return downloaded;
                }
            }

            return 0;
        }

        /// <summary>
        /// Verifica se uma URL é válida e acessível
        /// </summary>
        /// <param name="url">URL a verificar</param>
        /// <returns>True se a URL é válida e acessível</returns>
        public bool IsUrlAccessible(string url, string username = null, string password = null)
        {
            try
            {
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "HEAD";
                request.Timeout = 5000; // 5 segundos
                if (!string.IsNullOrEmpty(username) && !string.IsNullOrEmpty(password))
                {
                    request.Credentials = new NetworkCredential(username, password);
                    request.PreAuthenticate = true;
                    ApplyHttpBasicAuthRequest(request, username, password);
                }

                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    return response.StatusCode == HttpStatusCode.OK;
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Obtém o tamanho de um arquivo remoto sem baixá-lo
        /// </summary>
        /// <param name="url">URL do arquivo</param>
        /// <returns>Tamanho em bytes ou -1 se não conseguir obter</returns>
        public long GetRemoteFileSize(string url)
        {
            try
            {
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "HEAD";
                request.Timeout = 5000;

                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    return response.ContentLength;
                }
            }
            catch
            {
                return -1;
            }
        }
    }
}
