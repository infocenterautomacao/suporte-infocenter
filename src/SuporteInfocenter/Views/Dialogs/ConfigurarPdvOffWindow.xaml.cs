using System.IO;
using System.Windows;
using System.Windows.Controls;
using SuporteInfocenter.Services;

namespace SuporteInfocenter.Views.Dialogs
{
    public partial class ConfigurarPdvOffWindow : Window
    {
        private readonly RotinasService _rotinasService;
        private bool _usuarioEditouDestino;
        private bool _usuarioEditouExeRemoto;

        public string PastaOrigem { get; private set; }
        public string PastaDestino { get; private set; }
        public string ExeRemoto { get; private set; }
        public bool CriarAtalhos { get; private set; }
        public bool SobrescreverExistentes { get; private set; }

        public ConfigurarPdvOffWindow(RotinasService rotinasService, string pastaUpPadrao)
        {
            _rotinasService = rotinasService;
            InitializeComponent();

            TxtDestino.GotFocus += (s, e) => _usuarioEditouDestino = true;
            TxtExeRemoto.GotFocus += (s, e) => _usuarioEditouExeRemoto = true;

            string origem = string.IsNullOrWhiteSpace(pastaUpPadrao) ? @"C:\UpSystem" : pastaUpPadrao.Trim();
            TxtOrigem.Text = origem;
            TxtDestino.Text = Path.Combine(origem, "PDV_OFF");
            TxtExeRemoto.Text = _rotinasService.DetectarExeRemotoOrigem(origem);
        }

        private void TxtOrigem_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TxtDestino == null || TxtExeRemoto == null || _rotinasService == null) return;
            string origem = TxtOrigem.Text.Trim();
            if (string.IsNullOrEmpty(origem)) return;

            if (!_usuarioEditouDestino)
                TxtDestino.Text = Path.Combine(origem, "PDV_OFF");
            if (!_usuarioEditouExeRemoto)
                TxtExeRemoto.Text = _rotinasService.DetectarExeRemotoOrigem(origem);
        }

        private void BtnProcurarOrigem_Click(object sender, RoutedEventArgs e)
        {
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = TxtOrigem.Text })
            {
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _usuarioEditouDestino = false;
                    _usuarioEditouExeRemoto = false;
                    TxtOrigem.Text = fbd.SelectedPath;
                }
            }
        }

        private void BtnProcurarDestino_Click(object sender, RoutedEventArgs e)
        {
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = TxtDestino.Text })
            {
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _usuarioEditouDestino = true;
                    TxtDestino.Text = fbd.SelectedPath;
                }
            }
        }

        private void BtnConfirmar_Click(object sender, RoutedEventArgs e)
        {
            string origem = TxtOrigem.Text.Trim();
            string destino = TxtDestino.Text.Trim();

            if (string.IsNullOrWhiteSpace(origem) || !Directory.Exists(origem))
            {
                MessageBox.Show("O diretório de origem informado não existe.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(destino))
            {
                MessageBox.Show("Informe o diretório de destino do PDV OFF.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            PastaOrigem = origem;
            PastaDestino = destino;
            ExeRemoto = TxtExeRemoto.Text.Trim();
            CriarAtalhos = ChkCriarAtalhos.IsChecked == true;
            SobrescreverExistentes = ChkSobrescrever.IsChecked == true;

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
