using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace WindowsEmDia
{
    // One registry value a tweak controls. Off == null means "delete the value" (Windows default).
    internal sealed class RegEntry
    {
        public readonly string Key, Name;
        public readonly object On, Off;

        public RegEntry(string key, string name, object on, object off)
        {
            Key = key; Name = name; On = on; Off = off;
        }

        public bool Admin { get { return Key.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.Ordinal); } }
        public RegistryValueKind Kind { get { return On is string ? RegistryValueKind.String : RegistryValueKind.DWord; } }

        public static bool Same(object current, object wanted)
        {
            if (wanted == null) return current == null;
            if (current == null) return false;
            if (wanted is string) return string.Equals(current as string, (string)wanted, StringComparison.OrdinalIgnoreCase);
            return !(current is string) && Convert.ToInt64(current) == Convert.ToInt64(wanted);
        }

        public bool Is(bool on) { return Same(Registry.GetValue(Key, Name, null), on ? On : Off); }

        public void WriteUser(bool on)
        {
            object value = on ? On : Off;
            if (value != null) { Registry.SetValue(Key, Name, value, Kind); return; }
            using (var key = Registry.CurrentUser.OpenSubKey(Key.Substring("HKEY_CURRENT_USER\\".Length), true))
                if (key != null) key.DeleteValue(Name, false);
        }
    }

    internal sealed class Tweak
    {
        public string Id, Name, Description;
        public bool Restart;
        public RegEntry[] Entries = new RegEntry[0];
        public string[][] Services = new string[0][];   // { service, startup type when the tweak is off }
        public Func<bool> CustomRead;
        public Action<bool> CustomWrite;

        public bool NeedsAdmin { get { return Entries.Any(entry => entry.Admin) || Services.Length > 0; } }

        public bool IsOn()
        {
            if (CustomRead != null) return CustomRead();
            foreach (var entry in Entries) if (!entry.Is(true)) return false;
            foreach (var service in Services)
            {
                object start = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + service[0], "Start", null);
                if (start != null && Convert.ToInt32(start) != 4) return false;
            }
            return true;
        }
    }

    internal static class Tweaks
    {
        private const string Cdm = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        private const string Profile = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        private const string UltimateId = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        private const string OurUltimateId = "a3f5c1de-6b7e-4f27-9c11-5d0e8b2a7f10";
        private const string HighId = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        private const string BalancedId = "381b4222-f694-41f0-9685-ff5bb260df2e";

        public static readonly List<Tweak> All = Build();

        public static readonly KeyValuePair<string, string[]>[] Profiles =
        {
            new KeyValuePair<string, string[]>("Desempenho máximo (jogos)", new[] { "power", "fx", "transp", "gamemode", "gamedvr",
                "bgapps", "suggest", "mouse", "widgets", "copilot", "searchweb", "telemetry", "spooler", "netprio", "gamesprio",
                "hags", "delivopt", "startupdelay", "menudelay" }),
            new KeyValuePair<string, string[]>("Desempenho e trabalho", new[] { "fx", "transp", "gamemode", "gamedvr", "suggest",
                "copilot", "searchweb", "telemetry", "netprio", "gamesprio", "delivopt", "startupdelay", "menudelay" }),
            new KeyValuePair<string, string[]>("Trabalho (só limpeza leve)", new[] { "gamedvr", "suggest", "copilot", "searchweb",
                "telemetry", "delivopt", "startupdelay" }),
            new KeyValuePair<string, string[]>("Padrão do Windows (desfaz tudo)", new string[0])
        };

        private static List<Tweak> Build()
        {
            var list = new List<Tweak>();
            list.Add(new Tweak { Id = "power", Name = "Plano de energia de desempenho máximo",
                Description = "Mantém o processador sem economia. Gasta mais bateria em notebooks.",
                CustomRead = ReadPower, CustomWrite = WritePower });
            list.Add(new Tweak { Id = "fx", Name = "Reduzir animações do Windows",
                Description = "Desliga animações de janelas, menus e dicas.",
                CustomRead = ReadEffects, CustomWrite = WriteEffects });
            list.Add(Reg("transp", "Desativar transparência", "Janelas e menus sem efeito de vidro, mais leve para a GPU.",
                new RegEntry(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, 1)));
            list.Add(Reg("gamemode", "Modo Jogo do Windows", "Dá prioridade ao jogo em primeiro plano.",
                new RegEntry(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, null)));
            list.Add(Reg("gamedvr", "Desligar gravação em segundo plano (Game DVR)", "Evita que a Xbox Game Bar grave sem você pedir.",
                new RegEntry(@"HKEY_CURRENT_USER\System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                new RegEntry(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, 1)));
            list.Add(Reg("bgapps", "Bloquear apps da Store em segundo plano", "Libera memória. Pode atrasar notificações de Mail e Teams.",
                new RegEntry(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, null)));
            list.Add(Reg("suggest", "Remover anúncios e sugestões do Windows", "Sem dicas, apps patrocinados e anúncios no Iniciar e nas Configurações.",
                new RegEntry(Cdm, "SubscribedContent-338388Enabled", 0, 1), new RegEntry(Cdm, "SubscribedContent-338389Enabled", 0, 1),
                new RegEntry(Cdm, "SubscribedContent-353694Enabled", 0, 1), new RegEntry(Cdm, "SubscribedContent-353696Enabled", 0, 1),
                new RegEntry(Cdm, "SubscribedContent-338393Enabled", 0, 1), new RegEntry(Cdm, "SystemPaneSuggestionsEnabled", 0, 1),
                new RegEntry(Cdm, "SoftLandingEnabled", 0, 1), new RegEntry(Cdm, "SilentInstalledAppsEnabled", 0, 1),
                new RegEntry(Cdm, "OemPreInstalledAppsEnabled", 0, 1), new RegEntry(Cdm, "PreInstalledAppsEnabled", 0, 1),
                new RegEntry(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1)));
            var mouse = Reg("mouse", "Desligar aceleração do mouse", "Ponteiro mais previsível, ideal para jogos de mira. Vale no próximo logon.",
                new RegEntry(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseSpeed", "0", "1"),
                new RegEntry(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseThreshold1", "0", "6"),
                new RegEntry(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseThreshold2", "0", "10"));
            mouse.Restart = true;
            list.Add(mouse);
            list.Add(Reg("widgets", "Desativar Widgets e Notícias", "Remove o processo de widgets do Windows 11.",
                new RegEntry(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null)));
            list.Add(Reg("copilot", "Desativar o Copilot", "Tira o Copilot da barra de tarefas e do sistema.",
                new RegEntry(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null)));
            list.Add(Reg("searchweb", "Pesquisa do Iniciar sem resultados da web", "A busca fica local e mais rápida.",
                new RegEntry(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null)));
            list.Add(new Tweak { Id = "telemetry", Name = "Desativar telemetria (DiagTrack)", Description = "Para o serviço que envia diagnósticos à Microsoft.",
                Services = new[] { new[] { "DiagTrack", "Automatic" } } });
            list.Add(new Tweak { Id = "spooler", Name = "Desativar spooler de impressão", Description = "Impressoras deixam de funcionar. Não use no trabalho.",
                Services = new[] { new[] { "Spooler", "Automatic" } } });
            list.Add(Reg("netprio", "Liberar limite de rede multimídia", "Remove a limitação de rede e prioriza a resposta do sistema.",
                new RegEntry(Profile, "NetworkThrottlingIndex", -1, 10), new RegEntry(Profile, "SystemResponsiveness", 0, 20)));
            list.Add(Reg("gamesprio", "Prioridade alta para jogos", "Mais CPU e GPU para o processo do jogo.",
                new RegEntry(Profile + @"\Tasks\Games", "Priority", 6, 2),
                new RegEntry(Profile + @"\Tasks\Games", "Scheduling Category", "High", "Medium")));
            var hags = Reg("hags", "Agendamento de GPU por hardware", "Reduz latência em GPUs compatíveis. Exige reiniciar.",
                new RegEntry(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, null));
            hags.Restart = true;
            list.Add(hags);
            list.Add(Reg("delivopt", "Não compartilhar atualizações com outros PCs", "Economiza upload e banda da sua internet.",
                new RegEntry(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config", "DODownloadMode", 0, null)));
            list.Add(Reg("startupdelay", "Iniciar programas sem atraso", "Remove a espera de cerca de 10 s após o logon.",
                new RegEntry(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0, null)));
            list.Add(Reg("menudelay", "Menus sem atraso", "Os menus abrem na hora.",
                new RegEntry(@"HKEY_CURRENT_USER\Control Panel\Desktop", "MenuShowDelay", "0", "400")));
            return list;
        }

        private static Tweak Reg(string id, string name, string description, params RegEntry[] entries)
        {
            return new Tweak { Id = id, Name = name, Description = description, Entries = entries };
        }

        // ---- custom tweaks -------------------------------------------------

        private static bool ReadPower()
        {
            var active = PerformanceSettings.Plans().FirstOrDefault(plan => plan.Active);
            if (active == null) return false;
            string id = active.Id.ToString("D");
            return id == UltimateId || id == OurUltimateId || id == HighId;
        }

        private static void WritePower(bool on)
        {
            if (!on) { PowerCommand("/setactive " + BalancedId); return; }
            var plans = PerformanceSettings.Plans();
            var existing = plans.FirstOrDefault(plan => plan.Id.ToString("D") == OurUltimateId || plan.Id.ToString("D") == HighId
                || plan.Id.ToString("D") == UltimateId);
            if (existing == null)
            {
                var made = WindowsTools.Run("powercfg.exe", "/duplicatescheme " + UltimateId + " " + OurUltimateId, false);
                if (made.ExitCode != 0) WindowsTools.Run("powercfg.exe", "/duplicatescheme " + HighId + " " + OurUltimateId, true);
                PowerCommand("/changename " + OurUltimateId + " \"Desempenho máximo (Windows em Dia)\"");
                PowerCommand("/setactive " + OurUltimateId);
            }
            else PowerCommand("/setactive " + existing.Id.ToString("D"));
        }

        private static void PowerCommand(string arguments)
        {
            var result = WindowsTools.Run("powercfg.exe", arguments, false);
            if (result.ExitCode != 0) throw new InvalidOperationException("O Windows recusou o ajuste de energia. " + result.Output);
        }

        private static bool ReadEffects()
        {
            try
            {
                for (int i = 0; i < PerformanceSettings.Effects.Length; i++)
                    if (PerformanceSettings.GetEffect(i)) return false;
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        private static void WriteEffects(bool on)
        {
            for (int i = 0; i < PerformanceSettings.Effects.Length; i++) PerformanceSettings.SetEffect(i, !on);
        }

        // ---- apply ---------------------------------------------------------

        private static string Literal(object value)
        {
            if (value is string) return "'" + ((string)value).Replace("'", "''") + "'";
            return unchecked((uint)(int)value).ToString();
        }

        internal static string AdminScript(List<KeyValuePair<Tweak, bool>> changes)
        {
            var script = new StringBuilder();
            foreach (var change in changes)
            {
                bool on = change.Value;
                foreach (var entry in change.Key.Entries.Where(item => item.Admin))
                {
                    object value = on ? entry.On : entry.Off;
                    script.Append("$k='Registry::").Append(entry.Key).Append("'; ");
                    if (value == null)
                        script.Append("Remove-ItemProperty -Path $k -Name '").Append(entry.Name).Append("' -ErrorAction SilentlyContinue; ");
                    else
                        script.Append("if(!(Test-Path $k)){New-Item -Path $k -Force | Out-Null}; New-ItemProperty -Path $k -Name '")
                            .Append(entry.Name).Append("' -Value ").Append(Literal(value)).Append(" -PropertyType ")
                            .Append(entry.Kind == RegistryValueKind.String ? "String" : "DWord").Append(" -Force | Out-Null; ");
                }
                foreach (var service in change.Key.Services)
                {
                    string name = service[0];
                    script.Append("if(Get-Service -Name '").Append(name).Append("' -ErrorAction SilentlyContinue){ ");
                    if (on) script.Append("Set-Service -Name '").Append(name).Append("' -StartupType Disabled; Stop-Service -Name '")
                        .Append(name).Append("' -Force -ErrorAction SilentlyContinue }; ");
                    else script.Append("Set-Service -Name '").Append(name).Append("' -StartupType ").Append(service[1])
                        .Append("; Start-Service -Name '").Append(name).Append("' -ErrorAction SilentlyContinue }; ");
                }
            }
            return script.ToString();
        }

        // Applies the wanted state of each tweak and returns one message per tweak that could not be confirmed.
        public static List<string> Apply(List<KeyValuePair<Tweak, bool>> changes)
        {
            var problems = new List<string>();
            var admin = new List<KeyValuePair<Tweak, bool>>();
            foreach (var change in changes)
            {
                try
                {
                    if (change.Key.CustomWrite != null) change.Key.CustomWrite(change.Value);
                    else foreach (var entry in change.Key.Entries.Where(item => !item.Admin)) entry.WriteUser(change.Value);
                    if (change.Key.NeedsAdmin && change.Key.CustomWrite == null) admin.Add(change);
                }
                catch (Exception error)
                {
                    if (error is OperationCanceledException) throw;
                    problems.Add(change.Key.Name + " · " + error.Message);
                }
            }
            if (admin.Count > 0)
            {
                var result = WindowsTools.PowerShell(AdminScript(admin), true);
                if (result.ExitCode != 0) problems.Add("Os ajustes que exigem administrador não foram concluídos. Código " + result.ExitCode + ".");
            }
            foreach (var change in changes)
            {
                bool confirmed;
                try { confirmed = change.Key.IsOn() == change.Value; } catch (Exception) { confirmed = false; }
                if (!confirmed && !problems.Any(text => text.StartsWith(change.Key.Name, StringComparison.Ordinal)))
                    problems.Add(change.Key.Name + " · o Windows não confirmou a alteração.");
            }
            return problems;
        }
    }
}
