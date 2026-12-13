using System;
using System.Diagnostics;
using Microsoft.Win32;
using SuporteInfocenter.Models;

namespace SuporteInfocenter.Services
{
    public class UacService
    {
        private const string RegPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

        public UacStatus ObterStatus()
        {
            var st = new UacStatus
            {
                EnableLua = 1,
                ConsentPromptBehaviorAdmin = 5,
                PromptOnSecureDesktop = 1
            };

            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(RegPath, false))
                {
                    if (key != null)
                    {
                        st.EnableLua = Convert.ToInt32(key.GetValue("EnableLUA", 1));
                        st.ConsentPromptBehaviorAdmin = Convert.ToInt32(key.GetValue("ConsentPromptBehaviorAdmin", 5));
                        st.PromptOnSecureDesktop = Convert.ToInt32(key.GetValue("PromptOnSecureDesktop", 1));
                    }
                }
            }
            catch { }

            st.Ativado = st.EnableLua != 0;
            st.Descricao = st.Ativado
                ? $"UAC Ativado (EnableLUA={st.EnableLua}, Prompt={st.ConsentPromptBehaviorAdmin})"
                : "UAC Desativado (EnableLUA=0 — sem avisos de elevação)";
            return st;
        }

        public void DesabilitarUac(Action<string> log)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(RegPath, true))
            {
                if (key == null)
                    throw new InvalidOperationException("Chave de registro do UAC não encontrada.");

                key.SetValue("EnableLUA", 0, RegistryValueKind.DWord);
                key.SetValue("ConsentPromptBehaviorAdmin", 0, RegistryValueKind.DWord);
                key.SetValue("PromptOnSecureDesktop", 0, RegistryValueKind.DWord);
            }
            log?.Invoke("UAC desabilitado no Registro (EnableLUA=0). Reinicie o Windows para efeito completo.");
        }

        public void ReabilitarUac(Action<string> log)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(RegPath, true))
            {
                if (key == null)
                    throw new InvalidOperationException("Chave de registro do UAC não encontrada.");

                key.SetValue("EnableLUA", 1, RegistryValueKind.DWord);
                key.SetValue("ConsentPromptBehaviorAdmin", 5, RegistryValueKind.DWord);
                key.SetValue("PromptOnSecureDesktop", 1, RegistryValueKind.DWord);
            }
            log?.Invoke("UAC restaurado para o padrão do Windows (EnableLUA=1). Reinicie o Windows para efeito completo.");
        }

        public void ReiniciarComputador()
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "/r /t 3",
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
    }
}
