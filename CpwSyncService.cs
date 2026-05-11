using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using CPW.MainInstaller.Business.Services;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CPW.MainInstaller
{
    internal sealed class CpwSyncService
    {
        private readonly CpwApiClient _api;
        private readonly Func<string> _getOsNumero;
        private readonly Func<string> _getInstallationId;
        private readonly HardwareService _hardwareService;
        private readonly LogService _log;

        private int? _sessaoId;
        private int? _maquinaId;
        /// <summary>Dica opcional enviada só no primeiro POST /atendimentos/iniciar (criação de OS na API).</summary>
        private string _atendimentoClienteNome;
        private string _atendimentoClienteDocumento;

        public CpwSyncService(
            CpwApiClient api,
            Func<string> getOsNumero,
            Func<string> getInstallationId,
            HardwareService hardwareService = null,
            LogService logService = null)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
            _getOsNumero = getOsNumero ?? throw new ArgumentNullException(nameof(getOsNumero));
            _getInstallationId = getInstallationId ?? throw new ArgumentNullException(nameof(getInstallationId));
            _hardwareService = hardwareService;
            _log = logService;
        }

        public bool IsEnabled() => _api.IsEnabled();

        public int? GetSessaoId() => _sessaoId;
        public int? GetMaquinaId() => _maquinaId;

        public void ClearAtendimentoClienteAssociacao()
        {
            _atendimentoClienteNome = null;
            _atendimentoClienteDocumento = null;
        }

        /// <summary>Associar OS nova na API a um cliente (nome/documento). Usado só quando a API cria a OS automaticamente.</summary>
        public void SetAtendimentoClienteAssociacao(string nome, string documento)
        {
            _atendimentoClienteNome = string.IsNullOrWhiteSpace(nome) ? null : TrimToMax(nome.Trim(), 255);
            _atendimentoClienteDocumento = string.IsNullOrWhiteSpace(documento)
                ? null
                : TrimToMax(documento.Trim(), 32);
        }

        private static string TrimToMax(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Length <= maxLen ? s : s.Substring(0, maxLen);
        }

        public void TryStartInBackground()
        {
            if (!IsEnabled()) return;
            Task.Run(async () =>
            {
                try
                {
                    await EnsureAtendimentoStartedAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[CPW API] TryStartInBackground /atendimentos/iniciar: " + ex);
                    return;
                }
                try
                {
                    await SendInteracaoAsync("app", "iniciado", "Aplicativo iniciado", CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[CPW API] TryStartInBackground /sessoes/.../interacoes: " + ex);
                }
            });
        }

        public void TryFinalizeInBackground()
        {
            if (!IsEnabled()) return;
            int? sessaoId = _sessaoId;
            if (sessaoId == null) return;
            Task.Run(async () =>
            {
                try
                {
                    await _api.PostJsonAsync(_api.GetPrefix() + "/sessoes/" + sessaoId.Value + "/finalizar", "{}", CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // Não bloquear saída
                }
            });
        }

        public async Task EnsureAtendimentoStartedAsync(CancellationToken ct)
        {
            if (!IsEnabled()) return;
            if (_sessaoId != null && _maquinaId != null) return;

            string os = (_getOsNumero() ?? "").Trim();
            // Mesma normalização da API (trim + limite NVARCHAR(255)), evita mismatch em faltantes.
            string installationId = (_getInstallationId() ?? "").Trim();
            if (installationId.Length > 255)
                installationId = installationId.Substring(0, 255);
            if (string.IsNullOrWhiteSpace(os) || string.IsNullOrWhiteSpace(installationId))
                return;

            var req = new AtendimentoIniciar
            {
                os_numero = os,
                installation_id = installationId,
                versao_app = GetAppVersion(),
            };
            if (!string.IsNullOrWhiteSpace(_atendimentoClienteNome))
                req.cliente_nome = _atendimentoClienteNome;
            if (!string.IsNullOrWhiteSpace(_atendimentoClienteDocumento))
                req.cliente_documento = _atendimentoClienteDocumento;
            if (_hardwareService != null)
            {
                string mg = _hardwareService.GetWindowsMachineGuidOrEmpty();
                if (!string.IsNullOrWhiteSpace(mg)) req.machine_guid = mg;
                string bs = _hardwareService.GetBiosSerialOrEmpty();
                if (!string.IsNullOrWhiteSpace(bs)) req.bios_serial = bs;
                string cs = _hardwareService.GetChassisSerialOrEmpty();
                if (!string.IsNullOrWhiteSpace(cs)) req.chassis_serial = cs;
            }
            string json = Serialize(req);
            string respJson = await _api.PostJsonAsync(_api.GetPrefix() + "/atendimentos/iniciar", json, ct).ConfigureAwait(false);
            var resp = TryDeserialize<AtendimentoIniciarResponse>(respJson);
            if (resp != null)
            {
                _sessaoId = resp.sessao_id;
                _maquinaId = resp.maquina_id;
                ClearAtendimentoClienteAssociacao();
            }
        }

        public async Task SendInteracaoAsync(string tipo, string status, string mensagem, CancellationToken ct)
        {
            if (!IsEnabled()) return;
            await EnsureAtendimentoStartedAsync(ct).ConfigureAwait(false);
            if (_sessaoId == null) return;

            var req = new InteracaoCreate
            {
                tipo_evento = (tipo ?? "evento").Trim(),
                status = (status ?? "info").Trim(),
                mensagem = mensagem
            };
            string json = Serialize(req);
            await _api.PostJsonAsync(_api.GetPrefix() + "/sessoes/" + _sessaoId.Value + "/interacoes", json, ct).ConfigureAwait(false);
        }

        public async Task SendRelatorioCpuzAsync(string caminhoArquivo, CancellationToken ct)
        {
            if (!IsEnabled())
            {
                _log?.Log("CPW API / CPU-Z: envio ignorado — EnableCpwApiSync não está true no App.config.", "AVISO");
                return;
            }

            await EnsureAtendimentoStartedAsync(ct).ConfigureAwait(false);
            if (_sessaoId == null)
            {
                _log?.Log(
                    "CPW API / CPU-Z: sessão não iniciada (POST /atendimentos/iniciar não retornou sessão). " +
                    "Verifique OS preenchida, InstallationId e se a API está acessível. Relatório CPU-Z não foi enviado.",
                    "ERRO");
                return;
            }

            // Texto completo e auditoria vão no payload; caminho local não é persistido na API.
            var req = new RelatorioCpuzCreate { caminho_arquivo = null };
            string pathForLog = (caminhoArquivo ?? "").Trim();
            try
            {
                string p = pathForLog;
                if (!string.IsNullOrWhiteSpace(p) && File.Exists(p))
                {
                    byte[] bytes = File.ReadAllBytes(p);
                    req.tamanho_bytes = bytes.LongLength;
                    using (var sha = SHA256.Create())
                    {
                        req.sha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                    }
                    // CPU-Z txt costuma ser ANSI/UTF-8; tenta UTF-8 com fallback.
                    string text;
                    try { text = Encoding.UTF8.GetString(bytes); }
                    catch { text = Encoding.Default.GetString(bytes); }
                    if (text.Length > 250_000) text = text.Substring(0, 250_000);
                    req.conteudo_texto = text;
                    _log?.Log($"CPW API / CPU-Z: lendo relatório \"{p}\" ({req.tamanho_bytes} bytes, texto truncado a 250k se necessário).", "INFO");
                }
                else if (!string.IsNullOrWhiteSpace(p))
                {
                    _log?.Log(
                        $"CPW API / CPU-Z: arquivo esperado não encontrado: \"{p}\". A API receberá payload sem conteudo_texto (detalhe pode ficar só com audit_json).",
                        "AVISO");
                }
            }
            catch (Exception ex)
            {
                _log?.Log("CPW API / CPU-Z: falha ao ler arquivo do relatório — " + ex.Message, "ERRO");
                _log?.Log("CPW API / CPU-Z (leitura arquivo): " + ex, "ERRO");
            }
            // Mesmo JSON da última linha de {OS}_CPUZ_audit.jsonl (CpuZAuditSnapshot) — contrato alinhado ao teste TDD: ApiCpw/tests/fixtures/cpuz_audit_snapshot.json
            string auditLine = TryReadLastCpuZAuditJsonLine(_getOsNumero());
            if (!string.IsNullOrWhiteSpace(auditLine))
                req.audit_json = auditLine.Trim();

            string json = Serialize(req);
            await _api.PostJsonAsync(_api.GetPrefix() + "/sessoes/" + _sessaoId.Value + "/relatorios/cpuz", json, ct).ConfigureAwait(false);
            _log?.Log("CPW API / CPU-Z: POST .../relatorios/cpuz concluído com sucesso (relatório + detalhe gravados na API).", "SUCESSO");
        }

        /// <summary>
        /// Lê a última linha não vazia do log de auditoria CPU-Z (mesmo conteúdo que a coluna json do CSV).
        /// </summary>
        private static string TryReadLastCpuZAuditJsonLine(string osNumero)
        {
            if (string.IsNullOrWhiteSpace(osNumero)) return null;
            try
            {
                string logDir = ConfigurationManager.AppSettings["LogDir"] ?? @"C:\Compuword\Logs";
                string path = Path.Combine(logDir, osNumero.Trim() + "_CPUZ_audit.jsonl");
                if (!File.Exists(path)) return null;
                foreach (string line in File.ReadLines(path).Reverse())
                {
                    string s = (line ?? "").Trim();
                    if (s.Length > 0) return s;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[CPW API] CPU-Z audit jsonl: " + ex.Message);
            }
            return null;
        }

        public async Task SendRelatorioHardwareAsync(
            string processador,
            int? ramGb,
            int? discoGb,
            string gpu,
            string sistemaOperacional,
            string arquitetura,
            string placaMae,
            CancellationToken ct)
        {
            if (!IsEnabled()) return;
            await EnsureAtendimentoStartedAsync(ct).ConfigureAwait(false);
            if (_sessaoId == null) return;

            var req = new RelatorioHardwareCreate
            {
                processador = processador,
                ram_gb = ramGb,
                disco_gb = discoGb,
                gpu = gpu,
                sistema_operacional = sistemaOperacional,
                arquitetura = arquitetura,
                placa_mae = placaMae,
            };
            string json = Serialize(req);
            await _api.PostJsonAsync(_api.GetPrefix() + "/sessoes/" + _sessaoId.Value + "/relatorios/hardware", json, ct).ConfigureAwait(false);
        }

        public async Task SendInstalacaoAsync(string produtoCodigo, string produtoNome, bool sucesso, int? exitCode, CancellationToken ct)
        {
            if (!IsEnabled()) return;
            await EnsureAtendimentoStartedAsync(ct).ConfigureAwait(false);
            if (_sessaoId == null) return;

            var req = new InstalacaoCreate
            {
                produto_codigo = produtoCodigo,
                produto_nome_exibicao = produtoNome,
                sucesso = sucesso,
                faltava_antes = true,
                exit_code = exitCode
            };
            string json = Serialize(req);
            await _api.PostJsonAsync(_api.GetPrefix() + "/sessoes/" + _sessaoId.Value + "/instalacoes", json, ct).ConfigureAwait(false);
        }

        public async Task UpsertInventarioAsync(int maquinaId, List<InventarioItem> itens, CancellationToken ct)
        {
            if (!IsEnabled()) return;
            await EnsureAtendimentoStartedAsync(ct).ConfigureAwait(false);
            if (maquinaId <= 0) return;

            string os = (_getOsNumero() ?? "").Trim();
            if (os.Length > 32) os = os.Substring(0, 32);
            var req = new InventarioUpsertBody
            {
                os_numero = string.IsNullOrWhiteSpace(os) ? null : os,
                itens = itens ?? new List<InventarioItem>()
            };
            string json = Serialize(req);
            await _api.PostJsonAsync(_api.GetPrefix() + "/maquinas/" + maquinaId + "/inventario", json, ct).ConfigureAwait(false);
        }

        public async Task SendRelatorioMemoriaAsync(CancellationToken ct)
        {
            if (!IsEnabled()) return;
            await EnsureAtendimentoStartedAsync(ct).ConfigureAwait(false);
            if (_sessaoId == null) return;
            var slots = new List<MemorySlotItem>();
            if (_hardwareService != null)
            {
                foreach (var s in _hardwareService.GetMemorySlotsWithSerials() ?? new List<CPW.MainInstaller.Data.Models.MemorySlotInfo>())
                {
                    slots.Add(new MemorySlotItem
                    {
                        slot = s.Slot,
                        capacity_mb = (long)s.CapacityMB,
                        speed_mhz = (long)s.SpeedMHz,
                        serial_number = string.IsNullOrWhiteSpace(s.SerialNumber) ? null : s.SerialNumber,
                        manufacturer = string.IsNullOrWhiteSpace(s.Manufacturer) ? null : s.Manufacturer,
                        part_number = string.IsNullOrWhiteSpace(s.PartNumber) ? null : s.PartNumber,
                    });
                }
            }
            var req = new RelatorioMemoriaCreate { slots = slots };
            string json = Serialize(req);
            await _api.PostJsonAsync(_api.GetPrefix() + "/sessoes/" + _sessaoId.Value + "/relatorios/memoria", json, ct).ConfigureAwait(false);
        }

        public async Task SendRelatorioHwMonitorAsync(string exportFilePath, string destaquesTexto, CancellationToken ct)
        {
            if (!IsEnabled()) return;
            await EnsureAtendimentoStartedAsync(ct).ConfigureAwait(false);
            if (_sessaoId == null) return;
            if (string.IsNullOrWhiteSpace(exportFilePath) || !File.Exists(exportFilePath)) return;

            string text = null;
            try { text = File.ReadAllText(exportFilePath, Encoding.UTF8); }
            catch { try { text = File.ReadAllText(exportFilePath); } catch { text = null; } }

            string sha = null;
            long size = 0;
            try
            {
                byte[] bytes = File.ReadAllBytes(exportFilePath);
                size = bytes.LongLength;
                using (var h = SHA256.Create())
                    sha = BitConverter.ToString(h.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            }
            catch { }

            var req = new RelatorioHwMonitorCreate
            {
                caminho_arquivo = Path.GetFileName(exportFilePath),
                sha256 = sha,
                tamanho_bytes = size > 0 ? (long?)size : null,
                conteudo_texto = text,
                destaques_texto = string.IsNullOrWhiteSpace(destaquesTexto) ? null : destaquesTexto
            };
            string json = Serialize(req);
            await _api.PostJsonAsync(_api.GetPrefix() + "/sessoes/" + _sessaoId.Value + "/relatorios/hwmonitor", json, ct).ConfigureAwait(false);
        }

        public async Task AssociarClienteOsAsync(string osNumero, string clienteNome, string clienteDocumento, CancellationToken ct)
        {
            if (!IsEnabled()) return;
            string os = (osNumero ?? "").Trim();
            if (string.IsNullOrWhiteSpace(os)) return;
            if (os.Length > 32) os = os.Substring(0, 32);

            var req = new AssociarClienteBody
            {
                cliente_nome = string.IsNullOrWhiteSpace(clienteNome) ? null : TrimToMax(clienteNome.Trim(), 255),
                cliente_documento = string.IsNullOrWhiteSpace(clienteDocumento) ? null : TrimToMax(clienteDocumento.Trim(), 32),
            };
            string json = Serialize(req);
            await _api.PostJsonAsync(_api.GetPrefix() + "/ordens-servico/" + Uri.EscapeDataString(os) + "/associar-cliente", json, ct)
                .ConfigureAwait(false);
        }

        public async Task<Dictionary<string, (bool obrigatorio, bool concluido)>> ObterStatusProcessosOsAsync(string osNumero, CancellationToken ct)
        {
            if (!IsEnabled()) return new Dictionary<string, (bool, bool)>();
            string os = (osNumero ?? "").Trim();
            if (os.Length > 32) os = os.Substring(0, 32);
            string json = await _api.GetAsync(_api.GetPrefix() + "/ordens-servico/" + Uri.EscapeDataString(os) + "/processos", ct)
                .ConfigureAwait(false);
            var resp = TryDeserialize<List<ProcessoStatusItem>>(json) ?? new List<ProcessoStatusItem>();
            var dict = new Dictionary<string, (bool, bool)>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in resp)
            {
                bool obrig = it.obrigatorio;
                bool done = !string.IsNullOrWhiteSpace(it.concluido_em);
                if (!string.IsNullOrWhiteSpace(it.codigo))
                    dict[it.codigo] = (obrig, done);
            }
            return dict;
        }

        public async Task SalvarObrigatoriosProcessosOsAsync(string osNumero, Dictionary<string, bool> obrigatorios, CancellationToken ct)
        {
            if (!IsEnabled()) return;
            string os = (osNumero ?? "").Trim();
            if (os.Length > 32) os = os.Substring(0, 32);
            var itens = new List<ProcessoStatusItem>();
            foreach (var kv in obrigatorios ?? new Dictionary<string, bool>())
            {
                itens.Add(new ProcessoStatusItem
                {
                    codigo = kv.Key,
                    nome = kv.Key,
                    obrigatorio = kv.Value,
                    concluido_em = null
                });
            }
            string json = Serialize(itens);
            await _api.PutJsonAsync(_api.GetPrefix() + "/ordens-servico/" + Uri.EscapeDataString(os) + "/processos/obrigatorios", json, ct)
                .ConfigureAwait(false);
        }

        public async Task SalvarObrigatoriosProcessosOsAsync(string osNumero, List<(string codigo, string nome, bool obrigatorio)> itens, CancellationToken ct)
        {
            if (!IsEnabled()) return;
            string os = (osNumero ?? "").Trim();
            if (os.Length > 32) os = os.Substring(0, 32);
            var payload = new List<ProcessoStatusItem>();
            foreach (var it in itens ?? new List<(string, string, bool)>())
            {
                payload.Add(new ProcessoStatusItem
                {
                    codigo = it.codigo,
                    nome = it.nome,
                    obrigatorio = it.obrigatorio,
                    concluido_em = null
                });
            }
            string json = Serialize(payload);
            await _api.PutJsonAsync(_api.GetPrefix() + "/ordens-servico/" + Uri.EscapeDataString(os) + "/processos/obrigatorios", json, ct)
                .ConfigureAwait(false);
        }

        public async Task MarcarProcessoFeitoAsync(string osNumero, string codigo, CancellationToken ct)
        {
            if (!IsEnabled()) return;
            string os = (osNumero ?? "").Trim();
            if (os.Length > 32) os = os.Substring(0, 32);
            string c = (codigo ?? "").Trim();
            if (c.Length > 64) c = c.Substring(0, 64);
            await _api.PostJsonAsync(
                    _api.GetPrefix() + "/ordens-servico/" + Uri.EscapeDataString(os) + "/processos/" + Uri.EscapeDataString(c) + "/feito",
                    "{}",
                    ct
                )
                .ConfigureAwait(false);
        }

        private static string GetAppVersion()
        {
            try
            {
                return Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0";
            }
            catch
            {
                return "1.0.0";
            }
        }

        private static string Serialize<T>(T obj)
        {
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, obj);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static T TryDeserialize<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var ser = new DataContractJsonSerializer(typeof(T));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    return ser.ReadObject(ms) as T;
            }
            catch
            {
                return null;
            }
        }

        [DataContract]
        private sealed class AtendimentoIniciar
        {
            [DataMember] public string os_numero { get; set; }
            [DataMember] public string installation_id { get; set; }
            [DataMember(EmitDefaultValue = false)] public string versao_app { get; set; }
            [DataMember(EmitDefaultValue = false)] public string machine_guid { get; set; }
            [DataMember(EmitDefaultValue = false)] public string bios_serial { get; set; }
            [DataMember(EmitDefaultValue = false)] public string chassis_serial { get; set; }
            [DataMember(EmitDefaultValue = false)] public string cliente_nome { get; set; }
            [DataMember(EmitDefaultValue = false)] public string cliente_documento { get; set; }
        }

        [DataContract]
        private sealed class AtendimentoIniciarResponse
        {
            [DataMember] public int maquina_id { get; set; }
            [DataMember] public int sessao_id { get; set; }
        }

        [DataContract]
        private sealed class AssociarClienteBody
        {
            [DataMember(EmitDefaultValue = false)] public string cliente_nome { get; set; }
            [DataMember(EmitDefaultValue = false)] public string cliente_documento { get; set; }
        }

        [DataContract]
        private sealed class ProcessoStatusItem
        {
            [DataMember] public string codigo { get; set; }
            [DataMember] public string nome { get; set; }
            [DataMember] public bool obrigatorio { get; set; }
            [DataMember(EmitDefaultValue = false)] public string concluido_em { get; set; }
        }

        [DataContract]
        private sealed class InteracaoCreate
        {
            [DataMember] public string tipo_evento { get; set; }
            [DataMember] public string status { get; set; }
            [DataMember(EmitDefaultValue = false)] public string mensagem { get; set; }
        }

        [DataContract]
        private sealed class RelatorioCpuzCreate
        {
            [DataMember(EmitDefaultValue = false)] public string caminho_arquivo { get; set; }
            [DataMember(EmitDefaultValue = false)] public string sha256 { get; set; }
            [DataMember(EmitDefaultValue = false)] public long? tamanho_bytes { get; set; }
            [DataMember(EmitDefaultValue = false)] public string conteudo_texto { get; set; }
            [DataMember(EmitDefaultValue = false)] public string audit_json { get; set; }
        }

        [DataContract]
        private sealed class RelatorioHardwareCreate
        {
            [DataMember(EmitDefaultValue = false)] public string processador { get; set; }
            [DataMember(EmitDefaultValue = false)] public int? ram_gb { get; set; }
            [DataMember(EmitDefaultValue = false)] public int? disco_gb { get; set; }
            [DataMember(EmitDefaultValue = false)] public string gpu { get; set; }
            [DataMember(EmitDefaultValue = false)] public string sistema_operacional { get; set; }
            [DataMember(EmitDefaultValue = false)] public string arquitetura { get; set; }
            [DataMember(EmitDefaultValue = false)] public string placa_mae { get; set; }
        }

        [DataContract]
        private sealed class MemorySlotItem
        {
            [DataMember] public string slot { get; set; }
            [DataMember] public long capacity_mb { get; set; }
            [DataMember] public long speed_mhz { get; set; }
            [DataMember(EmitDefaultValue = false)] public string serial_number { get; set; }
            [DataMember(EmitDefaultValue = false)] public string manufacturer { get; set; }
            [DataMember(EmitDefaultValue = false)] public string part_number { get; set; }
        }

        [DataContract]
        private sealed class RelatorioMemoriaCreate
        {
            [DataMember] public List<MemorySlotItem> slots { get; set; }
        }

        [DataContract]
        private sealed class RelatorioHwMonitorCreate
        {
            [DataMember(EmitDefaultValue = false)] public string caminho_arquivo { get; set; }
            [DataMember(EmitDefaultValue = false)] public string sha256 { get; set; }
            [DataMember(EmitDefaultValue = false)] public long? tamanho_bytes { get; set; }
            [DataMember(EmitDefaultValue = false)] public string conteudo_texto { get; set; }
            [DataMember(EmitDefaultValue = false)] public string destaques_texto { get; set; }
        }

        [DataContract]
        private sealed class InstalacaoCreate
        {
            [DataMember] public string produto_codigo { get; set; }
            [DataMember] public string produto_nome_exibicao { get; set; }
            [DataMember] public bool sucesso { get; set; }
            [DataMember] public bool faltava_antes { get; set; }
            [DataMember(EmitDefaultValue = false)] public int? exit_code { get; set; }
        }

        [DataContract]
        private sealed class InventarioUpsertBody
        {
            [DataMember(EmitDefaultValue = false)] public string os_numero { get; set; }
            [DataMember] public List<InventarioItem> itens { get; set; }
        }

        [DataContract]
        internal sealed class InventarioItem
        {
            [DataMember] public string produto_codigo { get; set; }
            [DataMember] public string produto_nome_exibicao { get; set; }
            [DataMember(EmitDefaultValue = false)] public string versao_detetada { get; set; }
            [DataMember(EmitDefaultValue = false)] public string fonte { get; set; }
        }
    }
}

