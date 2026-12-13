using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Services
{
    public class ChangelogService
    {
        private readonly DownloadService _downloadService;

        public ChangelogService(DownloadService downloadService)
        {
            _downloadService = downloadService;
        }

        public async Task<Tuple<List<ChangelogVersao>, string>> ObterChangelogAsync(bool priorizarGitHub = true)
        {
            string markdownGit = null;
            string fonte = "GitHub (em tempo real)";

            if (priorizarGitHub)
            {
                try
                {
                    markdownGit = await _downloadService.ObterTextoAsync(AppConstants.UrlReadme + "?t=" + DateTime.Now.Ticks, 8);
                }
                catch
                {
                    markdownGit = null;
                }
            }

            string markdownLocal = LerReadmeEmbutido();

            var versoesGit = !string.IsNullOrWhiteSpace(markdownGit) ? ParseMarkdown(markdownGit) : new List<ChangelogVersao>();
            var versoesLocal = !string.IsNullOrWhiteSpace(markdownLocal) ? ParseMarkdown(markdownLocal) : new List<ChangelogVersao>();

            List<ChangelogVersao> resultado;
            if (versoesGit.Count > 0)
            {
                resultado = versoesGit;
                // Se a versão local atual ainda não estiver no GitHub (ex.: cache CDN 5min ou teste local), inclui no topo
                var localAtual = versoesLocal.FirstOrDefault(v => v.Versao == AppConstants.VersaoAtual);
                if (localAtual != null && !resultado.Any(v => v.Versao == AppConstants.VersaoAtual))
                {
                    resultado.Insert(0, localAtual);
                    fonte = "GitHub + Embutido (versão atual)";
                }
            }
            else if (versoesLocal.Count > 0)
            {
                resultado = versoesLocal;
                fonte = "Embutido no aplicativo (GitHub indisponível)";
            }
            else
            {
                resultado = new List<ChangelogVersao>();
                fonte = "Indisponível";
            }

            foreach (var v in resultado)
                v.EhVersaoAtual = string.Equals(v.Versao, AppConstants.VersaoAtual, StringComparison.OrdinalIgnoreCase);

            return Tuple.Create(resultado, fonte);
        }

        private static string LerReadmeEmbutido()
        {
            try
            {
                var uri = new Uri("pack://application:,,,/Assets/README.md", UriKind.Absolute);
                var info = Application.GetResourceStream(uri);
                if (info != null)
                {
                    using (var sr = new StreamReader(info.Stream, Encoding.UTF8))
                        return sr.ReadToEnd();
                }
            }
            catch { }
            return "";
        }

        private static List<ChangelogVersao> ParseMarkdown(string md)
        {
            var lista = new List<ChangelogVersao>();
            ChangelogVersao atual = null;

            string[] linhas = md.Replace("\r\n", "\n").Split('\n');
            foreach (string raw in linhas)
            {
                string line = raw.Trim();
                if (string.IsNullOrEmpty(line)) continue;

                var mVer = Regex.Match(line, @"^###\s+Vers[aã]o\s+([0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase);
                if (mVer.Success)
                {
                    atual = new ChangelogVersao { Versao = mVer.Groups[1].Value };
                    lista.Add(atual);
                    continue;
                }

                if (atual != null && (line.StartsWith("- ") || line.StartsWith("* ")))
                {
                    string texto = LimparMarkdown(line.Substring(2).Trim());
                    bool subItem = raw.StartsWith("  ") || raw.StartsWith("\t");
                    atual.Itens.Add((subItem ? "   ◦ " : "• ") + texto);
                }
            }

            return lista;
        }

        private static string LimparMarkdown(string texto)
        {
            texto = Regex.Replace(texto, @"\*\*([^*]+)\*\*", "$1");
            texto = Regex.Replace(texto, @"\*([^*]+)\*", "$1");
            texto = texto.Replace("`", "");
            return texto;
        }
    }
}
