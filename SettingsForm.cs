using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CPW.MainInstaller
{
    /// <summary>
    /// Editor visual de todas as chaves relevantes do App.config (appSettings).
    /// </summary>
    public class SettingsForm : Form
    {
        private readonly Dictionary<string, Control> _byKey = new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase);
        private TabControl _tabs;
        private Button _btnSave;
        private Button _btnCancel;

        public SettingsForm()
        {
            UiTheme.ApplyModalShell(this);
            Text = "Configurações do aplicativo (App.config)";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(780, 620);
            BackColor = UiTheme.AppBackground;

            _tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 4)
            };

            _tabs.TabPages.Add(BuildTabServidor());
            _tabs.TabPages.Add(BuildTabSiteHttp());
            _tabs.TabPages.Add(BuildTabCpwApi());
            _tabs.TabPages.Add(BuildTabPastas());
            _tabs.TabPages.Add(BuildTabAvancado());
            UiTheme.StyleTabControl(_tabs);

            _btnSave = new Button
            {
                Text = "Salvar",
                DialogResult = DialogResult.OK
            };
            UiTheme.StylePrimaryActionButton(_btnSave);
            _btnSave.Click += BtnSave_Click;

            _btnCancel = new Button
            {
                Text = "Cancelar",
                DialogResult = DialogResult.Cancel
            };
            UiTheme.StyleSecondaryActionButton(_btnCancel);

            var bottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 56,
                BackColor = UiTheme.DialogFooterBackground
            };
            var footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Padding = new Padding(16, 12, 16, 10)
            };
            _btnCancel.Margin = new Padding(8, 0, 0, 0);
            footer.Controls.Add(_btnSave);
            footer.Controls.Add(_btnCancel);
            bottom.Controls.Add(footer);

            Controls.Add(_tabs);
            Controls.Add(bottom);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            Load += (s, e) => LoadFromConfig();
        }

        private TabPage BuildTabServidor()
        {
            var tab = NewTab("Servidor (SMB / rede)");
            var t = NewScrollTable(tab);
            int r = 0;
            AddRow(t, r++, "ServerAddress", "Endereço do servidor (UNC host)", false);
            AddRow(t, r++, "ServerFallbackIp", "IP fallback (ping)", false);
            AddRow(t, r++, "ServerPingTimeoutMs", "Timeout ping (ms)", false);
            AddRow(t, r++, "ServerFolderPath", "Pasta Programas (UNC)", false);
            AddRow(t, r++, "ServerScriptPath", "Pasta script (UNC)", false);
            AddRow(t, r++, "NetworkUser", "Usuário rede (SMB)", false);
            AddRow(t, r++, "NetworkPassword", "Senha rede (SMB)", true);
            AddRow(t, r++, "NetworkDomain", "Domínio / sufixo (ex.: cpw → usuário@cpw)", false);
            return tab;
        }

        private TabPage BuildTabSiteHttp()
        {
            var tab = NewTab("Site / HTTP (programas)");
            var t = NewScrollTable(tab);
            int r = 0;
            AddRow(t, r++, "SoftwaresCompuword_LocalUrl", "URL local (http://)", false);
            AddRow(t, r++, "SoftwaresCompuword_BaseUrl", "URL externa (https://)", false);
            AddRow(t, r++, "SoftwaresCompuword_User", "Usuário HTTP", false);
            AddRow(t, r++, "SoftwaresCompuword_Password", "Senha HTTP", true);
            AddCheckRow(t, r++, "UseSoftwaresCompuwordFirst", "Priorizar site Compuword (local depois externo)");
            AddCheckRow(t, r++, "SoftwaresCompuword_SkipDirectoryListing", "CPU-Z: não listar pastas HTTP (só URLs diretas; menos 401 no log)");
            AddCheckRow(t, r++, "SoftwaresCompuword_OemArtHttp", "OEM/Wallpaper: tentar arte por HTTP (programas)");
            AddRow(t, r++, "SoftwaresCompuword_OemArtPath", "Pasta arte OEM sob /programas (ex.: art)", false);
            return tab;
        }

        private TabPage BuildTabCpwApi()
        {
            var tab = NewTab("CPW API");
            var t = NewScrollTable(tab);
            int r = 0;
            AddCheckRow(t, r++, "EnableCpwApiSync", "Habilitar integração com a CPW API (plus)");
            AddRow(t, r++, "ApiBaseUrl", "Raiz da API (ex.: http://127.0.0.1:8000)", false);
            AddRow(t, r++, "ApiPrefix", "Prefixo (ex.: /cpw/v1)", false);
            AddRow(t, r++, "ApiKey", "X-API-Key (opcional)", true);
            AddRow(t, r++, "ApiRefreshSeconds", "Atualização do painel (segundos)", false);
            return tab;
        }

        private TabPage BuildTabPastas()
        {
            var tab = NewTab("Pastas locais");
            var t = NewScrollTable(tab);
            int r = 0;
            AddRow(t, r++, "LogDir", "Logs", false);
            AddRow(t, r++, "OsFilePath", "Arquivo da OS", false);
            AddRow(t, r++, "ScriptDir", "Scripts", false);
            AddRow(t, r++, "ToolsDir", "Ferramentas", false);
            AddRow(t, r++, "ReportsDir", "Relatórios", false);
            AddRow(t, r++, "TempDir", "Temporários", false);
            return tab;
        }

        private TabPage BuildTabAvancado()
        {
            var tab = NewTab("Avançado");
            var t = NewScrollTable(tab);
            int r = 0;
            AddRow(t, r++, "DefaultTimeZoneId", "Timezone ID (Windows)", false);
            AddRow(t, r++, "DownloadTimeout", "Timeout download (s)", false);
            AddRow(t, r++, "InstallTimeout", "Timeout instalação (s)", false);
            AddRow(t, r++, "CPUZ_ExecutionTimeout", "Timeout CPU-Z (s)", false);
            AddCheckRow(t, r++, "EnableLegacyOemScripts", "Scripts OEM legados");
            AddRow(t, r++, "BrowserURL1", "URL navegador 1", false);
            AddRow(t, r++, "BrowserURL2", "URL navegador 2", false);
            AddRow(t, r++, "CPUZ_DownloadURL", "CPU-Z (URL)", false);
            AddRow(t, r++, "CPUZ_MD5Hash", "CPU-Z MD5 (opcional)", false);
            AddRow(t, r++, "Disk2VHD_DownloadURL", "Disk2VHD", false);
            AddRow(t, r++, "Autoruns_DownloadURL", "Autoruns", false);
            AddRow(t, r++, "ProcessExplorer_DownloadURL", "Process Explorer", false);
            AddRow(t, r++, "AdvancedIPScanner_DownloadURL", "Advanced IP Scanner", false);
            AddRow(t, r++, "GPUZ_DownloadURL", "GPU-Z", false);
            AddRow(t, r++, "CrystalDiskMark_DownloadURL", "CrystalDiskMark", false);
            AddRow(t, r++, "CrystalDiskInfo_DownloadURL", "CrystalDiskInfo", false);
            AddRow(t, r++, "HWMonitor_DownloadURL", "HWMonitor", false);
            AddRow(t, r++, "Defraggler_DownloadURL", "Defraggler", false);
            AddRow(t, r++, "TrID_DownloadURL", "TrID", false);
            return tab;
        }

        private static TabPage NewTab(string title)
        {
            return new TabPage(title) { Padding = new Padding(8), BackColor = UiTheme.CardBackground, UseVisualStyleBackColor = false };
        }

        private static TableLayoutPanel NewScrollTable(TabPage tab)
        {
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = UiTheme.CardBackground };
            var t = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Padding = new Padding(8),
                BackColor = UiTheme.CardBackground
            };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            scroll.Controls.Add(t);
            tab.Controls.Add(scroll);
            return t;
        }

        private void AddRow(TableLayoutPanel t, int row, string key, string label, bool password)
        {
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            var lbl = new Label
            {
                Text = label + ":",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = UiTheme.TextSecondary,
                Font = UiTheme.FontBody(9F),
                Margin = new Padding(4, 8, 8, 4)
            };
            TextBox tb = password
                ? new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 4, 4, 4), UseSystemPasswordChar = true }
                : new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 4, 4, 4) };
            t.Controls.Add(lbl, 0, row);
            t.Controls.Add(tb, 1, row);
            _byKey[key] = tb;
        }

        private void AddCheckRow(TableLayoutPanel t, int row, string key, string label)
        {
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            var chk = new CheckBox
            {
                Text = label,
                AutoSize = true,
                Margin = new Padding(4, 6, 4, 4)
            };
            t.SetColumnSpan(chk, 2);
            t.Controls.Add(chk, 0, row);
            _byKey[key] = chk;
        }

        private void LoadFromConfig()
        {
            foreach (var kv in _byKey.ToList())
            {
                string v = AppConfigurationHelper.Get(kv.Key, "");
                if (kv.Value is TextBox tb)
                    tb.Text = v;
                else if (kv.Value is CheckBox ch)
                    ch.Checked = string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
            }
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            try
            {
                var dict = new Dictionary<string, string>();
                foreach (var kv in _byKey)
                {
                    if (kv.Value is TextBox tb)
                        dict[kv.Key] = tb.Text ?? "";
                    else if (kv.Value is CheckBox ch)
                        dict[kv.Key] = ch.Checked ? "true" : "false";
                }
                AppConfigurationHelper.SaveBatch(dict);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Erro ao salvar: " + ex.Message, "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
                DialogResult = DialogResult.None;
            }
        }
    }
}
