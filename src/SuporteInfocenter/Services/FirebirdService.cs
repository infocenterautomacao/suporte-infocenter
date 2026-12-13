using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Services
{
    public class FirebirdService
    {
        private readonly DownloadService _downloadService;

        public FirebirdService(DownloadService downloadService)
        {
            _downloadService = downloadService;
        }

        public List<InstanciaFirebird> DetectarInstancias()
        {
            var resultado = new List<InstanciaFirebird>();
            var portasAtivas = ObterPortasTcpEscutando();

            try
            {
                var servicos = ServiceController.GetServices()
                    .Where(s => s.ServiceName.IndexOf("firebird", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                s.DisplayName.IndexOf("firebird", StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(s => s.ServiceName)
                    .ToList();

                foreach (var sc in servicos)
                {
                    string exePath = ObterCaminhoServicoWmi(sc.ServiceName);
                    string dir = !string.IsNullOrEmpty(exePath) ? Path.GetDirectoryName(exePath) : "";
                    int porta = LerPortaFirebirdConf(dir);
                    string versao = ObterVersaoFirebird(dir);

                    resultado.Add(new InstanciaFirebird
                    {
                        NomeServico = sc.ServiceName,
                        DisplayName = sc.DisplayName,
                        Status = sc.Status.ToString(),
                        Diretorio = string.IsNullOrEmpty(dir) ? "(não localizado)" : dir,
                        Porta = porta,
                        Versao = versao,
                        PortaEscutando = porta > 0 && portasAtivas.Contains(porta)
                    });
                }
            }
            catch { }

            return resultado;
        }

        public List<string> DetectarPastasFirebird()
        {
            var pastas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var inst in DetectarInstancias())
            {
                if (!string.IsNullOrEmpty(inst.Diretorio) && Directory.Exists(inst.Diretorio))
                    pastas.Add(inst.Diretorio);
            }

            string[] bases = {
                @"C:\Program Files\Firebird",
                @"C:\Program Files (x86)\Firebird"
            };

            foreach (string b in bases)
            {
                if (!Directory.Exists(b)) continue;
                try
                {
                    foreach (string sub in Directory.GetDirectories(b))
                    {
                        if (File.Exists(Path.Combine(sub, "firebird.conf")))
                            pastas.Add(sub);
                    }
                }
                catch { }
            }

            return pastas.OrderBy(p => p).ToList();
        }

        public int SugerirProximaPortaLivre(int portaInicial = 3051)
        {
            var ocupadas = new HashSet<int>(ObterPortasTcpEscutando());
            foreach (var inst in DetectarInstancias())
            {
                if (inst.Porta > 0) ocupadas.Add(inst.Porta);
            }

            int porta = portaInicial;
            while (ocupadas.Contains(porta) && porta < 3200)
                porta++;
            return porta;
        }

        public bool PortaEstaEmUso(int porta)
        {
            if (ObterPortasTcpEscutando().Contains(porta)) return true;
            return DetectarInstancias().Any(i => i.Porta == porta);
        }

        public bool ServicoExiste(string nomeInstancia)
        {
            try
            {
                return ServiceController.GetServices().Any(s =>
                    s.ServiceName.Equals(nomeInstancia, StringComparison.OrdinalIgnoreCase) ||
                    s.ServiceName.Equals("FirebirdServer" + nomeInstancia, StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }

        public async Task InstalarOuDuplicarAsync(
            bool modoIsoladoZip,
            string origemLocal, // pasta origem (duplicação) ou caminho opcional de .zip/pasta local (isolado)
            string destinoDir,
            int porta,
            string nomeInstancia,
            bool dataTypeCompatibility30,
            bool liberarFirewall,
            Action<string> log,
            IProgress<ProgressoOperacao> progresso,
            CancellationToken ct)
        {
            if (porta < 1024 || porta > 65535)
                throw new InvalidOperationException("Informe uma porta válida entre 1024 e 65535.");

            if (string.IsNullOrWhiteSpace(destinoDir))
                throw new InvalidOperationException("Informe o diretório de destino.");

            if (string.IsNullOrWhiteSpace(nomeInstancia))
                throw new InvalidOperationException("Informe o nome da nova instância.");

            if (ServicoExiste(nomeInstancia))
                throw new InvalidOperationException($"Já existe um serviço do Firebird registrado com o nome '{nomeInstancia}'. Escolha outro nome.");

            // Etapa 1: Obter/Copiar arquivos para destinoDir
            if (modoIsoladoZip)
            {
                string zipLocal = origemLocal;
                bool apagarZipTemp = false;

                // Se usuário informou uma pasta local já extraída contendo firebird.conf
                if (!string.IsNullOrWhiteSpace(zipLocal) && Directory.Exists(zipLocal))
                {
                    log?.Invoke($"[1/5] Copiando arquivos da pasta local '{zipLocal}' para '{destinoDir}'...");
                    progresso?.Report(new ProgressoOperacao { Titulo = "Firebird 5.0", Detalhe = "Etapa 1/5 • Copiando pasta local...", Indeterminado = true });
                    await Task.Run(() => CopiarDiretorio(zipLocal, destinoDir, ct), ct);
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(zipLocal))
                    {
                        // Verifica se existe dependencias\Firebird_5_0.zip ao lado do executável
                        string localAoLado = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dependencias", "Firebird_5_0.zip");
                        if (File.Exists(localAoLado))
                        {
                            zipLocal = localAoLado;
                            log?.Invoke($"[1/5] Usando pacote local encontrado: {zipLocal}");
                        }
                        else
                        {
                            string tempDir = Path.Combine(Path.GetTempPath(), "SuporteInfocenter_FB");
                            Directory.CreateDirectory(tempDir);
                            zipLocal = Path.Combine(tempDir, "Firebird_5_0.zip");
                            apagarZipTemp = true;

                            log?.Invoke("[1/5] Baixando Firebird 5.0 (Firebird_5_0.zip) do repositório Suporte Infocenter...");
                            await _downloadService.BaixarArquivoAsync(
                                AppConstants.UrlFirebirdZip,
                                zipLocal,
                                "Baixando Firebird 5.0 (.zip)",
                                progresso,
                                ct);
                        }
                    }

                    if (!File.Exists(zipLocal))
                        throw new FileNotFoundException("Pacote Firebird_5_0.zip não encontrado: " + zipLocal);

                    log?.Invoke($"[1/5] Extraindo Firebird 5.0 para '{destinoDir}'...");
                    progresso?.Report(new ProgressoOperacao { Titulo = "Firebird 5.0", Detalhe = "Etapa 1/5 • Extraindo arquivos...", Indeterminado = true });

                    await Task.Run(() =>
                    {
                        if (!Directory.Exists(destinoDir))
                            Directory.CreateDirectory(destinoDir);

                        using (var archive = ZipFile.OpenRead(zipLocal))
                        {
                            foreach (var entry in archive.Entries)
                            {
                                ct.ThrowIfCancellationRequested();
                                string destFile = Path.GetFullPath(Path.Combine(destinoDir, entry.FullName));
                                if (string.IsNullOrEmpty(entry.Name))
                                {
                                    Directory.CreateDirectory(destFile);
                                    continue;
                                }
                                string dir = Path.GetDirectoryName(destFile);
                                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                                entry.ExtractToFile(destFile, true);
                            }
                        }

                        // Restaura WOW64\icudt63l.dat deduplicado, se a pasta WOW64 existir
                        string icuRoot = Path.Combine(destinoDir, "icudt63l.dat");
                        string wow64Dir = Path.Combine(destinoDir, "WOW64");
                        string icuWow = Path.Combine(wow64Dir, "icudt63l.dat");
                        if (File.Exists(icuRoot) && Directory.Exists(wow64Dir) && !File.Exists(icuWow))
                        {
                            File.Copy(icuRoot, icuWow, true);
                        }
                    }, ct);

                    if (apagarZipTemp)
                    {
                        try { File.Delete(zipLocal); } catch { }
                    }
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(origemLocal) || !Directory.Exists(origemLocal))
                    throw new DirectoryNotFoundException("O diretório de origem do Firebird não existe: " + origemLocal);

                log?.Invoke($"[1/5] Copiando arquivos de '{origemLocal}' para '{destinoDir}'...");
                progresso?.Report(new ProgressoOperacao { Titulo = "Duplicar Firebird", Detalhe = "Etapa 1/5 • Copiando arquivos...", Indeterminado = true });
                await Task.Run(() => CopiarDiretorio(origemLocal, destinoDir, ct), ct);
            }

            // Etapa 2: Configurar firebird.conf
            string confFile = Path.Combine(destinoDir, "firebird.conf");
            if (!File.Exists(confFile))
                throw new FileNotFoundException("Arquivo firebird.conf não encontrado em: " + confFile);

            log?.Invoke($"[2/5] Configurando firebird.conf (RemoteServicePort = {porta}{(dataTypeCompatibility30 ? ", DataTypeCompatibility = 3.0" : "")})...");
            progresso?.Report(new ProgressoOperacao { Titulo = "Configurando Firebird", Detalhe = $"Etapa 2/5 • Ajustando porta {porta}...", Percentual = 55 });

            await Task.Run(() =>
            {
                string conteudo = File.ReadAllText(confFile, Encoding.UTF8);
                conteudo = AtualizarChaveFirebirdConf(conteudo, "RemoteServicePort", porta.ToString());
                if (dataTypeCompatibility30)
                    conteudo = AtualizarChaveFirebirdConf(conteudo, "DataTypeCompatibility", "3.0");
                File.WriteAllText(confFile, conteudo, new UTF8Encoding(false));
            }, ct);

            // Etapa 3: Registrar serviço via instsvc.exe
            string instSvc = Path.Combine(destinoDir, "instsvc.exe");
            if (!File.Exists(instSvc))
                throw new FileNotFoundException("Executável instsvc.exe não encontrado em: " + instSvc);

            log?.Invoke($"[3/5] Registrando serviço do Windows ({nomeInstancia})...");
            progresso?.Report(new ProgressoOperacao { Titulo = "Configurando Firebird", Detalhe = "Etapa 3/5 • Registrando serviço...", Percentual = 70 });

            var resInstall = await ExecutarProcessoAsync(instSvc, $"install -name \"{nomeInstancia}\"", destinoDir, ct);
            if (resInstall.Item1 != 0)
                throw new InvalidOperationException($"Falha ao registrar serviço (código {resInstall.Item1}): {resInstall.Item2}");

            // Configurar recuperação automática (sc failure)
            string nomeServicoReal = ResolverNomeServicoReal(nomeInstancia);
            await ExecutarProcessoAsync("sc.exe", $"failure \"{nomeServicoReal}\" reset= 86400 actions= restart/60000/restart/60000/restart/60000", destinoDir, ct);

            // Etapa 4: Iniciar serviço
            log?.Invoke($"[4/5] Iniciando serviço ({nomeInstancia})...");
            progresso?.Report(new ProgressoOperacao { Titulo = "Configurando Firebird", Detalhe = "Etapa 4/5 • Iniciando serviço...", Percentual = 85 });

            var resStart = await ExecutarProcessoAsync(instSvc, $"start -name \"{nomeInstancia}\"", destinoDir, ct);
            if (resStart.Item1 != 0)
                throw new InvalidOperationException($"Serviço registrado, mas falhou ao iniciar (código {resStart.Item1}): {resStart.Item2}");

            // Etapa 5: Liberar porta no Firewall
            if (liberarFirewall)
            {
                log?.Invoke($"[5/5] Liberando porta {porta} (TCP/UDP) no Firewall do Windows...");
                progresso?.Report(new ProgressoOperacao { Titulo = "Configurando Firebird", Detalhe = $"Etapa 5/5 • Liberando porta {porta} no Firewall...", Percentual = 95 });
                await LiberarPortaFirewallAsync(porta, ct);
            }
            else
            {
                log?.Invoke("[5/5] Regra de Firewall pulada conforme escolha do usuário.");
            }

            progresso?.Report(new ProgressoOperacao { Titulo = "Firebird pronto!", Detalhe = $"Instância {nomeInstancia} rodando na porta {porta}", Percentual = 100 });
            log?.Invoke($"SUCESSO! Firebird configurado e rodando na porta {porta} (Instância: {nomeInstancia}).");
        }

        private string ResolverNomeServicoReal(string nomeInstancia)
        {
            try
            {
                var sc = ServiceController.GetServices().FirstOrDefault(s =>
                    s.ServiceName.Equals("FirebirdServer" + nomeInstancia, StringComparison.OrdinalIgnoreCase) ||
                    s.ServiceName.Equals(nomeInstancia, StringComparison.OrdinalIgnoreCase));
                return sc != null ? sc.ServiceName : "FirebirdServer" + nomeInstancia;
            }
            catch
            {
                return "FirebirdServer" + nomeInstancia;
            }
        }

        public static async Task LiberarPortaFirewallAsync(int porta, CancellationToken ct)
        {
            string[] cmds =
            {
                $"advfirewall firewall delete rule name=\"up-TCP-{porta}\"",
                $"advfirewall firewall delete rule name=\"up-UDP-{porta}\"",
                $"advfirewall firewall add rule name=\"up-TCP-{porta}\" action=allow protocol=TCP dir=in localport={porta}",
                $"advfirewall firewall add rule name=\"up-UDP-{porta}\" action=allow protocol=UDP dir=in localport={porta}",
                $"advfirewall firewall add rule name=\"up-TCP-{porta}\" action=allow protocol=TCP dir=out localport={porta}",
                $"advfirewall firewall add rule name=\"up-UDP-{porta}\" action=allow protocol=UDP dir=out localport={porta}"
            };

            foreach (string args in cmds)
                await ExecutarProcessoAsync("netsh.exe", args, Environment.SystemDirectory, ct);
        }

        private static string AtualizarChaveFirebirdConf(string conteudo, string chave, string valor)
        {
            var regex = new Regex($@"^\s*#?\s*{Regex.Escape(chave)}\s*=.*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            if (regex.IsMatch(conteudo))
            {
                // Substitui apenas a primeira ocorrência para não mexer em exemplos comentados repetidos
                return regex.Replace(conteudo, $"{chave} = {valor}", 1);
            }
            return conteudo.TrimEnd() + Environment.NewLine + $"{chave} = {valor}" + Environment.NewLine;
        }

        private static void CopiarDiretorio(string origem, string destino, CancellationToken ct)
        {
            if (!Directory.Exists(destino))
                Directory.CreateDirectory(destino);

            foreach (string file in Directory.GetFiles(origem))
            {
                ct.ThrowIfCancellationRequested();
                string fn = Path.GetFileName(file);
                if (fn.Equals("firebird.log", StringComparison.OrdinalIgnoreCase) ||
                    fn.StartsWith("unins000", StringComparison.OrdinalIgnoreCase))
                    continue;

                File.Copy(file, Path.Combine(destino, fn), true);
            }

            foreach (string dir in Directory.GetDirectories(origem))
            {
                ct.ThrowIfCancellationRequested();
                string dn = Path.GetFileName(dir);
                CopiarDiretorio(dir, Path.Combine(destino, dn), ct);
            }
        }

        private static string ObterCaminhoServicoWmi(string serviceName)
        {
            try
            {
                string escaped = serviceName.Replace("'", "\\'");
                using (var searcher = new ManagementObjectSearcher($"SELECT PathName FROM Win32_Service WHERE Name = '{escaped}'"))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        string pathName = obj["PathName"]?.ToString()?.Trim();
                        if (string.IsNullOrEmpty(pathName)) continue;

                        var m = Regex.Match(pathName, "^\"([^\"]+)\"");
                        if (m.Success) return m.Groups[1].Value;
                        return pathName.Split(' ')[0];
                    }
                }
            }
            catch { }
            return "";
        }

        public static int LerPortaFirebirdConf(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return 3050;
            string conf = Path.Combine(dir, "firebird.conf");
            if (!File.Exists(conf)) return 3050;

            try
            {
                foreach (string line in File.ReadAllLines(conf))
                {
                    string t = line.Trim();
                    if (t.StartsWith("#") || string.IsNullOrEmpty(t)) continue;
                    var m = Regex.Match(t, @"^RemoteServicePort\s*=\s*(\d+)", RegexOptions.IgnoreCase);
                    if (m.Success && int.TryParse(m.Groups[1].Value, out int porta))
                        return porta;
                }
            }
            catch { }
            return 3050;
        }

        private static string ObterVersaoFirebird(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return "";
            string exe = Path.Combine(dir, "firebird.exe");
            if (!File.Exists(exe)) exe = Path.Combine(dir, "fbserver.exe");
            if (!File.Exists(exe)) return "";
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exe);
                return info.FileVersion ?? "";
            }
            catch { return ""; }
        }

        public static HashSet<int> ObterPortasTcpEscutando()
        {
            var set = new HashSet<int>();
            try
            {
                var props = IPGlobalProperties.GetIPGlobalProperties();
                foreach (var ep in props.GetActiveTcpListeners())
                    set.Add(ep.Port);
            }
            catch { }
            return set;
        }

        public static async Task<Tuple<int, string>> ExecutarProcessoAsync(string exe, string args, string workDir, CancellationToken ct)
        {
            return await Task.Run(() =>
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    WorkingDirectory = string.IsNullOrEmpty(workDir) ? Environment.SystemDirectory : workDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using (var proc = Process.Start(psi))
                {
                    string stdout = proc.StandardOutput.ReadToEnd();
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit();
                    string combined = (stdout + " " + stderr).Trim();
                    return Tuple.Create(proc.ExitCode, combined);
                }
            }, ct);
        }
    }
}
