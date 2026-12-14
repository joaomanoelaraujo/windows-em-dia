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
        private Dropdown themePicker;
        private Panel sideHost;
        private FlowLayoutPanel sidebar;
        private TableLayoutPanel footer;
        private int activePage;
        private bool dark;
        private Dropdown powerPlans;
        private Label powerSummary;
        private Button applyPower;
        private bool powerLoaded;
        private SpaceBreakdown breakdown;
        private List<DiskItem> duplicates;
        private Check deepScope;

        private void BuildThemePicker()
        {
            themeCaption = LabelFor("Tema", 9f, Role.Muted, true);
            themeCaption.Location = new Point(12, 4);
            sideFoot.Controls.Add(themeCaption);
            themePicker = Combo(224);
            themePicker.Location = new Point(12, 30);
            themePicker.AccessibleName = "Tema da interface";
            themePicker.Items.AddRange(new object[] { "Sistema", "Claro", "Escuro" });
            themePicker.SelectedIndex = ReadThemePreference();
            sideFoot.Controls.Add(themePicker);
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
            Ui.P = dark ? Ui.Dark : Ui.Light;
            SuspendLayout();
            BackColor = Ui.P.Canvas;
            ForeColor = Ui.P.Text;
            StyleTree(this);
            ResumeLayout(true);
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
                navigation[i].Active = activePage == i;
                navigation[i].Invalidate();
            }
        }

        // Applies palette colors to stock controls; custom controls read Ui.P when they paint.
        private void StyleTree(Control control)
        {
            var p = Ui.P;
            var tag = control.Tag as string;
            if (control is Label)
            {
                var label = (Label)control;
                label.BackColor = Color.Transparent;
                label.ForeColor = label.Tag is Role && (Role)label.Tag == Role.Muted ? p.Muted
                    : (label.Tag is Role && (Role)label.Tag == Role.Accent ? p.Accent : p.Text);
            }
            else if (control is DataGridView)
            {
                var grid = (DataGridView)control;
                Ui.ThemeScrollbars(grid);
                grid.BackgroundColor = p.Surface;
                grid.GridColor = p.Border;
                grid.ColumnHeadersDefaultCellStyle.BackColor = p.Side;
                grid.ColumnHeadersDefaultCellStyle.ForeColor = p.Muted;
                grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = p.Side;
                grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = p.Muted;
                grid.DefaultCellStyle.BackColor = p.Surface;
                grid.DefaultCellStyle.ForeColor = p.Text;
                grid.DefaultCellStyle.SelectionBackColor = p.AccentSoft;
                grid.DefaultCellStyle.SelectionForeColor = p.Text;
                grid.Columns[grid.Columns.Count - 1].DefaultCellStyle.ForeColor = p.Muted;
                grid.Columns[grid.Columns.Count - 1].DefaultCellStyle.SelectionForeColor = p.Muted;
            }
            else if (control is TextBox || control is CheckList)
            {
                Ui.ThemeScrollbars(control);
                control.BackColor = p.Surface;
                control.ForeColor = p.Text;
            }
            else if (control is SpaceBreakdown)
            {
                control.BackColor = p.Canvas;
                control.ForeColor = p.Text;
            }
            else if (control is Panel && tag != null)
            {
                control.BackColor = tag == "frame" || tag == "edge" ? p.Border : p.Surface;
            }
            else if (control is Panel || control is FlowLayoutPanel || control is TableLayoutPanel)
            {
                control.BackColor = ReferenceEquals(control, footer) ? p.Surface
                    : (control == sideHost || control == sidebar || control == sideFoot ? p.Side : p.Canvas);
            }
            foreach (Control child in control.Controls) StyleTree(child);
            control.Invalidate();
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

        private sealed class SpaceBreakdown : Control
        {
            private static readonly Color[] Colors = { Color.FromArgb(14, 150, 118), Color.FromArgb(70, 120, 220),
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
                var g = args.Graphics;
                var p = Ui.P;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(p.Canvas);
                float s = g.DpiX / 96f;
                var small = Ui.Font(9f, false);
                if (segments.Count == 0)
                {
                    TextRenderer.DrawText(g, "A distribuição por tipo aparece após a análise.", small,
                        new Rectangle(0, 0, Width, Height), p.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    return;
                }
                float barHeight = 8 * s;
                float usable = Width - 2 * s * (segments.Count - 1);
                long total = segments.Sum(pair => pair.Value);
                float left = 0;
                for (int i = 0; i < segments.Count; i++)
                {
                    float w = Math.Max(barHeight, usable * (float)segments[i].Value / total);
                    Ui.FillRound(g, new RectangleF(left, 2 * s, w, barHeight), 3 * s, Colors[i], null, 0);
                    left += w + 2 * s;
                }
                int cell = Width / segments.Count;
                for (int i = 0; i < segments.Count; i++)
                {
                    float x = i * cell;
                    using (var brush = new SolidBrush(Colors[i])) g.FillEllipse(brush, x, 22 * s, 8 * s, 8 * s);
                    var box = new Rectangle((int)(x + 14 * s), (int)(15 * s), (int)(cell - 18 * s), (int)(20 * s));
                    var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
                    TextRenderer.DrawText(g, segments[i].Key, Ui.Font(9.5f, true), box, p.Text, flags);
                    box.Y += (int)(19 * s);
                    TextRenderer.DrawText(g, Disk.Size(segments[i].Value), small, box, p.Muted, flags);
                }
            }
        }
    }
}
