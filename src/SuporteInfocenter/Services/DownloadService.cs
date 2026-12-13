using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Services
{
    public class DownloadService
    {
        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(20)
        };

        static DownloadService()
        {
            Http.DefaultRequestHeaders.UserAgent.ParseAdd("SuporteInfocenter/" + AppConstants.VersaoAtual);
        }

        public async Task<string> ResolverUrlDownloadDiretoAsync(string url, CancellationToken ct)
        {
            string atual = url;
            try
            {
                // Se for encurtador (ex: bit.ly), descobre o destino antes de baixar
                if (atual.IndexOf("bit.ly", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    using (var handler = new HttpClientHandler { AllowAutoRedirect = false })
                    using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) })
                    {
                        client.DefaultRequestHeaders.UserAgent.ParseAdd("SuporteInfocenter/" + AppConstants.VersaoAtual);
                        using (var resp = await client.GetAsync(atual, ct))
                        {
                            if (resp.Headers.Location != null)
                                atual = resp.Headers.Location.IsAbsoluteUri
                                    ? resp.Headers.Location.AbsoluteUri
                                    : new Uri(new Uri(atual), resp.Headers.Location).AbsoluteUri;
                        }
                    }
                }

                // Se apontar para Google Drive (/file/d/<ID>/view), converte para endpoint de download binário direto
                var mDrive = Regex.Match(atual, @"drive\.google\.com/file/d/([a-zA-Z0-9_-]+)", RegexOptions.IgnoreCase);
                if (mDrive.Success)
                {
                    return $"https://drive.usercontent.google.com/download?id={mDrive.Groups[1].Value}&export=download&confirm=t";
                }
            }
            catch { }

            return atual;
        }

        public async Task BaixarArquivoAsync(
            string url,
            string caminhoDestino,
            string tituloOperacao,
            IProgress<ProgressoOperacao> progresso,
            CancellationToken ct)
        {
            string urlResolvida = await ResolverUrlDownloadDiretoAsync(url, ct);

            string dir = Path.GetDirectoryName(caminhoDestino);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string tempDestino = caminhoDestino + ".part";
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, urlResolvida))
                using (var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    resp.EnsureSuccessStatusCode();
                    long totalBytes = resp.Content.Headers.ContentLength ?? -1;

                    using (var input = await resp.Content.ReadAsStreamAsync())
                    using (var output = new FileStream(tempDestino, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        byte[] buffer = new byte[81920];
                        long recebidos = 0;
                        var sw = Stopwatch.StartNew();
                        long ultimoReportMs = -200;

                        int lidos;
                        while ((lidos = await input.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                        {
                            await output.WriteAsync(buffer, 0, lidos, ct);
                            recebidos += lidos;

                            if (sw.ElapsedMilliseconds - ultimoReportMs >= 120)
                            {
                                ultimoReportMs = sw.ElapsedMilliseconds;
                                double seg = Math.Max(0.1, sw.Elapsed.TotalSeconds);
                                double vel = recebidos / seg;
                                double pct = totalBytes > 0 ? Math.Min(100.0, (recebidos * 100.0) / totalBytes) : 0;
                                TimeSpan? eta = (totalBytes > 0 && vel > 1)
                                    ? TimeSpan.FromSeconds(Math.Max(0, (totalBytes - recebidos) / vel))
                                    : (TimeSpan?)null;

                                progresso?.Report(new ProgressoOperacao
                                {
                                    Titulo = tituloOperacao,
                                    Percentual = pct,
                                    Indeterminado = totalBytes <= 0,
                                    BytesRecebidos = recebidos,
                                    TotalBytes = totalBytes,
                                    BytesPorSegundo = vel,
                                    TempoRestante = eta
                                });
                            }
                        }

                        progresso?.Report(new ProgressoOperacao
                        {
                            Titulo = tituloOperacao,
                            Percentual = 100,
                            Indeterminado = false,
                            BytesRecebidos = recebidos,
                            TotalBytes = totalBytes > 0 ? totalBytes : recebidos,
                            BytesPorSegundo = sw.Elapsed.TotalSeconds > 0 ? recebidos / sw.Elapsed.TotalSeconds : 0,
                            TempoRestante = TimeSpan.Zero
                        });
                    }
                }

                if (File.Exists(caminhoDestino))
                    File.Delete(caminhoDestino);
                File.Move(tempDestino, caminhoDestino);
            }
            catch
            {
                try { if (File.Exists(tempDestino)) File.Delete(tempDestino); } catch { }
                throw;
            }
        }

        public async Task<string> ObterTextoAsync(string url, int timeoutSegundos = 10)
        {
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSegundos)))
            {
                var resp = await Http.GetAsync(url, cts.Token);
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsStringAsync();
            }
        }

        public async Task<bool> UrlExisteAsync(string url, int timeoutSegundos = 4)
        {
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSegundos)))
                using (var req = new HttpRequestMessage(HttpMethod.Head, url))
                using (var resp = await Http.SendAsync(req, cts.Token))
                {
                    return resp.IsSuccessStatusCode;
                }
            }
            catch
            {
                return false;
            }
        }

        public async Task<List<SistemaDownload>> BuscarVersoesDisponiveisAsync(Action<string> log)
        {
            var lista = new List<SistemaDownload>();

            // 1. UpSystem, ServidorForcaVendas, MobileUpWin via codigoup
            try
            {
                string html = await ObterTextoAsync(AppConstants.UrlCodigoUpFiles, 12);
                string pattern = "<a href=\"([^\"]+\\.rar)\">[^<]*</a>\\s*</td>\\s*<td[^>]*>\\s*(\\d{4}-\\d{2}-\\d{2}\\s+\\d{2}:\\d{2})\\s*</td>\\s*<td[^>]*>\\s*([^<]+?)\\s*</td>";
                var matches = Regex.Matches(html, pattern);

                var dict = new Dictionary<string, Tuple<string, DateTime, string, string>>();
                foreach (Match m in matches)
                {
                    string href = m.Groups[1].Value;
                    string nomeDecodado = Uri.UnescapeDataString(href);
                    if (!DateTime.TryParseExact(m.Groups[2].Value, "yyyy-MM-dd HH:mm", null, System.Globalization.DateTimeStyles.None, out DateTime dataMod))
                        continue;
                    string tamanho = m.Groups[3].Value.Trim();

                    string prefixo = null;
                    if (nomeDecodado.StartsWith("UpSystem", StringComparison.OrdinalIgnoreCase)) prefixo = "UpSystem";
                    else if (nomeDecodado.StartsWith("ServidorForcaVendas", StringComparison.OrdinalIgnoreCase)) prefixo = "ServidorForcaVendas";
                    else if (nomeDecodado.StartsWith("MobileUpWin", StringComparison.OrdinalIgnoreCase)) prefixo = "MobileUpWin";

                    if (prefixo != null && (!dict.ContainsKey(prefixo) || dict[prefixo].Item2 < dataMod))
                    {
                        dict[prefixo] = Tuple.Create(AppConstants.UrlCodigoUpFiles + href, dataMod, tamanho, nomeDecodado);
                    }
                }

                string[] order = { "UpSystem", "ServidorForcaVendas", "MobileUpWin" };
                foreach (string p in order)
                {
                    if (dict.TryGetValue(p, out var info))
                    {
                        lista.Add(new SistemaDownload
                        {
                            Nome = p,
                            ArquivoNome = info.Item4,
                            UrlDownload = info.Item1,
                            Exibicao = $"{info.Item3} • {info.Item2:dd/MM/yyyy}"
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                log?.Invoke("Aviso ao buscar listagem CodigoUP: " + ex.Message);
            }

            // 2. eHub API
            try
            {
                string json = await ObterTextoAsync(AppConstants.UrlECarrinho, 8);
                var mVer = Regex.Match(json, "\"latest_version\"\\s*:\\s*\"([^\"]+)\"");
                var mUrl = Regex.Match(json, "\"download_url\"\\s*:\\s*\"([^\"]+)\"");
                var mSize = Regex.Match(json, "\"size_bytes\"\\s*:\\s*(\\d+)");

                if (mVer.Success && mUrl.Success)
                {
                    string url = mUrl.Groups[1].Value.Replace("\\/", "/");
                    string version = mVer.Groups[1].Value;
                    long size = mSize.Success ? long.Parse(mSize.Groups[1].Value) : 0;
                    string sizeStr = size > 0 ? $" • {size / 1048576.0:N1} MB" : "";

                    lista.Add(new SistemaDownload
                    {
                        Nome = "eHub",
                        ArquivoNome = Path.GetFileName(new Uri(url).LocalPath),
                        UrlDownload = url,
                        Exibicao = $"v{version}{sizeStr}"
                    });
                }
            }
            catch (Exception ex)
            {
                log?.Invoke("Aviso ao checar eHub: " + ex.Message);
            }

            // 3. GeSync
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6)))
                using (var req = new HttpRequestMessage(HttpMethod.Head, AppConstants.UrlGeSync))
                using (var resp = await Http.SendAsync(req, cts.Token))
                {
                    long len = resp.Content.Headers.ContentLength ?? 0;
                    string sizeStr = len > 0 ? $"{len / 1048576.0:N1} MB" : "Disponível";
                    string dateStr = resp.Content.Headers.LastModified.HasValue
                        ? $" • {resp.Content.Headers.LastModified.Value.LocalDateTime:dd/MM/yyyy}"
                        : "";

                    lista.Add(new SistemaDownload
                    {
                        Nome = "GeSync",
                        ArquivoNome = "GeSyncSetup.zip",
                        UrlDownload = AppConstants.UrlGeSync,
                        Exibicao = sizeStr + dateStr
                    });
                }
            }
            catch (Exception ex)
            {
                log?.Invoke("Aviso ao checar GeSync: " + ex.Message);
            }

            // 4. Firebird-UpSystem
            lista.Add(new SistemaDownload
            {
                Nome = "Firebird-UpSystem (Instalador)",
                ArquivoNome = "Firebird-5.0.3.1683-0-windows-x64.exe",
                UrlDownload = AppConstants.UrlFirebirdExe,
                Exibicao = "v5.0.3 • Instalador Oficial"
            });

            // 5. Suporte Acesso Remoto Infocenter (Master Remote - bit.ly/inforemoto)
            lista.Add(new SistemaDownload
            {
                Nome = "Suporte Acesso Remoto Infocenter (Master Remote)",
                ArquivoNome = "Instalador Suporte Infocenter.exe",
                UrlDownload = AppConstants.UrlInfoRemoto,
                Exibicao = "bit.ly/inforemoto • ~24,6 MB"
            });

            return lista;
        }
    }
}
