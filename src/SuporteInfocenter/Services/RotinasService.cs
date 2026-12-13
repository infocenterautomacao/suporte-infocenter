using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Services
{
    public class RotinasService
    {
        private readonly DownloadService _downloadService;

        public RotinasService(DownloadService downloadService)
        {
            _downloadService = downloadService;
        }

        public async Task<int> CopiarCertificadosEImagensAsync(
            string pastaDestino,
            string pastaUpLocal,
            Action<string> log,
            IProgress<ProgressoOperacao> progresso,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(pastaDestino))
                pastaDestino = pastaUpLocal;

            string confIni = Path.Combine(pastaUpLocal, "CONF.INI");
            string configArqIni = Path.Combine(pastaUpLocal, "CONFIGARQUIVOS.INI");

            if (!File.Exists(confIni))
                throw new FileNotFoundException($"Arquivo CONF.INI não encontrado em {confIni}.");

            string srv = "";
            foreach (string line in File.ReadAllLines(confIni))
            {
                if (line.TrimStart().StartsWith("SRV=", StringComparison.OrdinalIgnoreCase))
                {
                    srv = line.Substring(line.IndexOf('=') + 1).Trim();
                    break;
                }
            }

            if (string.IsNullOrEmpty(srv))
                throw new InvalidOperationException("Chave SRV= não encontrada no arquivo CONF.INI.");

            string origem = "";
            if (srv.Equals("localhost", StringComparison.OrdinalIgnoreCase) || srv == "127.0.0.1")
            {
                log?.Invoke("Servidor local detectado no CONF.INI. Lendo CONFIGARQUIVOS.INI...");
                if (!File.Exists(configArqIni))
                    throw new FileNotFoundException($"Arquivo CONFIGARQUIVOS.INI não encontrado em {configArqIni}.");

                foreach (string line in File.ReadAllLines(configArqIni))
                {
                    if (line.TrimStart().StartsWith("exeremoto=", StringComparison.OrdinalIgnoreCase))
                    {
                        string exeRemoto = line.Substring(line.IndexOf('=') + 1).Trim();
                        origem = Path.GetDirectoryName(exeRemoto);
                        break;
                    }
                }
            }
            else
            {
                log?.Invoke($"Servidor de rede detectado no CONF.INI: {srv}");
                origem = $@"\\{srv}\upsystem";
            }

            if (string.IsNullOrWhiteSpace(origem) || !Directory.Exists(origem))
                throw new DirectoryNotFoundException($"Pasta de origem inacessível ou inexistente: {origem}");

            if (!Directory.Exists(pastaDestino))
                Directory.CreateDirectory(pastaDestino);

            log?.Invoke($"Origem: {origem} → Destino: {pastaDestino}");
            progresso?.Report(new ProgressoOperacao { Titulo = "Certificados e Imagens", Detalhe = "Buscando arquivos...", Indeterminado = true });

            string[] exts = { ".pfx", ".png", ".jpg", ".jpeg" };
            int copiados = 0;

            await Task.Run(() =>
            {
                var arquivos = Directory.GetFiles(origem)
                    .Where(f => exts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .ToList();

                for (int i = 0; i < arquivos.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string arq = arquivos[i];
                    string nome = Path.GetFileName(arq);
                    string dest = Path.Combine(pastaDestino, nome);

                    bool precisaCopiar = !File.Exists(dest) ||
                                         File.GetLastWriteTimeUtc(arq) > File.GetLastWriteTimeUtc(dest);
                    if (precisaCopiar)
                    {
                        File.Copy(arq, dest, true);
                        copiados++;
                        log?.Invoke($"Copiado: {nome}");
                    }

                    double pct = arquivos.Count > 0 ? ((i + 1) * 100.0 / arquivos.Count) : 100;
                    progresso?.Report(new ProgressoOperacao
                    {
                        Titulo = "Certificados e Imagens",
                        Detalhe = $"{i + 1}/{arquivos.Count} verificados ({copiados} copiados)",
                        Percentual = pct
                    });
                }
            }, ct);

            log?.Invoke($"Varredura concluída: {copiados} arquivo(s) copiado(s)/atualizado(s).");
            return copiados;
        }

        public async Task AplicarPermissoesPortasCompartilhamentoAsync(
            string pastaUp,
            Action<string> log,
            IProgress<ProgressoOperacao> progresso,
            CancellationToken ct)
        {
            if (!Directory.Exists(pastaUp))
                throw new DirectoryNotFoundException($"A pasta '{pastaUp}' não existe.");

            // 1. Permissões via SIDs universais (funciona em Windows PT-BR e EN-US!)
            log?.Invoke($"[1/5] Aplicando permissões de Controle Total em {pastaUp}...");
            progresso?.Report(new ProgressoOperacao { Titulo = "Permissões e Portas ERP", Detalhe = "1/5 • Aplicando permissões na pasta...", Percentual = 15 });

            string[] sids =
            {
                "*S-1-1-0",      // Todos / Everyone
                "*S-1-5-32-545", // Usuários / Users
                "*S-1-5-2",      // Rede / Network
                "*S-1-5-32-544", // Administradores / Administrators
                "*S-1-5-18",     // SISTEMA / SYSTEM
                "*S-1-5-11"      // Usuários Autenticados / Authenticated Users
            };

            foreach (string sid in sids)
            {
                ct.ThrowIfCancellationRequested();
                await FirebirdService.ExecutarProcessoAsync("icacls.exe", $"\"{pastaUp}\" /grant {sid}:(OI)(CI)F /T /C /Q", Environment.SystemDirectory, ct);
            }
            await FirebirdService.ExecutarProcessoAsync("icacls.exe", $"\"{pastaUp}\" /inheritance:r", Environment.SystemDirectory, ct);
            log?.Invoke("Permissões aplicadas com sucesso.");

            // 2. Compartilhamento de rede
            log?.Invoke("[2/5] Configurando compartilhamento de rede 'UpSystem'...");
            progresso?.Report(new ProgressoOperacao { Titulo = "Permissões e Portas ERP", Detalhe = "2/5 • Compartilhando pasta na rede...", Percentual = 35 });

            await FirebirdService.ExecutarProcessoAsync("net.exe", "share UpSystem /delete /y", Environment.SystemDirectory, ct);
            var resShare = await FirebirdService.ExecutarProcessoAsync("net.exe", $"share UpSystem=\"{pastaUp}\" /grant:Todos,FULL", Environment.SystemDirectory, ct);
            if (resShare.Item1 != 0)
            {
                // Fallback para Windows em inglês
                await FirebirdService.ExecutarProcessoAsync("net.exe", $"share UpSystem=\"{pastaUp}\" /grant:Everyone,FULL", Environment.SystemDirectory, ct);
            }
            log?.Invoke("Compartilhamento 'UpSystem' configurado.");

            // 3. Portas no Firewall
            log?.Invoke("[3/5] Liberando portas 3050, 8082, 2018, 7079 e 1080 no Firewall...");
            progresso?.Report(new ProgressoOperacao { Titulo = "Permissões e Portas ERP", Detalhe = "3/5 • Liberando portas no Firewall...", Percentual = 60 });

            int[] portas = { 3050, 8082, 2018, 7079, 1080 };
            foreach (int porta in portas)
            {
                ct.ThrowIfCancellationRequested();
                await FirebirdService.LiberarPortaFirewallAsync(porta, ct);
            }
            log?.Invoke("Regras de Firewall aplicadas (TCP/UDP entrada e saída).");

            // 4. Exclusões no Windows Defender
            log?.Invoke("[4/5] Adicionando exclusões ao Windows Defender...");
            progresso?.Report(new ProgressoOperacao { Titulo = "Permissões e Portas ERP", Detalhe = "4/5 • Adicionando exclusões no Defender...", Percentual = 80 });

            string psCmd = $"-NoProfile -Command \"Add-MpPreference -ExclusionPath 'C:\\Program Files (x86)\\MasterRemote','C:\\ProgramData\\MasterRemote','{pastaUp}'\"";
            await FirebirdService.ExecutarProcessoAsync("powershell.exe", psCmd, Environment.SystemDirectory, ct);
            log?.Invoke("Exclusões do Windows Defender aplicadas.");

            // 5. Recuperação automática de serviços
            log?.Invoke("[5/5] Configurando ações de recuperação automática (Firebird e Spooler)...");
            progresso?.Report(new ProgressoOperacao { Titulo = "Permissões e Portas ERP", Detalhe = "5/5 • Configurando recuperação de serviços...", Percentual = 95 });

            var servicosRecuperar = new List<string> { "Spooler" };
            try
            {
                foreach (var sc in ServiceController.GetServices())
                {
                    if (sc.ServiceName.IndexOf("Firebird", StringComparison.OrdinalIgnoreCase) >= 0)
                        servicosRecuperar.Add(sc.ServiceName);
                }
            }
            catch { servicosRecuperar.Add("FirebirdServerDefaultInstance"); }

            foreach (string srv in servicosRecuperar.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                await FirebirdService.ExecutarProcessoAsync("sc.exe", $"failure \"{srv}\" reset= 86400 actions= restart/60000/restart/60000/restart/60000", Environment.SystemDirectory, ct);
            }

            progresso?.Report(new ProgressoOperacao { Titulo = "Permissões e Portas ERP", Detalhe = "Concluído com sucesso!", Percentual = 100 });
            log?.Invoke("Rotina de Permissões, Portas, Compartilhamento e Defender finalizada com sucesso!");
        }

        public async Task InstalarServicoForcaVendasNssmAsync(
            string pastaForca,
            string nomeServico,
            Action<string> log,
            IProgress<ProgressoOperacao> progresso,
            CancellationToken ct)
        {
            if (!Directory.Exists(pastaForca))
                throw new DirectoryNotFoundException($"Pasta não encontrada: {pastaForca}");

            string exeApp = Path.Combine(pastaForca, "ServidorForcaVendas.exe");
            if (!File.Exists(exeApp))
                throw new FileNotFoundException($"Executável ServidorForcaVendas.exe não encontrado em: {pastaForca}");

            bool jaExiste = ServiceController.GetServices().Any(s =>
                s.ServiceName.Equals(nomeServico, StringComparison.OrdinalIgnoreCase));
            if (jaExiste)
                throw new InvalidOperationException($"Já existe um serviço chamado '{nomeServico}'. Escolha outro nome.");

            string nssmPath = Path.Combine(pastaForca, "nssm.exe");
            if (!File.Exists(nssmPath))
            {
                string nssmLocal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dependencias", "nssm.exe");
                if (File.Exists(nssmLocal))
                {
                    File.Copy(nssmLocal, nssmPath, true);
                    log?.Invoke("nssm.exe copiado da pasta local de dependências.");
                }
                else
                {
                    log?.Invoke("Baixando nssm.exe do repositório Suporte Infocenter...");
                    await _downloadService.BaixarArquivoAsync(AppConstants.UrlNssm, nssmPath, "Baixando NSSM", progresso, ct);
                }
            }

            progresso?.Report(new ProgressoOperacao { Titulo = "Serviço Força de Vendas", Detalhe = $"Instalando serviço {nomeServico}...", Indeterminado = true });
            log?.Invoke($"Registrando serviço '{nomeServico}' via NSSM...");

            var resInst = await FirebirdService.ExecutarProcessoAsync(nssmPath, $"install \"{nomeServico}\" \"{exeApp}\"", pastaForca, ct);
            if (resInst.Item1 != 0)
                throw new InvalidOperationException($"Falha ao instalar serviço via NSSM (código {resInst.Item1}): {resInst.Item2}");

            await FirebirdService.ExecutarProcessoAsync(nssmPath, $"set \"{nomeServico}\" AppDirectory \"{pastaForca}\"", pastaForca, ct);
            await FirebirdService.ExecutarProcessoAsync(nssmPath, $"set \"{nomeServico}\" Start SERVICE_AUTO_START", pastaForca, ct);
            await FirebirdService.ExecutarProcessoAsync("sc.exe", $"failure \"{nomeServico}\" reset= 86400 actions= restart/60000/restart/60000/restart/60000", pastaForca, ct);

            log?.Invoke($"Iniciando serviço '{nomeServico}'...");
            var resStart = await FirebirdService.ExecutarProcessoAsync("net.exe", $"start \"{nomeServico}\"", pastaForca, ct);
            if (resStart.Item1 != 0)
                throw new InvalidOperationException($"Serviço instalado, mas falhou ao iniciar: {resStart.Item2}");

            progresso?.Report(new ProgressoOperacao { Titulo = "Serviço Força de Vendas", Detalhe = $"Serviço '{nomeServico}' em execução!", Percentual = 100 });
            log?.Invoke($"Serviço '{nomeServico}' instalado e iniciado com sucesso!");
        }
    }
}
