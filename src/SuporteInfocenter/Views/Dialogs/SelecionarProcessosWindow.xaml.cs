using System.Collections.Generic;
using System.Linq;
using System.Windows;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Views.Dialogs
{
    public partial class SelecionarProcessosWindow : Window
    {
        private readonly List<ItemProcessoDetalhado> _itens;
        public List<ItemProcessoDetalhado> ProcessosSelecionados { get; private set; } = new List<ItemProcessoDetalhado>();

        public SelecionarProcessosWindow(List<ItemProcessoDetalhado> processos, string nomeSistema, string pastaAtualizacao)
        {
            InitializeComponent();
            _itens = processos;

            int mesmaPasta = processos.Count(p => p.MesmoDiretorio);
            int outrasPastas = processos.Count - mesmaPasta;

            Title = $"Instâncias em Execução — {nomeSistema}";
            TxtTitulo.Text = $"Processos de {nomeSistema} em execução ({processos.Count})";
            TxtSubtitulo.Text = $"Pasta sendo atualizada: {pastaAtualizacao}\n" +
                                $"Por segurança, somente instâncias desta pasta vêm marcadas por padrão. Desmarque ou marque conforme necessário.";
            TxtResumo.Text = $"{mesmaPasta} nesta pasta • {outrasPastas} em outra(s) pasta(s)";

            GridProcessos.ItemsSource = _itens;
        }

        private void BtnSoEstaPasta_Click(object sender, RoutedEventArgs e)
        {
            foreach (var p in _itens) p.Selecionado = p.MesmoDiretorio;
        }

        private void BtnMarcarTodos_Click(object sender, RoutedEventArgs e)
        {
            foreach (var p in _itens) p.Selecionado = true;
        }

        private void BtnDesmarcarTodos_Click(object sender, RoutedEventArgs e)
        {
            foreach (var p in _itens) p.Selecionado = false;
        }

        private void BtnConfirmar_Click(object sender, RoutedEventArgs e)
        {
            ProcessosSelecionados = _itens.Where(p => p.Selecionado).ToList();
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
