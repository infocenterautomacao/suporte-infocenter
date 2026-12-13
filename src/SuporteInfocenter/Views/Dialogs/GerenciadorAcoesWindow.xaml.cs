using System;
using System.Windows;
using System.Windows.Controls;
using SuporteInfocenter.Models;
using SuporteInfocenter.Services;

namespace SuporteInfocenter.Views.Dialogs
{
    public partial class GerenciadorAcoesWindow : Window
    {
        private readonly ProcessosServicosService _service;
        private readonly Action<string> _log;

        public GerenciadorAcoesWindow(ProcessosServicosService service, Action<string> log)
        {
            InitializeComponent();
            _service = service;
            _log = log;
            Loaded += async (s, e) => await CarregarAsync();
        }

        private async System.Threading.Tasks.Task CarregarAsync()
        {
            BtnAtualizar.IsEnabled = false;
            TxtInfo.Text = "Carregando processos e serviços...";
            try
            {
                var itens = await _service.ListarAsync();
                GridItens.ItemsSource = itens;
                TxtInfo.Text = $"{itens.Count} item(ns) encontrado(s).";
                AtualizarBotoes();
            }
            catch (Exception ex)
            {
                TxtInfo.Text = "Erro: " + ex.Message;
            }
            finally
            {
                BtnAtualizar.IsEnabled = true;
            }
        }

        private void AtualizarBotoes()
        {
            var sel = GridItens.SelectedItem as ItemProcessoServico;
            BtnFinalizar.IsEnabled = sel != null && sel.EhProcesso;
            BtnIniciar.IsEnabled = sel != null && sel.EhServico;
            BtnParar.IsEnabled = sel != null && sel.EhServico;
            BtnReiniciar.IsEnabled = sel != null && sel.EhServico;
        }

        private void GridItens_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AtualizarBotoes();
        }

        private async void BtnAtualizar_Click(object sender, RoutedEventArgs e)
        {
            await CarregarAsync();
        }

        private async void BtnFinalizar_Click(object sender, RoutedEventArgs e)
        {
            var sel = GridItens.SelectedItem as ItemProcessoServico;
            if (sel == null || !sel.EhProcesso) return;

            var conf = MessageBox.Show(
                $"Finalizar o processo '{sel.Nome}' (PID {sel.Pid}, Usuário: {sel.Usuario})?",
                "Confirmar Finalização",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (conf != MessageBoxResult.Yes) return;

            try
            {
                _service.FinalizarProcesso(sel.Pid);
                _log?.Invoke($"Processo {sel.Nome} (PID {sel.Pid}) finalizado.");
                await CarregarAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao finalizar processo: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnIniciar_Click(object sender, RoutedEventArgs e) => await ExecutarServicoAsync("iniciar");
        private async void BtnParar_Click(object sender, RoutedEventArgs e) => await ExecutarServicoAsync("parar");
        private async void BtnReiniciar_Click(object sender, RoutedEventArgs e) => await ExecutarServicoAsync("reiniciar");

        private async System.Threading.Tasks.Task ExecutarServicoAsync(string acao)
        {
            var sel = GridItens.SelectedItem as ItemProcessoServico;
            if (sel == null || !sel.EhServico) return;

            BtnIniciar.IsEnabled = BtnParar.IsEnabled = BtnReiniciar.IsEnabled = BtnAtualizar.IsEnabled = false;
            TxtInfo.Text = $"Executando '{acao}' no serviço {sel.NomeServico}...";
            try
            {
                string msg = await _service.ExecutarAcaoServicoAsync(sel.NomeServico, acao);
                _log?.Invoke(msg);
                TxtInfo.Text = msg;
                await CarregarAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Erro ao {acao} serviço '{sel.NomeServico}':\n{ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                TxtInfo.Text = "Falha na operação.";
                await CarregarAsync();
            }
        }
    }
}
