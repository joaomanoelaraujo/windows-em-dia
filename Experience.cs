using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WindowsEmDia
{
    internal sealed class PowerPlan
    {
        public Guid Id;
        public string Name;
        public bool Active;

        public override string ToString() { return Active ? Name + "  ·  ativo" : Name; }
    }

    internal static class PerformanceSettings
    {
        private static readonly Guid EcoId = new Guid("11d628d9-f256-4901-92e3-9e1c6c26ff4e");

        internal static List<PowerPlan> ParsePlans(string output)
        {
            var plans = new List<PowerPlan>();
            const string pattern = @"(?im)^[^\r\n]*?\b(?<id>[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})\b[ \t]*\((?<name>[^\r\n]+)\)[ \t]*(?<active>\*)?";
            foreach (Match plan in Regex.Matches(output, pattern))
            {
                plans.Add(new PowerPlan { Id = Guid.Parse(plan.Groups["id"].Value),
                    Name = plan.Groups["name"].Value.Trim(), Active = plan.Groups["active"].Success });
            }
            return plans;
        }

        public static List<PowerPlan> Plans()
        {
            var result = WindowsTools.Run("powercfg.exe", "/list", false);
            if (result.ExitCode != 0) throw new InvalidOperationException(result.Output);
            return ParsePlans(result.Output);
        }

        public static void SetPlan(PowerPlan plan)
        {
            var result = WindowsTools.Run("powercfg.exe", "/setactive " + plan.Id.ToString("D"), false);
            if (result.ExitCode != 0 || !Plans().Any(item => item.Active && item.Id == plan.Id))
                throw new InvalidOperationException("O Windows não ativou o plano. " + result.Output);
        }

        public static PowerPlan CreateEcoPlan()
        {
            var plans = Plans();
            var existing = plans.FirstOrDefault(plan => plan.Id == EcoId);
            if (existing != null) return existing;
            var current = plans.FirstOrDefault(plan => plan.Active);
            if (current == null) throw new InvalidOperationException("Ative um plano de energia antes de gerar o plano de economia.");

            string id = EcoId.ToString("D");
            RequirePower("/duplicatescheme " + current.Id.ToString("D") + " " + id);
            try
            {
                RequirePower("/changename " + id + " \"Economia (Windows em Dia)\"");
                RequirePower("/setdcvalueindex " + id + " SUB_PROCESSOR PROCTHROTTLEMAX 80");
                RequirePower("/setacvalueindex " + id + " SUB_PROCESSOR PROCTHROTTLEMAX 95");
                var now = Plans().FirstOrDefault(plan => plan.Id == EcoId);
                if (now == null) throw new InvalidOperationException("O Windows não listou o plano de economia.");
                return now;
            }
            catch (InvalidOperationException error)
            {
                var rollback = WindowsTools.Run("powercfg.exe", "/delete " + id, false);
                if (rollback.ExitCode != 0)
                    throw new InvalidOperationException(error.Message + " Um plano parcial pode aparecer na lista.", error);
                throw;
            }
        }

        private static void RequirePower(string arguments)
        {
            var result = WindowsTools.Run("powercfg.exe", arguments, false);
            if (result.ExitCode != 0)
                throw new InvalidOperationException("O Windows não aplicou o ajuste de energia. " + result.Output);
        }

        public static readonly string[] Effects = { "Animações de aplicativos", "Animações de minimizar e maximizar",
            "Animações dos menus clássicos", "Animações das dicas de ferramenta clássicas" };

        private static readonly uint[] ReadActions = { 0x1042, 0x0048, 0x1002, 0x1016 };
        private const uint PersistAndNotify = 3;

        public static bool GetEffect(int index)
        {
            if (index == 1)
            {
                var info = NewAnimationInfo();
                if (!AnimationApi(ReadActions[index], info.Size, ref info, 0)) throw new Win32Exception();
                return info.Enabled != 0;
            }
            int value;
            if (!ReadEffect(ReadActions[index], 0, out value, 0)) throw new Win32Exception();
            return value != 0;
        }

        public static void SetEffect(int index, bool enabled)
        {
            uint action = ReadActions[index] + 1;
            bool success;
            if (index == 1)
            {
                var info = NewAnimationInfo();
                info.Enabled = enabled ? 1 : 0;
                success = AnimationApi(action, info.Size, ref info, PersistAndNotify);
            }
            else success = WriteEffect(action, 0, enabled ? new IntPtr(1) : IntPtr.Zero, PersistAndNotify);
            if (!success) throw new Win32Exception();
            if (GetEffect(index) != enabled) throw new InvalidOperationException("O Windows não confirmou o ajuste.");
        }

        private static AnimationInfo NewAnimationInfo()
        {
            return new AnimationInfo { Size = (uint)Marshal.SizeOf(typeof(AnimationInfo)) };
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AnimationInfo
        {
            public uint Size;
            public int Enabled;
        }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool ReadEffect(uint action, uint size, out int value, uint flags);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool WriteEffect(uint action, uint size, IntPtr value, uint flags);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool AnimationApi(uint action, uint size, ref AnimationInfo value, uint flags);
    }

    internal sealed partial class MainWindow
    {
        private ComboBox themePicker;
        private FlowLayoutPanel sidebar;
        private TableLayoutPanel footer;
        private int activePage;
        private bool dark;
        private ComboBox powerPlans;
        private Label powerSummary;
        private CheckedListBox effects;
        private Button applyPower;
        private bool powerLoaded;
        private SpaceBreakdown breakdown;
        private List<DiskItem> duplicates;
        private CheckBox deepScope;

        private static readonly Color DarkCanvas = Color.FromArgb(19, 24, 34);
        private static readonly Color DarkSurface = Color.FromArgb(30, 38, 51);
        private static readonly Color DarkText = Color.FromArgb(236, 242, 249);
        private static readonly Color DarkMuted = Color.FromArgb(172, 189, 207);
        private static readonly Color DarkLine = Color.FromArgb(50, 64, 81);
        private static readonly Color Accent = Color.FromArgb(20, 106, 100);
        private static readonly Color DarkAccent = Color.FromArgb(138, 228, 209);
        private static readonly Color Nav = Color.FromArgb(20, 32, 48);
        private static readonly Color NavHover = Color.FromArgb(44, 63, 82);

        private void BuildThemePicker()
        {
            var caption = LabelFor("Tema", 9, Mint, true);
            caption.Margin = new Padding(12, 26, 0, 2);
            sidebar.Controls.Add(caption);
            themePicker = Combo(172);
            themePicker.FlatStyle = FlatStyle.Flat;
            themePicker.Margin = new Padding(8, 2, 0, 0);
            themePicker.AccessibleName = "Tema da interface";
            themePicker.Items.AddRange(new object[] { "Sistema", "Claro", "Escuro" });
            themePicker.SelectedIndex = ReadThemePreference();
            sidebar.Controls.Add(themePicker);
            themePicker.SelectedIndexChanged += delegate
            {
                try { Registry.SetValue(@"HKEY_CURRENT_USER\Software\WindowsEmDia", "Tema",
                    themePicker.SelectedIndex, RegistryValueKind.DWord); }
                catch (System.Security.SecurityException) { } catch (UnauthorizedAccessException) { }
                ApplyTheme();
            };
            Activated += delegate
            {
                if (themePicker.SelectedIndex == 0 && dark != ReadSystemDark()) ApplyTheme();
            };
            ApplyTheme();
        }

        private static int ReadThemePreference()
        {
            try
            {
                object value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\WindowsEmDia", "Tema", 0);
                return value is int && (int)value >= 0 && (int)value <= 2 ? (int)value : 0;
            }
            catch (System.Security.SecurityException) { return 0; } catch (UnauthorizedAccessException) { return 0; }
        }

        private static bool ReadSystemDark()
        {
            try
            {
                return Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1), 0);
            }
            catch (System.Security.SecurityException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        private void ApplyTheme()
        {
            UsePalette(themePicker.SelectedIndex == 2 || (themePicker.SelectedIndex == 0 && ReadSystemDark()));
        }

        private void UsePalette(bool useDarkPalette)
        {
            dark = useDarkPalette;
            BackColor = dark ? DarkCanvas : Canvas;
            ForeColor = dark ? DarkText : Ink;
            StyleTree(this);
            sidebar.BackColor = Nav;
            footer.BackColor = dark ? DarkSurface : Color.White;
            StyleNavigation();
            if (IsHandleCreated) StyleTitleBar();
        }

        protected override void OnHandleCreated(EventArgs args)
        {
            base.OnHandleCreated(args);
            StyleTitleBar();
        }

        private void StyleTitleBar()
        {
            int enabled = dark ? 1 : 0;
            if (DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(Handle, 19, ref enabled, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private void StyleNavigation()
        {
            for (int i = 0; i < navigation.Count; i++)
            {
                bool current = activePage == i;
                var button = navigation[i];
                button.BackColor = current ? DarkAccent : Nav;
                button.ForeColor = current ? Nav : Color.White;
                button.FlatAppearance.MouseOverBackColor = current ? DarkAccent : NavHover;
                button.FlatAppearance.MouseDownBackColor = current ? DarkAccent : NavHover;
            }
        }

        private void StyleTree(Control control)
        {
            Color surface = dark ? DarkSurface : Color.White;
            Color text = dark ? DarkText : Ink;
            Color border = dark ? DarkLine : Line;
            if (control is Button)
            {
                var button = (Button)control;
                bool primary = Equals(button.Tag, true);
                button.BackColor = primary ? (dark ? DarkAccent : Accent) : surface;
                button.ForeColor = primary ? (dark ? Nav : Color.White) : text;
                button.FlatAppearance.BorderColor = primary ? button.BackColor : border;
                button.FlatAppearance.MouseOverBackColor = primary ? button.BackColor : (dark ? DarkLine : Canvas);
                button.FlatAppearance.MouseDownBackColor = button.FlatAppearance.MouseOverBackColor;
            }
            else if (control is Label)
            {
                var label = (Label)control;
                if (ReferenceEquals(label, volumeText)) label.BackColor = surface;
                if (Equals(label.Tag, Mint)) label.ForeColor = DarkAccent;
                else if (Equals(label.Tag, Forest)) label.ForeColor = dark ? DarkAccent : Accent;
                else label.ForeColor = Equals(label.Tag, Ink) ? text : (dark ? DarkMuted : Muted);
            }
            else if (control is DataGridView)
            {
                var grid = (DataGridView)control;
                grid.BackgroundColor = surface;
                grid.GridColor = border;
                grid.ColumnHeadersDefaultCellStyle.BackColor = dark ? DarkLine : Nav;
                grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = grid.ColumnHeadersDefaultCellStyle.BackColor;
                grid.DefaultCellStyle.BackColor = surface;
                grid.DefaultCellStyle.ForeColor = text;
                grid.DefaultCellStyle.SelectionBackColor = dark ? Color.FromArgb(46, 81, 88) : Color.FromArgb(219, 243, 237);
                grid.DefaultCellStyle.SelectionForeColor = text;
                grid.AlternatingRowsDefaultCellStyle.BackColor = dark ? Color.FromArgb(34, 44, 58) : Color.FromArgb(245, 249, 251);
            }
            else if (control is CheckedListBox || control is ComboBox || control is TextBox || control is CheckBox)
            {
                control.BackColor = control is CheckBox ? BackColor : surface;
                control.ForeColor = text;
            }
            else if (control is VolumeMeter)
            {
                var meter = (VolumeMeter)control;
                meter.TrackColor = border;
                meter.FillColor = dark ? DarkAccent : Accent;
            }
            else if (control is SpaceBreakdown)
            {
                control.BackColor = surface;
                control.ForeColor = text;
            }
            foreach (Control child in control.Controls) StyleTree(child);
            control.Invalidate();
        }

        private void BuildPerformance()
        {
            var page = CreatePage("Desempenho", "Ajuste consumo de energia e os efeitos visuais do Windows.");
            AddRow(page, LabelFor("Energia", 16, Ink, true), 36);
            powerSummary = Summary("Carregando os planos de energia do computador…");
            AddRow(page, powerSummary, 34);
            powerPlans = Combo(230);
            powerPlans.AccessibleName = "Plano de energia";
            applyPower = ButtonFor("Ativar plano", ApplyPower, true);
            applyPower.Enabled = false;
            powerPlans.SelectedIndexChanged += delegate
            {
                var selected = powerPlans.SelectedItem as PowerPlan;
                applyPower.Enabled = selected != null && !selected.Active;
            };
            AddRow(page, Bar(powerPlans, applyPower,
                ButtonFor("Modo de energia do Windows", delegate { OpenSettings("ms-settings:powersleep"); }, false)), 48);
            AddRow(page, Bar(ButtonFor("Criar plano econômico", CreateEcoPlan, false)), 45);
            AddRow(page, LabelFor("Efeitos visuais", 16, Ink, true), 36);
            AddRow(page, Summary("As caixas marcam os efeitos ativos. Desmarque para reduzir animações."), 35);
            effects = Checklist();
            AddRow(page, effects, 123);
            AddRow(page, Bar(ButtonFor("Aplicar efeitos", ApplyEffects, true),
                ButtonFor("Reduzir animações", delegate
                {
                    for (int i = 0; i < effects.Items.Count; i++) effects.SetItemChecked(i, false);
                    ApplyEffects();
                }, false),
                ButtonFor("Recarregar", RefreshPerformance, false)), 47);
        }

        private async void RefreshPerformance()
        {
            if (busy) return;
            RefreshEffects();
            await Work("Lendo planos de energia…", false, async delegate(CancellationToken token)
            {
                await LoadPlans(token);
                return "Ajustes atualizados.";
            });
        }

        private async Task LoadPlans(CancellationToken token)
        {
            var plans = await Task.Run(() => PerformanceSettings.Plans(), token);
            powerPlans.Items.Clear();
            powerPlans.Items.AddRange(plans.Cast<object>().ToArray());
            int current = plans.FindIndex(plan => plan.Active);
            if (plans.Count > 0) powerPlans.SelectedIndex = Math.Max(0, current);
            else applyPower.Enabled = false;
            powerSummary.Text = current < 0 ? "Nenhum plano ativo foi identificado." : "Plano ativo   ·   " + plans[current].Name;
            powerLoaded = true;
        }

        private async void ApplyPower()
        {
            var plan = powerPlans.SelectedItem as PowerPlan;
            if (plan == null || plan.Active) return;
            await Work("Alterando plano de energia…", false, async delegate(CancellationToken token)
            {
                await Task.Run(() => PerformanceSettings.SetPlan(plan), token);
                await LoadPlans(token);
                return "Plano ativado: " + plan.Name;
            });
        }

        private async void CreateEcoPlan()
        {
            if (!Confirm("Criar um plano separado com limite máximo do processador de 80% na bateria e 95% na tomada? " +
                "O plano ativo continuará selecionado no Windows até você ativar o plano econômico.")) return;
            await Work("Preparando o plano de economia…", false, async delegate(CancellationToken token)
            {
                var plan = await Task.Run(() => PerformanceSettings.CreateEcoPlan(), token);
                await LoadPlans(token);
                var inList = powerPlans.Items.Cast<PowerPlan>().FirstOrDefault(item => item.Id == plan.Id);
                if (inList != null) powerPlans.SelectedItem = inList;
                return "Plano econômico disponível na lista.";
            });
        }

        private void RefreshEffects()
        {
            effects.Items.Clear();
            for (int i = 0; i < PerformanceSettings.Effects.Length; i++)
            {
                try { effects.Items.Add(new Choice<int>(i, PerformanceSettings.Effects[i]), PerformanceSettings.GetEffect(i)); }
                catch (Win32Exception) { }
            }
        }

        private void ApplyEffects()
        {
            var failures = new List<string>();
            for (int i = 0; i < effects.Items.Count; i++)
            {
                var option = (Choice<int>)effects.Items[i];
                bool enabled = effects.GetItemChecked(i);
                try
                {
                    if (PerformanceSettings.GetEffect(option.Value) != enabled)
                        PerformanceSettings.SetEffect(option.Value, enabled);
                }
                catch (Exception error) { failures.Add(PerformanceSettings.Effects[option.Value] + " · " + error.Message); }
            }
            RefreshEffects();
            status.Text = failures.Count == 0 ? "Efeitos visuais atualizados." : "Alguns efeitos não foram atualizados.";
            if (failures.Count > 0) Alert(string.Join("\n", failures));
        }

        private sealed class SpaceBreakdown : Control
        {
            private static readonly Color[] Colors = { Color.FromArgb(45, 153, 137), Color.FromArgb(74, 133, 214),
                Color.FromArgb(153, 114, 214), Color.FromArgb(220, 139, 67), Color.FromArgb(114, 133, 154) };
            private List<KeyValuePair<string, long>> segments = new List<KeyValuePair<string, long>>();

            public void Load(ScanResult result)
            {
                segments = result.Categories.Where(pair => pair.Value > 0).OrderByDescending(pair => pair.Value).Take(4).ToList();
                long remaining = result.Bytes - segments.Sum(pair => pair.Value);
                if (remaining > 0) segments.Add(new KeyValuePair<string, long>("Demais tipos", remaining));
                AccessibleDescription = string.Join(" · ", segments.Select(pair => pair.Key + " " + Disk.Size(pair.Value)));
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                base.OnPaint(args);
                if (segments.Count == 0)
                {
                    TextRenderer.DrawText(args.Graphics, "A distribuição por tipo aparece após a análise.",
                        Font, new Point(12, 14), ForeColor);
                    return;
                }
                int left = 12;
                int usableWidth = Math.Max(0, Width - 24);
                long total = segments.Sum(pair => pair.Value);
                long running = 0;
                for (int i = 0; i < segments.Count; i++)
                {
                    running += segments[i].Value;
                    int right = 12 + (int)(usableWidth * (double)running / total);
                    using (var brush = new SolidBrush(Colors[i]))
                        args.Graphics.FillRectangle(brush, left, 11, right - left, 9);
                    left = right;
                }
                int cell = usableWidth / segments.Count;
                for (int i = 0; i < segments.Count; i++)
                {
                    int x = 12 + i * cell;
                    using (var brush = new SolidBrush(Colors[i])) args.Graphics.FillEllipse(brush, x, 33, 8, 8);
                    TextRenderer.DrawText(args.Graphics, segments[i].Key, Font, new Rectangle(x + 13, 27, cell - 14, 20),
                        ForeColor, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
                    TextRenderer.DrawText(args.Graphics, Disk.Size(segments[i].Value), Font, new Rectangle(x + 13, 47, cell - 14, 20),
                        ForeColor, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }
}
