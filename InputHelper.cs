using System;
using System.Drawing;
using System.Windows.Forms;

namespace CPW.MainInstaller
{
    /// <summary>Dados opcionais de cliente ao informar a OS (enviados no /atendimentos/iniciar quando a API cria a OS).</summary>
    public sealed class OsEntryResult
    {
        public string OsNumber { get; set; }
        public string ClienteNome { get; set; }
        public string ClienteDocumento { get; set; }
    }

    public static class InputHelper
    {
        /// <summary>Diálogo: número da OS (obrigatório) e cliente opcional para associação na primeira criação na API.</summary>
        public static OsEntryResult ShowOsEntryDialog()
        {
            var prompt = new Form
            {
                Width = 420,
                Height = 280,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                Text = "Ordem de serviço e cliente",
                StartPosition = FormStartPosition.CenterScreen,
                MaximizeBox = false,
                MinimizeBox = false
            };

            var lblOs = new Label { Left = 16, Top = 16, Width = 380, Text = "Número da OS (apenas dígitos):" };
            var tbOs = new TextBox { Left = 16, Top = 38, Width = 370 };

            var lblCli = new Label
            {
                Left = 16,
                Top = 78,
                Width = 380,
                Text = "Cliente (opcional — só ao criar OS nova na API):"
            };
            var lblNome = new Label { Left = 16, Top = 100, Width = 120, Text = "Nome / razão social:" };
            var tbNome = new TextBox { Left = 16, Top = 120, Width = 370 };
            var lblDoc = new Label { Left = 16, Top = 152, Width = 200, Text = "Documento (CPF/CNPJ, opcional):" };
            var tbDoc = new TextBox { Left = 16, Top = 172, Width = 200 };

            var btnOk = new Button { Text = "OK", Left = 200, Width = 90, Top = 215, DialogResult = DialogResult.OK };
            var btnCancel = new Button { Text = "Cancelar", Left = 296, Width = 90, Top = 215, DialogResult = DialogResult.Cancel };

            prompt.Controls.Add(lblOs);
            prompt.Controls.Add(tbOs);
            prompt.Controls.Add(lblCli);
            prompt.Controls.Add(lblNome);
            prompt.Controls.Add(tbNome);
            prompt.Controls.Add(lblDoc);
            prompt.Controls.Add(tbDoc);
            prompt.Controls.Add(btnOk);
            prompt.Controls.Add(btnCancel);
            prompt.AcceptButton = btnOk;
            prompt.CancelButton = btnCancel;

            if (prompt.ShowDialog() != DialogResult.OK)
                return null;

            return new OsEntryResult
            {
                OsNumber = tbOs.Text.Trim(),
                ClienteNome = string.IsNullOrWhiteSpace(tbNome.Text) ? null : tbNome.Text.Trim(),
                ClienteDocumento = string.IsNullOrWhiteSpace(tbDoc.Text) ? null : tbDoc.Text.Trim()
            };
        }
    }
}
