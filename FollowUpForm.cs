using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CPW.MainInstaller
{
    internal sealed class FollowUpForm : Form
    {
        private readonly CpwApiClient _api;
        private readonly string _osNumero;
        private readonly string _installationId;
        private readonly Func<int?> _tryGetSessaoId;
        private readonly CpwSyncService _cpwSync;
        private int _sessaoId;

        private readonly TabControl _tabs;
        private readonly TextBox _txtRaw;
        private readonly Label _lblApiStatus;
        private readonly Label _lblOsStatus;
        private readonly Label _lblCounts;
        private readonly ListView _lvFaltantes;
        private readonly ListView _lvPresentes;
        private readonly ListView _lvEventos;
        private readonly ListView _lvInstalacoes;
        private readonly ListView _lvCpuz;
        private readonly Label _lblStatus;
        private readonly Label _lblCtx;
        private readonly CheckBox _chkAuto;
        private readonly CheckBox _chkInstOnlyFailures;
        private readonly CheckBox _chkInstLatestOnly;
        private readonly System.Windows.Forms.Timer _timer;
        private CancellationTokenSource _cts;

        public FollowUpForm(CpwApiClient api, string osNumero, string installationId, Func<int?> tryGetSessaoId, CpwSyncService cpwSync = null)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
            _osNumero = (osNumero ?? "").Trim();
            string iid = (installationId ?? "").Trim();
            if (iid.Length > 255) iid = iid.Substring(0, 255);
            _installationId = iid;
            _tryGetSessaoId = tryGetSessaoId;
            _cpwSync = cpwSync;
            _sessaoId = _tryGetSessaoId?.Invoke() ?? 0;

            UiTheme.ApplyModalShell(this);
            Text = "Acompanhamento (CPW API)";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(920, 640);
            MinimumSize = new Size(780, 520);
            BackColor = UiTheme.AppBackground;

            var top = new Panel { Dock = DockStyle.Top, Height = 88, Padding = new Padding(16, 14, 16, 10), BackColor = UiTheme.CardBackground };
            Controls.Add(top);

            var lblTitle = new Label
            {
                AutoSize = true,
                Text = "Acompanhamento do Atendimento",
                Font = UiTheme.FontSection(14F),
                ForeColor = UiTheme.TextPrimary,
                Location = new Point(14, 10)
            };
            top.Controls.Add(lblTitle);

            _lblCtx = new Label
            {
                AutoSize = true,
                Text = $"OS: {_osNumero}   |   InstallationId: {_installationId}   |   Sessão: {(_sessaoId > 0 ? _sessaoId.ToString() : "—")}",
                Font = UiTheme.FontBody(10F),
                ForeColor = UiTheme.TextSecondary,
                Location = new Point(16, 44)
            };
            top.Controls.Add(_lblCtx);

            var btnRefresh = new Button
            {
                Text = "Atualizar agora",
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(top.Width - 156, 16)
            };
            UiTheme.StylePrimaryActionButton(btnRefresh, width: 140, height: 32);
            btnRefresh.Click += async (s, e) => await RefreshAsync();
            top.Controls.Add(btnRefresh);
            top.Resize += (s, e) => { btnRefresh.Left = top.Width - btnRefresh.Width - 16; };

            _chkAuto = new CheckBox
            {
                Text = "Auto (polling)",
                AutoSize = true,
                ForeColor = UiTheme.TextPrimary,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(btnRefresh.Left - 130, 22)
            };
            top.Controls.Add(_chkAuto);
            top.Resize += (s, e) => { _chkAuto.Left = btnRefresh.Left - 130; };

            _lblStatus = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Bottom,
                Height = 22,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = UiTheme.TextSecondary,
                BackColor = UiTheme.DialogFooterBackground,
                Padding = new Padding(16, 0, 16, 0),
                Text = "Pronto."
            };
            Controls.Add(_lblStatus);

            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 12), BackColor = UiTheme.AppBackground };
            Controls.Add(body);
            body.BringToFront();

            // Cards de resumo (topo do corpo)
            var summary = new Panel { Dock = DockStyle.Top, Height = 88, BackColor = UiTheme.AppBackground };
            body.Controls.Add(summary);

            Panel MakeCard(int left, string title)
            {
                var card = new Panel
                {
                    Left = left,
                    Top = 0,
                    Height = 88,
                    Width = 260,
                    BackColor = UiTheme.CardBackground,
                    BorderStyle = BorderStyle.FixedSingle
                };
                var lblT = new Label
                {
                    Left = 12,
                    Top = 10,
                    Width = 230,
                    Height = 18,
                    Text = title,
                    ForeColor = UiTheme.TextSecondary,
                    Font = UiTheme.FontBodyBold(9F)
                };
                card.Controls.Add(lblT);
                summary.Controls.Add(card);
                return card;
            }

            var cardApi = MakeCard(0, "API");
            _lblApiStatus = new Label
            {
                Left = 12,
                Top = 32,
                Width = 230,
                Height = 44,
                Text = "—",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontBody(11F)
            };
            cardApi.Controls.Add(_lblApiStatus);

            var cardOs = MakeCard(276, "Ordem de serviço");
            _lblOsStatus = new Label
            {
                Left = 12,
                Top = 32,
                Width = 230,
                Height = 44,
                Text = "—",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontBody(11F)
            };
            cardOs.Controls.Add(_lblOsStatus);

            var cardCounts = MakeCard(552, "Plano / Inventário");
            _lblCounts = new Label
            {
                Left = 12,
                Top = 32,
                Width = 230,
                Height = 44,
                Text = "—",
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.FontBody(11F)
            };
            cardCounts.Controls.Add(_lblCounts);

            void LayoutSummary()
            {
                int w = Math.Max(740, body.ClientSize.Width);
                int cardW = Math.Max(220, (w - 16) / 3 - 10);
                cardApi.Width = cardW;
                cardOs.Width = cardW;
                cardCounts.Width = cardW;
                cardApi.Left = 0;
                cardOs.Left = cardW + 12;
                cardCounts.Left = (cardW + 12) * 2;
            }
            LayoutSummary();
            body.Resize += (s, e) => LayoutSummary();

            // Tabs (faltantes/presentes/raw)
            _tabs = new TabControl { Dock = DockStyle.Fill };
            body.Controls.Add(_tabs);
            _tabs.BringToFront();

            var tabP = new TabPage("Presentes");
            var tabE = new TabPage("Eventos");
            var tabI = new TabPage("Instalações");
            var tabC = new TabPage("CPU-Z");
            var tabR = new TabPage("Raw (debug)");
            _tabs.TabPages.Add(tabP);
            _tabs.TabPages.Add(tabE);
            _tabs.TabPages.Add(tabI);
            _tabs.TabPages.Add(tabC);
            _tabs.TabPages.Add(tabR);
            UiTheme.StyleTabControl(_tabs);

            _lvFaltantes = CreateListView();
            _lvPresentes = CreateListView();
            tabP.Controls.Add(_lvPresentes);

            _lvEventos = CreateEventsListView();
            tabE.Controls.Add(_lvEventos);

            _lvInstalacoes = CreateInstallsListView();
            var instWrap = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
            tabI.Controls.Add(instWrap);

            var instTop = new Panel
            {
                Dock = DockStyle.Top,
                Height = 38,
                Padding = new Padding(10, 8, 10, 0),
                BackColor = UiTheme.AppBackground
            };
            instWrap.Controls.Add(instTop);

            var instFilters = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = true,
                BackColor = UiTheme.AppBackground
            };
            instTop.Controls.Add(instFilters);

            _chkInstLatestOnly = new CheckBox
            {
                AutoSize = true,
                Checked = false,
                Text = "Última tentativa por software",
                ForeColor = UiTheme.TextPrimary
            };
            instFilters.Controls.Add(_chkInstLatestOnly);

            _chkInstOnlyFailures = new CheckBox
            {
                AutoSize = true,
                Checked = false,
                Text = "Somente falhas",
                ForeColor = UiTheme.TextPrimary,
                Margin = new Padding(16, 3, 3, 3)
            };
            instFilters.Controls.Add(_chkInstOnlyFailures);

            _lvInstalacoes.Dock = DockStyle.Fill;
            instWrap.Controls.Add(_lvInstalacoes);
            _lvInstalacoes.BringToFront();

            _lvCpuz = CreateCpuZListView();
            tabC.Controls.Add(_lvCpuz);

            _txtRaw = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 9.5F),
                BackColor = UiTheme.CardBackground
            };
            tabR.Controls.Add(_txtRaw);

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = Math.Max(1000, _api.GetRefreshSeconds() * 1000);
            _timer.Tick += async (s, e) =>
            {
                if (_chkAuto.Checked)
                    await RefreshAsync();
            };

            _chkInstOnlyFailures.CheckedChanged += async (s, e) => await RefreshAsync();
            _chkInstLatestOnly.CheckedChanged += async (s, e) => await RefreshAsync();

            Shown += async (s, e) =>
            {
                _timer.Start();
                await RefreshAsync();
            };
            FormClosing += (s, e) => CancelInFlight();
        }

        private static ListView CreateListView()
        {
            var lv = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true
            };
            lv.Columns.Add("Código", 140);
            lv.Columns.Add("Nome", 520);
            lv.Columns.Add("Versão", 120);
            lv.Columns.Add("Fonte", 120);
            UiTheme.StyleDetailsListView(lv);
            return lv;
        }

        private static ListView CreateEventsListView()
        {
            var lv = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true
            };
            lv.Columns.Add("Quando", 170);
            lv.Columns.Add("Tipo", 140);
            lv.Columns.Add("Status", 110);
            lv.Columns.Add("Mensagem", 420);
            UiTheme.StyleDetailsListView(lv);
            return lv;
        }

        private static ListView CreateInstallsListView()
        {
            var lv = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true
            };
            lv.Columns.Add("Quando", 170);
            lv.Columns.Add("Código", 120);
            lv.Columns.Add("Nome", 380);
            lv.Columns.Add("Resultado", 90);
            lv.Columns.Add("Exit", 60);
            UiTheme.StyleDetailsListView(lv);
            return lv;
        }

        private static ListView CreateCpuZListView()
        {
            var lv = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true
            };
            lv.Columns.Add("Campo", 240);
            lv.Columns.Add("Valor", 640);
            UiTheme.StyleDetailsListView(lv);
            return lv;
        }

        private void CancelInFlight()
        {
            try { _cts?.Cancel(); } catch { }
            try { _cts?.Dispose(); } catch { }
            _cts = null;
        }

        [DataContract]
        private sealed class HealthResponse
        {
            [DataMember(Name = "status")] public string Status { get; set; }
        }

        [DataContract]
        private sealed class OrdemServicoResponse
        {
            [DataMember(Name = "os_numero")] public string OsNumero { get; set; }
            [DataMember(Name = "status")] public string Status { get; set; }
            [DataMember(Name = "cliente_id")] public int ClienteId { get; set; }
        }

        [DataContract]
        private sealed class FaltantesResponse
        {
            [DataMember(Name = "maquina_id")] public int MaquinaId { get; set; }
            [DataMember(Name = "faltantes")] public List<ItemProduto> Faltantes { get; set; }
            [DataMember(Name = "presentes")] public List<ItemProdutoPresente> Presentes { get; set; }
            [DataMember(Name = "requeridos")] public List<ItemProduto> Requeridos { get; set; }
        }

        [DataContract]
        private sealed class ProcessoStatusItem
        {
            [DataMember(Name = "codigo")] public string Codigo { get; set; }
            [DataMember(Name = "nome")] public string Nome { get; set; }
            [DataMember(Name = "obrigatorio")] public bool Obrigatorio { get; set; }
            [DataMember(Name = "concluido_em")] public string ConcluidoEm { get; set; }
        }

        [DataContract]
        private class ItemProduto
        {
            [DataMember(Name = "produto_codigo")] public string ProdutoCodigo { get; set; }
            [DataMember(Name = "produto_nome_exibicao")] public string ProdutoNomeExibicao { get; set; }
            [DataMember(Name = "versao_detetada")] public string VersaoDetetada { get; set; }
            [DataMember(Name = "fonte")] public string Fonte { get; set; }
        }

        [DataContract]
        private sealed class ItemProdutoPresente : ItemProduto
        {
            [DataMember(Name = "detetado_em")] public string DetetadoEm { get; set; }
        }

        [DataContract]
        private sealed class EventoItem
        {
            [DataMember(Name = "os_numero")] public string OsNumero { get; set; }
            [DataMember(Name = "tipo_evento")] public string TipoEvento { get; set; }
            [DataMember(Name = "status")] public string Status { get; set; }
            [DataMember(Name = "mensagem")] public string Mensagem { get; set; }
            [DataMember(Name = "criado_em")] public string CriadoEm { get; set; }
        }

        [DataContract]
        private sealed class InstalacaoItem
        {
            [DataMember(Name = "produto_id")] public int? ProdutoId { get; set; }
            [DataMember(Name = "os_numero")] public string OsNumero { get; set; }
            [DataMember(Name = "produto_codigo")] public string ProdutoCodigo { get; set; }
            [DataMember(Name = "produto_nome_exibicao")] public string ProdutoNomeExibicao { get; set; }
            [DataMember(Name = "sucesso")] public bool Sucesso { get; set; }
            [DataMember(Name = "exit_code")] public int? ExitCode { get; set; }
            [DataMember(Name = "executado_em")] public string ExecutadoEm { get; set; }
        }

        [DataContract]
        private sealed class SessaoItem
        {
            [DataMember(Name = "id")] public int? Id { get; set; }
            [DataMember(Name = "sessao_id")] public int? SessaoId { get; set; }
            [DataMember(Name = "os_numero")] public string OsNumero { get; set; }
            [DataMember(Name = "criado_em")] public string CriadoEm { get; set; }
        }

        [DataContract]
        private sealed class RelatorioCpuzItem
        {
            [DataMember] public long id { get; set; }
        }

        [DataContract]
        private sealed class RelatorioCpuzDetalheItem
        {
            [DataMember] public long? sessao_id { get; set; }
            [DataMember] public int? maquina_id { get; set; }
            [DataMember] public string relatorio_gerado_em { get; set; }
            [DataMember] public string os_numero { get; set; }
            [DataMember] public string data_hora { get; set; }
            [DataMember] public string cpuz_versao { get; set; }

            [DataMember] public string cpu_nome { get; set; }
            [DataMember] public string cpu_fabricante { get; set; }
            [DataMember] public int? cpu_nucleos { get; set; }
            [DataMember] public int? cpu_threads { get; set; }
            [DataMember] public int? cpu_velocidade_mhz { get; set; }
            [DataMember] public decimal? cpu_tdp_watts { get; set; }
            [DataMember] public string cpu_socket { get; set; }
            [DataMember] public string cpu_arquitetura { get; set; }

            [DataMember] public int? memoria_total_gb { get; set; }
            [DataMember] public int? memoria_modulos_instalados { get; set; }
            [DataMember] public string memoria_modulos_json { get; set; }
            [DataMember] public string memoria_tipo { get; set; }
            [DataMember] public string memoria_canais { get; set; }
            [DataMember] public string memoria_frequencia { get; set; }

            [DataMember] public string placa_mae_fabricante { get; set; }
            [DataMember] public string placa_mae_modelo { get; set; }
            [DataMember] public string placa_mae_serial { get; set; }
            [DataMember] public string bios_versao { get; set; }
            [DataMember] public string bios_data { get; set; }

            [DataMember] public string gpus_json { get; set; }
            [DataMember] public string discos_json { get; set; }
            [DataMember] public string gpu_nome { get; set; }
            [DataMember] public string gpu_fabricante { get; set; }
            [DataMember] public string gpu_memoria { get; set; }
            [DataMember] public string gpu_driver { get; set; }
            [DataMember] public string disco_nome { get; set; }
            [DataMember] public string disco_capacidade { get; set; }
            [DataMember] public string disco_tipo { get; set; }

            [DataMember] public string so_nome { get; set; }
            [DataMember] public string so_arquitetura { get; set; }
            [DataMember] public string so_maquina { get; set; }

            [DataMember] public decimal? temp_cpu_package_c { get; set; }
            [DataMember] public decimal? temp_cpu_max_c { get; set; }
            [DataMember] public decimal? temp_cpu_core0_c { get; set; }
            [DataMember] public decimal? temp_cpu_core1_c { get; set; }
        }

        // (removido) RelatorioCpuzCampoItem — não usamos mais relatorio_cpuz_campo na UI.

        private static T TryDeserialize<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var ser = new DataContractJsonSerializer(typeof(T));
                using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                {
                    return ser.ReadObject(ms) as T;
                }
            }
            catch
            {
                return null;
            }
        }

        private static void FillList(ListView lv, IEnumerable<ItemProduto> items)
        {
            lv.BeginUpdate();
            try
            {
                lv.Items.Clear();
                if (items == null) return;
                foreach (var it in items)
                {
                    string code = it?.ProdutoCodigo ?? "";
                    string name = it?.ProdutoNomeExibicao ?? "";
                    string ver = it?.VersaoDetetada ?? "";
                    string src = it?.Fonte ?? "";
                    var row = new ListViewItem(new[] { code, name, ver, src });
                    lv.Items.Add(row);
                }
            }
            finally
            {
                lv.EndUpdate();
            }
        }

        private static void FillProcessosFaltantesAsProdutos(ListView lv, IEnumerable<ProcessoStatusItem> items)
        {
            lv.BeginUpdate();
            try
            {
                lv.Items.Clear();
                if (items == null) return;
                foreach (var it in items)
                {
                    string code = it?.Codigo ?? "";
                    string name = it?.Nome ?? "";
                    var row = new ListViewItem(new[] { code, name, "", "processo" });
                    lv.Items.Add(row);
                }
            }
            finally
            {
                lv.EndUpdate();
            }
        }

        private static string BuildInstallNamesForEvent(EventoItem ev, List<InstalacaoItem> installs)
        {
            if (ev == null || installs == null || installs.Count == 0) return "";

            // Só enriquece eventos ligados ao fluxo de instalação.
            string tipo = (ev.TipoEvento ?? "").Trim().ToLowerInvariant();
            if (tipo != "install_standard" && tipo != "execucao_padrao") return "";

            DateTime? evDt = TryParseDateTime(ev.CriadoEm);
            if (!evDt.HasValue) return "";

            // Junta produtos com timestamp muito próximo (até 2s), pois API pode gravar com pequenas variações.
            var names = new List<string>();
            foreach (var it in installs)
            {
                if (it == null) continue;
                DateTime? itDt = TryParseDateTime(it.ExecutadoEm);
                if (!itDt.HasValue) continue;
                double delta = Math.Abs((itDt.Value - evDt.Value).TotalSeconds);
                if (delta > 2.0) continue;

                string n = (it.ProdutoNomeExibicao ?? it.ProdutoCodigo ?? "").Trim();
                if (string.IsNullOrWhiteSpace(n)) continue;
                if (!names.Exists(x => x.Equals(n, StringComparison.OrdinalIgnoreCase)))
                    names.Add(n);
            }

            if (names.Count == 0) return "";
            return string.Join(", ", names);
        }

        private static void FillEventos(ListView lv, IEnumerable<EventoItem> items, List<InstalacaoItem> installs)
        {
            lv.BeginUpdate();
            try
            {
                lv.Items.Clear();
                if (items == null) return;
                foreach (var it in items)
                {
                    string msg = it?.Mensagem ?? "";
                    string proc = BuildInstallNamesForEvent(it, installs);
                    if (!string.IsNullOrWhiteSpace(proc))
                        msg = string.IsNullOrWhiteSpace(msg) ? ("Software: " + proc) : (msg + " | Software(s): " + proc);

                    lv.Items.Add(new ListViewItem(new[]
                    {
                        it?.CriadoEm ?? "",
                        it?.TipoEvento ?? "",
                        it?.Status ?? "",
                        msg
                    }));
                }
            }
            finally { lv.EndUpdate(); }
        }

        private static DateTime? TryParseDateTime(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            if (DateTime.TryParse(s, out DateTime dt)) return dt;
            return null;
        }

        private static IEnumerable<InstalacaoItem> ApplyInstallViewTransform(IEnumerable<InstalacaoItem> items, bool latestOnly, bool onlyFailures)
        {
            var list = new List<InstalacaoItem>();
            if (items != null) list.AddRange(items);

            if (onlyFailures)
                list = list.FindAll(i => i != null && !i.Sucesso);

            if (latestOnly)
            {
                var byCode = new Dictionary<string, InstalacaoItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var it in list)
                {
                    if (it == null) continue;
                    string code = (it.ProdutoCodigo ?? "").Trim();
                    if (string.IsNullOrEmpty(code)) code = "(sem-codigo)";

                    if (!byCode.TryGetValue(code, out InstalacaoItem cur) || cur == null)
                    {
                        byCode[code] = it;
                        continue;
                    }

                    DateTime? curDt = TryParseDateTime(cur.ExecutadoEm);
                    DateTime? itDt = TryParseDateTime(it.ExecutadoEm);
                    if (itDt.HasValue && (!curDt.HasValue || itDt.Value > curDt.Value))
                        byCode[code] = it;
                }

                list = new List<InstalacaoItem>(byCode.Values);
            }

            // Ordena por data desc (últimas primeiro)
            list.Sort((a, b) =>
            {
                DateTime? da = TryParseDateTime(a?.ExecutadoEm);
                DateTime? db = TryParseDateTime(b?.ExecutadoEm);
                if (da.HasValue && db.HasValue) return db.Value.CompareTo(da.Value);
                if (db.HasValue) return 1;
                if (da.HasValue) return -1;
                return 0;
            });

            return list;
        }

        private static void FillPresentesEFaltantesByInstalacoes(ListView lvPresentes, ListView lvFaltantes, List<InstalacaoItem> insts)
        {
            var latestByCode = new Dictionary<string, InstalacaoItem>(StringComparer.OrdinalIgnoreCase);
            if (insts != null)
            {
                foreach (var it in insts)
                {
                    if (it == null) continue;
                    string code = (it.ProdutoCodigo ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(code))
                    {
                        string nome = (it.ProdutoNomeExibicao ?? "").Trim();
                        if (!string.IsNullOrWhiteSpace(nome))
                            code = "NOME:" + nome.ToLowerInvariant();
                        else if (it.ProdutoId.HasValue)
                            code = "ID:" + it.ProdutoId.Value;
                    }
                    if (string.IsNullOrWhiteSpace(code)) continue;

                    if (!latestByCode.TryGetValue(code, out InstalacaoItem cur) || cur == null)
                    {
                        latestByCode[code] = it;
                        continue;
                    }

                    DateTime? curDt = TryParseDateTime(cur.ExecutadoEm);
                    DateTime? itDt = TryParseDateTime(it.ExecutadoEm);
                    if (itDt.HasValue && (!curDt.HasValue || itDt.Value > curDt.Value))
                        latestByCode[code] = it;
                }
            }

            var presentes = new List<ItemProduto>();
            var faltantes = new List<ItemProduto>();
            foreach (var kv in latestByCode)
            {
                var it = kv.Value;
                string displayCode = string.IsNullOrWhiteSpace(it.ProdutoCodigo)
                    ? (it.ProdutoId.HasValue ? ("id:" + it.ProdutoId.Value) : "(sem-codigo)")
                    : it.ProdutoCodigo;
                var p = new ItemProduto
                {
                    ProdutoCodigo = displayCode,
                    ProdutoNomeExibicao = string.IsNullOrWhiteSpace(it.ProdutoNomeExibicao) ? it.ProdutoCodigo : it.ProdutoNomeExibicao,
                    VersaoDetetada = "",
                    Fonte = "sessao_instalacao"
                };
                if (it.Sucesso) presentes.Add(p);
                else faltantes.Add(p);
            }

            FillList(lvPresentes, presentes);
            FillList(lvFaltantes, faltantes);
        }

        private static void FillInstalacoes(ListView lv, IEnumerable<InstalacaoItem> items, bool latestOnly, bool onlyFailures)
        {
            lv.BeginUpdate();
            try
            {
                lv.Items.Clear();
                if (items == null) return;
                foreach (var it in ApplyInstallViewTransform(items, latestOnly, onlyFailures))
                {
                    string result = (it != null && it.Sucesso) ? "Sucesso" : "Falha";
                    var row = new ListViewItem(new[]
                    {
                        it?.ExecutadoEm ?? "",
                        it?.ProdutoCodigo ?? "",
                        it?.ProdutoNomeExibicao ?? "",
                        result,
                        it?.ExitCode?.ToString() ?? ""
                    });
                    row.ForeColor = (it != null && it.Sucesso)
                        ? Color.FromArgb(34, 197, 94)
                        : Color.FromArgb(248, 113, 113);
                    lv.Items.Add(row);
                }
            }
            finally { lv.EndUpdate(); }
        }

        private static void FillCpuZ(ListView lv, RelatorioCpuzDetalheItem det)
        {
            lv.BeginUpdate();
            try
            {
                lv.Items.Clear();
                if (det == null)
                {
                    lv.Items.Add(new ListViewItem(new[] { "CPU-Z", "Sem dados" }));
                    return;
                }
                string Nd(string v) => string.IsNullOrWhiteSpace(v) ? "N/D" : v.Trim();
                void Row(string k, string v)
                {
                    lv.Items.Add(new ListViewItem(new[] { k, v ?? "" }));
                }
                void AddDec(string k, decimal? v)
                {
                    Row(k, v.HasValue ? v.Value.ToString() : "N/D");
                }

                Row("Ordem de serviço (OS)", Nd(det.os_numero));
                Row("Sessão", det.sessao_id.HasValue ? det.sessao_id.Value.ToString() : "N/D");
                Row("Máquina (id)", det.maquina_id.HasValue ? det.maquina_id.Value.ToString() : "N/D");
                Row("Relatório gravado em (servidor)", Nd(det.relatorio_gerado_em));

                // Mesma ordem/linguagem do "RESUMO CPU-Z (CONDENSADO)" no InstallLog.
                Row("Versão CPU-Z", Nd(det.cpuz_versao));
                string cpuLine = Nd(det.cpu_nome);
                if (det.cpu_nucleos.HasValue || det.cpu_threads.HasValue)
                {
                    string c = det.cpu_nucleos.HasValue ? det.cpu_nucleos.Value.ToString() : "N/D";
                    string t = det.cpu_threads.HasValue ? det.cpu_threads.Value.ToString() : "N/D";
                    cpuLine = Nd(det.cpu_nome) + " | Cores: " + c + " | Threads: " + t;
                }
                Row("CPU", cpuLine);

                string clk = det.cpu_velocidade_mhz.HasValue ? det.cpu_velocidade_mhz.Value + " MHz" : "N/D";
                string tdp = det.cpu_tdp_watts.HasValue ? det.cpu_tdp_watts.Value.ToString() + " W" : "N/D";
                Row("Clock atual | TDP", clk + " | TDP: " + tdp);

                AddDec("Temperatura: CPU Package (°C)", det.temp_cpu_package_c);
                AddDec("Temperatura (extra): CPU Max (°C)", det.temp_cpu_max_c);
                AddDec("Temperatura (extra): CPU Core #0 (°C)", det.temp_cpu_core0_c);
                AddDec("Temperatura (extra): CPU Core #1 (°C)", det.temp_cpu_core1_c);

                string memGb = det.memoria_total_gb.HasValue ? det.memoria_total_gb.Value + " GBytes" : "N/D";
                Row("Memória",
                    memGb + " " + Nd(det.memoria_tipo) + " | Canais: " + Nd(det.memoria_canais) + " | Freq: " + Nd(det.memoria_frequencia));

                Row("Disco",
                    Nd(det.disco_nome) + " | Capacidade: " + Nd(det.disco_capacidade) + " | Tipo: " + Nd(det.disco_tipo));

                Row("GPU",
                    Nd(det.gpu_nome) + " | Fabricante: " + Nd(det.gpu_fabricante) + " | Memória: " + Nd(det.gpu_memoria) +
                    " | Driver: " + Nd(det.gpu_driver));

                Row("Placa-mãe | BIOS",
                    Nd(det.placa_mae_modelo) + " | BIOS: " + Nd(det.bios_versao));

                Row("Data/Hora (captura audit)", Nd(det.data_hora));
                Row("CPU Fabricante", Nd(det.cpu_fabricante));
                Row("CPU Socket", Nd(det.cpu_socket));
                Row("CPU Arquitetura", Nd(det.cpu_arquitetura));
                Row("Placa-mãe Fabricante", Nd(det.placa_mae_fabricante));
                Row("Placa-mãe Serial", Nd(det.placa_mae_serial));
                Row("Data BIOS", Nd(det.bios_data));
                Row("Módulos (JSON)", string.IsNullOrWhiteSpace(det.memoria_modulos_json) ? "N/D" : det.memoria_modulos_json);
                Row("GPUs (JSON)", string.IsNullOrWhiteSpace(det.gpus_json) ? "N/D" : det.gpus_json);
                Row("Discos (JSON)", string.IsNullOrWhiteSpace(det.discos_json) ? "N/D" : det.discos_json);
                Row("SO Nome", Nd(det.so_nome));
                Row("SO Arquitetura", Nd(det.so_arquitetura));
                Row("SO Máquina", Nd(det.so_maquina));
            }
            finally { lv.EndUpdate(); }
        }

        // (removido) Fallback por linhas (relatorio_cpuz_campo) — não é o formato desejado.

        private async Task RefreshAsync()
        {
            if (!_api.IsEnabled())
            {
                _txtRaw.Text =
                    "A integração com a CPW API está desabilitada.\r\n\r\n" +
                    "Ative no App.config:\r\n" +
                    "  EnableCpwApiSync=true\r\n" +
                    "  ApiBaseUrl=http://127.0.0.1:8000\r\n" +
                    "  ApiPrefix=/cpw/v1\r\n" +
                    "  ApiKey=<opcional>\r\n";
                _lblApiStatus.Text = "Desabilitada";
                _lblOsStatus.Text = "—";
                _lblCounts.Text = "—";
                FillList(_lvFaltantes, null);
                FillList(_lvPresentes, null);
                _lblStatus.Text = "Integração desabilitada.";
                return;
            }

            if (string.IsNullOrWhiteSpace(_osNumero))
            {
                _lblStatus.Text = "OS não definida.";
                return;
            }

            CancelInFlight();
            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;

            try
            {
                _lblStatus.Text = "Atualizando...";

                string rawPrefix = "";
                if (_cpwSync != null && _cpwSync.IsEnabled())
                {
                    try
                    {
                        await _cpwSync.EnsureAtendimentoStartedAsync(ct).ConfigureAwait(true);
                    }
                    catch (Exception ex)
                    {
                        rawPrefix = "Bootstrap (atendimentos/iniciar):\r\n" + ex + "\r\n\r\n";
                    }
                }

                // O bootstrap pode acontecer em background; atualiza sessao_id a cada refresh.
                int sid = _tryGetSessaoId?.Invoke() ?? 0;
                if (sid > 0) _sessaoId = sid;
                _lblCtx.Text = $"OS: {_osNumero}   |   InstallationId: {_installationId}   |   Sessão: {(_sessaoId > 0 ? _sessaoId.ToString() : "—")}";

                string healthJson = "";
                string osJson = "";
                string faltantes = "";
                string eventosJson = "";
                string instJson = "";

                try { healthJson = await _api.GetAsync("/health", ct); }
                catch (Exception ex) { healthJson = "ERRO /health:\r\n" + ex; }

                try { osJson = await _api.GetAsync(_api.GetPrefix() + "/ordens-servico/" + Uri.EscapeDataString(_osNumero), ct); }
                catch (Exception ex) { osJson = "ERRO OS:\r\n" + ex; }

                try
                {
                    // Preferir faltantes por processo (novo). Se não existir (API antiga), cai no legado por inventário.
                    faltantes = await _api.GetAsync(
                        _api.GetPrefix() + "/ordens-servico/" + Uri.EscapeDataString(_osNumero) + "/processos/faltantes",
                        ct);
                }
                catch (Exception exNew)
                {
                    if (!string.IsNullOrWhiteSpace(_installationId))
                    {
                        try
                        {
                            faltantes = await _api.GetAsync(
                                _api.GetPrefix() + "/ordens-servico/" + Uri.EscapeDataString(_osNumero) +
                                "/faltantes?installation_id=" + Uri.EscapeDataString(_installationId),
                                ct);
                        }
                        catch (Exception exOld)
                        {
                            faltantes = "ERRO faltantes:\r\n" + exNew + "\r\n---\r\n(legado falhou)\r\n" + exOld;
                        }
                    }
                    else
                    {
                        faltantes = "ERRO faltantes:\r\n" + exNew;
                    }
                }

                _txtRaw.Text = rawPrefix +
                    "=== /health ===\r\n" + healthJson + "\r\n\r\n" +
                    "=== OS ===\r\n" + osJson + "\r\n\r\n" +
                    "=== faltantes ===\r\n" + (string.IsNullOrWhiteSpace(faltantes) ? "(installation_id vazio ou endpoint indisponível)" : faltantes);

                bool healthFailed = healthJson.StartsWith("ERRO ", StringComparison.Ordinal);
                var health = healthFailed ? null : TryDeserialize<HealthResponse>(healthJson);
                _lblApiStatus.Text = healthFailed || health == null
                    ? "Falha (" + _api.GetBaseUrl() + ")"
                    : (health.Status ?? "OK") + " (" + _api.GetBaseUrl() + ")";

                bool osFailed = osJson.StartsWith("ERRO ", StringComparison.Ordinal);
                var os = osFailed ? null : TryDeserialize<OrdemServicoResponse>(osJson);
                if (osFailed)
                {
                    int cut = Math.Min(120, osJson.Length);
                    _lblOsStatus.Text = "Falha — " + osJson.Substring(0, cut).Replace("\r\n", " ");
                }
                else if (os != null)
                {
                    _lblOsStatus.Text = $"{os.OsNumero} | {os.Status ?? "—"} | Cliente: {os.ClienteId}";
                }
                else
                {
                    _lblOsStatus.Text = "OS (sem parse) — veja Raw";
                }

                bool faltFailed = !string.IsNullOrEmpty(faltantes) && faltantes.StartsWith("ERRO ", StringComparison.Ordinal);
                if (!faltFailed && (faltantes ?? "").TrimStart().StartsWith("["))
                {
                    // Novo formato: lista de processos faltantes
                    var procs = TryDeserialize<List<ProcessoStatusItem>>(faltantes);
                    int fal = procs?.Count ?? 0;
                    _lblCounts.Text = $"Processos faltantes: {fal}";
                    FillProcessosFaltantesAsProdutos(_lvFaltantes, procs);
                    FillList(_lvPresentes, null);
                }
                else
                {
                    var falt = faltFailed ? null : TryDeserialize<FaltantesResponse>(faltantes);
                    if (falt != null)
                    {
                        int req = falt.Requeridos?.Count ?? 0;
                        int pres = falt.Presentes?.Count ?? 0;
                        int fal = falt.Faltantes?.Count ?? 0;
                        _lblCounts.Text = $"Requeridos: {req} | Presentes: {pres} | Faltantes: {fal}";
                        FillList(_lvFaltantes, falt.Faltantes);
                        // Força a projeção para evitar erro de conversão em tempo de compilação (covariância)
                        FillList(_lvPresentes, (falt.Presentes ?? new List<ItemProdutoPresente>()).ConvertAll(p => (ItemProduto)p));
                    }
                    else if (faltFailed)
                    {
                        _lblCounts.Text = "Falha ao carregar faltantes — veja Raw";
                        FillList(_lvFaltantes, null);
                        FillList(_lvPresentes, null);
                    }
                    else
                    {
                        _lblCounts.Text = "Sem dados de faltantes (endpoint não disponível?)";
                        FillList(_lvFaltantes, null);
                        FillList(_lvPresentes, null);
                    }
                }

                // Eventos e instalações (sempre puxando pela OS, agregando sessões)
                if (_sessaoId > 0)
                {
                    OsHistoryResult history = await TryCollectOsHistoryAsync(_osNumero, _sessaoId, ct).ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(_lastOsHistoryProbeLog))
                        _txtRaw.Text += "\r\n\r\n=== os_history_probe ===\r\n" + _lastOsHistoryProbeLog;

                    var eventos = history?.Eventos ?? new List<EventoItem>();
                    var insts = history?.Instalacoes ?? new List<InstalacaoItem>();

                    eventosJson = $"[agregado por OS {_osNumero}] {eventos.Count} evento(s) em {history?.MatchedSessions?.Count ?? 0} sessão(ões)";
                    instJson = $"[agregado por OS {_osNumero}] {insts.Count} instalação(ões) em {history?.MatchedSessions?.Count ?? 0} sessão(ões)";
                    _txtRaw.Text += "\r\n\r\n=== eventos ===\r\n" + eventosJson + "\r\n\r\n=== instalacoes ===\r\n" + instJson;

                    // Abas Presentes/Faltantes baseadas no que foi salvo no banco (sessao_instalacao).
                    FillPresentesEFaltantesByInstalacoes(_lvPresentes, _lvFaltantes, insts);
                    FillInstalacoes(_lvInstalacoes, insts, latestOnly: _chkInstLatestOnly.Checked, onlyFailures: _chkInstOnlyFailures.Checked);
                    FillEventos(_lvEventos, eventos, insts);

                    // Atualiza resumo com contagem de instalações (sempre baseado no JSON completo, sem filtro)
                    int okCount = 0, failCount = 0;
                    if (insts != null)
                    {
                        foreach (var it in insts)
                        {
                            if (it == null) continue;
                            if (it.Sucesso) okCount++; else failCount++;
                        }
                    }
                    if (okCount + failCount > 0)
                        _lblCounts.Text = _lblCounts.Text + $" | Instalações: {okCount} OK / {failCount} Falha";

                    // CPU-Z (pega o último relatório da sessão e mostra detalhe wide; se não houver, mostra campos chave/valor)
                    try
                    {
                        long lastId = 0;
                        var probe = await TryFindBestCpuZFromSessionsAsync(_osNumero, history?.MatchedSessions, _sessaoId, ct).ConfigureAwait(true);
                        if (!string.IsNullOrWhiteSpace(_lastCpuzProbeLog))
                            _txtRaw.Text += "\r\n\r\n=== cpuz_probe ===\r\n" + _lastCpuzProbeLog;
                        if (probe != null && probe.BestSessaoId > 0 && probe.LastRelatorioId > 0)
                        {
                            lastId = probe.LastRelatorioId;
                            _txtRaw.Text += "\r\n(Obs) CPU-Z encontrado na sessão: " + probe.BestSessaoId;
                        }
                        if (lastId > 0)
                        {
                            RelatorioCpuzDetalheItem det = null;
                            try
                            {
                                string detJson = await _api.GetAsync(_api.GetPrefix() + "/relatorios/cpuz/" + lastId + "/detalhe", ct);
                                _txtRaw.Text += "\r\n\r\n=== cpuz_detalhe ===\r\n" + detJson;
                                det = TryDeserialize<RelatorioCpuzDetalheItem>(detJson);
                            }
                            catch (Exception exDet)
                            {
                                _txtRaw.Text += "\r\n\r\n(sem detalhe) " + exDet.Message;
                            }

                            // Agora o esperado é sempre preencher o DETALHE (colunas).
                            FillCpuZ(_lvCpuz, det);
                        }
                        else
                        {
                            FillCpuZ(_lvCpuz, null);
                        }
                    }
                    catch (Exception ex)
                    {
                        _txtRaw.Text += "\r\n\r\nERRO cpuz:\r\n" + ex;
                        FillCpuZ(_lvCpuz, null);
                    }
                }
                else
                {
                    FillEventos(_lvEventos, null, null);
                    FillInstalacoes(_lvInstalacoes, null, latestOnly: _chkInstLatestOnly.Checked, onlyFailures: _chkInstOnlyFailures.Checked);
                    FillCpuZ(_lvCpuz, null);
                }

                _lblStatus.Text = "Atualizado em " + DateTime.Now.ToString("HH:mm:ss");
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Falha ao atualizar.";
                _txtRaw.Text = "Erro inesperado:\r\n" + ex;
                _lblApiStatus.Text = "Falha";
            }
        }

        private string _lastSessaoProbeLog;
        private sealed class OsHistoryResult
        {
            public List<EventoItem> Eventos { get; set; }
            public List<InstalacaoItem> Instalacoes { get; set; }
            public List<int> MatchedSessions { get; set; }
        }

        private string _lastOsHistoryProbeLog;
        private async Task<OsHistoryResult> TryCollectOsHistoryAsync(string osNumero, int startSessaoId, CancellationToken ct)
        {
            var sb = new System.Text.StringBuilder();
            var eventos = new List<EventoItem>();
            var instalacoes = new List<InstalacaoItem>();
            var matchedSessions = new List<int>();

            int start = startSessaoId > 0 ? startSessaoId : (_tryGetSessaoId?.Invoke() ?? 0);
            if (start <= 0)
            {
                sb.AppendLine("Sessão inicial inválida para agregação por OS.");
                _lastOsHistoryProbeLog = sb.ToString();
                return new OsHistoryResult { Eventos = eventos, Instalacoes = instalacoes, MatchedSessions = matchedSessions };
            }

            const int window = 220; // varredura menor para atualização rápida da UI
            int min = Math.Max(1, start - window);
            sb.AppendLine("Agregação por OS: de " + start + " até " + min + " (desc).");

            int emptyStreak = 0;
            bool foundAny = false;
            int notFoundStreak = 0;

            for (int sid = start; sid >= min; sid--)
            {
                ct.ThrowIfCancellationRequested();

                bool matchedThisSession = false;

                try
                {
                    string jsonI = await _api.GetAsync(_api.GetPrefix() + "/sessoes/" + sid + "/instalacoes", ct).ConfigureAwait(true);
                    var insts = TryDeserialize<List<InstalacaoItem>>(jsonI);
                    if (insts != null && insts.Count > 0)
                    {
                        int added = 0;
                        foreach (var it in insts)
                        {
                            if (it == null) continue;
                            if (!string.IsNullOrWhiteSpace(it.OsNumero) &&
                                !string.Equals(it.OsNumero, osNumero, StringComparison.OrdinalIgnoreCase))
                                continue;
                            instalacoes.Add(it);
                            added++;
                        }
                        if (added > 0)
                        {
                            matchedThisSession = true;
                            foundAny = true;
                            sb.AppendLine("sid=" + sid + " instalacoes adicionadas=" + added);
                        }
                    }
                }
                catch (Exception exI)
                {
                    sb.AppendLine("sid=" + sid + " instalacoes erro: " + exI.Message);
                    if (exI.Message.IndexOf("Sessão não encontrada", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        exI.Message.IndexOf("HTTP 404", StringComparison.OrdinalIgnoreCase) >= 0)
                        notFoundStreak++;
                }

                try
                {
                    string jsonE = await _api.GetAsync(_api.GetPrefix() + "/sessoes/" + sid + "/interacoes", ct).ConfigureAwait(true);
                    var evs = TryDeserialize<List<EventoItem>>(jsonE);
                    if (evs != null && evs.Count > 0)
                    {
                        int added = 0;
                        foreach (var ev in evs)
                        {
                            if (ev == null) continue;
                            if (!string.IsNullOrWhiteSpace(ev.OsNumero) &&
                                !string.Equals(ev.OsNumero, osNumero, StringComparison.OrdinalIgnoreCase))
                                continue;
                            eventos.Add(ev);
                            added++;
                        }
                        if (added > 0)
                        {
                            matchedThisSession = true;
                            foundAny = true;
                            sb.AppendLine("sid=" + sid + " interacoes adicionadas=" + added);
                        }
                    }
                }
                catch (Exception exE)
                {
                    sb.AppendLine("sid=" + sid + " interacoes erro: " + exE.Message);
                    if (exE.Message.IndexOf("Sessão não encontrada", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        exE.Message.IndexOf("HTTP 404", StringComparison.OrdinalIgnoreCase) >= 0)
                        notFoundStreak++;
                }

                if (matchedThisSession)
                {
                    matchedSessions.Add(sid);
                    emptyStreak = 0;
                    notFoundStreak = 0;
                }
                else
                {
                    emptyStreak++;
                }

                // Heurística de corte: após já achar dados da OS, se houver muitos IDs seguidos sem nada,
                // encerramos para não travar o botão "Atualizar".
                if (foundAny && emptyStreak >= 45)
                {
                    sb.AppendLine("Parada antecipada: " + emptyStreak + " sessões seguidas sem dados após encontrar histórico.");
                    break;
                }

                // Se começarmos a receber muitos 404 em sequência, significa que descemos para uma faixa
                // de IDs não existentes; interrompe cedo para evitar lentidão e excesso de log.
                if (foundAny && notFoundStreak >= 12)
                {
                    sb.AppendLine("Parada antecipada: sequência de sessões inexistentes (404) detectada.");
                    break;
                }
            }

            // ordena por data desc
            eventos.Sort((a, b) =>
            {
                DateTime? da = TryParseDateTime(a?.CriadoEm);
                DateTime? db = TryParseDateTime(b?.CriadoEm);
                if (da.HasValue && db.HasValue) return db.Value.CompareTo(da.Value);
                if (db.HasValue) return 1;
                if (da.HasValue) return -1;
                return 0;
            });
            instalacoes.Sort((a, b) =>
            {
                DateTime? da = TryParseDateTime(a?.ExecutadoEm);
                DateTime? db = TryParseDateTime(b?.ExecutadoEm);
                if (da.HasValue && db.HasValue) return db.Value.CompareTo(da.Value);
                if (db.HasValue) return 1;
                if (da.HasValue) return -1;
                return 0;
            });

            sb.AppendLine("Resumo agregação: sessões=" + matchedSessions.Count + ", instalações=" + instalacoes.Count + ", eventos=" + eventos.Count);
            _lastOsHistoryProbeLog = sb.ToString();
            return new OsHistoryResult { Eventos = eventos, Instalacoes = instalacoes, MatchedSessions = matchedSessions };
        }

        private async Task<CpuzProbeResult> TryFindBestCpuZFromSessionsAsync(string osNumero, IEnumerable<int> sessionIds, int startSessaoId, CancellationToken ct)
        {
            var sb = new System.Text.StringBuilder();
            _lastCpuzProbeLog = null;

            var ids = new List<int>();
            if (sessionIds != null)
            {
                foreach (int s in sessionIds)
                    if (s > 0 && !ids.Contains(s)) ids.Add(s);
            }

            if (ids.Count == 0 && startSessaoId > 0)
                ids.Add(startSessaoId);

            ids.Sort((a, b) => b.CompareTo(a));

            int scanned = 0;
            foreach (int sid in ids)
            {
                ct.ThrowIfCancellationRequested();
                scanned++;
                if (scanned > 80)
                {
                    sb.AppendLine("Parada antecipada CPU-Z: limite de varredura atingido (80 sessões).");
                    break;
                }
                try
                {
                    string path = _api.GetPrefix() + "/sessoes/" + sid + "/relatorios/cpuz?include_conteudo=false&include_caminho=false";
                    string json = await _api.GetAsync(path, ct).ConfigureAwait(true);
                    var rels = TryDeserialize<List<RelatorioCpuzItem>>(json);
                    long lastId = 0;
                    if (rels != null)
                    {
                        foreach (var r in rels)
                            if (r != null && r.id > lastId) lastId = r.id;
                    }
                    if (lastId > 0)
                    {
                        sb.AppendLine("sid=" + sid + " cpuz lastId=" + lastId);
                        _lastCpuzProbeLog = sb.ToString();
                        return new CpuzProbeResult { BestSessaoId = sid, LastRelatorioId = lastId };
                    }
                    sb.AppendLine("sid=" + sid + " cpuz vazio");
                }
                catch (Exception ex)
                {
                    sb.AppendLine("sid=" + sid + " cpuz erro: " + ex.Message);
                }
            }

            _lastCpuzProbeLog = sb.ToString();
            return null;
        }

        private async Task<int> TryFindBestSessaoIdForOsAsync(string osNumero, CancellationToken ct)
        {
            var sb = new System.Text.StringBuilder();

            // Importante: pela especificação OpenAPI atual, NÃO existe endpoint para listar sessões por OS.
            // Para ainda assim encontrar a sessão "com dados", fazemos uma sondagem curta em sessao_id anteriores:
            // - tenta /sessoes/{id}/instalacoes e /sessoes/{id}/interacoes
            // - escolhe o ID mais recente que tenha INSTALAÇÕES (preferencial). Só usa "tem eventos" como fallback.
            int start = _sessaoId > 0 ? _sessaoId : 0;
            if (start <= 0)
            {
                sb.AppendLine("Sessão atual inválida (<=0); sem base para sondagem automática.");
                _lastSessaoProbeLog = sb.ToString();
                return 0;
            }

            const int window = 300; // manter curto para não travar UI / API
            int min = Math.Max(1, start - window);
            sb.AppendLine("Sondagem de sessão: de " + start + " até " + min + " (desc).");

            int bestInstSid = 0;
            int bestInstCount = 0;
            int bestWithEvents = 0;
            for (int sid = start; sid >= min; sid--)
            {
                ct.ThrowIfCancellationRequested();

                // 1) instalações
                try
                {
                    string pathI = _api.GetPrefix() + "/sessoes/" + sid + "/instalacoes";
                    string jsonI = await _api.GetAsync(pathI, ct).ConfigureAwait(true);
                    var insts = TryDeserialize<List<InstalacaoItem>>(jsonI);
                    int count = insts?.Count ?? 0;
                    if (count > 0)
                    {
                        bool match = false;
                        foreach (var it in insts)
                        {
                            // A resposta inclui os_numero; a UI usa o que vier da API para confirmar.
                            // Se a API futuramente não enviar os_numero, ainda aceitamos "tem dados".
                            if (string.IsNullOrWhiteSpace(osNumero) || string.Equals(it?.OsNumero, osNumero, StringComparison.OrdinalIgnoreCase))
                            {
                                match = true;
                                break;
                            }
                        }
                        sb.AppendLine("OK instalacoes sid=" + sid + " itens=" + count + (match ? " (match OS)" : " (OS diferente?)"));
                        if (match || string.IsNullOrWhiteSpace(osNumero))
                        {
                            // NÃO retorna no primeiro achado: escolhe a melhor sessão (mais instalações).
                            if (count > bestInstCount || (count == bestInstCount && sid > bestInstSid))
                            {
                                bestInstCount = count;
                                bestInstSid = sid;
                            }
                        }
                    }
                }
                catch (Exception exI)
                {
                    // silencioso: pode ser 404/401/500 em sessões inexistentes
                    sb.AppendLine("instalacoes sid=" + sid + " ERRO: " + exI.Message);
                }

                // 2) interações
                try
                {
                    string pathE = _api.GetPrefix() + "/sessoes/" + sid + "/interacoes";
                    string jsonE = await _api.GetAsync(pathE, ct).ConfigureAwait(true);
                    var evs = TryDeserialize<List<EventoItem>>(jsonE);
                    int count = evs?.Count ?? 0;
                    if (count > 0)
                    {
                        // EventoRead não tem os_numero no nosso contrato local; mas sessão com eventos já é útil
                        sb.AppendLine("OK interacoes sid=" + sid + " itens=" + count);
                        if (bestWithEvents <= 0) bestWithEvents = sid;
                    }
                }
                catch (Exception exE)
                {
                    sb.AppendLine("interacoes sid=" + sid + " ERRO: " + exE.Message);
                }
            }

            if (bestInstSid > 0)
            {
                sb.AppendLine("Escolhida sessão com instalações: sid=" + bestInstSid + " (itens=" + bestInstCount + ")");
                _lastSessaoProbeLog = sb.ToString();
                return bestInstSid;
            }

            if (bestWithEvents > 0)
            {
                sb.AppendLine("Fallback: nenhuma sessão com instalações na janela; usando sessão com eventos sid=" + bestWithEvents);
                _lastSessaoProbeLog = sb.ToString();
                return bestWithEvents;
            }

            _lastSessaoProbeLog = sb.ToString();
            return 0;
        }

        private sealed class CpuzProbeResult
        {
            public int BestSessaoId { get; set; }
            public long LastRelatorioId { get; set; }
        }

        private string _lastCpuzProbeLog;
        private async Task<CpuzProbeResult> TryFindBestCpuZAsync(string osNumero, CancellationToken ct)
        {
            var sb = new System.Text.StringBuilder();
            _lastCpuzProbeLog = null;

            int start = _sessaoId > 0 ? _sessaoId : 0;
            if (start <= 0)
            {
                sb.AppendLine("Sessão atual inválida (<=0); sem base para sondagem CPU-Z.");
                _lastCpuzProbeLog = sb.ToString();
                return null;
            }

            const int window = 300;
            int min = Math.Max(1, start - window);
            sb.AppendLine("Sondagem CPU-Z: de " + start + " até " + min + " (desc).");

            for (int sid = start; sid >= min; sid--)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    string path = _api.GetPrefix() + "/sessoes/" + sid + "/relatorios/cpuz?include_conteudo=false&include_caminho=false";
                    string json = await _api.GetAsync(path, ct).ConfigureAwait(true);
                    var rels = TryDeserialize<List<RelatorioCpuzItem>>(json);
                    long lastId = 0;
                    if (rels != null)
                    {
                        foreach (var r in rels)
                            if (r != null && r.id > lastId) lastId = r.id;
                    }
                    if (lastId > 0)
                    {
                        sb.AppendLine("OK cpuz sid=" + sid + " lastId=" + lastId);
                        _lastCpuzProbeLog = sb.ToString();
                        return new CpuzProbeResult { BestSessaoId = sid, LastRelatorioId = lastId };
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine("cpuz sid=" + sid + " ERRO: " + ex.Message);
                }
            }

            _lastCpuzProbeLog = sb.ToString();
            return null;
        }

        private string _lastInstalacoesProbeLog;
        private async Task<string> TryGetInstalacoesByOsAsync(string osNumero, CancellationToken ct)
        {
            var sb = new System.Text.StringBuilder();
            string[] candidates =
            {
                _api.GetPrefix() + "/ordens-servico/" + Uri.EscapeDataString(osNumero) + "/instalacoes",
                _api.GetPrefix() + "/instalacoes?os_numero=" + Uri.EscapeDataString(osNumero),
                _api.GetPrefix() + "/instalacoes?os=" + Uri.EscapeDataString(osNumero)
            };

            foreach (string path in candidates)
            {
                try
                {
                    sb.AppendLine("GET " + path);
                    string json = await _api.GetAsync(path, ct).ConfigureAwait(true);
                    sb.AppendLine("OK " + (json?.Length ?? 0) + " bytes");
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        _lastInstalacoesProbeLog = sb.ToString();
                        return json;
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine("ERRO: " + ex.Message);
                }
            }
            _lastInstalacoesProbeLog = sb.ToString();
            return null;
        }
    }
}

