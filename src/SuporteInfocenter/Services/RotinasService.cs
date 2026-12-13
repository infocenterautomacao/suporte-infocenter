using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Services
{
    public class ResultadoPdvOff
    {
        public int ArquivosCopiados { get; set; }
        public string PastaPdvOff { get; set; }
        public string PastaDados { get; set; }
        public bool BaseDadosJaExiste { get; set; }
        public bool AtalhosCriados { get; set; }
    }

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

        public string DetectarExeRemotoOrigem(string pastaOrigem)
        {
            if (string.IsNullOrWhiteSpace(pastaOrigem))
                return @"C:\UpSystem\UpSystem.exe";

            try
            {
                string cfgArq = Path.Combine(pastaOrigem, "ConfigArquivos.ini");
                if (File.Exists(cfgArq))
                {
                    foreach (string line in File.ReadAllLines(cfgArq))
                    {
                        string t = line.Trim();
                        if (t.StartsWith("exeRemoto=", StringComparison.OrdinalIgnoreCase))
                        {
                            string val = t.Substring(t.IndexOf('=') + 1).Trim();
                            if (!string.IsNullOrWhiteSpace(val)) return val;
                        }
                    }
                }

                string confIni = Path.Combine(pastaOrigem, "Conf.INI");
                if (File.Exists(confIni))
                {
                    foreach (string line in File.ReadAllLines(confIni))
                    {
                        string t = line.Trim();
                        if (t.StartsWith("SRV=", StringComparison.OrdinalIgnoreCase))
                        {
                            string srv = t.Substring(t.IndexOf('=') + 1).Trim();
                            if (!string.IsNullOrWhiteSpace(srv) &&
                                !srv.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
                                !srv.Equals("LOCAL", StringComparison.OrdinalIgnoreCase) &&
                                srv != "127.0.0.1")
                            {
                                return $@"\\{srv}\UpSystem\UpSystem.exe";
                            }
                        }
                    }
                }
            }
            catch { }

            return Path.Combine(pastaOrigem, "UpSystem.exe");
        }

        public async Task<ResultadoPdvOff> ConfigurarPdvOffAsync(
            string pastaOrigem,
            string pastaDestino,
            string exeRemoto,
            bool criarAtalhos,
            bool sobrescreverExistentes,
            Action<string> log,
            IProgress<ProgressoOperacao> progresso,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(pastaOrigem) || !Directory.Exists(pastaOrigem))
                throw new DirectoryNotFoundException($"A pasta de origem do UpSystem não existe: {pastaOrigem}");

            if (string.IsNullOrWhiteSpace(pastaDestino))
                pastaDestino = Path.Combine(pastaOrigem, "PDV_OFF");

            string pastaDados = Path.Combine(pastaOrigem, "Dados");
            int copiados = 0;
            bool atalhosOk = false;

            await Task.Run(() =>
            {
                Directory.CreateDirectory(pastaDestino);
                Directory.CreateDirectory(pastaDados);

                // 1. Selecionar arquivos da raiz da origem: UpSystem.exe, Iniciar.Exe, *.dll, *.ini e imagens/ícones
                string[] extsPermitidas = { ".dll", ".ini", ".ico", ".png", ".jpg", ".jpeg", ".bmp" };
                string[] exesPermitidos = { "upsystem.exe", "iniciar.exe" };

                var arquivosOrigem = Directory.GetFiles(pastaOrigem)
                    .Where(f =>
                    {
                        string fn = Path.GetFileName(f).ToLowerInvariant();
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        return extsPermitidas.Contains(ext) || exesPermitidos.Contains(fn);
                    })
                    .ToList();

                log?.Invoke($"[1/3] Copiando arquivos de '{pastaOrigem}' para '{pastaDestino}' ({arquivosOrigem.Count} arquivo(s) elegíveis)...");

                for (int i = 0; i < arquivosOrigem.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string srcFile = arquivosOrigem[i];
                    string fn = Path.GetFileName(srcFile);
                    string dstFile = Path.Combine(pastaDestino, fn);

                    if (sobrescreverExistentes || !File.Exists(dstFile))
                    {
                        File.Copy(srcFile, dstFile, true);
                        copiados++;
                    }

                    double pct = arquivosOrigem.Count > 0 ? ((i + 1) * 70.0 / arquivosOrigem.Count) : 70;
                    progresso?.Report(new ProgressoOperacao
                    {
                        Titulo = "Configurando PDV OFF",
                        Detalhe = $"Copiando arquivos ({i + 1}/{arquivosOrigem.Count})...",
                        Percentual = pct
                    });
                }

                log?.Invoke($"Arquivos copiados para PDV_OFF: {copiados}.");

                // 2. Configurar Conf.INI e ConfigArquivos.ini dentro de PDV_OFF
                progresso?.Report(new ProgressoOperacao
                {
                    Titulo = "Configurando PDV OFF",
                    Detalhe = "Gravando Conf.INI e ConfigArquivos.ini...",
                    Percentual = 82
                });

                string imgLogin = File.Exists(Path.Combine(pastaDestino, "loginpdvoff.png"))
                    ? Path.Combine(pastaDestino, "loginpdvoff.png")
                    : Path.Combine(pastaDestino, "login.png");

                string iconePath = File.Exists(Path.Combine(pastaOrigem, "Icone-PDV-OFF.ico"))
                    ? Path.Combine(pastaOrigem, "Icone-PDV-OFF.ico")
                    : (File.Exists(Path.Combine(pastaDestino, "Icone-PDV-OFF.ico"))
                        ? Path.Combine(pastaDestino, "Icone-PDV-OFF.ico")
                        : Path.Combine(pastaOrigem, "icone.ico"));

                string confPdvPath = Path.Combine(pastaDestino, "Conf.INI");
                AtualizarIni(confPdvPath, new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["BASE"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["SRV"] = "LOCAL",
                        ["BNC"] = Path.Combine(pastaDados, "DADOS.FDB"),
                        ["TIPO_ESTACAO"] = "PDV SUPER",
                        ["LIB"] = Path.Combine(pastaOrigem, "fbclient.dll"),
                        ["IMAGEM"] = imgLogin,
                        ["ICONE"] = iconePath,
                        ["TITULO"] = "Infocenter ERP"
                    },
                    ["PDV"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["TIPO_TELA"] = "N"
                    }
                });
                log?.Invoke($"[2/3] Conf.INI configurado em: {confPdvPath}");

                string exeLocalPdv = Path.Combine(pastaDestino, "Upsystem.exe");
                string exeRemotoFinal = string.IsNullOrWhiteSpace(exeRemoto) ? DetectarExeRemotoOrigem(pastaOrigem) : exeRemoto.Trim();
                string cfgArqPdvPath = Path.Combine(pastaDestino, "ConfigArquivos.ini");
                AtualizarIni(cfgArqPdvPath, new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ARQUIVOS"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["exeLocal"] = exeLocalPdv,
                        ["exeRemoto"] = exeRemotoFinal,
                        ["BloqueiaVariosProcessos"] = "S"
                    }
                });
                log?.Invoke($"[2/3] ConfigArquivos.ini configurado em: {cfgArqPdvPath}");

                // 3. Criar atalhos opcionais "Infocenter PDV"
                if (criarAtalhos)
                {
                    progresso?.Report(new ProgressoOperacao
                    {
                        Titulo = "Configurando PDV OFF",
                        Detalhe = "Criando atalhos Infocenter PDV...",
                        Percentual = 94
                    });

                    string alvoExe = File.Exists(Path.Combine(pastaDestino, "Iniciar.Exe"))
                        ? Path.Combine(pastaDestino, "Iniciar.Exe")
                        : Path.Combine(pastaDestino, "UpSystem.exe");

                    string desktopPublico = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                    if (string.IsNullOrEmpty(desktopPublico) || !Directory.Exists(desktopPublico))
                        desktopPublico = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

                    string programasPublico = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
                    if (string.IsNullOrEmpty(programasPublico) || !Directory.Exists(programasPublico))
                        programasPublico = Environment.GetFolderPath(Environment.SpecialFolder.Programs);

                    bool ok1 = CriarAtalhoWindows(Path.Combine(desktopPublico, "Infocenter PDV.lnk"), alvoExe, pastaDestino, iconePath);
                    bool ok2 = CriarAtalhoWindows(Path.Combine(programasPublico, "Infocenter PDV.lnk"), alvoExe, pastaDestino, iconePath);
                    atalhosOk = ok1 || ok2;
                    log?.Invoke(atalhosOk
                        ? "[3/3] Atalho 'Infocenter PDV' criado na Área de Trabalho e Menu Iniciar."
                        : "[3/3] Aviso: não foi possível criar os atalhos automaticamente.");
                }
                else
                {
                    log?.Invoke("[3/3] Criação de atalhos pulada conforme escolha do usuário.");
                }

                progresso?.Report(new ProgressoOperacao
                {
                    Titulo = "PDV OFF Configurado",
                    Detalhe = "Arquivos e configurações aplicados com sucesso!",
                    Percentual = 100
                });
            }, ct);

            return new ResultadoPdvOff
            {
                ArquivosCopiados = copiados,
                PastaPdvOff = pastaDestino,
                PastaDados = pastaDados,
                BaseDadosJaExiste = File.Exists(Path.Combine(pastaDados, "DADOS.FDB")),
                AtalhosCriados = atalhosOk
            };
        }

        private static void AtualizarIni(string caminhoArquivo, Dictionary<string, Dictionary<string, string>> secoesAtualizar)
        {
            var linhas = File.Exists(caminhoArquivo)
                ? File.ReadAllLines(caminhoArquivo, Encoding.Default).ToList()
                : new List<string>();

            foreach (var secPair in secoesAtualizar)
            {
                string secaoAlvo = secPair.Key;
                int inicioSecao = -1;
                int fimSecao = linhas.Count;

                for (int i = 0; i < linhas.Count; i++)
                {
                    string t = linhas[i].Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        string nomeSec = t.Substring(1, t.Length - 2).Trim();
                        if (inicioSecao == -1 && nomeSec.Equals(secaoAlvo, StringComparison.OrdinalIgnoreCase))
                        {
                            inicioSecao = i;
                        }
                        else if (inicioSecao != -1)
                        {
                            fimSecao = i;
                            break;
                        }
                    }
                }

                if (inicioSecao == -1)
                {
                    if (linhas.Count > 0 && !string.IsNullOrWhiteSpace(linhas[linhas.Count - 1]))
                        linhas.Add("");
                    linhas.Add($"[{secaoAlvo}]");
                    foreach (var kv in secPair.Value)
                        linhas.Add($"{kv.Key}={kv.Value}");
                }
                else
                {
                    foreach (var kv in secPair.Value)
                    {
                        bool encontrou = false;
                        for (int i = inicioSecao + 1; i < fimSecao; i++)
                        {
                            string t = linhas[i].Trim();
                            if (t.StartsWith(kv.Key + "=", StringComparison.OrdinalIgnoreCase))
                            {
                                linhas[i] = $"{kv.Key}={kv.Value}";
                                encontrou = true;
                                break;
                            }
                        }
                        if (!encontrou)
                        {
                            linhas.Insert(fimSecao, $"{kv.Key}={kv.Value}");
                            fimSecao++;
                        }
                    }
                }
            }

            File.WriteAllLines(caminhoArquivo, linhas, Encoding.Default);
        }

        private static bool CriarAtalhoWindows(string caminhoLnk, string alvoExe, string workingDir, string iconePath)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return false;
                dynamic shell = Activator.CreateInstance(shellType);
                dynamic shortcut = shell.CreateShortcut(caminhoLnk);
                shortcut.TargetPath = alvoExe;
                shortcut.WorkingDirectory = workingDir;
                if (!string.IsNullOrEmpty(iconePath) && File.Exists(iconePath))
                    shortcut.IconLocation = iconePath + ",0";
                shortcut.Description = "Infocenter PDV (PDV OFF)";
                shortcut.Save();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
