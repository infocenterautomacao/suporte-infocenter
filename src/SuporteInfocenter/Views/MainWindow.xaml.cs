using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.VisualBasic;
using SuporteInfocenter.Models;
using SuporteInfocenter.Services;
using SuporteInfocenter.Views.Dialogs;

namespace SuporteInfocenter.Views
{
    public partial class MainWindow : Window
    {
        private readonly DownloadService _downloadService;
        private readonly UpdaterService _updaterService;
        private readonly FirebirdService _firebirdService;
        private readonly NetTimeService _netTimeService;
        private readonly UacService _uacService;
        private readonly RotinasService _rotinasService;
        private readonly ProcessosServicosService _processosService;
        private readonly CheckupService _checkupService;
        private readonly ChangelogService _changelogService;

        private readonly ObservableCollection<LogEntry> _logs = new ObservableCollection<LogEntry>();
        private List<SistemaDownload> _downloads = new List<SistemaDownload>();
        private List<ItemCheckup> _ultimoCheckup = new List<ItemCheckup>();
        private CancellationTokenSource _operacaoCts;
        private bool _operacaoAtiva;
        private bool _fbUsuarioEditouDestino;
        private bool _fbUsuarioEditouInstancia;

        public MainWindow()
        {
            _downloadService = new DownloadService();
            _updaterService = new UpdaterService(_downloadService);
            _firebirdService = new FirebirdService(_downloadService);
            _netTimeService = new NetTimeService(_downloadService);
            _uacService = new UacService();
            _rotinasService = new RotinasService(_downloadService);
            _processosService = new ProcessosServicosService();
            _checkupService = new CheckupService(_updaterService, _firebirdService, _netTimeService, _uacService);
            _changelogService = new ChangelogService(_downloadService);

            InitializeComponent();

            LstLog.ItemsSource = _logs;
            TxtVersaoSidebar.Text = "Versão " + AppConstants.VersaoAtual;
            TxtPastaDownloads.Text = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Downloads");

            TxtFbDestino.GotFocus += (s, e) => _fbUsuarioEditouDestino = true;
            TxtFbInstancia.GotFocus += (s, e) => _fbUsuarioEditouInstancia = true;

            Loaded += MainWindow_Loaded;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Log("Suporte Infocenter v" + AppConstants.VersaoAtual + " iniciado.", Colors.SkyBlue);
            AtualizarCardsLocais();
            AtualizarPainelSistema();
            AtualizarPainelFirebird();

            // Carrega checagem de update, downloads e checkup inicial em paralelo sem travar UI
            _ = ChecarAtualizacaoAppAsync();
            _ = CarregarDownloadsAsync();
            await ExecutarCheckupAsync();

            // Se acabou de atualizar (--pos-update ou versão nova em relação à última vista), exibe "O que há de novo"
            bool veioDeUpdate = Environment.GetCommandLineArgs().Any(a => a.Equals("--pos-update", StringComparison.OrdinalIgnoreCase));
            bool versaoNovaDetectada = !string.IsNullOrEmpty(_updaterService.LastSeenVersion) &&
                                       !string.Equals(_updaterService.LastSeenVersion, AppConstants.VersaoAtual, StringComparison.OrdinalIgnoreCase);

            if (veioDeUpdate || versaoNovaDetectada)
            {
                _updaterService.LastSeenVersion = AppConstants.VersaoAtual;
                _updaterService.SalvarConfiguracao();
                var dlgNovidades = new ChangelogWindow(_changelogService, modoNovidades: true) { Owner = this };
                dlgNovidades.ShowDialog();
            }
            else if (string.IsNullOrEmpty(_updaterService.LastSeenVersion))
            {
                _updaterService.LastSeenVersion = AppConstants.VersaoAtual;
                _updaterService.SalvarConfiguracao();
            }
        }

        private void BtnChangelog_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new ChangelogWindow(_changelogService, modoNovidades: false) { Owner = this };
            dlg.ShowDialog();
        }

