using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CPW.MainInstaller
{
    internal sealed class ProcessosOsForm : Form
    {
        private readonly CpwSyncService _cpwSync;
        private readonly Func<string> _getOs;

        private readonly DataGridView _grid = new DataGridView();
        private readonly Button _btnSalvar = new Button();
        private readonly Button _btnSelecionarTodos = new Button();
        private readonly Button _btnDesmarcarTodos = new Button();
        private readonly Button _btnMarcarFeito = new Button();
        private readonly Button _btnAdicionar = new Button();
        private readonly TextBox _tbBusca = new TextBox();
        private readonly CheckBox _chkSomenteObrigatorios = new CheckBox();
        private readonly CheckBox _chkSomentePendentes = new CheckBox();
        private readonly Label _lblResumo = new Label();
        private readonly List<ProcessoItem> _items = new List<ProcessoItem>();

        internal sealed class ProcessoItem
        {
            public string Codigo { get; set; }
            public string Nome { get; set; }
            public bool Obrigatorio { get; set; }
            public bool Concluido { get; set; }
        }

        public ProcessosOsForm(CpwSyncService cpwSync, Func<string> getOs)
        {
            _cpwSync = cpwSync;
            _getOs = getOs;

            UiTheme.ApplyModalShell(this);
            Text = "Processos da OS";
            Width = 920;
            Height = 600;
            MinimumSize = new Size(760, 520);
            StartPosition = FormStartPosition.CenterParent;

            BackColor = UiTheme.ModalBackground;

            _grid.Dock = DockStyle.Fill;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.RowHeadersVisible = false;
            _grid.BorderStyle = BorderStyle.None;
            _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            _grid.GridColor = UiTheme.CardBorder;
            _grid.BackgroundColor = UiTheme.CardBackground;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = UiTheme.NavPanelBackground;
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = UiTheme.TextPrimary;
            _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5F, FontStyle.Bold);
            _grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(10, 8, 10, 8);
            _grid.DefaultCellStyle.BackColor = UiTheme.CardBackground;
            _grid.DefaultCellStyle.ForeColor = UiTheme.TextPrimary;
            _grid.DefaultCellStyle.SelectionBackColor = UiTheme.UseDarkTheme ? Color.FromArgb(34, 43, 61) : Color.FromArgb(230, 242, 255);
            _grid.DefaultCellStyle.SelectionForeColor = UiTheme.TextPrimary;
            _grid.DefaultCellStyle.Padding = new Padding(10, 6, 10, 6);
            _grid.AlternatingRowsDefaultCellStyle.BackColor = UiTheme.UseDarkTheme ? Color.FromArgb(20, 23, 30) : Color.FromArgb(252, 253, 255);
            _grid.RowTemplate.Height = 36;
            _grid.AllowUserToResizeRows = false;
            _grid.AutoGenerateColumns = false;
            _grid.CellFormatting += GridCellFormatting;

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Codigo", HeaderText = "Código", ReadOnly = true, FillWeight = 30 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Nome", HeaderText = "Processo", ReadOnly = true, FillWeight = 55 });
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Obrigatorio", HeaderText = "Obrigatório", FillWeight = 15 });
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Concluido", HeaderText = "Feito", ReadOnly = true, FillWeight = 15 });

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Color.White,
                Padding = new Padding(14)
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var header = BuildHeader();
            var footer = BuildFooter();

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(_grid, 0, 1);
            root.Controls.Add(footer, 0, 2);

            Controls.Add(root);

            Load += async (s, e) => await CarregarAsync();
        }

        private Control BuildHeader()
        {
            var header = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 2,
                AutoSize = true,
                BackColor = UiTheme.ModalBackground,
                Margin = new Padding(0, 0, 0, 10)
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var title = new Label
            {
                AutoSize = true,
                Text = "Processos",
                Font = new Font("Segoe UI Semibold", 14F, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary,
                Margin = new Padding(0, 0, 0, 2)
            };
            var subtitle = new Label
            {
                AutoSize = true,
                Text = "Defina os obrigatórios e marque o que já foi feito nesta OS.",
                ForeColor = UiTheme.TextSecondary,
                Margin = new Padding(0, 0, 0, 0)
            };

            var left = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0)
            };
            left.Controls.Add(title);
            left.Controls.Add(subtitle);

            var right = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Margin = new Padding(0)
            };

            _tbBusca.Width = 280;
            _tbBusca.Margin = new Padding(0, 6, 10, 0);
            SetCueBanner(_tbBusca, "Buscar processo ou código...");
            _tbBusca.TextChanged += (s, e) => ApplyFilters();

            _chkSomenteObrigatorios.Text = "Somente obrigatórios";
            _chkSomenteObrigatorios.AutoSize = true;
            _chkSomenteObrigatorios.Margin = new Padding(0, 10, 10, 0);
            _chkSomenteObrigatorios.CheckedChanged += (s, e) => ApplyFilters();

            _chkSomentePendentes.Text = "Somente pendentes";
            _chkSomentePendentes.AutoSize = true;
            _chkSomentePendentes.Margin = new Padding(0, 10, 0, 0);
            _chkSomentePendentes.CheckedChanged += (s, e) => ApplyFilters();

            right.Controls.Add(_tbBusca);
            right.Controls.Add(_chkSomenteObrigatorios);
            right.Controls.Add(_chkSomentePendentes);

            header.Controls.Add(left, 0, 0);
            header.Controls.Add(right, 1, 0);

            _lblResumo.AutoSize = true;
            _lblResumo.ForeColor = Color.FromArgb(90, 100, 112);
            _lblResumo.Margin = new Padding(0, 8, 0, 0);

            var summaryRow = new Panel { Dock = DockStyle.Top, Height = 24, Margin = new Padding(0, 8, 0, 0) };
            summaryRow.Controls.Add(_lblResumo);

            var wrap = new Panel { Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0) };
            wrap.Controls.Add(summaryRow);
            wrap.Controls.Add(header);

            return wrap;
        }

        private Control BuildFooter()
        {
            var footer = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                ColumnCount = 2,
                AutoSize = true,
                BackColor = UiTheme.DialogFooterBackground,
                Margin = new Padding(0, 10, 0, 0),
                Padding = new Padding(12)
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var hint = new Label
            {
                AutoSize = true,
                Text = "Fluxo rápido: Selecionar todos / Desmarcar todos -> Salvar no banco.",
                ForeColor = UiTheme.TextSecondary,
                Margin = new Padding(0, 8, 0, 0)
            };

            var buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0)
            };

            StyleButton(_btnSelecionarTodos, "Selecionar todos", 150);
            _btnSelecionarTodos.Click += (s, e) => SetObrigatorioForVisibleRows(true);

            StyleButton(_btnDesmarcarTodos, "Desmarcar todos", 150);
            _btnDesmarcarTodos.Click += (s, e) => SetObrigatorioForVisibleRows(false);

            StyleButton(_btnSalvar, "Salvar no banco", 170);
            _btnSalvar.Click += async (s, e) => await SalvarObrigatoriosAsync();

            StyleButton(_btnMarcarFeito, "Marcar como feito", 160);
            _btnMarcarFeito.Click += async (s, e) => await MarcarFeitoAsync();

            StyleButton(_btnAdicionar, "Adicionar", 120);
            _btnAdicionar.Click += (s, e) => AdicionarProcesso();

            var btnFechar = new Button();
            StyleButton(btnFechar, "Fechar", 120);
            btnFechar.Click += (s, e) => Close();

            buttons.Controls.Add(_btnSelecionarTodos);
            buttons.Controls.Add(_btnDesmarcarTodos);
            buttons.Controls.Add(_btnSalvar);
            buttons.Controls.Add(_btnMarcarFeito);
            buttons.Controls.Add(_btnAdicionar);
            buttons.Controls.Add(btnFechar);

            footer.Controls.Add(hint, 0, 0);
            footer.Controls.Add(buttons, 1, 0);
            return footer;
        }

        private void SetObrigatorioForVisibleRows(bool value)
        {
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.IsNewRow) continue;
                row.Cells["Obrigatorio"].Value = value;
                string cod = row.Cells["Codigo"].Value?.ToString() ?? "";
                var item = _items.FirstOrDefault(x => string.Equals(x.Codigo, cod, StringComparison.OrdinalIgnoreCase));
                if (item != null) item.Obrigatorio = value;
            }
            ApplyFilters();
        }

        private static void StyleButton(Button b, string text, int width)
        {
            b.Text = text;
            b.Width = width;
            b.Height = 34;
            b.Margin = new Padding(0, 0, 10, 0);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = UiTheme.CardBorder;
            b.BackColor = UiTheme.CardBackground;
            b.ForeColor = UiTheme.TextPrimary;
        }

        private static void SetCueBanner(TextBox textBox, string cue)
        {
            try
            {
                if (textBox == null || textBox.IsDisposed) return;
                textBox.HandleCreated += (s, e) => SendMessage(textBox.Handle, 0x1501, (IntPtr)1, cue);
                if (textBox.IsHandleCreated)
                    SendMessage(textBox.Handle, 0x1501, (IntPtr)1, cue);
            }
            catch
            {
                // best-effort: não quebra a UI em versões/temas que não suportem cue banner
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private void GridCellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var row = _grid.Rows[e.RowIndex];
            bool done = row.Cells["Concluido"].Value is bool b && b;
            if (done)
            {
                row.DefaultCellStyle.ForeColor = UiTheme.TextSecondary;
            }
        }

        private void AdicionarProcesso()
        {
            using (var f = new Form
            {
                Width = 560,
                Height = 280,
                Text = "Adicionar processo",
                StartPosition = FormStartPosition.CenterParent,
                Font = UiTheme.FontBody(),
                BackColor = UiTheme.ModalBackground,
                AutoScaleMode = AutoScaleMode.Dpi
            })
            {
                var root = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    RowCount = 5,
                    Padding = new Padding(16),
                    BackColor = UiTheme.ModalBackground
                };
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lbl1 = new Label { AutoSize = true, Text = "Código (ex.: PROC_XYZ) — sem espaços:", ForeColor = UiTheme.TextSecondary, Margin = new Padding(0, 0, 0, 6) };
                var tbCod = new TextBox { Dock = DockStyle.Top, Width = 480, Margin = new Padding(0, 0, 0, 12) };
                var lbl2 = new Label { AutoSize = true, Text = "Nome do processo:", ForeColor = UiTheme.TextSecondary, Margin = new Padding(0, 0, 0, 6) };
                var tbNome = new TextBox { Dock = DockStyle.Top, Width = 480, Margin = new Padding(0, 0, 0, 12) };
                var chk = new CheckBox { AutoSize = true, Text = "Obrigatório", Margin = new Padding(0, 0, 0, 14) };

                var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new Padding(0) };
                var ok = new Button { DialogResult = DialogResult.OK };
                StyleButton(ok, "Adicionar", 120);
                ok.Margin = new Padding(10, 0, 0, 0);
                var cancel = new Button { DialogResult = DialogResult.Cancel };
                StyleButton(cancel, "Cancelar", 120);
                cancel.Margin = new Padding(0);
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);

                root.Controls.Add(lbl1);
                root.Controls.Add(tbCod);
                root.Controls.Add(lbl2);
                root.Controls.Add(tbNome);
                root.Controls.Add(chk);
                root.Controls.Add(buttons);

                f.Controls.Add(root);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                if (f.ShowDialog(this) != DialogResult.OK) return;

                string cod = (tbCod.Text ?? "").Trim();
                string nome = (tbNome.Text ?? "").Trim();
                if (string.IsNullOrWhiteSpace(cod) || string.IsNullOrWhiteSpace(nome)) return;
                _items.Add(new ProcessoItem { Codigo = cod, Nome = nome, Obrigatorio = chk.Checked, Concluido = false });
                ApplyFilters();
            }
        }

        private List<ProcessoItem> GetProcessosPadrao()
        {
            // Lista ampla (menu + rotinas + ferramentas). Códigos estáveis.
            var list = new List<ProcessoItem>
            {
                new ProcessoItem{ Codigo="PROC_INVENTARIO", Nome="Inventário (programas instalados)", Obrigatorio=true },
                new ProcessoItem{ Codigo="PROC_CPUZ", Nome="Relatório CPU-Z", Obrigatorio=true },
                new ProcessoItem{ Codigo="PROC_HARDWARE", Nome="Inventário de Hardware (resumo)", Obrigatorio=true },
                new ProcessoItem{ Codigo="PROC_MEMORIA", Nome="Relatório de Memórias (slots)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_HWMONITOR", Nome="Relatório HWMonitor (export)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_INSTALL_PADRAO", Nome="Instalação de Programas Padrões", Obrigatorio=true },
                new ProcessoItem{ Codigo="PROC_INSTALL_DEV", Nome="Instalação de Programas Desenvolvedor", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ATIVACAO", Nome="Ativação Windows/Office", Obrigatorio=true },
                new ProcessoItem{ Codigo="PROC_UPDATE", Nome="Windows Update / PowerShell", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ANTIVIRUS", Nome="Executar Antivírus", Obrigatorio=false },

                // Dashboard cards (alto nível)
                new ProcessoItem{ Codigo="PROC_ARMAZENAMENTO", Nome="Armazenamento e Backup", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_REDE", Nome="Rede", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_MANUTENCAO_WIN", Nome="Manutenção do Windows", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_BOOT_RECUP", Nome="Boot e Recuperação", Obrigatorio=false },

                // Ativação (opções)
                new ProcessoItem{ Codigo="PROC_ATIV_HVID", Nome="HWID - Ativar Windows (automático)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ATIV_OHOOK", Nome="Ohook - Ativar Office (automático)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ATIV_ONLINE_KMS", Nome="Online KMS - Windows + Office (automático)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ATIV_TSFORGE", Nome="TSforge - Windows + Office + ESU (automático)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ATIV_WIN_SERV", Nome="Ativar Windows (Servidor)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ATIV_OFFICE_SERV", Nome="Ativar Office (Servidor)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ATIV_KMS_LOCAL", Nome="Ativar Windows Enterprise (KMS Local)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ATIV_DESC_KMS", Nome="Descobrir Host de Licenciamento", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ATIV_GET_KEY", Nome="Recuperar Chave do Windows", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_ATIV_STATUS", Nome="Verificar Status de Ativação", Obrigatorio=false },

                // Atualização / PowerShell
                new ProcessoItem{ Codigo="PROC_WIN7", Nome="Atualizar Windows 7", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_PS7", Nome="Instalar PowerShell 7", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_WINUPDATE", Nome="Executar Windows Update", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_REPAIR_WU", Nome="Reparo Windows Update (0x800700d)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_WSUS", Nome="Apontar para WSUS Corporativo", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_CLEANUP", Nome="Limpeza de Temporários", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_DEEP_CLEANUP", Nome="Limpeza Completa Integrada", Obrigatorio=false },

                // Ferramentas
                new ProcessoItem{ Codigo="PROC_TOOL_CHOCO", Nome="Instalar via Chocolatey (Scripts)", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_TOOL_REMOVE_APPS", Nome="Remover Apps Padrão do Windows", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_TOOL_CPUZ_ABRIR", Nome="Abrir CPU-Z", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_TOOL_GPUZ", Nome="Abrir GPU-Z", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_TOOL_IPSCAN", Nome="Abrir Advanced IP Scanner", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_TOOL_CRYSTAL", Nome="Abrir CrystalDiskMark", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_TOOL_HWMONITOR", Nome="Abrir HWMonitor / WindowsHW", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_TOOL_DEFRAG", Nome="Abrir Defraggler", Obrigatorio=false },
                new ProcessoItem{ Codigo="PROC_TOOL_TRID", Nome="Abrir TrID", Obrigatorio=false },
            };
            return list;
        }

        private async Task CarregarAsync()
        {
            _items.Clear();
            string os = (_getOs() ?? "").Trim();
            if (string.IsNullOrWhiteSpace(os))
            {
                MessageBox.Show("OS não definida.", "Processos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Carrega status do servidor se existir; senão usa default.
            Dictionary<string, (bool obrigatorio, bool concluido)> remote = null;
            try
            {
                remote = await _cpwSync.ObterStatusProcessosOsAsync(os, CancellationToken.None).ConfigureAwait(true);
            }
            catch
            {
                remote = null;
            }

            foreach (var p in GetProcessosPadrao())
            {
                if (remote != null && remote.TryGetValue(p.Codigo, out var st))
                {
                    p.Obrigatorio = st.obrigatorio;
                    p.Concluido = st.concluido;
                }
                _items.Add(p);
            }

            ApplyFilters();
        }

        private void ApplyFilters()
        {
            string q = (_tbBusca.Text ?? "").Trim();
            bool onlyRequired = _chkSomenteObrigatorios.Checked;
            bool onlyPending = _chkSomentePendentes.Checked;

            IEnumerable<ProcessoItem> view = _items;
            if (!string.IsNullOrWhiteSpace(q))
            {
                view = view.Where(p =>
                    (!string.IsNullOrWhiteSpace(p.Codigo) && p.Codigo.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrWhiteSpace(p.Nome) && p.Nome.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0));
            }
            if (onlyRequired) view = view.Where(p => p.Obrigatorio);
            if (onlyPending) view = view.Where(p => !p.Concluido);

            var list = view.ToList();

            _grid.Rows.Clear();
            foreach (var p in list)
            {
                _grid.Rows.Add(p.Codigo, p.Nome, p.Obrigatorio, p.Concluido);
            }

            int total = _items.Count;
            int required = _items.Count(x => x.Obrigatorio);
            int done = _items.Count(x => x.Concluido);
            int pending = total - done;
            _lblResumo.Text = $"Total: {total}  •  Obrigatórios: {required}  •  Feitos: {done}  •  Pendentes: {pending}";

            _btnMarcarFeito.Enabled = _grid.Rows.Count > 0;
            _btnSalvar.Enabled = total > 0;
            _btnSelecionarTodos.Enabled = _grid.Rows.Count > 0;
            _btnDesmarcarTodos.Enabled = _grid.Rows.Count > 0;
        }

        private async Task SalvarObrigatoriosAsync()
        {
            string os = (_getOs() ?? "").Trim();
            if (string.IsNullOrWhiteSpace(os)) return;
            var updates = new List<(string codigo, string nome, bool obrigatorio)>();
            foreach (DataGridViewRow r in _grid.Rows)
            {
                string cod = r.Cells["Codigo"].Value?.ToString() ?? "";
                string nome = r.Cells["Nome"].Value?.ToString() ?? "";
                bool obrig = r.Cells["Obrigatorio"].Value is bool b && b;
                if (!string.IsNullOrWhiteSpace(cod) && !string.IsNullOrWhiteSpace(nome))
                    updates.Add((cod.Trim(), nome.Trim(), obrig));
            }

            await _cpwSync.SalvarObrigatoriosProcessosOsAsync(os, updates, CancellationToken.None).ConfigureAwait(true);
            // Atualiza modelo local para manter UI consistente com o que foi salvo.
            foreach (var u in updates)
            {
                var item = _items.FirstOrDefault(x => string.Equals(x.Codigo, u.codigo, StringComparison.OrdinalIgnoreCase));
                if (item != null) item.Obrigatorio = u.obrigatorio;
            }
            ApplyFilters();
            MessageBox.Show("Obrigatórios salvos na API.", "Processos", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async Task MarcarFeitoAsync()
        {
            if (_grid.SelectedRows.Count == 0) return;
            var row = _grid.SelectedRows[0];
            string cod = row.Cells["Codigo"].Value?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(cod)) return;
            string os = (_getOs() ?? "").Trim();
            if (string.IsNullOrWhiteSpace(os)) return;

            await _cpwSync.MarcarProcessoFeitoAsync(os, cod, CancellationToken.None).ConfigureAwait(true);
            var item = _items.FirstOrDefault(x => string.Equals(x.Codigo, cod, StringComparison.OrdinalIgnoreCase));
            if (item != null) item.Concluido = true;
            ApplyFilters();
        }
    }
}

