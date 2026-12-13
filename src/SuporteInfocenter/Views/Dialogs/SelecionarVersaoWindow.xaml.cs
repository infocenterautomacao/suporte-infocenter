using System.Collections.Generic;
using System.Windows;

namespace SuporteInfocenter.Views.Dialogs
{
    public partial class SelecionarVersaoWindow : Window
    {
        public string VersaoEscolhida { get; private set; }

        public SelecionarVersaoWindow(List<string> versoes, string tipo)
        {
            InitializeComponent();
            Title = "Selecionar Versão - " + tipo;
            TxtTitulo.Text = $"Versões disponíveis para {tipo} (a última é a mais recente):";
            LstVersoes.ItemsSource = versoes;
            if (versoes.Count > 0) LstVersoes.SelectedIndex = versoes.Count - 1;
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            if (LstVersoes.SelectedItem == null) return;
            VersaoEscolhida = LstVersoes.SelectedItem.ToString();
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
