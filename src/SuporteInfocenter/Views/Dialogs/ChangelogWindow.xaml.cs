using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using SuporteInfocenter.Models;
using SuporteInfocenter.Services;

namespace SuporteInfocenter.Views.Dialogs
{
    public partial class ChangelogWindow : Window
    {
        private readonly ChangelogService _changelogService;
        private readonly bool _modoNovidades;
        private List<ChangelogVersao> _todasVersoes = new List<ChangelogVersao>();

        public ChangelogWindow(ChangelogService changelogService, bool modoNovidades = false)
        {
            InitializeComponent();
            _changelogService = changelogService;
            _modoNovidades = modoNovidades;

            if (_modoNovidades)
            {
                Title = $"O que há de novo — v{AppConstants.VersaoAtual}";
                TxtTitulo.Text = $"✨ O que há de novo na versão {AppConstants.VersaoAtual}";
                TxtSubtitulo.Text = "Confira as melhorias incluídas nesta atualização:";
            }

            Loaded += async (s, e) => await CarregarAsync();
        }

        private async Task CarregarAsync()
        {
            BtnAtualizar.IsEnabled = false;
            if (!_modoNovidades)
                TxtSubtitulo.Text = "Buscando README.md no GitHub...";

            try
            {
                var res = await _changelogService.ObterChangelogAsync(priorizarGitHub: true);
                _todasVersoes = res.Item1;
                string fonte = res.Item2;

                if (_todasVersoes.Count == 0)
                {
                    TxtSubtitulo.Text = "Não foi possível carregar o changelog no momento.";
                    ListaVersoes.ItemsSource = null;
                    return;
                }

                if (_modoNovidades)
                {
                    var atual = _todasVersoes.FirstOrDefault(v => v.EhVersaoAtual) ?? _todasVersoes.First();
                    ListaVersoes.ItemsSource = new List<ChangelogVersao> { atual };
                    BtnVerHistoricoCompleto.Visibility = _todasVersoes.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                    TxtSubtitulo.Text = $"Atualizado com sucesso para a versão {atual.Versao} • Fonte: {fonte}";
                }
                else
                {
                    ListaVersoes.ItemsSource = _todasVersoes;
                    BtnVerHistoricoCompleto.Visibility = Visibility.Collapsed;
                    TxtSubtitulo.Text = $"{_todasVersoes.Count} versão(ões) registrada(s) • Fonte: {fonte}";
                }
            }
            catch (Exception ex)
            {
                TxtSubtitulo.Text = "Erro ao buscar changelog: " + ex.Message;
            }
            finally
            {
                BtnAtualizar.IsEnabled = true;
            }
        }

        private async void BtnAtualizar_Click(object sender, RoutedEventArgs e)
        {
            await CarregarAsync();
        }

        private void BtnVerHistoricoCompleto_Click(object sender, RoutedEventArgs e)
        {
            Title = "Changelog — Suporte Infocenter";
            TxtTitulo.Text = "Histórico Completo de Atualizações";
            ListaVersoes.ItemsSource = _todasVersoes;
            BtnVerHistoricoCompleto.Visibility = Visibility.Collapsed;
        }

        private void BtnFechar_Click(object sender, RoutedEventArgs e) => Close();
    }
}
