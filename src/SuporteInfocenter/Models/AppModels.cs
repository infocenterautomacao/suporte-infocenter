using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace SuporteInfocenter.Models
{
    public static class AppConstants
    {
        public const string VersaoAtual = "2.0.5.0";
        public const string UrlVersao = "https://raw.githubusercontent.com/infocenterautomacao/suporte-infocenter/main/config/versao.txt";
        public const string UrlExe = "https://raw.githubusercontent.com/infocenterautomacao/suporte-infocenter/main/bin/SuporteInfocenter.exe";
        public const string UrlReadme = "https://raw.githubusercontent.com/infocenterautomacao/suporte-infocenter/main/README.md";
        public const string UrlFirebirdZip = "https://raw.githubusercontent.com/infocenterautomacao/suporte-infocenter/main/dependencias/Firebird_5_0.zip";
        public const string UrlFirebirdExe = "https://raw.githubusercontent.com/infocenterautomacao/suporte-infocenter/main/dependencias/Firebird-5.0.3.1683-0-windows-x64.exe";
        public const string UrlNssm = "https://raw.githubusercontent.com/infocenterautomacao/suporte-infocenter/main/dependencias/nssm.exe";
        public const string UrlCodigoUpFiles = "https://www.codigoup.com/painel/files/";
        public const string UrlBaseUp = "https://www.codigoup.com/painel/files/UpSystem%20v";
        public const string UrlBaseForca = "https://www.codigoup.com/painel/files/ServidorForcaVendas%20v";
        public const string UrlECarrinho = "https://www.ecarrinho.com/api/agent/version?channel=stable&platform=windows-x64";
        public const string UrlGeSync = "https://download.geplug.com.br/GeSyncSetup.zip";
        public const string UrlNetTime = "https://timesynctool.com/NetTimeSetup-314.exe";
        public const string UrlInfoRemoto = "https://bit.ly/inforemoto";
    }

    public class NotifyModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string prop = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
        }
    }

    public class SistemaDownload : NotifyModel
    {
        private bool _selecionado = true;
        private string _statusItem = "Pronto";

        public string Nome { get; set; }
        public string ArquivoNome { get; set; }
        public string UrlDownload { get; set; }
        public string Exibicao { get; set; }

        public bool Selecionado
        {
            get => _selecionado;
            set { _selecionado = value; OnPropertyChanged(); }
        }

        public string StatusItem
        {
            get => _statusItem;
            set { _statusItem = value; OnPropertyChanged(); }
        }
    }

    public class ProgressoOperacao
    {
        public string Titulo { get; set; }
        public double Percentual { get; set; }
        public bool Indeterminado { get; set; }
        public long BytesRecebidos { get; set; }
        public long TotalBytes { get; set; }
        public double BytesPorSegundo { get; set; }
        public TimeSpan? TempoRestante { get; set; }
        public string Detalhe { get; set; }

        public string FormatarResumo()
        {
            if (!string.IsNullOrWhiteSpace(Detalhe))
                return string.IsNullOrWhiteSpace(Titulo) ? Detalhe : $"{Titulo} • {Detalhe}";

            if (Indeterminado)
                return Titulo ?? "Processando...";

            string recebido = FormatarTamanho(BytesRecebidos);
            string total = TotalBytes > 0 ? FormatarTamanho(TotalBytes) : "?";
            string vel = BytesPorSegundo > 0 ? FormatarVelocidade(BytesPorSegundo) : "";
            string eta = TempoRestante.HasValue && TempoRestante.Value.TotalSeconds >= 1
                ? $"~{FormatarTempo(TempoRestante.Value)} restantes"
                : "";

            string partes = $"{Titulo} • {Percentual:0}% ({recebido} / {total})";
            if (!string.IsNullOrEmpty(vel)) partes += $" • {vel}";
            if (!string.IsNullOrEmpty(eta)) partes += $" • {eta}";
            return partes;
        }

        public static string FormatarTamanho(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L)
                return $"{bytes / (1024.0 * 1024.0 * 1024.0):N2} GB";
            if (bytes >= 1024L * 1024L)
                return $"{bytes / (1024.0 * 1024.0):N1} MB";
            if (bytes >= 1024L)
                return $"{bytes / 1024.0:N0} KB";
            return $"{bytes} B";
        }

        public static string FormatarVelocidade(double bytesPorSeg)
        {
            if (bytesPorSeg >= 1024.0 * 1024.0)
                return $"{bytesPorSeg / (1024.0 * 1024.0):N2} MB/s";
            return $"{bytesPorSeg / 1024.0:N0} KB/s";
        }

        public static string FormatarTempo(TimeSpan ts)
        {
            if (ts.TotalHours >= 1)
                return $"{(int)ts.TotalHours}h {ts.Minutes}m";
            if (ts.TotalMinutes >= 1)
                return $"{ts.Minutes}m {ts.Seconds}s";
            return $"{Math.Max(1, (int)Math.Ceiling(ts.TotalSeconds))}s";
        }
    }

    public enum StatusCheckup
    {
        Ok,
        Atencao,
        Erro,
        Info
    }

    public class ItemCheckup
    {
        public string Categoria { get; set; }
        public string Titulo { get; set; }
        public string Detalhe { get; set; }
        public StatusCheckup Status { get; set; }
        public string AcaoChave { get; set; }
        public string AcaoTexto { get; set; }

        public bool TemAcao => !string.IsNullOrWhiteSpace(AcaoChave);

        public string StatusTexto => Status switch
        {
            StatusCheckup.Ok => "OK",
            StatusCheckup.Atencao => "ATENÇÃO",
            StatusCheckup.Erro => "ERRO",
            _ => "INFO"
        };

        public Brush StatusCor => Status switch
        {
            StatusCheckup.Ok => new SolidColorBrush(Color.FromRgb(34, 197, 94)),
            StatusCheckup.Atencao => new SolidColorBrush(Color.FromRgb(245, 158, 11)),
            StatusCheckup.Erro => new SolidColorBrush(Color.FromRgb(239, 68, 68)),
            _ => new SolidColorBrush(Color.FromRgb(56, 189, 248))
        };

        public Brush StatusFundo => Status switch
        {
            StatusCheckup.Ok => new SolidColorBrush(Color.FromArgb(40, 34, 197, 94)),
            StatusCheckup.Atencao => new SolidColorBrush(Color.FromArgb(40, 245, 158, 11)),
            StatusCheckup.Erro => new SolidColorBrush(Color.FromArgb(40, 239, 68, 68)),
            _ => new SolidColorBrush(Color.FromArgb(40, 56, 189, 248))
        };
    }

    public class InstanciaFirebird
    {
        public string NomeServico { get; set; }
        public string DisplayName { get; set; }
        public string Status { get; set; }
        public string Diretorio { get; set; }
        public int Porta { get; set; }
        public string Versao { get; set; }
        public bool PortaEscutando { get; set; }

        public string Resumo => $"{DisplayName} ({NomeServico}) — Porta: {(Porta > 0 ? Porta.ToString() : "N/D")} • {Status} • {Diretorio}";
    }

    public class ItemProcessoServico
    {
        public string Tipo { get; set; } // "Processo" ou "Serviço"
        public string Nome { get; set; }
        public string PidOuStatus { get; set; }
        public string Usuario { get; set; }
        public int Pid { get; set; }
        public string NomeServico { get; set; }

        public bool EhProcesso => Tipo == "Processo";
        public bool EhServico => Tipo == "Serviço";

        public Brush BadgeCor
        {
            get
            {
                if (EhProcesso) return new SolidColorBrush(Color.FromRgb(56, 189, 248));
                if (string.Equals(PidOuStatus, "Running", StringComparison.OrdinalIgnoreCase))
                    return new SolidColorBrush(Color.FromRgb(34, 197, 94));
                return new SolidColorBrush(Color.FromRgb(245, 158, 11));
            }
        }
    }

    public class NetTimeStatus
    {
        public bool Instalado { get; set; }
        public string DisplayName { get; set; }
        public string Versao { get; set; }
        public string Desinstalador { get; set; }
        public bool ServicoExiste { get; set; }
        public bool ServicoRodando { get; set; }
        public string StatusTexto { get; set; }
    }

    public class UacStatus
    {
        public bool Ativado { get; set; }
        public int EnableLua { get; set; }
        public int ConsentPromptBehaviorAdmin { get; set; }
        public int PromptOnSecureDesktop { get; set; }
        public string Descricao { get; set; }
    }

    public class ItemProcessoDetalhado : NotifyModel
    {
        private bool _selecionado;

        public int Pid { get; set; }
        public string Nome { get; set; }
        public string Usuario { get; set; }
        public string CaminhoExecutavel { get; set; }
        public string Diretorio { get; set; }
        public bool MesmoDiretorio { get; set; }

        public bool Selecionado
        {
            get => _selecionado;
            set { _selecionado = value; OnPropertyChanged(); }
        }

        public string OrigemTag => MesmoDiretorio ? "MESMA PASTA" : "OUTRA PASTA";

        public Brush OrigemCor => MesmoDiretorio
            ? new SolidColorBrush(Color.FromRgb(239, 68, 68))
            : new SolidColorBrush(Color.FromRgb(100, 116, 139));
    }

    public class ChangelogVersao
    {
        public string Versao { get; set; }
        public bool EhVersaoAtual { get; set; }
        public System.Collections.Generic.List<string> Itens { get; set; } = new System.Collections.Generic.List<string>();

        public string TituloExibicao => EhVersaoAtual ? $"Versão {Versao}  (Instalada)" : $"Versão {Versao}";
    }

    public class LogEntry
    {
        public string Hora { get; set; }
        public string Mensagem { get; set; }
        public Brush Cor { get; set; }
    }
}
