using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Services
{
    public class NetTimeService
    {
        private readonly DownloadService _downloadService;

        public NetTimeService(DownloadService downloadService)
        {
            _downloadService = downloadService;
        }

        public NetTimeStatus ObterStatus()
        {
            var status = new NetTimeStatus();
            string[] chaves =
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            RegistryHive[] hives = { RegistryHive.LocalMachine, RegistryHive.CurrentUser };

            foreach (var hive in hives)
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                    {
                        foreach (string subPath in chaves)
                        {
                            using (var key = baseKey.OpenSubKey(subPath))
                            {
                                if (key == null) continue;
                                foreach (string subName in key.GetSubKeyNames())
                                {
                                    using (var appKey = key.OpenSubKey(subName))
                                    {
                                        if (appKey == null) continue;
                                        string dn = appKey.GetValue("DisplayName")?.ToString();
                                        if (!string.IsNullOrEmpty(dn) && dn.IndexOf("NetTime", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            status.Instalado = true;
                                            status.DisplayName = dn;
                                            status.Versao = appKey.GetValue("DisplayVersion")?.ToString() ?? "";
                                            string unStr = appKey.GetValue("UninstallString")?.ToString()?.Trim() ?? "";
                                            var m = Regex.Match(unStr, "^\"([^\"]+)\"");
                                            status.Desinstalador = m.Success ? m.Groups[1].Value : unStr.Split(' ')[0];
                                            break;
                                        }
                                    }
                                }
                            }
                            if (status.Instalado) break;
                        }
                    }
                }
                catch { }
                if (status.Instalado) break;
            }

            try
            {
                var sc = ServiceController.GetServices().FirstOrDefault(s =>
                    s.ServiceName.Equals("NetTimeSvc", StringComparison.OrdinalIgnoreCase) ||
                    s.DisplayName.IndexOf("NetTime", StringComparison.OrdinalIgnoreCase) >= 0);
                if (sc != null)
                {
                    status.ServicoExiste = true;
                    status.ServicoRodando = sc.Status == ServiceControllerStatus.Running;
                }
            }
            catch { }

            if (!status.Instalado && !status.ServicoExiste)
                status.StatusTexto = "Não instalado";
            else if (status.ServicoRodando)
                status.StatusTexto = $"Instalado {(string.IsNullOrEmpty(status.Versao) ? "" : "v" + status.Versao)} • Serviço em execução".Trim();
            else
                status.StatusTexto = $"Instalado {(string.IsNullOrEmpty(status.Versao) ? "" : "v" + status.Versao)} • Serviço parado".Trim();

            return status;
        }

        public async Task InstalarAsync(
            bool configurarNtpBrasil,
            Action<string> log,
            IProgress<ProgressoOperacao> progresso,
            CancellationToken ct)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "SuporteNetTime");
            Directory.CreateDirectory(tempDir);
            string destino = Path.Combine(tempDir, "NetTimeSetup-314.exe");

            try
            {
                log?.Invoke("Baixando NetTime (Sincronizador NTP)...");
                await _downloadService.BaixarArquivoAsync(
                    AppConstants.UrlNetTime,
                    destino,
                    "Baixando NetTime",
                    progresso,
                    ct);

                log?.Invoke("Instalando NetTime em modo silencioso...");
                progresso?.Report(new ProgressoOperacao
                {
                    Titulo = "NetTime",
                    Detalhe = "Instalando silenciosamente...",
                    Indeterminado = true
                });

                var res = await FirebirdService.ExecutarProcessoAsync(
                    destino,
                    "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-",
                    tempDir,
                    ct);

                if (res.Item1 != 0)
                    throw new InvalidOperationException($"Instalador do NetTime terminou com código {res.Item1}.");

                if (configurarNtpBrasil)
                {
                    ConfigurarServidoresNtpBrasil(log);
                }

                await ReiniciarOuIniciarServicoAsync(log);
                progresso?.Report(new ProgressoOperacao { Titulo = "NetTime", Detalhe = "Instalado com sucesso!", Percentual = 100 });
                log?.Invoke("NetTime instalado e serviço verificado com sucesso!");
            }
            finally
            {
                try { if (File.Exists(destino)) File.Delete(destino); } catch { }
            }
        }

        public async Task RemoverAsync(
            Action<string> log,
            IProgress<ProgressoOperacao> progresso,
            CancellationToken ct)
        {
            var status = ObterStatus();
            if (!status.Instalado || string.IsNullOrEmpty(status.Desinstalador) || !File.Exists(status.Desinstalador))
                throw new InvalidOperationException("NetTime não encontrado no Registro do Windows ou já foi desinstalado.");

            log?.Invoke($"Desinstalando {status.DisplayName} em modo silencioso...");
            progresso?.Report(new ProgressoOperacao
            {
                Titulo = "NetTime",
                Detalhe = "Desinstalando silenciosamente...",
                Indeterminado = true
            });

            var res = await FirebirdService.ExecutarProcessoAsync(
                status.Desinstalador,
                "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART",
                Path.GetDirectoryName(status.Desinstalador),
                ct);

            if (res.Item1 != 0)
                throw new InvalidOperationException($"Desinstalador do NetTime retornou código {res.Item1}.");

            progresso?.Report(new ProgressoOperacao { Titulo = "NetTime", Detalhe = "Removido com sucesso!", Percentual = 100 });
            log?.Invoke("NetTime removido por completo!");
        }

        public void ConfigurarServidoresNtpBrasil(Action<string> log)
        {
            string[] caminhos =
            {
                @"SOFTWARE\WOW6432Node\Subjective Software\NetTime",
                @"SOFTWARE\Subjective Software\NetTime"
            };

            bool aplicado = false;
            foreach (string path in caminhos)
            {
                try
                {
                    using (var key = Registry.LocalMachine.OpenSubKey(path, true))
                    {
                        if (key == null) continue;
                        key.SetValue("Hostname0", "a.st1.ntp.br", RegistryValueKind.String);
                        key.SetValue("Hostname1", "b.st1.ntp.br", RegistryValueKind.String);
                        key.SetValue("Hostname2", "c.st1.ntp.br", RegistryValueKind.String);
                        key.SetValue("Hostname3", "pool.ntp.br", RegistryValueKind.String);
                        aplicado = true;
                    }
                }
                catch { }
            }

            if (aplicado)
                log?.Invoke("Servidores NTP do Brasil (ntp.br) configurados no NetTime.");
        }

        public async Task ReiniciarOuIniciarServicoAsync(Action<string> log)
        {
            await Task.Run(() =>
            {
                try
                {
                    var sc = ServiceController.GetServices().FirstOrDefault(s =>
                        s.ServiceName.Equals("NetTimeSvc", StringComparison.OrdinalIgnoreCase) ||
                        s.DisplayName.IndexOf("NetTime", StringComparison.OrdinalIgnoreCase) >= 0);

                    if (sc == null) return;

                    if (sc.Status == ServiceControllerStatus.Running)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
                    }
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
                    log?.Invoke("Serviço NetTimeSvc iniciado/reiniciado para sincronização imediata.");
                }
                catch (Exception ex)
                {
                    log?.Invoke("Aviso ao iniciar NetTimeSvc: " + ex.Message);
                }
            });
        }
    }
}
