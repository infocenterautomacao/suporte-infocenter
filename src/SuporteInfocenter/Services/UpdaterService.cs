using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Services
{
    public class UpdaterService
    {
        private readonly DownloadService _downloadService;
        private readonly string _configPath;

        public string PathUp { get; set; } = @"C:\UpSystem";
        public string PathForca { get; set; } = @"C:\UpSystem\ForcaVendas";
        public string LastSeenVersion { get; set; } = "";

        public UpdaterService(DownloadService downloadService)
        {
            _downloadService = downloadService;
            _configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini");
            CarregarConfiguracao();
        }

        public void CarregarConfiguracao()
        {
            try
            {
                if (!File.Exists(_configPath)) return;
                foreach (string linha in File.ReadAllLines(_configPath))
                {
                    if (linha.StartsWith("PathUp=", StringComparison.OrdinalIgnoreCase))
                    {
                        string v = linha.Substring(7).Trim();
                        if (!string.IsNullOrEmpty(v)) PathUp = v;
                    }
                    else if (linha.StartsWith("PathForca=", StringComparison.OrdinalIgnoreCase))
                    {
                        string v = linha.Substring(10).Trim();
                        if (!string.IsNullOrEmpty(v)) PathForca = v;
                    }
                    else if (linha.StartsWith("LastSeenVersion=", StringComparison.OrdinalIgnoreCase))
                    {
                        LastSeenVersion = linha.Substring(16).Trim();
                    }
                }
            }
            catch { }
        }

        public void SalvarConfiguracao()
        {
            try
            {
                File.WriteAllLines(_configPath, new[]
                {
                    "PathUp=" + PathUp,
                    "PathForca=" + PathForca,
                    "LastSeenVersion=" + LastSeenVersion
                });
            }
            catch { }
        }

        public bool TryDetectLocalVersion(string tipo, out string major, out string minor, out string patch)
        {
            major = minor = patch = "";
            try
            {
                string dir = tipo == "UpSystem" ? PathUp : PathForca;
                if (!Directory.Exists(dir)) return false;

                string exeName = tipo == "UpSystem" ? "UpSystem.exe" : "ServidorForcaVendas.exe";
                string exePath = Path.Combine(dir, exeName);
                if (!File.Exists(exePath) && tipo == "ServidorForcaVendas")
                {
                    var files = Directory.GetFiles(dir, "ServidorForcaVendas*.exe");
                    if (files.Length > 0)
                        exePath = files.OrderByDescending(f => new FileInfo(f).LastWriteTime).First();
                }

                if (File.Exists(exePath))
                {
                    var vi = FileVersionInfo.GetVersionInfo(exePath);
                    if (tipo == "UpSystem" && vi.FileMajorPart > 0)
                    {
                        major = vi.FileMajorPart.ToString();
                        minor = vi.FileBuildPart.ToString();
                        patch = vi.FilePrivatePart.ToString();
                        if (minor != "0" || patch != "0") return true;
                    }
                    else if (tipo == "ServidorForcaVendas" && vi.FileMajorPart > 0)
                    {
                        major = vi.FileBuildPart > 0 ? vi.FileBuildPart.ToString() : vi.FileMajorPart.ToString();
                        patch = vi.FilePrivatePart.ToString();
                        if (!string.IsNullOrEmpty(patch) && patch != "0") return true;
                    }
                }

                var rarFiles = Directory.GetFiles(dir, tipo + "*.rar");
                if (rarFiles.Length > 0)
                {
                    var latest = rarFiles.Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
                    if (latest != null)
                    {
                        if (tipo == "UpSystem")
                        {
                            var m = Regex.Match(latest.Name, @"UpSystem.*?(\d+)[-.](\d+)[-.](\d+)", RegexOptions.IgnoreCase);
                            if (m.Success)
                            {
                                major = m.Groups[1].Value;
                                minor = m.Groups[2].Value;
                                patch = m.Groups[3].Value;
                                return true;
                            }
                        }
                        else
                        {
                            var m = Regex.Match(latest.Name, @"ServidorForcaVendas.*?(\d+)[-.](\d+)", RegexOptions.IgnoreCase);
                            if (m.Success)
                            {
                                major = m.Groups[1].Value;
                                patch = m.Groups[2].Value;
                                return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public string ObterTextoVersaoLocal(string tipo)
        {
            if (TryDetectLocalVersion(tipo, out string maj, out string min, out string pat))
                return tipo == "UpSystem" ? $"{maj}-{min}-{pat}" : $"{maj}-{pat}";
            return "Não detectada";
        }

        public async Task<List<string>> BuscarVersoesAtualizacaoAsync(string tipo, string major, string minor, int startPatch, int count = 30)
        {
            bool isUp = tipo == "UpSystem";
            string baseUrl = isUp ? AppConstants.UrlBaseUp : AppConstants.UrlBaseForca;
            var tasks = new List<Task<KeyValuePair<string, bool>>>();

            if (isUp)
            {
                if (!int.TryParse(minor, out int minNum)) minNum = 9;
                for (int i = minNum; i <= minNum + 8; i++)
                {
                    int ini = (i == minNum) ? (startPatch + 1) : 0;
                    int fim = (i == minNum) ? (startPatch + count) : count;
                    for (int j = ini; j <= fim; j++)
                    {
                        string versao = $"{major}-{i}-{j}";
                        string url = baseUrl + versao + ".rar";
                        tasks.Add(Task.Run(async () => new KeyValuePair<string, bool>(versao, await _downloadService.UrlExisteAsync(url))));
                    }
                }
            }
            else
            {
                for (int k = 1; k <= count; k++)
                {
                    string versao = $"{major}-{startPatch + k}";
                    string url = baseUrl + versao + ".rar";
                    tasks.Add(Task.Run(async () => new KeyValuePair<string, bool>(versao, await _downloadService.UrlExisteAsync(url))));
                }
            }

            var results = await Task.WhenAll(tasks);
            return results
                .Where(r => r.Value)
                .Select(r => r.Key)
                .OrderBy(v =>
                {
                    var parts = v.Split('-');
                    if (isUp && parts.Length == 3)
                    {
                        int.TryParse(parts[1], out int a);
                        int.TryParse(parts[2], out int b);
                        return a * 10000 + b;
                    }
                    int.TryParse(parts.Last(), out int p);
                    return p;
                })
                .ToList();
        }

        public bool ExtrairRar(string arquivoRar, string pastaDestino, Action<string> log, out string erro)
        {
            erro = null;
            string[] candidatos =
            {
                @"C:\Program Files\7-Zip\7z.exe",
                @"C:\Program Files (x86)\7-Zip\7z.exe",
                @"C:\Program Files\WinRAR\WinRAR.exe",
                @"C:\Program Files (x86)\WinRAR\WinRAR.exe",
                @"C:\Program Files\WinRAR\UnRAR.exe"
            };

            string tool = candidatos.FirstOrDefault(File.Exists);
            if (tool == null)
            {
                erro = "Nenhuma ferramenta de extração (7-Zip ou WinRAR) foi encontrada nos caminhos padrão. Extraia o arquivo manualmente.";
                log?.Invoke("ERRO: 7-Zip / WinRAR não encontrados.");
                return false;
            }

            string args;
            string fn = Path.GetFileName(tool);
            if (fn.Equals("7z.exe", StringComparison.OrdinalIgnoreCase))
                args = $"x \"{arquivoRar}\" -o\"{pastaDestino}\" -y";
            else if (fn.Equals("WinRAR.exe", StringComparison.OrdinalIgnoreCase))
                args = $"x -ibck -y \"{arquivoRar}\" \"{pastaDestino}\\\"";
            else
                args = $"x -y \"{arquivoRar}\" \"{pastaDestino}\\\"";

            try
            {
                log?.Invoke($"Extraindo '{Path.GetFileName(arquivoRar)}' usando {fn}...");
                var psi = new ProcessStartInfo
                {
                    FileName = tool,
                    Arguments = args,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var proc = Process.Start(psi))
                {
                    proc.WaitForExit(60000);
                    if (proc.ExitCode == 0)
                    {
                        log?.Invoke("Extração concluída com sucesso!");
                        return true;
                    }
                    erro = $"Falha na extração (código de saída {proc.ExitCode}).";
                    log?.Invoke(erro);
                    return false;
                }
            }
            catch (Exception ex)
            {
                erro = ex.Message;
                log?.Invoke("Erro ao extrair: " + ex.Message);
                return false;
            }
        }

        public List<ServiceController> ObterServicosForcaAtivos()
        {
            try
            {
                return ServiceController.GetServices()
                    .Where(s => (s.ServiceName.IndexOf("Forca", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 s.ServiceName.IndexOf("Força", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 s.DisplayName.IndexOf("Forca", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 s.DisplayName.IndexOf("Força", StringComparison.OrdinalIgnoreCase) >= 0) &&
                                s.Status != ServiceControllerStatus.Stopped)
                    .OrderBy(s => s.ServiceName)
                    .ToList();
            }
            catch { return new List<ServiceController>(); }
        }

        public async Task<string> ChecarNovaVersaoAppAsync()
        {
            try
            {
                string raw = await _downloadService.ObterTextoAsync(AppConstants.UrlVersao + "?t=" + DateTime.Now.Ticks, 6);
                string verStr = raw.Trim();
                if (!string.IsNullOrEmpty(verStr) &&
                    Version.TryParse(verStr, out var vServ) &&
                    Version.TryParse(AppConstants.VersaoAtual, out var vAtual) &&
                    vServ > vAtual)
                {
                    return verStr;
                }
            }
            catch { }
            return null;
        }

        public async Task BaixarEAplicarAutoUpdateAsync(IProgress<ProgressoOperacao> progresso, CancellationToken ct)
        {
            string exeAtual = Process.GetCurrentProcess().MainModule.FileName;
            string dir = Path.GetDirectoryName(exeAtual);
            string novoExe = Path.Combine(dir, "Suporte_Novo.exe");
            string finalPath = Path.Combine(dir, "SuporteInfocenter.exe");

            await _downloadService.BaixarArquivoAsync(AppConstants.UrlExe, novoExe, "Atualizando Suporte Infocenter", progresso, ct);

            string batPath = Path.Combine(dir, "update.bat");
            string batScript =
                "@echo off\r\n" +
                "timeout /t 2 /nobreak > NUL\r\n" +
                $"del /f /q \"{exeAtual}\"\r\n" +
                $"if exist \"{finalPath}\" del /f /q \"{finalPath}\"\r\n" +
                $"ren \"{novoExe}\" \"SuporteInfocenter.exe\"\r\n" +
                $"start \"\" \"{finalPath}\" --pos-update\r\n" +
                "del \"%~f0\"";

            File.WriteAllText(batPath, batScript);
            Process.Start(new ProcessStartInfo
            {
                FileName = batPath,
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
    }
}
