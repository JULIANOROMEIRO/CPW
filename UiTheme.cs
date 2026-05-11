using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CPW.MainInstaller
{
    /// <summary>
    /// Paleta e estilos compartilhados para manter a UI consistente (WinForms).
    /// </summary>
    internal static class UiTheme
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        // Toggle simples para você identificar a mudança.
        public static bool UseDarkTheme => true;

        public static Color AppBackground => UseDarkTheme ? Color.FromArgb(12, 14, 18) : Color.FromArgb(241, 243, 248);
        public static Color NavPanelBackground => UseDarkTheme ? Color.FromArgb(16, 18, 24) : Color.FromArgb(252, 252, 254);
        public static Color StatusPanelBackground => UseDarkTheme ? Color.FromArgb(16, 18, 24) : Color.FromArgb(248, 249, 252);
        public static Color HeaderBackground => UseDarkTheme ? Color.FromArgb(10, 10, 12) : Color.FromArgb(15, 48, 92);
        public static Color HeaderTextPrimary => Color.White;
        public static Color HeaderTextSecondary => UseDarkTheme ? Color.FromArgb(168, 178, 192) : Color.FromArgb(200, 215, 235);
        public static Color TextPrimary => UseDarkTheme ? Color.FromArgb(236, 240, 248) : Color.FromArgb(28, 37, 46);
        public static Color TextSecondary => UseDarkTheme ? Color.FromArgb(160, 170, 184) : Color.FromArgb(90, 100, 112);
        public static Color CardBackground => UseDarkTheme ? Color.FromArgb(22, 25, 33) : Color.White;
        public static Color CardBorder => UseDarkTheme ? Color.FromArgb(36, 40, 50) : Color.FromArgb(226, 232, 240);
        public static Color AccentBlue => UseDarkTheme ? Color.FromArgb(59, 130, 246) : Color.FromArgb(0, 99, 197);
        public static Color AccentBlueHover => UseDarkTheme ? Color.FromArgb(37, 99, 235) : Color.FromArgb(0, 79, 167);
        public static Color ToolbarButtonBackground => HeaderBackground;
        public static Color ToolbarButtonForeground => Color.White;
        public static Color ProgressTrack => UseDarkTheme ? Color.FromArgb(30, 34, 44) : Color.FromArgb(232, 236, 242);
        public static Color ProgressFill => AccentBlue;
        public static Color ModalBackground => UseDarkTheme ? Color.FromArgb(12, 14, 18) : Color.White;
        public static Color DangerBackground => UseDarkTheme ? Color.FromArgb(185, 28, 28) : Color.FromArgb(183, 45, 45);
        public static Color DangerHover => UseDarkTheme ? Color.FromArgb(153, 27, 27) : Color.FromArgb(150, 35, 35);
        public static Color DialogFooterBackground => StatusPanelBackground;

        public static Font FontBody(float size = 9.5F) => new Font("Segoe UI", size, FontStyle.Regular);
        public static Font FontBodyBold(float size = 9.5F) => new Font("Segoe UI Semibold", size, FontStyle.Bold);
        public static Font FontTitle(float size = 20F) => new Font("Segoe UI Semibold", size, FontStyle.Bold);
        public static Font FontSection(float size = 12F) => new Font("Segoe UI Semibold", size, FontStyle.Bold);

        public static void ApplyModalShell(Form form)
        {
            form.BackColor = ModalBackground;
            form.Font = FontBody();
            form.AutoScaleMode = AutoScaleMode.Dpi;
            if (UseDarkTheme)
            {
                // Best-effort: tenta aplicar tema dark nativo em barras de rolagem/controles.
                form.HandleCreated += (s, e) => ApplyDarkExplorerThemeRecursive(form);
                form.Shown += (s, e) => ApplyDarkExplorerThemeRecursive(form);
            }
        }

        public static void StyleToolbarIconButton(Button button)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = ToolbarButtonBackground;
            button.ForeColor = ToolbarButtonForeground;
            button.Cursor = Cursors.Hand;
        }

        /// <summary>Botões de lista em diálogos (largura definida pelo container).</summary>
        public static void StylePrimaryActionButton(Button button, int width = 120, int height = 34)
        {
            button.Width = width;
            button.Height = height;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = AccentBlue;
            button.ForeColor = Color.White;
            button.Font = FontBodyBold(9.5F);
            button.Cursor = Cursors.Hand;
            Color normal = AccentBlue;
            Color hover = AccentBlueHover;
            button.MouseEnter += (s, e) => button.BackColor = hover;
            button.MouseLeave += (s, e) => button.BackColor = normal;
        }

        public static void StyleSecondaryActionButton(Button button, int width = 120, int height = 34)
        {
            button.Width = width;
            button.Height = height;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = CardBorder;
            button.BackColor = CardBackground;
            button.ForeColor = TextPrimary;
            button.Font = FontBodyBold(9.5F);
            button.Cursor = Cursors.Hand;
            Color normal = CardBackground;
            Color hover = UseDarkTheme ? Color.FromArgb(28, 32, 42) : Color.FromArgb(236, 242, 252);
            button.MouseEnter += (s, e) => button.BackColor = hover;
            button.MouseLeave += (s, e) => button.BackColor = normal;
        }

        public static void StyleDialogListButton(Button button)
        {
            button.Height = 40;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = CardBorder;
            button.BackColor = UseDarkTheme ? CardBackground : Color.FromArgb(252, 253, 255);
            button.ForeColor = TextPrimary;
            button.Font = FontBodyBold(9.75F);
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.Padding = new Padding(14, 0, 12, 0);
            button.Cursor = Cursors.Hand;
            button.Margin = new Padding(0, 0, 0, 8);
            Color normal = button.BackColor;
            Color hover = UseDarkTheme ? Color.FromArgb(28, 32, 42) : Color.FromArgb(236, 242, 252);
            button.MouseEnter += (s, e) => button.BackColor = hover;
            button.MouseLeave += (s, e) => button.BackColor = normal;
        }

        /// <summary>Item do menu lateral: branco com borda suave; "Sair" em vermelho.</summary>
        public static void StyleNavMenuButton(Button button, bool destructive)
        {
            button.Dock = DockStyle.Fill;
            button.FlatStyle = FlatStyle.Flat;
            button.TextImageRelation = TextImageRelation.ImageBeforeText;
            button.ImageAlign = ContentAlignment.MiddleLeft;
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.Padding = new Padding(14, 0, 12, 0);
            button.Font = FontBodyBold(10F);
            button.Cursor = Cursors.Hand;
            button.AutoEllipsis = true;
            button.Margin = new Padding(0, 0, 0, 6);

            if (destructive)
            {
                button.FlatAppearance.BorderSize = 0;
                button.BackColor = DangerBackground;
                button.ForeColor = Color.White;
                button.MouseEnter += (s, e) => button.BackColor = DangerHover;
                button.MouseLeave += (s, e) => button.BackColor = DangerBackground;
            }
            else
            {
                button.FlatAppearance.BorderSize = 1;
                button.FlatAppearance.BorderColor = CardBorder;
                button.BackColor = CardBackground;
                button.ForeColor = TextPrimary;
                Color normal = CardBackground;
                Color hover = UseDarkTheme ? Color.FromArgb(28, 32, 42) : Color.FromArgb(236, 242, 252);
                button.MouseEnter += (s, e) => button.BackColor = hover;
                button.MouseLeave += (s, e) => button.BackColor = normal;
            }
        }

        public static void StyleDetailsListView(ListView listView)
        {
            listView.BorderStyle = BorderStyle.FixedSingle;
            listView.BackColor = CardBackground;
            listView.ForeColor = TextPrimary;
            listView.Font = FontBody(9F);
            listView.FullRowSelect = true;
            listView.HideSelection = false;
            listView.GridLines = true;
            if (UseDarkTheme)
                TryApplyDarkExplorerTheme(listView);
        }

        public static void StyleTabControl(TabControl tabs)
        {
            tabs.Padding = new Point(10, 6);
            tabs.Font = FontBody(9F);
            foreach (TabPage page in tabs.TabPages)
            {
                page.BackColor = CardBackground;
                page.UseVisualStyleBackColor = false;
            }
            if (UseDarkTheme)
                TryApplyDarkExplorerTheme(tabs);
        }

        public static void ApplyDarkExplorerThemeRecursive(Control root)
        {
            if (!UseDarkTheme || root == null) return;
            TryApplyDarkExplorerTheme(root);
            foreach (Control child in root.Controls)
                ApplyDarkExplorerThemeRecursive(child);
        }

        private static void TryApplyDarkExplorerTheme(Control control)
        {
            if (control == null) return;
            void ApplyNow()
            {
                try
                {
                    if (control.IsHandleCreated)
                        SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
                }
                catch
                {
                    // best-effort only
                }
            }

            if (control.IsHandleCreated) ApplyNow();
            else control.HandleCreated += (s, e) => ApplyNow();
        }
    }
}
