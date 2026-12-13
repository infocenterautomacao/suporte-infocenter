using System;
using System.Linq;
using System.ServiceProcess;
using System.Windows;

namespace SuporteInfocenter.Views.Dialogs
{
    public partial class ServicoForcaVendasWindow : Window
    {
        public string DiretorioSelecionado { get; private set; }
        public string NomeServico { get; private set; }

        public ServicoForcaVendasWindow(string pastaPadrao)
        {
            InitializeComponent();
            if (!string.IsNullOrWhiteSpace(pastaPadrao))
                TxtPasta.Text = pastaPadrao;

            try
            {
                var lista = ServiceController.GetServices()
                    .Where(s => s.ServiceName.IndexOf("Forca", StringComparison.OrdinalIgnoreCase) >= 0)
                    .Select(s => $"• {s.ServiceName} ({s.Status})")
                    .ToList();
                TxtExistentes.Text = lista.Count == 0
                    ? "Nenhum serviço com a palavra 'Forca' encontrado."
                    : string.Join(Environment.NewLine, lista);
            }
            catch
            {
                TxtExistentes.Text = "Não foi possível consultar os serviços.";
            }
        }

        private void BtnProcurar_Click(object sender, RoutedEventArgs e)
        {
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                fbd.SelectedPath = TxtPasta.Text;
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    TxtPasta.Text = fbd.SelectedPath;
            }
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtPasta.Text) || string.IsNullOrWhiteSpace(TxtNomeServico.Text))
            {
                MessageBox.Show("Preencha a pasta e o nome do serviço.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DiretorioSelecionado = TxtPasta.Text.Trim();
            NomeServico = TxtNomeServico.Text.Trim();
            DialogResult = true;
            Close();
        }

        private void BtnCancelar_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
