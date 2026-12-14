using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WindowsEmDia
{
    internal sealed partial class MainWindow
    {
        private CheckList tweakList;
        private Dropdown profilePicker;
        private readonly Dictionary<string, bool> tweakState = new Dictionary<string, bool>();

        private void BuildPerformance()
        {
            var page = CreatePage("Desempenho", "Perfis de desempenho e ajustes do Windows. O que ficar marcado é ativado; o que ficar desmarcado volta ao padrão.");
            powerSummary = Summary("Carregando os planos de energia do computador…");
            AddRow(page, powerSummary, 30);
            powerPlans = Combo(260);
            powerPlans.AccessibleName = "Plano de energia";
            applyPower = ButtonFor("Ativar plano", ApplyPower, true);
            applyPower.Enabled = false;
            powerPlans.SelectedIndexChanged += delegate
            {
                var selected = powerPlans.SelectedItem as PowerPlan;
                applyPower.Enabled = selected != null && !selected.Active;
            };
            AddRow(page, Bar(powerPlans, applyPower, ButtonFor("Criar plano econômico", CreateEcoPlan, false)), 44);
            AddRow(page, Section("Perfis e ajustes"), 50);
            tweakList = Checklist();
            tweakList.TwoLine = true;
            tweakList.RowHeight = 58;
            profilePicker = Combo(300);
            profilePicker.AccessibleName = "Perfil de desempenho";
            profilePicker.Items.Add("Estado atual do Windows");
            foreach (var profile in Tweaks.Profiles) profilePicker.Items.Add(profile.Key);
            profilePicker.SelectedIndexChanged += delegate { SelectProfile(); };
            AddRow(page, Bar(profilePicker, ButtonFor("Aplicar ajustes", ApplyTweaks, true),
                ButtonFor("Recarregar", RefreshPerformance, false),
                ButtonFor("Modo de energia do Windows", delegate { OpenSettings("ms-settings:powersleep"); }, false)), 46);
            AddRow(page, tweakList, -1);
            profilePicker.SelectedIndex = 0;
        }

        private void SelectProfile()
        {
            if (tweakList == null || profilePicker.SelectedIndex < 0) return;
            var ids = profilePicker.SelectedIndex == 0 ? null : new HashSet<string>(Tweaks.Profiles[profilePicker.SelectedIndex - 1].Value);
            for (int i = 0; i < tweakList.Items.Count; i++)
            {
                var tweak = ((Choice<Tweak>)tweakList.Items[i]).Value;
                bool state;
                tweakList.SetItemChecked(i, ids != null ? ids.Contains(tweak.Id) : (tweakState.TryGetValue(tweak.Id, out state) && state));
            }
        }

        private async void RefreshPerformance()
        {
            if (busy) return;
            await Work("Lendo ajustes do Windows…", false, async delegate(CancellationToken token)
            {
                await LoadPlans(token);
                await LoadTweaks(token);
                return "Ajustes atualizados.";
            });
        }

        private async Task LoadTweaks(CancellationToken token)
        {
            var states = await Task.Run(() => Tweaks.All.ToDictionary(tweak => tweak.Id, tweak =>
            {
                try { return tweak.IsOn(); } catch (Exception) { return false; }
            }), token);
            tweakState.Clear();
            foreach (var pair in states) tweakState[pair.Key] = pair.Value;
            tweakList.Items.Clear();
            foreach (var tweak in Tweaks.All)
                tweakList.Add(new Choice<Tweak>(tweak, tweak.Name + "  ·  " + tweak.Description), tweakState[tweak.Id]);
            if (profilePicker.SelectedIndex > 0) SelectProfile();
        }

        private async void ApplyTweaks()
        {
            if (busy) return;
            var changes = new List<KeyValuePair<Tweak, bool>>();
            for (int i = 0; i < tweakList.Items.Count; i++)
            {
                var tweak = ((Choice<Tweak>)tweakList.Items[i]).Value;
                bool wanted = tweakList.GetItemChecked(i);
                bool current;
                if (!tweakState.TryGetValue(tweak.Id, out current) || current != wanted)
                    changes.Add(new KeyValuePair<Tweak, bool>(tweak, wanted));
            }
            if (changes.Count == 0) { Alert("Nenhuma mudança a aplicar. O Windows já está como a seleção."); return; }
            var answer = MessageBox.Show(this, "Aplicar estas mudanças?\n\n"
                + string.Join("\n", changes.Select(change => (change.Value ? "Ativar  " : "Desfazer  ") + change.Key.Name))
                + "\n\nCriar um ponto de restauração antes?\nSim: cria e aplica. Não: aplica direto. Cancelar: volta.",
                Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            if (answer == DialogResult.Cancel) return;
            bool restore = answer == DialogResult.Yes;
            await Work("Aplicando ajustes…", false, async delegate(CancellationToken token)
            {
                if (restore) RequireRestorePoint(await Task.Run(() => WindowsTools.CreateRestorePoint()));
                var problems = await Task.Run(() => Tweaks.Apply(changes));
                await LoadPlans(token);
                await LoadTweaks(token);
                var notes = new List<string>();
                if (problems.Count > 0) notes.Add("Não foi possível confirmar:\n" + string.Join("\n", problems));
                if (changes.Any(change => change.Key.Restart)) notes.Add("Alguns ajustes só valem depois de reiniciar ou entrar de novo no Windows.");
                if (notes.Count > 0) Alert(string.Join("\n\n", notes));
                return problems.Count == 0 ? "Ajustes aplicados e confirmados." : "Ajustes aplicados com avisos.";
            });
        }
    }
}