        // ==================== WINDOW CHROME & NAVEGAÇÃO ====================

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
                AlternarMaximizar();
            else
                DragMove();
        }

        private void BtnMinimizar_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void BtnMaximizar_Click(object sender, RoutedEventArgs e) => AlternarMaximizar();
        private void BtnFechar_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

        private void AlternarMaximizar()
        {
            if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
                BtnMaximizar.Content = "□";
            }
            else
            {
                WindowState = WindowState.Maximized;
                BtnMaximizar.Content = "❐";
            }
        }

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (ViewCheckup == null) return;
            ViewCheckup.Visibility = NavCheckup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewDownloads.Visibility = NavDownloads.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewLocal.Visibility = NavLocal.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewFirebird.Visibility = NavFirebird.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewRotinas.Visibility = NavRotinas.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewAcoes.Visibility = NavAcoes.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        // ==================== LOG & BARRA DE PROGRESSO UNIFICADA ====================

        private void Log(string msg, Color? cor = null)
        {
            Dispatcher.Invoke(() =>
            {
                var brush = new SolidColorBrush(cor ?? Color.FromRgb(226, 232, 240));
                _logs.Add(new LogEntry
                {
                    Hora = DateTime.Now.ToString("HH:mm:ss"),
                    Mensagem = msg,
                    Cor = brush
                });
                if (_logs.Count > 500) _logs.RemoveAt(0);
                if (LstLog.Items.Count > 0)
                    LstLog.ScrollIntoView(LstLog.Items[LstLog.Items.Count - 1]);
                if (!_operacaoAtiva)
                    TxtStatusRodape.Text = msg;
            });
        }

        private IProgress<ProgressoOperacao> CriarProgressoRodape()
        {
            return new Progress<ProgressoOperacao>(p =>
            {
                BarraProgresso.Visibility = Visibility.Visible;
                BarraProgresso.IsIndeterminate = p.Indeterminado;
                if (!p.Indeterminado)
                    BarraProgresso.Value = Math.Max(0, Math.Min(100, p.Percentual));
                TxtStatusRodape.Text = p.FormatarResumo();
            });
        }

        private CancellationToken IniciarOperacao(string titulo, bool cancelavel = true)
        {
            _operacaoAtiva = true;
            _operacaoCts?.Dispose();
            _operacaoCts = new CancellationTokenSource();
            TxtStatusRodape.Text = titulo;
            BarraProgresso.Visibility = Visibility.Visible;
            BarraProgresso.IsIndeterminate = true;
            BtnCancelarOperacao.Visibility = cancelavel ? Visibility.Visible : Visibility.Collapsed;
            return _operacaoCts.Token;
        }

        private void FinalizarOperacao(string textoFinal = "Pronto.")
        {
            _operacaoAtiva = false;
            BtnCancelarOperacao.Visibility = Visibility.Collapsed;
            BarraProgresso.IsIndeterminate = false;
            BarraProgresso.Visibility = Visibility.Collapsed;
            TxtStatusRodape.Text = textoFinal;
        }

        private void BtnCancelarOperacao_Click(object sender, RoutedEventArgs e)
        {
            if (_operacaoCts != null && !_operacaoCts.IsCancellationRequested)
            {
                _operacaoCts.Cancel();
                Log("Cancelamento solicitado pelo usuário...", Colors.Orange);
            }
        }

        private void BtnToggleLog_Click(object sender, RoutedEventArgs e)
        {
            bool abrir = DrawerLog.Visibility != Visibility.Visible;
            DrawerLog.Visibility = abrir ? Visibility.Visible : Visibility.Collapsed;
            BtnToggleLog.Content = abrir ? "Log ▼" : "Log ▲";
        }

        private void BtnLimparLog_Click(object sender, RoutedEventArgs e) => _logs.Clear();

        private void BtnCopiarLog_Click(object sender, RoutedEventArgs e)
        {
            var sb = new StringBuilder();
            foreach (var l in _logs) sb.AppendLine($"[{l.Hora}] {l.Mensagem}");
            Clipboard.SetText(sb.ToString());
            Log("Log copiado para a área de transferência.", Colors.LightGreen);
        }

        // ==================== AUTO-UPDATE DO SUPORTE INFOCENTER ====================

        private async Task ChecarAtualizacaoAppAsync()
        {
            string nova = await _updaterService.ChecarNovaVersaoAppAsync();
            if (!string.IsNullOrEmpty(nova))
            {
                BtnUpdateApp.Style = (Style)FindResource("DangerButton");
                BtnUpdateApp.Content = $"⬆ Atualizar para v{nova}";
                Log($"Nova versão do Suporte Infocenter disponível: {nova}!", Colors.LightGreen);
            }
        }

        private async void BtnUpdateApp_Click(object sender, RoutedEventArgs e)
        {
            if (_operacaoAtiva)
            {
                MessageBox.Show("Aguarde a operação atual terminar.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            BtnUpdateApp.IsEnabled = false;
            BtnUpdateApp.Content = "Verificando...";
            try
            {
                string nova = await _updaterService.ChecarNovaVersaoAppAsync();
                if (string.IsNullOrEmpty(nova))
                {
                    MessageBox.Show($"Você já está utilizando a versão mais recente ({AppConstants.VersaoAtual}).",
                        "Atualizado", MessageBoxButton.OK, MessageBoxImage.Information);
                    BtnUpdateApp.Content = "Suporte: Atualizado";
                    return;
                }

                var conf = MessageBox.Show($"Nova versão {nova} encontrada!\nDeseja baixar e atualizar agora?",
                    "Atualização Disponível", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (conf != MessageBoxResult.Yes)
                {
                    BtnUpdateApp.Content = $"⬆ Atualizar para v{nova}";
                    return;
                }

                var ct = IniciarOperacao($"Baixando Suporte Infocenter v{nova}...");
                await _updaterService.BaixarEAplicarAutoUpdateAsync(CriarProgressoRodape(), ct);
                Application.Current.Shutdown();
            }
            catch (OperationCanceledException)
            {
                Log("Atualização do aplicativo cancelada.", Colors.Orange);
                FinalizarOperacao("Atualização cancelada.");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Falha ao atualizar: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Warning);
                FinalizarOperacao("Erro na atualização.");
            }
            finally
            {
                BtnUpdateApp.IsEnabled = true;
            }
        }

        // ==================== 1. CHECKUP ====================

        private async void BtnExecutarCheckup_Click(object sender, RoutedEventArgs e)
        {
            await ExecutarCheckupAsync();
        }

        private async Task ExecutarCheckupAsync()
        {
            if (_operacaoAtiva) return;
            BtnExecutarCheckup.IsEnabled = false;
            var ct = IniciarOperacao("Executando checkup do ambiente...", cancelavel: false);
            try
            {
                _ultimoCheckup = await _checkupService.ExecutarVarreduraAsync(CriarProgressoRodape(), ct);
                ListaCheckup.ItemsSource = _ultimoCheckup;
                TxtCountOk.Text = _ultimoCheckup.Count(i => i.Status == StatusCheckup.Ok).ToString();
                TxtCountAtencao.Text = _ultimoCheckup.Count(i => i.Status == StatusCheckup.Atencao).ToString();
                TxtCountErro.Text = _ultimoCheckup.Count(i => i.Status == StatusCheckup.Erro).ToString();
                BtnCopiarRelatorio.IsEnabled = _ultimoCheckup.Count > 0;
                Log($"Checkup concluído: {TxtCountOk.Text} OK, {TxtCountAtencao.Text} atenção, {TxtCountErro.Text} erro(s).", Colors.LightGreen);
                FinalizarOperacao("Checkup concluído.");
            }
            catch (Exception ex)
            {
                Log("Erro no checkup: " + ex.Message, Colors.OrangeRed);
                FinalizarOperacao("Erro no checkup.");
            }
            finally
            {
                BtnExecutarCheckup.IsEnabled = true;
            }
        }

        private void BtnCopiarRelatorio_Click(object sender, RoutedEventArgs e)
        {
            if (_ultimoCheckup.Count == 0) return;
            Clipboard.SetText(_checkupService.GerarRelatorioTexto(_ultimoCheckup));
            Log("Relatório do checkup copiado para a área de transferência.", Colors.LightGreen);
            MessageBox.Show("Relatório copiado! Já pode colar no chamado ou WhatsApp.", "Copiado", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void BtnAcaoCheckup_Click(object sender, RoutedEventArgs e)
        {
            string acao = (sender as Button)?.Tag?.ToString();
            if (string.IsNullOrEmpty(acao)) return;

            if (acao == "DESABILITAR_UAC")
            {
                DesabilitarOuReabilitarUac(forcarDesabilitar: true);
                await ExecutarCheckupAsync();
            }
            else if (acao == "INSTALAR_NETTIME")
            {
                await ExecutarInstalacaoNetTimeAsync();
                await ExecutarCheckupAsync();
            }
            else if (acao == "INICIAR_NETTIME")
            {
                await _netTimeService.ReiniciarOuIniciarServicoAsync(m => Log(m, Colors.SkyBlue));
                AtualizarPainelSistema();
                await ExecutarCheckupAsync();
            }
            else if (acao == "APLICAR_PERMISSOES")
            {
                await ExecutarRotinaPermissoesAsync();
                await ExecutarCheckupAsync();
            }
            else if (acao == "ABRIR_FIREBIRD")
            {
                NavFirebird.IsChecked = true;
            }
            else if (acao == "INICIAR_MASTERREMOTE")
            {
                await IniciarServicosMasterRemoteAsync();
                await ExecutarCheckupAsync();
            }
            else if (acao == "INSTALAR_MASTERREMOTE")
            {
                await BaixarEAbrirMasterRemoteAsync();
                await ExecutarCheckupAsync();
            }
        }

        private async Task IniciarServicosMasterRemoteAsync()
        {
            if (_operacaoAtiva) return;
            var ct = IniciarOperacao("Iniciando serviços Master Remote...", cancelavel: false);
            try
            {
                string[] nomes = { "MasterNGRemote", "MasterRemoteWService" };
                foreach (string srv in nomes)
                {
                    try
                    {
                        string msg = await _processosService.ExecutarAcaoServicoAsync(srv, "iniciar");
                        Log(msg, Colors.LightGreen);
                    }
                    catch (Exception ex)
                    {
                        Log($"Aviso ao iniciar {srv}: {ex.Message}", Colors.Orange);
                    }
                }
                FinalizarOperacao("Serviços Master Remote verificados.");
            }
            catch (Exception ex)
            {
                Log("Erro ao iniciar Master Remote: " + ex.Message, Colors.OrangeRed);
                FinalizarOperacao("Erro.");
            }
        }

        private async Task BaixarEAbrirMasterRemoteAsync()
        {
            if (_operacaoAtiva) return;
            string pasta = TxtPastaDownloads.Text.Trim();
            if (string.IsNullOrWhiteSpace(pasta))
                pasta = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Downloads");
            if (!Directory.Exists(pasta)) Directory.CreateDirectory(pasta);

            string destino = Path.Combine(pasta, "Instalador Suporte Infocenter.exe");
            var ct = IniciarOperacao("Baixando Instalador Suporte Infocenter (bit.ly/inforemoto)...");
            try
            {
                Log("Baixando Suporte Acesso Remoto Infocenter (bit.ly/inforemoto)...", Colors.SkyBlue);
                await _downloadService.BaixarArquivoAsync(
                    AppConstants.UrlInfoRemoto,
                    destino,
                    "Suporte Acesso Remoto Infocenter",
                    CriarProgressoRodape(),
                    ct);

                Log($"Instalador salvo em: {destino}", Colors.LightGreen);
                FinalizarOperacao("Instalador baixado! Abrindo...");

                Process.Start(new ProcessStartInfo
                {
                    FileName = destino,
                    WorkingDirectory = pasta,
                    UseShellExecute = true
                });
                MessageBox.Show(
                    "O instalador do Suporte Remoto Infocenter foi baixado e aberto.\n\nConclua a instalação e clique em 'Executar Varredura' no Checkup para validar os serviços.",
                    "Suporte Acesso Remoto",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (OperationCanceledException)
            {
                Log("Download do Suporte Remoto cancelado.", Colors.Orange);
                FinalizarOperacao("Cancelado.");
            }
            catch (Exception ex)
            {
                Log("Erro ao baixar Suporte Remoto: " + ex.Message, Colors.OrangeRed);
                MessageBox.Show("Erro ao baixar o instalador:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                FinalizarOperacao("Erro.");
            }
        }

        // ==================== 2. DOWNLOADS ====================

        private async Task CarregarDownloadsAsync()
        {
            BtnRecarregarDownloads.IsEnabled = false;
            try
            {
                _downloads = await _downloadService.BuscarVersoesDisponiveisAsync(m => Log(m, Colors.Orange));
                ListaDownloads.ItemsSource = _downloads;
                Log($"Lista de downloads carregada ({_downloads.Count} itens).", Colors.LightGreen);
            }
            catch (Exception ex)
            {
                Log("Erro ao carregar downloads: " + ex.Message, Colors.OrangeRed);
            }
            finally
            {
                BtnRecarregarDownloads.IsEnabled = true;
            }
        }

        private async void BtnRecarregarDownloads_Click(object sender, RoutedEventArgs e) => await CarregarDownloadsAsync();

        private void BtnProcurarDownloads_Click(object sender, RoutedEventArgs e)
        {
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                fbd.SelectedPath = TxtPastaDownloads.Text;
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    TxtPastaDownloads.Text = fbd.SelectedPath;
            }
        }

        private void BtnAbrirPastaDownloads_Click(object sender, RoutedEventArgs e)
        {
            string pasta = TxtPastaDownloads.Text;
            if (!Directory.Exists(pasta)) Directory.CreateDirectory(pasta);
            Process.Start("explorer.exe", pasta);
        }

        private async void BtnBaixarSelecionados_Click(object sender, RoutedEventArgs e)
        {
            if (_operacaoAtiva)
            {
                MessageBox.Show("Já existe uma operação em andamento.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var selecionados = _downloads.Where(d => d.Selecionado).ToList();
            if (selecionados.Count == 0)
            {
                MessageBox.Show("Marque pelo menos um item para baixar.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string pasta = TxtPastaDownloads.Text.Trim();
            if (!Directory.Exists(pasta)) Directory.CreateDirectory(pasta);

            BtnBaixarSelecionados.IsEnabled = false;
            var ct = IniciarOperacao("Preparando downloads...");
            var prog = CriarProgressoRodape();
            int sucesso = 0;

            try
            {
                for (int i = 0; i < selecionados.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var item = selecionados[i];
                    item.StatusItem = "Baixando...";
                    string destino = Path.Combine(pasta, item.ArquivoNome);
                    Log($"[{i + 1}/{selecionados.Count}] Baixando {item.Nome} ({item.ArquivoNome})...", Colors.SkyBlue);

                    try
                    {
                        await _downloadService.BaixarArquivoAsync(
                            item.UrlDownload,
                            destino,
                            $"[{i + 1}/{selecionados.Count}] {item.Nome}",
                            prog,
                            ct);
                        item.StatusItem = "✓ Concluído";
                        sucesso++;
                        Log($"OK — {item.Nome} salvo em {destino}", Colors.LightGreen);
                    }
                    catch (OperationCanceledException)
                    {
                        item.StatusItem = "Cancelado";
                        throw;
                    }
                    catch (Exception ex)
                    {
                        item.StatusItem = "Erro";
                        Log($"ERRO ao baixar {item.Nome}: {ex.Message}", Colors.OrangeRed);
                    }
                }
                FinalizarOperacao($"Downloads concluídos ({sucesso}/{selecionados.Count}).");
            }
            catch (OperationCanceledException)
            {
                Log("Downloads cancelados pelo usuário.", Colors.Orange);
                FinalizarOperacao("Download cancelado.");
            }
            finally
            {
                BtnBaixarSelecionados.IsEnabled = true;
            }
        }

        // ==================== 3. ATUALIZADOR LOCAL ====================

        private void AtualizarCardsLocais()
        {
            TxtUpPasta.Text = "Pasta: " + _updaterService.PathUp;
            TxtForcaPasta.Text = "Pasta: " + _updaterService.PathForca;
            TxtUpVersao.Text = "Versão local: " + _updaterService.ObterTextoVersaoLocal("UpSystem");
            TxtForcaVersao.Text = "Versão local: " + _updaterService.ObterTextoVersaoLocal("ServidorForcaVendas");
        }

        private void BtnPastaUp_Click(object sender, RoutedEventArgs e)
        {
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = _updaterService.PathUp })
            {
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _updaterService.PathUp = fbd.SelectedPath;
                    _updaterService.SalvarConfiguracao();
                    AtualizarCardsLocais();
                }
            }
        }

        private void BtnPastaForca_Click(object sender, RoutedEventArgs e)
        {
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = _updaterService.PathForca })
            {
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _updaterService.PathForca = fbd.SelectedPath;
                    _updaterService.SalvarConfiguracao();
                    AtualizarCardsLocais();
                }
            }
        }

        private async void BtnAtualizarUp_Click(object sender, RoutedEventArgs e) => await ExecutarAtualizacaoLocalAsync("UpSystem");
        private async void BtnAtualizarForca_Click(object sender, RoutedEventArgs e) => await ExecutarAtualizacaoLocalAsync("ServidorForcaVendas");

        private async Task ExecutarAtualizacaoLocalAsync(string tipo)
        {
            if (_operacaoAtiva)
            {
                MessageBox.Show("Aguarde a operação atual terminar.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool isUp = tipo == "UpSystem";
            var btn = isUp ? BtnAtualizarUp : BtnAtualizarForca;
            var txtStatus = isUp ? TxtUpStatus : TxtForcaStatus;

            if (!_updaterService.TryDetectLocalVersion(tipo, out string major, out string minor, out string startPatch))
            {
                string prompt = isUp
                    ? "Digite a versão atual no formato Major-Minor-Patch (ex: 1-13-3):"
                    : "Digite a versão atual no formato Major-Patch (ex: 2-16):";
                string input = Interaction.InputBox(prompt, "Versão local não detectada");
                if (string.IsNullOrWhiteSpace(input)) return;

                var parts = input.Trim().Split('-');
                if (isUp && parts.Length == 3) { major = parts[0]; minor = parts[1]; startPatch = parts[2]; }
                else if (!isUp && parts.Length == 2) { major = parts[0]; minor = ""; startPatch = parts[1]; }
                else
                {
                    MessageBox.Show("Formato de versão inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            if (!int.TryParse(startPatch, out int patchNum))
            {
                MessageBox.Show("Patch inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            btn.IsEnabled = false;
            txtStatus.Text = "Buscando atualizações...";
            var ct = IniciarOperacao($"Buscando atualizações para {tipo}...");

            try
            {
                Log($"[{tipo}] Buscando novas versões a partir do patch {patchNum}...", Colors.SkyBlue);
                var disponiveis = await _updaterService.BuscarVersoesAtualizacaoAsync(tipo, major, minor, patchNum, 30);

                if (disponiveis.Count == 0)
                {
                    txtStatus.Text = "✓ Sistema já está atualizado!";
                    Log($"[{tipo}] Nenhuma atualização mais recente encontrada.", Colors.LightGreen);
                    FinalizarOperacao("Sistema atualizado.");
                    MessageBox.Show($"O {tipo} já está na versão mais recente!", "Tudo atualizado", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                string escolha = disponiveis.Last();
                if (disponiveis.Count > 1)
                {
                    var dlg = new SelecionarVersaoWindow(disponiveis, tipo) { Owner = this };
                    if (dlg.ShowDialog() != true)
                    {
                        txtStatus.Text = "Cancelado.";
                        FinalizarOperacao("Download cancelado.");
                        return;
                    }
                    escolha = dlg.VersaoEscolhida;
                }
                else
                {
                    var conf = MessageBox.Show($"Nova versão disponível: {escolha}\n\nDeseja baixar agora?",
                        "Atualização disponível", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (conf != MessageBoxResult.Yes)
                    {
                        txtStatus.Text = "Cancelado.";
                        FinalizarOperacao("Download cancelado.");
                        return;
                    }
                }

                string targetDir = isUp ? _updaterService.PathUp : _updaterService.PathForca;
                if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

                string nomeArq = isUp ? $"UpSystem v{escolha}.rar" : $"ServidorForcaVendas v{escolha}.rar";
                string destino = Path.Combine(targetDir, nomeArq);
                string url = (isUp ? AppConstants.UrlBaseUp : AppConstants.UrlBaseForca) + escolha + ".rar";

                txtStatus.Text = $"Baixando {escolha}...";
                await _downloadService.BaixarArquivoAsync(url, destino, nomeArq, CriarProgressoRodape(), ct);

                txtStatus.Text = $"✓ {escolha} baixado!";
                Log($"[{tipo}] Download concluído: {destino}", Colors.LightGreen);
                FinalizarOperacao($"{nomeArq} baixado!");

                var extrair = MessageBox.Show(
                    $"Download concluído em:\n{destino}\n\nDeseja extrair e aplicar a atualização automaticamente agora?",
                    "Extrair Atualização", MessageBoxButton.YesNo, MessageBoxImage.Question);

                if (extrair == MessageBoxResult.Yes)
                {
                    // 1. Para o Força de Vendas: parar serviços PRIMEIRO (evita NSSM reiniciar o exe se matar o processo antes)
                    var nomesServicosParados = new List<string>();
                    if (!isUp)
                    {
                        var ativos = _updaterService.ObterServicosForcaAtivos();
                        if (ativos.Count > 0)
                        {
                            var dlgSrv = new SelecionarServicosWindow(ativos) { Owner = this };
                            if (dlgSrv.ShowDialog() != true)
                            {
                                Log($"[{tipo}] Extração cancelada pelo usuário na seleção de serviços.", Colors.Orange);
                                return;
                            }
                            foreach (var srv in dlgSrv.ServicosSelecionados)
                            {
                                try
                                {
                                    Log($"Parando serviço {srv.ServiceName}...", Colors.SkyBlue);
                                    await _processosService.ExecutarAcaoServicoAsync(srv.ServiceName, "parar");
                                    nomesServicosParados.Add(srv.ServiceName);
                                    Log($"Serviço {srv.ServiceName} parado com sucesso.", Colors.SkyBlue);
                                }
                                catch (Exception exSrv)
                                {
                                    Log($"Erro ao parar serviço {srv.ServiceName}: {exSrv.Message}", Colors.Orange);
                                }
                            }
                        }
                    }

                    // 2. Listar instâncias de processos ainda em execução (com usuário e diretório) para não fechar outras pastas
                    string procName = isUp ? "UpSystem" : "ServidorForcaVendas";
                    var procsDetalhados = _processosService.ListarProcessosComDetalhes(procName, targetDir);
                    if (procsDetalhados.Count > 0)
                    {
                        var dlgProcs = new SelecionarProcessosWindow(procsDetalhados, tipo, targetDir) { Owner = this };
                        if (dlgProcs.ShowDialog() != true)
                        {
                            Log($"[{tipo}] Extração cancelada pelo usuário na seleção de processos.", Colors.Orange);
                            return;
                        }

                        foreach (var pSel in dlgProcs.ProcessosSelecionados)
                        {
                            try
                            {
                                _processosService.FinalizarProcesso(pSel.Pid);
                                Log($"[{tipo}] Processo {pSel.Nome} (PID {pSel.Pid}, Usuário: {pSel.Usuario}) finalizado.", Colors.SkyBlue);
                            }
                            catch (Exception exKill)
                            {
                                Log($"[{tipo}] Aviso ao finalizar PID {pSel.Pid}: {exKill.Message}", Colors.Orange);
                            }
                        }
                    }

                    if (_updaterService.ExtrairRar(destino, targetDir, m => Log(m, Colors.SkyBlue), out string erroExt))
                    {
                        AtualizarCardsLocais();

                        if (!isUp && nomesServicosParados.Count > 0)
                        {
                            string listaNomes = string.Join("\n", nomesServicosParados.Select(n => "• " + n));
                            var reinSrv = MessageBox.Show(
                                $"Atualização extraída e aplicada com sucesso!\n\nDeseja iniciar novamente o(s) serviço(s) abaixo agora?\n\n{listaNomes}",
                                "Iniciar Serviço Novamente", MessageBoxButton.YesNo, MessageBoxImage.Question);
                            if (reinSrv == MessageBoxResult.Yes)
                            {
                                var iniciados = new List<string>();
                                var falhas = new List<string>();
                                foreach (string nomeSrv in nomesServicosParados)
                                {
                                    try
                                    {
                                        string msg = await _processosService.ExecutarAcaoServicoAsync(nomeSrv, "iniciar");
                                        Log(msg, Colors.LightGreen);
                                        iniciados.Add(nomeSrv);
                                    }
                                    catch (Exception exStart)
                                    {
                                        Log($"Erro ao iniciar serviço {nomeSrv}: {exStart.Message}", Colors.OrangeRed);
                                        falhas.Add($"{nomeSrv}: {exStart.Message}");
                                    }
                                }

                                if (falhas.Count == 0)
                                    MessageBox.Show($"Serviço(s) iniciado(s) com sucesso!\n\n{string.Join("\n", iniciados.Select(n => "• " + n))}",
                                        "Serviço Iniciado", MessageBoxButton.OK, MessageBoxImage.Information);
                                else
                                    MessageBox.Show($"Alguns serviços não puderam ser iniciados:\n\n{string.Join("\n", falhas)}",
                                        "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                            }
                        }
                        else
                        {
                            string exeAlvo = Path.Combine(targetDir, isUp ? "UpSystem.exe" : "ServidorForcaVendas.exe");
                            if (!isUp && !File.Exists(exeAlvo))
                            {
                                exeAlvo = Directory.GetFiles(targetDir, "ServidorForcaVendas*.exe")
                                    .OrderByDescending(f => new FileInfo(f).LastWriteTime)
                                    .FirstOrDefault() ?? exeAlvo;
                            }

                            string nomeAmigavel = isUp ? "UpSystem" : "Servidor Força de Vendas";
                            var abrir = MessageBox.Show(
                                $"Atualização extraída e aplicada com sucesso!\n\nDeseja abrir o {nomeAmigavel} agora?",
                                "Atualização Concluída", MessageBoxButton.YesNo, MessageBoxImage.Question);

                            if (abrir == MessageBoxResult.Yes)
                            {
                                if (File.Exists(exeAlvo))
                                {
                                    Process.Start(new ProcessStartInfo
                                    {
                                        FileName = exeAlvo,
                                        WorkingDirectory = targetDir,
                                        UseShellExecute = true
                                    });
                                    Log($"[{tipo}] Sistema iniciado: {exeAlvo}", Colors.LightGreen);
                                }
                                else
                                {
                                    MessageBox.Show($"Executável não encontrado em:\n{exeAlvo}", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                                }
                            }
                        }
                    }
                    else
                    {
                        MessageBox.Show(erroExt, "Erro na Extração", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                txtStatus.Text = "Download cancelado.";
                Log($"[{tipo}] Download cancelado pelo usuário.", Colors.Orange);
                FinalizarOperacao("Cancelado.");
            }
            catch (Exception ex)
            {
                txtStatus.Text = "Erro na atualização.";
                Log($"[{tipo}] ERRO: {ex.Message}", Colors.OrangeRed);
                MessageBox.Show("Erro: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                FinalizarOperacao("Erro.");
            }
            finally
            {
                btn.IsEnabled = true;
            }
        }

        // ==================== 4. FIREBIRD ====================

        private void AtualizarPainelFirebird()
        {
            var instancias = _firebirdService.DetectarInstancias();
            if (instancias.Count == 0)
            {
                TxtFirebirdExistentes.Text = "Nenhuma instância Firebird detectada neste computador.";
            }
            else
            {
                TxtFirebirdExistentes.Text = string.Join(Environment.NewLine, instancias.Select(i => "• " + i.Resumo));
            }

            var pastas = _firebirdService.DetectarPastasFirebird();
            CmbFbOrigem.ItemsSource = pastas;
            if (pastas.Count > 0 && string.IsNullOrWhiteSpace(CmbFbOrigem.Text))
                CmbFbOrigem.SelectedIndex = 0;

            ValidarPortaFirebirdVisual();
        }

        private void BtnRecarregarFirebird_Click(object sender, RoutedEventArgs e) => AtualizarPainelFirebird();

        private void RbFbModo_Changed(object sender, RoutedEventArgs e)
        {
            if (PnlFbOrigemIsolado == null) return;
            bool isolado = RbFbIsolado.IsChecked == true;
            PnlFbOrigemIsolado.Visibility = isolado ? Visibility.Visible : Visibility.Collapsed;
            PnlFbOrigemDuplicar.Visibility = isolado ? Visibility.Collapsed : Visibility.Visible;
        }

        private void TxtFbPorta_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TxtFbDestino == null || TxtFbInstancia == null) return;
            string pTxt = TxtFbPorta.Text.Trim();
            if (int.TryParse(pTxt, out int porta) && porta >= 1024 && porta <= 65535)
            {
                if (!_fbUsuarioEditouInstancia)
                    TxtFbInstancia.Text = $"Firebird_5_0_{porta}";
                if (!_fbUsuarioEditouDestino)
                    TxtFbDestino.Text = $@"C:\Program Files\Firebird\Firebird_5_0_{porta}";
            }
            ValidarPortaFirebirdVisual();
        }

        private void ValidarPortaFirebirdVisual()
        {
            if (TxtFbPortaAviso == null || _firebirdService == null) return;
            if (int.TryParse(TxtFbPorta.Text.Trim(), out int porta))
            {
                bool emUso = _firebirdService.PortaEstaEmUso(porta);
                TxtFbPortaAviso.Visibility = emUso ? Visibility.Visible : Visibility.Collapsed;
                TxtFbPortaAviso.Text = emUso ? $"⚠ Porta {porta} já está em uso!" : "";
            }
            else
            {
                TxtFbPortaAviso.Visibility = Visibility.Visible;
                TxtFbPortaAviso.Text = "Informe um número de porta.";
            }
        }

        private void BtnSugerirPorta_Click(object sender, RoutedEventArgs e)
        {
            _fbUsuarioEditouDestino = false;
            _fbUsuarioEditouInstancia = false;
            int livre = _firebirdService.SugerirProximaPortaLivre(3051);
            TxtFbPorta.Text = livre.ToString();
        }

        private void BtnEscolherFbZip_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Pacote Firebird (*.zip)|*.zip|Todos os arquivos (*.*)|*.*",
                Title = "Selecionar Firebird_5_0.zip"
            };
            if (dlg.ShowDialog() == true) TxtFbZipLocal.Text = dlg.FileName;
        }

        private void BtnEscolherFbPastaOrigemIsolado_Click(object sender, RoutedEventArgs e)
        {
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    TxtFbZipLocal.Text = fbd.SelectedPath;
            }
        }

        private void BtnProcurarFbOrigem_Click(object sender, RoutedEventArgs e)
        {
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    CmbFbOrigem.Text = fbd.SelectedPath;
            }
        }

        private void BtnProcurarFbDestino_Click(object sender, RoutedEventArgs e)
        {
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = TxtFbDestino.Text })
            {
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _fbUsuarioEditouDestino = true;
                    TxtFbDestino.Text = fbd.SelectedPath;
                }
            }
        }

        private async void BtnExecutarFirebird_Click(object sender, RoutedEventArgs e)
        {
            if (_operacaoAtiva)
            {
                MessageBox.Show("Aguarde a operação atual terminar.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!int.TryParse(TxtFbPorta.Text.Trim(), out int porta) || porta < 1024 || porta > 65535)
            {
                MessageBox.Show("Informe uma porta válida (ex: 3050, 3051, 3052).", "Porta Inválida", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_firebirdService.PortaEstaEmUso(porta))
            {
                var cont = MessageBox.Show(
                    $"Atenção: a porta {porta} parece já estar em uso neste computador.\nDeseja continuar mesmo assim?",
                    "Porta em Uso", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (cont != MessageBoxResult.Yes) return;
            }

            bool modoIsolado = RbFbIsolado.IsChecked == true;
            string origem = modoIsolado ? TxtFbZipLocal.Text.Trim() : CmbFbOrigem.Text.Trim();
            string destino = TxtFbDestino.Text.Trim();
            string instancia = TxtFbInstancia.Text.Trim();

            var conf = MessageBox.Show(
                $"Confirmar configuração do Firebird?\n\n" +
                $"• Modo: {(modoIsolado ? "Instalar Firebird 5.0 Isolado" : "Duplicar Instância Existente")}\n" +
                $"• Porta: {porta}\n" +
                $"• Instância: {instancia}\n" +
                $"• Destino: {destino}\n" +
                $"• DataTypeCompatibility=3.0: {(ChkFbCompat30.IsChecked == true ? "Sim" : "Não")}\n" +
                $"• Liberar Firewall: {(ChkFbFirewall.IsChecked == true ? "Sim" : "Não")}",
                "Confirmar Operação Firebird", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (conf != MessageBoxResult.Yes) return;

            BtnExecutarFirebird.IsEnabled = false;
            var ct = IniciarOperacao($"Configurando Firebird na porta {porta}...");

            try
            {
                await _firebirdService.InstalarOuDuplicarAsync(
                    modoIsolado,
                    origem,
                    destino,
                    porta,
                    instancia,
                    ChkFbCompat30.IsChecked == true,
                    ChkFbFirewall.IsChecked == true,
                    m => Log(m, Colors.SkyBlue),
                    CriarProgressoRodape(),
                    ct);

                FinalizarOperacao($"Firebird pronto na porta {porta}!");
                AtualizarPainelFirebird();
                MessageBox.Show($"Instância '{instancia}' configurada e iniciada com sucesso na porta {porta}!",
                    "Firebird Configurado", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (OperationCanceledException)
            {
                Log("Operação Firebird cancelada.", Colors.Orange);
                FinalizarOperacao("Cancelado.");
            }
            catch (Exception ex)
            {
                Log("ERRO Firebird: " + ex.Message, Colors.OrangeRed);
                MessageBox.Show("Erro ao configurar Firebird:\n\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                FinalizarOperacao("Erro no Firebird.");
            }
            finally
            {
                BtnExecutarFirebird.IsEnabled = true;
            }
        }

        // ==================== 5. ROTINAS & SISTEMA (NETTIME, UAC, ERP) ====================

        private void AtualizarPainelSistema()
        {
            var nt = _netTimeService.ObterStatus();
            TxtNetTimeStatus.Text = nt.StatusTexto;
            TxtNetTimeStatus.Foreground = nt.ServicoRodando
                ? (Brush)FindResource("SuccessGreenBrush")
                : (nt.Instalado ? (Brush)FindResource("WarningOrangeBrush") : (Brush)FindResource("TextSecondaryBrush"));
            BtnNetTimeInstalar.Content = nt.Instalado ? "↻ Reinstalar" : "⬇ Instalar";
            BtnNetTimeRemover.IsEnabled = nt.Instalado;
            BtnNetTimeSync.IsEnabled = nt.ServicoExiste;

            var uac = _uacService.ObterStatus();
            TxtUacStatus.Text = uac.Descricao;
            TxtUacStatus.Foreground = uac.Ativado
                ? (Brush)FindResource("WarningOrangeBrush")
                : (Brush)FindResource("SuccessGreenBrush");
            BtnUacToggle.Content = uac.Ativado ? "Desabilitar UAC" : "Reativar UAC (Padrão)";
            BtnUacToggle.Style = (Style)FindResource(uac.Ativado ? "WarningButton" : "SecondaryButton");

            AtualizarStatusPdvOff();
        }

        private void AtualizarStatusPdvOff()
        {
            if (TxtPdvOffStatus == null) return;
            string pastaPdv = Path.Combine(_updaterService.PathUp, "PDV_OFF");
            bool existePdv = Directory.Exists(pastaPdv) && File.Exists(Path.Combine(pastaPdv, "Conf.INI"));
            bool existeBase = File.Exists(Path.Combine(_updaterService.PathUp, "Dados", "DADOS.FDB"));

            if (existePdv)
            {
                TxtPdvOffStatus.Text = $"PDV_OFF detectado em {pastaPdv} • Base DADOS.FDB: {(existeBase ? "Encontrada" : "Ausente em Dados\\")}.";
            }
            else
            {
                TxtPdvOffStatus.Text = $"PDV_OFF não configurado em {pastaPdv}. Copia UpSystem.exe, DLLs, imagens e gera Conf.INI / ConfigArquivos.ini locais.";
            }
        }

        private void BtnAtualizarSistema_Click(object sender, RoutedEventArgs e) => AtualizarPainelSistema();

        private async void BtnNetTimeInstalar_Click(object sender, RoutedEventArgs e) => await ExecutarInstalacaoNetTimeAsync();

        private async Task ExecutarInstalacaoNetTimeAsync()
        {
            if (_operacaoAtiva) return;
            BtnNetTimeInstalar.IsEnabled = BtnNetTimeRemover.IsEnabled = BtnNetTimeSync.IsEnabled = false;
            var ct = IniciarOperacao("Instalando NetTime...");
            try
            {
                await _netTimeService.InstalarAsync(
                    ChkNetTimeNtpBr.IsChecked == true,
                    m => Log(m, Colors.SkyBlue),
                    CriarProgressoRodape(),
                    ct);
                FinalizarOperacao("NetTime instalado com sucesso!");
                MessageBox.Show("NetTime instalado e configurado com sucesso!", "NetTime", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (OperationCanceledException)
            {
                Log("Instalação do NetTime cancelada.", Colors.Orange);
                FinalizarOperacao("Cancelado.");
            }
            catch (Exception ex)
            {
                Log("Erro ao instalar NetTime: " + ex.Message, Colors.OrangeRed);
                MessageBox.Show("Erro ao instalar NetTime:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                FinalizarOperacao("Erro no NetTime.");
            }
            finally
            {
                BtnNetTimeInstalar.IsEnabled = true;
                AtualizarPainelSistema();
            }
        }

        private async void BtnNetTimeRemover_Click(object sender, RoutedEventArgs e)
        {
            if (_operacaoAtiva) return;
            var conf = MessageBox.Show("Deseja realmente remover o NetTime por completo?",
                "Confirmar Remoção", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (conf != MessageBoxResult.Yes) return;

            BtnNetTimeInstalar.IsEnabled = BtnNetTimeRemover.IsEnabled = BtnNetTimeSync.IsEnabled = false;
            var ct = IniciarOperacao("Removendo NetTime...", cancelavel: false);
            try
            {
                await _netTimeService.RemoverAsync(m => Log(m, Colors.SkyBlue), CriarProgressoRodape(), ct);
                FinalizarOperacao("NetTime removido!");
                MessageBox.Show("NetTime removido com sucesso!", "NetTime", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log("Erro ao remover NetTime: " + ex.Message, Colors.OrangeRed);
                MessageBox.Show("Erro ao remover NetTime:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                FinalizarOperacao("Erro.");
            }
            finally
            {
                BtnNetTimeInstalar.IsEnabled = true;
                AtualizarPainelSistema();
            }
        }

        private async void BtnNetTimeSync_Click(object sender, RoutedEventArgs e)
        {
            if (ChkNetTimeNtpBr.IsChecked == true)
                _netTimeService.ConfigurarServidoresNtpBrasil(m => Log(m, Colors.SkyBlue));
            await _netTimeService.ReiniciarOuIniciarServicoAsync(m => Log(m, Colors.LightGreen));
            AtualizarPainelSistema();
        }

        private void BtnUacToggle_Click(object sender, RoutedEventArgs e) => DesabilitarOuReabilitarUac(forcarDesabilitar: false);

        private void DesabilitarOuReabilitarUac(bool forcarDesabilitar)
        {
            var st = _uacService.ObterStatus();
            bool desabilitar = forcarDesabilitar || st.Ativado;

            string acao = desabilitar ? "DESABILITAR" : "REATIVAR";
            var conf = MessageBox.Show(
                $"Deseja {acao} o Controle de Conta de Usuário (UAC) no Registro do Windows?\n\nSerá necessário reiniciar o computador para aplicar completamente.",
                "Controle de UAC", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (conf != MessageBoxResult.Yes) return;

            try
            {
                if (desabilitar) _uacService.DesabilitarUac(m => Log(m, Colors.LightGreen));
                else _uacService.ReabilitarUac(m => Log(m, Colors.SkyBlue));

                AtualizarPainelSistema();

                var rein = MessageBox.Show(
                    "Alteração de UAC gravada com sucesso!\n\nDeseja reiniciar o computador agora para efetivar?",
                    "Reiniciar Windows", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (rein == MessageBoxResult.Yes)
                    _uacService.ReiniciarComputador();
            }
            catch (Exception ex)
            {
                Log("Erro ao alterar UAC: " + ex.Message, Colors.OrangeRed);
                MessageBox.Show("Erro ao alterar UAC:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnReiniciarPc_Click(object sender, RoutedEventArgs e)
        {
            var conf = MessageBox.Show("Tem certeza que deseja reiniciar este computador agora?",
                "Reiniciar Computador", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (conf == MessageBoxResult.Yes)
                _uacService.ReiniciarComputador();
        }

        private async void BtnRotinaPermissoes_Click(object sender, RoutedEventArgs e) => await ExecutarRotinaPermissoesAsync();

        private async Task ExecutarRotinaPermissoesAsync()
        {
            if (_operacaoAtiva) return;
            BtnRotinaPermissoes.IsEnabled = false;
            var ct = IniciarOperacao("Aplicando permissões, portas e compartilhamento...", cancelavel: false);
            try
            {
                await _rotinasService.AplicarPermissoesPortasCompartilhamentoAsync(
                    _updaterService.PathUp,
                    m => Log(m, Colors.SkyBlue),
                    CriarProgressoRodape(),
                    ct);
                FinalizarOperacao("Permissões, portas e Defender aplicados!");
                MessageBox.Show("Rotina de Permissões, Portas, Compartilhamento e Defender concluída com sucesso!",
                    "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log("Erro na rotina de permissões: " + ex.Message, Colors.OrangeRed);
                MessageBox.Show("Erro:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                FinalizarOperacao("Erro.");
            }
            finally
            {
                BtnRotinaPermissoes.IsEnabled = true;
            }
        }

        private async void BtnRotinaCertificados_Click(object sender, RoutedEventArgs e)
        {
            if (_operacaoAtiva) return;
            string destino = Interaction.InputBox(
                "Informe a pasta de destino para salvar os certificados e imagens (ou mantenha o padrão):",
                "Copiar Certificados e Imagens",
                _updaterService.PathUp);
            if (string.IsNullOrWhiteSpace(destino)) return;

            BtnRotinaCertificados.IsEnabled = false;
            var ct = IniciarOperacao("Copiando certificados e imagens...");
            try
            {
                int copiados = await _rotinasService.CopiarCertificadosEImagensAsync(
                    destino.Trim(),
                    _updaterService.PathUp,
                    m => Log(m, Colors.SkyBlue),
                    CriarProgressoRodape(),
                    ct);
                FinalizarOperacao($"{copiados} arquivo(s) copiado(s).");
                MessageBox.Show($"Cópia concluída!\n{copiados} arquivo(s) novo(s) ou atualizado(s) copiado(s).",
                    "Concluído", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log("Erro ao copiar certificados/imagens: " + ex.Message, Colors.OrangeRed);
                MessageBox.Show("Erro:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                FinalizarOperacao("Erro.");
            }
            finally
            {
                BtnRotinaCertificados.IsEnabled = true;
            }
        }

        private async void BtnRotinaNssm_Click(object sender, RoutedEventArgs e)
        {
            if (_operacaoAtiva) return;
            var dlg = new ServicoForcaVendasWindow(_updaterService.PathForca) { Owner = this };
            if (dlg.ShowDialog() != true) return;

            BtnRotinaNssm.IsEnabled = false;
            var ct = IniciarOperacao($"Instalando serviço {dlg.NomeServico}...");
            try
            {
                await _rotinasService.InstalarServicoForcaVendasNssmAsync(
                    dlg.DiretorioSelecionado,
                    dlg.NomeServico,
                    m => Log(m, Colors.SkyBlue),
                    CriarProgressoRodape(),
                    ct);
                FinalizarOperacao($"Serviço {dlg.NomeServico} em execução!");
                MessageBox.Show($"Serviço '{dlg.NomeServico}' instalado e iniciado com sucesso!",
                    "Serviço Instalado", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log("Erro ao instalar serviço NSSM: " + ex.Message, Colors.OrangeRed);
                MessageBox.Show("Erro:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                FinalizarOperacao("Erro.");
            }
            finally
            {
                BtnRotinaNssm.IsEnabled = true;
            }
        }

        private async void BtnRotinaPdvOff_Click(object sender, RoutedEventArgs e)
        {
            if (_operacaoAtiva) return;
            var dlg = new ConfigurarPdvOffWindow(_rotinasService, _updaterService.PathUp) { Owner = this };
            if (dlg.ShowDialog() != true) return;

            BtnRotinaPdvOff.IsEnabled = false;
            var ct = IniciarOperacao("Configurando PDV OFF...", cancelavel: true);
            try
            {
                var res = await _rotinasService.ConfigurarPdvOffAsync(
                    dlg.PastaOrigem,
                    dlg.PastaDestino,
                    dlg.ExeRemoto,
                    dlg.CriarAtalhos,
                    dlg.SobrescreverExistentes,
                    m => Log(m, Colors.SkyBlue),
                    CriarProgressoRodape(),
                    ct);

                AtualizarStatusPdvOff();
                FinalizarOperacao($"PDV OFF configurado ({res.ArquivosCopiados} arquivos copiados).");

                string avisoBase = res.BaseDadosJaExiste
                    ? $"Observação: já existe um arquivo DADOS.FDB em {res.PastaDados}. Verifique se essa é a base correta para este terminal PDV OFF."
                    : $"O arquivo Conf.INI foi apontado para:\n{Path.Combine(res.PastaDados, "DADOS.FDB")}\n\n" +
                      "Agora você precisa colocar a base de dados (DADOS.FDB) nessa pasta:\n\n" +
                      "• Opção 1 (Recomendada — Base limpa): acesse o FTP da Infocenter, baixe a base limpa do PDV OFF e salve na pasta Dados.\n\n" +
                      "• Opção 2 (Base já em uso): ATENÇÃO! Utilize uma base já em uso SOMENTE se o outro terminal NÃO for mais utilizado como PDV OFF, para evitar conflito de numeração e sincronização.\n\n" +
                      "• Dica de desempenho (evite VPN): prefira gerar ou preparar essa base diretamente no servidor local. Evite criar ou transferir o banco de dados via VPN, pois em bases grandes o processo pode demorar muito.";

                var abrirDados = MessageBox.Show(
                    $"PDV OFF criado e configurado com sucesso em:\n{res.PastaPdvOff}\n" +
                    $"({res.ArquivosCopiados} arquivo(s) copiado(s) da pasta local)\n\n" +
                    $"{avisoBase}\n\n" +
                    $"Deseja abrir a pasta '{res.PastaDados}' agora?",
                    "PDV OFF Configurado — Atenção ao Banco de Dados",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (abrirDados == MessageBoxResult.Yes)
                {
                    if (!Directory.Exists(res.PastaDados)) Directory.CreateDirectory(res.PastaDados);
                    Process.Start("explorer.exe", res.PastaDados);
                }
            }
            catch (OperationCanceledException)
            {
                Log("Configuração do PDV OFF cancelada pelo usuário.", Colors.Orange);
                FinalizarOperacao("Cancelado.");
            }
            catch (Exception ex)
            {
                Log("Erro ao configurar PDV OFF: " + ex.Message, Colors.OrangeRed);
                MessageBox.Show("Erro ao configurar PDV OFF:\n\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                FinalizarOperacao("Erro.");
            }
            finally
            {
                BtnRotinaPdvOff.IsEnabled = true;
            }
        }

        // ==================== 6. AÇÕES (POPUP) ====================

        private void BtnAbrirGerenciadorAcoes_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new GerenciadorAcoesWindow(_processosService, m => Log(m, Colors.SkyBlue))
            {
                Owner = this
            };
            dlg.ShowDialog();
        }
    }
}
