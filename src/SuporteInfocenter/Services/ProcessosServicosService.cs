using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.ServiceProcess;
using System.Threading.Tasks;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Services
{
    public class ProcessosServicosService
    {
        public async Task<List<ItemProcessoServico>> ListarAsync()
        {
            return await Task.Run(() =>
            {
                var lista = new List<ItemProcessoServico>();

                // 1. Processos UPSYSTEM e ForcaDeVendas
                var donos = MapearDonosProcessosWmi();
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        string nomeLower = p.ProcessName.ToLowerInvariant();
                        if (nomeLower.Contains("upsystem") || nomeLower.Contains("forcadevendas") || nomeLower.Contains("forcavendas"))
                        {
                            string owner = donos.TryGetValue(p.Id, out string u) ? u : "SYSTEM";
                            lista.Add(new ItemProcessoServico
                            {
                                Tipo = "Processo",
                                Nome = p.ProcessName + ".exe",
                                PidOuStatus = "PID " + p.Id,
                                Usuario = owner,
                                Pid = p.Id
                            });
                        }
                    }
                    catch { }
                }

                // 2. Serviços ForcaDeVendas, Firebird e Master Remote
                foreach (var sc in ServiceController.GetServices())
                {
                    try
                    {
                        string dn = sc.DisplayName.ToLowerInvariant();
                        string sn = sc.ServiceName.ToLowerInvariant();
                        if (dn.Contains("forcadevendas") || sn.Contains("forcadevendas") ||
                            dn.Contains("forcavendas") || sn.Contains("forcavendas") ||
                            dn.Contains("firebird") || sn.Contains("firebird") ||
                            sn == "masterngremote" || sn == "masterremotewservice" ||
                            dn.Contains("master remote"))
                        {
                            lista.Add(new ItemProcessoServico
                            {
                                Tipo = "Serviço",
                                Nome = sc.DisplayName,
                                PidOuStatus = sc.Status.ToString(),
                                Usuario = "SYSTEM",
                                NomeServico = sc.ServiceName
                            });
                        }
                    }
                    catch { }
                }

                return lista.OrderBy(i => i.Tipo).ThenBy(i => i.Nome).ToList();
            });
        }

        private static Dictionary<int, string> MapearDonosProcessosWmi()
        {
            var dict = new Dictionary<int, string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT ProcessId, Name FROM Win32_Process WHERE Name LIKE '%upsystem%' OR Name LIKE '%forca%'"))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        try
                        {
                            int pid = Convert.ToInt32(obj["ProcessId"]);
                            object[] args = { string.Empty, string.Empty };
                            int ret = Convert.ToInt32(obj.InvokeMethod("GetOwner", args));
                            if (ret == 0 && !string.IsNullOrEmpty(args[0]?.ToString()))
                            {
                                string dom = args[1]?.ToString();
                                string usr = args[0]?.ToString();
                                dict[pid] = string.IsNullOrEmpty(dom) ? usr : $"{dom}\\{usr}";
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return dict;
        }

        public void FinalizarProcesso(int pid)
        {
            using (var proc = Process.GetProcessById(pid))
            {
                proc.Kill();
                proc.WaitForExit(5000);
            }
        }

        public List<ItemProcessoDetalhado> ListarProcessosComDetalhes(string nomeProcesso, string diretorioAlvo)
        {
            var lista = new List<ItemProcessoDetalhado>();
            string alvoNorm = NormalizarDiretorio(diretorioAlvo);

            try
            {
                string filtroWmi = nomeProcesso.Replace("'", "''");
                string query = $"SELECT ProcessId, Name, ExecutablePath FROM Win32_Process WHERE Name LIKE '%{filtroWmi}%'";
                using (var searcher = new ManagementObjectSearcher(query))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        try
                        {
                            int pid = Convert.ToInt32(obj["ProcessId"]);
                            string nome = obj["Name"]?.ToString() ?? (nomeProcesso + ".exe");
                            string exePath = obj["ExecutablePath"]?.ToString() ?? "";

                            if (string.IsNullOrEmpty(exePath))
                            {
                                try
                                {
                                    using (var p = Process.GetProcessById(pid))
                                        exePath = p.MainModule?.FileName ?? "";
                                }
                                catch { }
                            }

                            string dir = !string.IsNullOrEmpty(exePath) ? System.IO.Path.GetDirectoryName(exePath) : "";
                            bool mesmaPasta = !string.IsNullOrEmpty(dir) &&
                                              !string.IsNullOrEmpty(alvoNorm) &&
                                              NormalizarDiretorio(dir).Equals(alvoNorm, StringComparison.OrdinalIgnoreCase);

                            string usuario = "SYSTEM";
                            try
                            {
                                object[] args = { string.Empty, string.Empty };
                                int ret = Convert.ToInt32(obj.InvokeMethod("GetOwner", args));
                                if (ret == 0 && !string.IsNullOrEmpty(args[0]?.ToString()))
                                {
                                    string dom = args[1]?.ToString();
                                    string usr = args[0]?.ToString();
                                    usuario = string.IsNullOrEmpty(dom) ? usr : $"{dom}\\{usr}";
                                }
                            }
                            catch { }

                            lista.Add(new ItemProcessoDetalhado
                            {
                                Pid = pid,
                                Nome = nome,
                                Usuario = usuario,
                                CaminhoExecutavel = string.IsNullOrEmpty(exePath) ? "(caminho não identificado)" : exePath,
                                Diretorio = string.IsNullOrEmpty(dir) ? "(não identificado)" : dir,
                                MesmoDiretorio = mesmaPasta,
                                Selecionado = mesmaPasta
                            });
                        }
                        catch { }
                    }
                }
            }
            catch
            {
                // Fallback caso WMI falhe
                foreach (var p in Process.GetProcessesByName(nomeProcesso))
                {
                    try
                    {
                        string exePath = "";
                        try { exePath = p.MainModule?.FileName ?? ""; } catch { }
                        string dir = !string.IsNullOrEmpty(exePath) ? System.IO.Path.GetDirectoryName(exePath) : "";
                        bool mesmaPasta = !string.IsNullOrEmpty(dir) &&
                                          !string.IsNullOrEmpty(alvoNorm) &&
                                          NormalizarDiretorio(dir).Equals(alvoNorm, StringComparison.OrdinalIgnoreCase);

                        lista.Add(new ItemProcessoDetalhado
                        {
                            Pid = p.Id,
                            Nome = p.ProcessName + ".exe",
                            Usuario = "N/D",
                            CaminhoExecutavel = string.IsNullOrEmpty(exePath) ? "(caminho não identificado)" : exePath,
                            Diretorio = string.IsNullOrEmpty(dir) ? "(não identificado)" : dir,
                            MesmoDiretorio = mesmaPasta,
                            Selecionado = mesmaPasta
                        });
                    }
                    catch { }
                }
            }

            return lista
                .OrderByDescending(i => i.MesmoDiretorio)
                .ThenBy(i => i.Usuario)
                .ThenBy(i => i.Pid)
                .ToList();
        }

        private static string NormalizarDiretorio(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            try
            {
                return System.IO.Path.GetFullPath(path).TrimEnd('\\', '/');
            }
            catch
            {
                return path.Trim().TrimEnd('\\', '/');
            }
        }

        public async Task<string> ExecutarAcaoServicoAsync(string nomeServico, string acao)
        {
            return await Task.Run(() =>
            {
                using (var sc = new ServiceController(nomeServico))
                {
                    sc.Refresh();
                    if (acao == "iniciar")
                    {
                        if (sc.Status == ServiceControllerStatus.Running)
                            return $"Serviço '{nomeServico}' já está em execução.";
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
                        return $"Serviço '{nomeServico}' iniciado com sucesso.";
                    }
                    if (acao == "parar")
                    {
                        if (sc.Status == ServiceControllerStatus.Stopped)
                            return $"Serviço '{nomeServico}' já está parado.";
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                        return $"Serviço '{nomeServico}' parado com sucesso.";
                    }
                    if (acao == "reiniciar")
                    {
                        if (sc.Status == ServiceControllerStatus.Running || sc.Status == ServiceControllerStatus.StartPending)
                        {
                            sc.Stop();
                            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                        }
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                        return $"Serviço '{nomeServico}' reiniciado com sucesso.";
                    }
                    return "Ação desconhecida.";
                }
            });
        }
    }
}
