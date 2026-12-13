using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Services
{
    public class CheckupService
    {
        private readonly UpdaterService _updater;
        private readonly FirebirdService _firebird;
        private readonly NetTimeService _netTime;
        private readonly UacService _uac;

        public CheckupService(UpdaterService updater, FirebirdService firebird, NetTimeService netTime, UacService uac)
        {
            _updater = updater;
            _firebird = firebird;
            _netTime = netTime;
            _uac = uac;
        }

        public async Task<List<ItemCheckup>> ExecutarVarreduraAsync(IProgress<ProgressoOperacao> progresso, CancellationToken ct)
        {
            return await Task.Run(() =>
            {
                var itens = new List<ItemCheckup>();

                // 1. Privilégio de Administrador
                progresso?.Report(new ProgressoOperacao { Titulo = "Checkup do Ambiente", Detalhe = "Verificando privilégios e UAC...", Percentual = 10 });
                bool isAdmin = VerificarAdministrador();
                itens.Add(new ItemCheckup
                {
                    Categoria = "Sistema",
                    Titulo = "Privilégio de Administrador",
                    Detalhe = isAdmin ? "Executando com elevação de Administrador." : "Sem privilégio de Administrador — algumas correções podem falhar.",
                    Status = isAdmin ? StatusCheckup.Ok : StatusCheckup.Erro
                });

                // 2. UAC
                var uacSt = _uac.ObterStatus();
                itens.Add(new ItemCheckup
                {
                    Categoria = "Sistema",
                    Titulo = "Controle de Conta de Usuário (UAC)",
                    Detalhe = uacSt.Descricao,
                    Status = uacSt.Ativado ? StatusCheckup.Atencao : StatusCheckup.Ok,
                    AcaoChave = uacSt.Ativado ? "DESABILITAR_UAC" : null,
                    AcaoTexto = uacSt.Ativado ? "Desabilitar UAC" : null
                });

                // 3. NetTime
                progresso?.Report(new ProgressoOperacao { Titulo = "Checkup do Ambiente", Detalhe = "Verificando NetTime (NTP)...", Percentual = 22 });
                var ntSt = _netTime.ObterStatus();
                itens.Add(new ItemCheckup
                {
                    Categoria = "Sistema",
                    Titulo = "Sincronizador de Hora (NetTime)",
                    Detalhe = $"{ntSt.StatusTexto} • Hora local: {DateTime.Now:dd/MM/yyyy HH:mm:ss}",
                    Status = ntSt.ServicoRodando ? StatusCheckup.Ok : (ntSt.Instalado ? StatusCheckup.Atencao : StatusCheckup.Atencao),
                    AcaoChave = ntSt.ServicoRodando ? null : (ntSt.Instalado ? "INICIAR_NETTIME" : "INSTALAR_NETTIME"),
                    AcaoTexto = ntSt.ServicoRodando ? null : (ntSt.Instalado ? "Iniciar Serviço" : "Instalar NetTime")
                });

                // 4. UpSystem & Versão
                progresso?.Report(new ProgressoOperacao { Titulo = "Checkup do Ambiente", Detalhe = "Verificando UpSystem e permissões...", Percentual = 38 });
                string pathUp = _updater.PathUp;
                bool upExiste = Directory.Exists(pathUp) && File.Exists(Path.Combine(pathUp, "UpSystem.exe"));
                string verUp = _updater.ObterTextoVersaoLocal("UpSystem");
                int procsUp = Process.GetProcessesByName("UpSystem").Length;
                itens.Add(new ItemCheckup
                {
                    Categoria = "UpSystem",
                    Titulo = "Instalação UpSystem",
                    Detalhe = upExiste
                        ? $"Encontrado em {pathUp} • Versão: {verUp} • {procsUp} instância(s) em execução"
                        : $"UpSystem.exe não encontrado em {pathUp}",
                    Status = upExiste ? StatusCheckup.Ok : StatusCheckup.Erro
                });

                // 5. Permissões da pasta UpSystem
                if (Directory.Exists(pathUp))
                {
                    bool permOk = VerificarPermissaoTodosFull(pathUp);
                    itens.Add(new ItemCheckup
                    {
                        Categoria = "UpSystem",
                        Titulo = "Permissões da Pasta UpSystem",
                        Detalhe = permOk
                            ? $"Grupo 'Todos' possui Controle Total em {pathUp}."
                            : $"Grupo 'Todos' sem Controle Total detectado em {pathUp}.",
                        Status = permOk ? StatusCheckup.Ok : StatusCheckup.Atencao,
                        AcaoChave = permOk ? null : "APLICAR_PERMISSOES",
                        AcaoTexto = permOk ? null : "Corrigir Permissões/Portas"
                    });

                    // 6. Compartilhamento de rede UpSystem
                    bool shareOk = VerificarCompartilhamento("UpSystem");
                    itens.Add(new ItemCheckup
                    {
                        Categoria = "UpSystem",
                        Titulo = "Compartilhamento de Rede (UpSystem)",
                        Detalhe = shareOk
                            ? $"Compartilhamento \\\\{Environment.MachineName}\\UpSystem ativo."
                            : "Compartilhamento 'UpSystem' não está configurado.",
                        Status = shareOk ? StatusCheckup.Ok : StatusCheckup.Atencao,
                        AcaoChave = shareOk ? null : "APLICAR_PERMISSOES",
                        AcaoTexto = shareOk ? null : "Configurar Agora"
                    });
                }

                // 7. Força de Vendas
                progresso?.Report(new ProgressoOperacao { Titulo = "Checkup do Ambiente", Detalhe = "Verificando Força de Vendas...", Percentual = 55 });
                string pathForca = _updater.PathForca;
                bool forcaExe = Directory.Exists(pathForca) && Directory.GetFiles(pathForca, "ServidorForcaVendas*.exe").Length > 0;
                string verForca = _updater.ObterTextoVersaoLocal("ServidorForcaVendas");
                var servsForca = ServiceController.GetServices()
                    .Where(s => s.ServiceName.IndexOf("Forca", StringComparison.OrdinalIgnoreCase) >= 0)
                    .ToList();
                var procsForca = Process.GetProcesses()
                    .Where(p => p.ProcessName.IndexOf("ForcaDeVendas", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                p.ProcessName.IndexOf("ServidorForcaVendas", StringComparison.OrdinalIgnoreCase) >= 0)
                    .ToList();

                string resumoForca;
                StatusCheckup stForca;
                if (!forcaExe && servsForca.Count == 0)
                {
                    resumoForca = $"Não detectado em {pathForca} nem como serviço Windows.";
                    stForca = StatusCheckup.Info;
                }
                else
                {
                    string srvDesc = servsForca.Count > 0
                        ? string.Join(", ", servsForca.Select(s => $"{s.ServiceName} ({s.Status})"))
                        : "sem serviço Windows";
                    resumoForca = $"Versão: {verForca} • Serviços: {srvDesc} • Processos app: {procsForca.Count}";
                    bool rodando = servsForca.Any(s => s.Status == ServiceControllerStatus.Running) || procsForca.Count > 0;
                    stForca = rodando ? StatusCheckup.Ok : StatusCheckup.Atencao;
                }

                itens.Add(new ItemCheckup
                {
                    Categoria = "Força de Vendas",
                    Titulo = "Servidor Força de Vendas",
                    Detalhe = resumoForca,
                    Status = stForca
                });

                // 8. Firebird
                progresso?.Report(new ProgressoOperacao { Titulo = "Checkup do Ambiente", Detalhe = "Verificando instâncias Firebird...", Percentual = 70 });
                var instanciasFb = _firebird.DetectarInstancias();
                if (instanciasFb.Count == 0)
                {
                    itens.Add(new ItemCheckup
                    {
                        Categoria = "Firebird",
                        Titulo = "Instâncias Firebird",
                        Detalhe = "Nenhum serviço Firebird encontrado neste computador.",
                        Status = StatusCheckup.Erro,
                        AcaoChave = "ABRIR_FIREBIRD",
                        AcaoTexto = "Instalar Firebird 5.0"
                    });
                }
                else
                {
                    foreach (var fb in instanciasFb)
                    {
                        bool okFb = fb.Status.Equals("Running", StringComparison.OrdinalIgnoreCase) && fb.PortaEscutando;
                        itens.Add(new ItemCheckup
                        {
                            Categoria = "Firebird",
                            Titulo = $"{fb.DisplayName} (Porta {fb.Porta})",
                            Detalhe = $"Serviço: {fb.NomeServico} ({fb.Status}) • Porta {fb.Porta}: {(fb.PortaEscutando ? "Escutando" : "Fechada")} • Versão: {(string.IsNullOrEmpty(fb.Versao) ? "N/D" : fb.Versao)} • Pasta: {fb.Diretorio}",
                            Status = okFb ? StatusCheckup.Ok : StatusCheckup.Atencao
                        });
                    }
                }

                // 9. Firewall e Portas
                progresso?.Report(new ProgressoOperacao { Titulo = "Checkup do Ambiente", Detalhe = "Verificando regras de Firewall...", Percentual = 84 });
                int[] portasPadrao = { 3050, 8082, 2018, 7079, 1080 };
                var portasFaltando = VerificarPortasFirewallFaltando(portasPadrao);
                itens.Add(new ItemCheckup
                {
                    Categoria = "Rede & Firewall",
                    Titulo = "Portas ERP no Firewall (3050, 8082, 2018, 7079, 1080)",
                    Detalhe = portasFaltando.Count == 0
                        ? "Todas as regras padrão (up-TCP/UDP) encontradas no Firewall do Windows."
                        : "Regras ausentes para porta(s): " + string.Join(", ", portasFaltando),
                    Status = portasFaltando.Count == 0 ? StatusCheckup.Ok : StatusCheckup.Atencao,
                    AcaoChave = portasFaltando.Count == 0 ? null : "APLICAR_PERMISSOES",
                    AcaoTexto = portasFaltando.Count == 0 ? null : "Liberar Portas"
                });

                // 10. Windows Defender
                progresso?.Report(new ProgressoOperacao { Titulo = "Checkup do Ambiente", Detalhe = "Verificando exclusões do Windows Defender...", Percentual = 88 });
                bool defOk = VerificarExclusaoDefender(pathUp);
                itens.Add(new ItemCheckup
                {
                    Categoria = "Segurança",
                    Titulo = "Exclusões Windows Defender",
                    Detalhe = defOk
                        ? $"Pasta '{pathUp}' está nas exclusões do Windows Defender."
                        : $"Pasta '{pathUp}' não localizada nas exclusões do Windows Defender.",
                    Status = defOk ? StatusCheckup.Ok : StatusCheckup.Atencao,
                    AcaoChave = defOk ? null : "APLICAR_PERMISSOES",
                    AcaoTexto = defOk ? null : "Adicionar Exclusões"
                });

                // 11. Suporte Acesso Remoto Infocenter (Master Remote)
                progresso?.Report(new ProgressoOperacao { Titulo = "Checkup do Ambiente", Detalhe = "Verificando Acesso Remoto Infocenter (Master Remote)...", Percentual = 95 });
                string pastaMaster = @"C:\Program Files (x86)\MasterRemote";
                bool exeMasterRem = File.Exists(Path.Combine(pastaMaster, "MasterRemote.exe"));
                bool exeMasterSrv = File.Exists(Path.Combine(pastaMaster, "MasterService.exe"));
                bool pastaMasterOk = Directory.Exists(pastaMaster) && (exeMasterRem || exeMasterSrv);

                var todosServicos = ServiceController.GetServices();
                var srvNg = todosServicos.FirstOrDefault(s => s.ServiceName.Equals("MasterNGRemote", StringComparison.OrdinalIgnoreCase));
                var srvWs = todosServicos.FirstOrDefault(s => s.ServiceName.Equals("MasterRemoteWService", StringComparison.OrdinalIgnoreCase));

                bool ngRodando = srvNg != null && srvNg.Status == ServiceControllerStatus.Running;
                bool wsRodando = srvWs != null && srvWs.Status == ServiceControllerStatus.Running;

                StatusCheckup stMaster;
                string detMaster;
                string acaoMaster = null;
                string txtAcaoMaster = null;

                if (!pastaMasterOk && srvNg == null && srvWs == null)
                {
                    stMaster = StatusCheckup.Erro;
                    detMaster = $"Não instalado em {pastaMaster} e serviços MasterNGRemote / MasterRemoteWService não encontrados.";
                    acaoMaster = "INSTALAR_MASTERREMOTE";
                    txtAcaoMaster = "Baixar e Instalar";
                }
                else if (pastaMasterOk && ngRodando && wsRodando)
                {
                    stMaster = StatusCheckup.Ok;
                    detMaster = $"Instalado em {pastaMaster} • MasterNGRemote: Running • MasterRemoteWService: Running";
                }
                else
                {
                    stMaster = StatusCheckup.Atencao;
                    string stNg = srvNg != null ? srvNg.Status.ToString() : "Não instalado";
                    string stWs = srvWs != null ? srvWs.Status.ToString() : "Não instalado";
                    detMaster = $"Pasta: {(pastaMasterOk ? "OK" : "Ausente")} • MasterNGRemote: {stNg} • MasterRemoteWService: {stWs}";
                    if (srvNg != null || srvWs != null)
                    {
                        acaoMaster = "INICIAR_MASTERREMOTE";
                        txtAcaoMaster = "Iniciar Serviços";
                    }
                    else
                    {
                        acaoMaster = "INSTALAR_MASTERREMOTE";
                        txtAcaoMaster = "Baixar e Instalar";
                    }
                }

                itens.Add(new ItemCheckup
                {
                    Categoria = "Acesso Remoto",
                    Titulo = "Suporte Remoto Infocenter (Master Remote)",
                    Detalhe = detMaster,
                    Status = stMaster,
                    AcaoChave = acaoMaster,
                    AcaoTexto = txtAcaoMaster
                });

                progresso?.Report(new ProgressoOperacao { Titulo = "Checkup concluído", Detalhe = $"{itens.Count} itens verificados.", Percentual = 100 });
                return itens;
            }, ct);
        }

        public string GerarRelatorioTexto(IEnumerable<ItemCheckup> itens)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"=== CHECKUP SUPORTE INFOCENTER v{AppConstants.VersaoAtual} ===");
            sb.AppendLine($"Computador: {Environment.MachineName} | Usuário: {Environment.UserName}");
            sb.AppendLine($"Data/Hora:  {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
            sb.AppendLine();

            foreach (var it in itens)
            {
                sb.AppendLine($"[{it.StatusTexto}] ({it.Categoria}) {it.Titulo}");
                sb.AppendLine($"   -> {it.Detalhe}");
            }
            return sb.ToString();
        }

        private static bool VerificarAdministrador()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static bool VerificarPermissaoTodosFull(string pasta)
        {
            try
            {
                var sidTodos = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
                var acl = Directory.GetAccessControl(pasta);
                var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier));
                foreach (FileSystemAccessRule rule in rules)
                {
                    if (rule.IdentityReference.Equals(sidTodos) &&
                        rule.AccessControlType == AccessControlType.Allow &&
                        (rule.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl)
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool VerificarCompartilhamento(string nomeShare)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "net.exe",
                    Arguments = $"share \"{nomeShare}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit(5000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        private static List<int> VerificarPortasFirewallFaltando(int[] portas)
        {
            var faltando = new List<int>();
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "netsh.exe",
                    Arguments = "advfirewall firewall show rule name=all dir=in",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true
                };
                string output;
                using (var p = Process.Start(psi))
                {
                    output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(8000);
                }

                foreach (int porta in portas)
                {
                    bool tem = output.IndexOf($"up-TCP-{porta}", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               output.IndexOf($"LocalPort:                            {porta}", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               output.IndexOf($":{porta}", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!tem) faltando.Add(porta);
                }
            }
            catch
            {
                faltando.AddRange(portas);
            }
            return faltando;
        }

        private static bool VerificarExclusaoDefender(string pasta)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -Command \"(Get-MpPreference).ExclusionPath -join ';'\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true
                };
                using (var p = Process.Start(psi))
                {
                    string outStr = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(6000);
                    return outStr.IndexOf(pasta.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }
    }
}
