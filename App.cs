using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WindowsEmDia
{
    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainWindow());
        }
    }

    internal sealed partial class MainWindow : Form
    {
        private static readonly Color Canvas = Color.FromArgb(238, 244, 249);
        private static readonly Color Ink = Color.FromArgb(21, 36, 53);
        private static readonly Color Muted = Color.FromArgb(68, 86, 107);
        private static readonly Color Forest = Color.FromArgb(19, 56, 44);
        private static readonly Color Mint = Color.FromArgb(186, 235, 200);
        private static readonly Color Line = Color.FromArgb(211, 223, 232);
        private readonly Panel content = new Panel();
        private readonly Label status = new Label();
        private readonly Button cancel = new Button();
        private readonly List<Button> navigation = new List<Button>();
        private readonly List<Panel> pages = new List<Panel>();
        private CancellationTokenSource active;
        private bool busy;
        private ComboBox drives;
        private Label volumeText;
        private VolumeMeter volumeMeter;
        private Label scanSummary;
        private DataGridView diskGrid;
        private TextBox filter;
        private ComboBox view;
        private Button openItem;
        private Button parent;
        private Button findDuplicates;
        private string scanPath;
        private ScanResult scan;
        private List<DiskItem> diskRows = new List<DiskItem>();
        private List<CleanupFile> cleanupRows = new List<CleanupFile>();
        private CheckedListBox cleanupList;
        private Label cleanupSummary;
        private Button cleanButton;
        private DataGridView cleanupGrid;
        private CleanupPreview preview;
        private CheckedListBox appList;
        private Label appsSummary;
        private Button removeApps;
        private bool loadedApps;
        private HashSet<string> detectedApps;
        private CheckedListBox startupList;
        private readonly ToolTip tooltips = new ToolTip();

        private sealed class VolumeMeter : Control
        {
            public double UsedFraction { get; private set; }
            public Color TrackColor = Line;
            public Color FillColor = Accent;

            public void SetFraction(double fraction)
            {
                UsedFraction = Math.Min(1, Math.Max(0, fraction));
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                using (var track = new SolidBrush(TrackColor))
                using (var fill = new SolidBrush(FillColor))
                {
                    args.Graphics.FillRectangle(track, ClientRectangle);
                    args.Graphics.FillRectangle(fill, 0, 0, (int)(Width * UsedFraction), Height);
                }
            }
        }

        public MainWindow()
        {
            Text = "Windows em Dia";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ClientSize = new Size(1200, 795);
            MinimumSize = new Size(1020, 680);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 10);
            ForeColor = Ink;
            BackColor = Canvas;

            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 218));
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(shell);
            sidebar = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                BackColor = Forest, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                Padding = new Padding(16, 26, 12, 0) };
            shell.Controls.Add(sidebar, 0, 0);
            var brand = LabelFor("Windows\nem Dia", 24, Mint, true);
            brand.AutoSize = false;
            brand.Size = new Size(174, 90);
            brand.Margin = new Padding(7, 0, 0, 22);
            sidebar.Controls.Add(brand);
            string[] names = { "Gerenciador de espaço", "Limpeza", "Debloat", "Inicialização", "Manutenção", "Desempenho" };
            for (int index = 0; index < names.Length; index++)
            {
                int selected = index;
                var button = ButtonFor(names[index], delegate { ShowPage(selected); }, false);
                button.Size = new Size(180, 42);
                button.Margin = new Padding(0, 0, 0, 7);
                button.TextAlign = ContentAlignment.MiddleLeft;
                button.Padding = new Padding(9, 0, 0, 0);
                button.FlatAppearance.BorderSize = 0;
                navigation.Add(button);
                sidebar.Controls.Add(button);
            }

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1, RowCount = 2 };
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 47));
            shell.Controls.Add(right, 1, 0);
            content.Dock = DockStyle.Fill;
            content.Margin = Padding.Empty;
            right.Controls.Add(content, 0, 0);
            footer = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2,
                BackColor = Color.White, Padding = new Padding(24, 0, 18, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true;
            status.ForeColor = Muted;
            status.Tag = Muted;
            footer.Controls.Add(status, 0, 0);
            StyleButton(cancel, false);
            cancel.Text = "Cancelar";
            cancel.Dock = DockStyle.Fill;
            cancel.Margin = new Padding(2, 6, 0, 6);
            cancel.Visible = false;
            cancel.Click += delegate { if (active != null) active.Cancel(); };
            footer.Controls.Add(cancel, 1, 0);
            right.Controls.Add(footer, 0, 1);

            BuildDisk();
            BuildCleanup();
            BuildDebloat();
            BuildStartup();
            BuildMaintenance();
            BuildPerformance();
            ShowPage(0);
            BuildThemePicker();
            FormClosing += delegate(object sender, FormClosingEventArgs args)
            {
                if (!busy) return;
                if (active != null) active.Cancel();
                args.Cancel = true;
                status.Text = "Aguarde a operação terminar antes de fechar.";
            };
        }

        private void ShowPage(int index)
        {
            if (busy) return;
            activePage = index;
            for (int i = 0; i < navigation.Count; i++)
                pages[i].Visible = i == index;
            StyleNavigation();
            pages[index].BringToFront();
            status.Text = "Pronto.";
            if (index == 2 && !loadedApps) RefreshApps();
            if (index == 3) RefreshStartup();
            if (index == 5 && !powerLoaded) RefreshPerformance();
        }

        private static Label LabelFor(string text, float size, Color color, bool bold)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = color, Tag = color,
                Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                Margin = new Padding(0, 0, 0, 6) };
        }

        private static void StyleButton(Button button, bool primary)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.Tag = primary;
            button.BackColor = primary ? Forest : Color.White;
            button.ForeColor = primary ? Color.White : Ink;
            button.FlatAppearance.BorderColor = primary ? Forest : Line;
            button.AutoSize = true;
            button.MinimumSize = new Size(0, 36);
            button.Padding = new Padding(9, 0, 9, 0);
            button.Margin = new Padding(0, 0, 8, 0);
            button.Cursor = Cursors.Hand;
        }

        private static Button ButtonFor(string text, Action action, bool primary)
        {
            var button = new Button { Text = text };
            StyleButton(button, primary);
            button.Click += delegate { action(); };
            return button;
        }

        private TableLayoutPanel CreatePage(string title, string subtitle)
        {
            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 20, 24, 10) };
            pages.Add(page);
            content.Controls.Add(page);
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            page.Controls.Add(table);
            AddRow(table, LabelFor(title, 25, Ink, true), 49);
            var description = LabelFor(subtitle, 10, Muted, false);
            description.AutoSize = false;
            AddRow(table, description, 35);
            return table;
        }

        private static void AddRow(TableLayoutPanel parent, Control control, int height)
        {
            int row = parent.RowCount++;
            parent.RowStyles.Add(height < 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
            control.Dock = DockStyle.Fill;
            parent.Controls.Add(control, 0, row);
        }

        private static FlowLayoutPanel Bar(params Control[] controls)
        {
            var row = new FlowLayoutPanel { Margin = Padding.Empty, WrapContents = false };
            row.Controls.AddRange(controls);
            return row;
        }

        private static Label Summary(string text)
        {
            var label = LabelFor(text, 10, Muted, false);
            label.AutoSize = false;
            label.AutoEllipsis = true;
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        private static ComboBox Combo(int width)
        {
            var combo = new ComboBox { Width = width, DropDownStyle = ComboBoxStyle.DropDownList,
                DrawMode = DrawMode.OwnerDrawFixed, FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 5, 8, 0), BackColor = Color.White };
            combo.DrawItem += delegate(object sender, DrawItemEventArgs args)
            {
                bool selected = (args.State & DrawItemState.Selected) != 0 &&
                    (args.State & DrawItemState.ComboBoxEdit) == 0;
                var background = selected ? (combo.BackColor == DarkSurface ? DarkLine : Canvas) : combo.BackColor;
                using (var brush = new SolidBrush(background)) args.Graphics.FillRectangle(brush, args.Bounds);
                if (args.Index < 0) return;
                TextRenderer.DrawText(args.Graphics, combo.GetItemText(combo.Items[args.Index]), combo.Font,
                    args.Bounds, combo.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (selected) args.DrawFocusRectangle();
            };
            return combo;
        }

        private static CheckedListBox Checklist()
        {
            return new CheckedListBox { CheckOnClick = true, IntegralHeight = false,
                BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Ink,
                HorizontalScrollbar = true, Margin = new Padding(0, 3, 0, 7) };
        }

        private static DataGridView Grid(string first, string second, string third)
        {
            var grid = new DataGridView { ReadOnly = true, AllowUserToAddRows = false,
                AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                BackgroundColor = Color.White, BorderStyle = BorderStyle.None, GridColor = Line,
                EnableHeadersVisualStyles = false, ColumnHeadersHeight = 37,
                RowTemplate = { Height = 31 }, Margin = new Padding(0, 3, 0, 0) };
            grid.ColumnHeadersDefaultCellStyle.BackColor = Forest;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Forest;
            grid.DefaultCellStyle.ForeColor = Ink;
            grid.DefaultCellStyle.SelectionBackColor = Mint;
            grid.DefaultCellStyle.SelectionForeColor = Ink;
            grid.DefaultCellStyle.Padding = new Padding(7, 0, 4, 0);
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 251, 249);
            grid.Columns.Add("name", first);
            grid.Columns.Add("size", second);
            grid.Columns.Add("path", third);
            grid.Columns[0].Width = 228;
            grid.Columns[1].Width = 95;
            grid.Columns[2].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
            return grid;
        }

        private void BuildDisk()
        {
            var page = CreatePage("Gerenciador de espaço", "Veja quais pastas e arquivos ocupam mais espaço em uma unidade ou pasta.");
            drives = Combo(112);
            drives.AccessibleName = "Unidade";
            foreach (var drive in DriveInfo.GetDrives())
                if (drive.DriveType == DriveType.Fixed || drive.DriveType == DriveType.Removable)
                    drives.Items.Add(drive.Name);
            volumeText = Summary("Selecione uma unidade");
            volumeText.Font = new Font("Segoe UI", 11, FontStyle.Bold);
            volumeText.Tag = Forest;
            volumeText.BackColor = Color.White;
            volumeText.Padding = new Padding(12, 0, 0, 0);
            volumeMeter = new VolumeMeter { Margin = new Padding(0, 0, 0, 11) };
            AddRow(page, volumeText, 42);
            AddRow(page, volumeMeter, 22);
            drives.SelectedIndexChanged += delegate { RefreshVolume(); };
            string system = Path.GetPathRoot(Environment.SystemDirectory);
            if (drives.Items.Count > 0) drives.SelectedIndex = Math.Max(0, drives.Items.IndexOf(system));

            parent = ButtonFor("Subir um nível", delegate
            {
                var directory = scanPath == null ? null : Directory.GetParent(scanPath);
                if (directory != null) Scan(directory.FullName);
            }, false);
            parent.Enabled = false;
            findDuplicates = ButtonFor("Buscar duplicados", FindDuplicates, false);
            findDuplicates.Enabled = false;
            AddRow(page, Bar(drives, ButtonFor("Analisar unidade", delegate
            {
                if (drives.SelectedItem != null) Scan((string)drives.SelectedItem);
            }, true), ButtonFor("Escolher pasta…", delegate
            {
                using (var dialog = new FolderBrowserDialog { ShowNewFolderButton = false, Description = "Pasta a analisar" })
                    if (dialog.ShowDialog(this) == DialogResult.OK) Scan(dialog.SelectedPath);
            }, false), parent, findDuplicates), 43);
            scanSummary = Summary("Escolha uma unidade ou pasta para começar.");
            AddRow(page, scanSummary, 35);
            breakdown = new SpaceBreakdown { Margin = new Padding(0, 0, 0, 8) };
            AddRow(page, breakdown, 81);
            view = Combo(195);
            view.AccessibleName = "Tipo de resultado";
            view.Items.AddRange(new object[] { "Pastas e arquivos", "250 maiores arquivos", "Arquivos para revisar", "Duplicados" });
            view.SelectedIndex = 0;
            filter = new TextBox { Width = 152, Margin = new Padding(0, 5, 8, 0), AccessibleName = "Filtro" };
            openItem = ButtonFor("Mostrar no Explorer", OpenDiskItem, false);
            openItem.Enabled = false;
            var filterLabel = LabelFor("Filtrar", 9, Muted, false);
            filterLabel.Margin = new Padding(0, 9, 5, 0);
            AddRow(page, Bar(view, filterLabel, filter, openItem), 41);
            diskGrid = Grid("Nome", "Tamanho", "Local");
            diskGrid.VirtualMode = true;
            diskGrid.CellValueNeeded += delegate(object sender, DataGridViewCellValueEventArgs args)
            {
                if (args.RowIndex >= diskRows.Count) return;
                var item = diskRows[args.RowIndex];
                if (args.ColumnIndex == 0) args.Value = (item.DuplicateGroup > 0 ? "Grupo " + item.DuplicateGroup + " · " :
                    (item.Folder ? "▸  " : "")) + Path.GetFileName(item.Path);
                else if (args.ColumnIndex == 1) args.Value = Disk.Size(item.Bytes);
                else args.Value = item.Path;
            };
            diskGrid.SelectionChanged += delegate { openItem.Enabled = SelectedDisk() != null; };
            diskGrid.CellDoubleClick += delegate(object sender, DataGridViewCellEventArgs args)
            {
                if (args.RowIndex < 0 || args.RowIndex >= diskRows.Count) return;
                var item = diskRows[args.RowIndex];
                if (item.Folder) Scan(item.Path);
                else OpenDiskItem();
            };
            AddRow(page, diskGrid, -1);
            view.SelectedIndexChanged += delegate { RenderScan(); };
            filter.TextChanged += delegate { RenderScan(); };
        }

        private void RefreshVolume()
        {
            if (drives.SelectedItem == null) return;
            try
            {
                var drive = new DriveInfo((string)drives.SelectedItem);
                long used = drive.TotalSize - drive.TotalFreeSpace;
                volumeText.Text = drive.Name + "   " + Disk.Size(used) + " usados de " + Disk.Size(drive.TotalSize)
                    + "    ·    " + Disk.Size(drive.AvailableFreeSpace) + " disponíveis";
                volumeMeter.SetFraction(drive.TotalSize == 0 ? 0 : (double)used / drive.TotalSize);
            }
            catch (Exception error)
            {
                if (!Disk.FileError(error)) throw;
                volumeText.Text = "Unidade indisponível.";
                volumeMeter.SetFraction(0);
            }
        }

        private async void Scan(string path)
        {
            if (busy) return;
            await Work("Analisando " + path, true, async delegate(CancellationToken token)
            {
                var progress = new Progress<long>(count => { if (busy && !token.IsCancellationRequested)
                    status.Text = "Analisando… " + count.ToString("N0") + " arquivos"; });
                var result = await Task.Run(() => Disk.Scan(path, token, progress), token);
                scan = result;
                scanPath = path;
                duplicates = null;
                findDuplicates.Enabled = true;
                parent.Enabled = Directory.GetParent(path) != null;
                breakdown.Load(result);
                if (view.SelectedIndex == 3) view.SelectedIndex = 0;
                filter.Clear();
                RenderScan();
                return "Análise concluída. Dê duplo clique em uma pasta para detalhar.";
            });
        }

        private async void FindDuplicates()
        {
            string path = scanPath;
            if (path == null || busy) return;
            await Work("Buscando arquivos duplicados em " + path, true, async delegate(CancellationToken token)
            {
                var progress = new Progress<long>(count =>
                {
                    if (busy && !token.IsCancellationRequested)
                        status.Text = "Comparando conteúdo… " + count.ToString("N0") + " candidatos";
                });
                duplicates = await Task.Run(() => Disk.FindDuplicates(path, token, progress), token);
                view.SelectedIndex = 3;
                filter.Clear();
                RenderScan();
                return "Busca concluída. Confira os grupos no Explorer.";
            });
        }

        private DiskItem SelectedDisk()
        {
            var current = diskGrid.CurrentCell;
            return current == null || current.RowIndex >= diskRows.Count ? null : diskRows[current.RowIndex];
        }

        private void RenderScan()
        {
            if (scan == null) return;
            var items = view.SelectedIndex == 3 ? (duplicates ?? new List<DiskItem>()) :
                (view.SelectedIndex == 2 ? scan.Review : (view.SelectedIndex == 1 ? scan.Large : scan.Items));
            string search = filter.Text.Trim();
            diskRows = search.Length == 0 ? items : items.Where(item =>
                item.Path.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            diskGrid.RowCount = diskRows.Count;
            diskGrid.Invalidate();
            if (view.SelectedIndex == 3)
            {
                scanSummary.Text = duplicates == null ? "Use Buscar duplicados para comparar arquivos com pelo menos 1 MB."
                    : duplicates.Count.ToString("N0") + " arquivos em " +
                        duplicates.Select(item => item.DuplicateGroup).Distinct().Count().ToString("N0") +
                        " grupos de conteúdo idêntico (SHA-256).";
            }
            else if (view.SelectedIndex == 2)
                scanSummary.Text = "Até 250 instaladores, imagens e compactados com mais de 90 dias e ao menos 1 MB.";
            else
                scanSummary.Text = Disk.Size(scan.Bytes) + " visíveis   ·   " + scan.Files.ToString("N0") + " arquivos   ·   "
                    + scan.Skipped.ToString("N0") + " ignorados   ·   " + scanPath;
            tooltips.SetToolTip(scanSummary, scanSummary.Text);
            openItem.Enabled = SelectedDisk() != null;
        }

        private void OpenDiskItem()
        {
            var item = SelectedDisk();
            if (item == null) return;
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    "explorer.exe"), "/select,\"" + item.Path + "\"") { UseShellExecute = false });
            }
            catch (Exception error) { Alert(error.Message); }
        }

        private void BuildCleanup()
        {
            var page = CreatePage("Limpeza", "Revise temporários e caches com pelo menos sete dias antes de apagar.");
            cleanupList = Checklist();
            foreach (var target in Disk.Targets()) cleanupList.Items.Add(new Choice<CleanupTarget>(target,
                target.Name + "  ·  " + target.Description));
            AddRow(page, cleanupList, 160);
            cleanButton = ButtonFor("Apagar arquivos da prévia", ClearFiles, true);
            cleanButton.Enabled = false;
            AddRow(page, Bar(ButtonFor("Gerar prévia", PreviewFiles, false), cleanButton), 43);
            cleanupSummary = Summary("Marque as categorias que deseja avaliar.");
            AddRow(page, cleanupSummary, 36);
            cleanupGrid = Grid("Arquivo", "Tamanho", "Local");
            cleanupGrid.VirtualMode = true;
            cleanupGrid.CellValueNeeded += delegate(object sender, DataGridViewCellValueEventArgs args)
            {
                if (args.RowIndex >= cleanupRows.Count) return;
                var item = cleanupRows[args.RowIndex];
                if (args.ColumnIndex == 0) args.Value = Path.GetFileName(item.Path);
                else if (args.ColumnIndex == 1) args.Value = Disk.Size(item.Bytes);
                else args.Value = item.Path;
            };
            AddRow(page, cleanupGrid, -1);
            cleanupList.ItemCheck += delegate
            {
                preview = null;
                cleanButton.Enabled = false;
                ShowCleanupRows(null);
                cleanupSummary.Text = "Seleção atualizada. Gere uma prévia.";
            };
        }

        private async void PreviewFiles()
        {
            var targets = Selected<CleanupTarget>(cleanupList);
            if (targets.Count == 0) { Alert("Marque pelo menos uma categoria."); return; }
            preview = null;
            cleanButton.Enabled = false;
            ShowCleanupRows(null);
            cleanupSummary.Text = "Buscando arquivos elegíveis…";
            await Work("Gerando prévia de limpeza…", true, async delegate(CancellationToken token)
            {
                preview = await Task.Run(() =>
                {
                    var result = Disk.Preview(targets, token);
                    result.Files.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
                    return result;
                }, token);
                ShowCleanupRows(preview.Files);
                cleanupSummary.Text = preview.Files.Count.ToString("N0") + " candidatos   ·   "
                    + Disk.Size(preview.Bytes) + " estimados   ·   " + preview.Skipped.ToString("N0") + " locais ignorados";
                cleanButton.Enabled = preview.Files.Count > 0;
                return "Prévia concluída.";
            });
            if (preview == null) cleanupSummary.Text = "Gere uma prévia para continuar.";
        }

        private void ShowCleanupRows(List<CleanupFile> rows)
        {
            cleanupRows = rows ?? new List<CleanupFile>();
            cleanupGrid.RowCount = cleanupRows.Count;
            cleanupGrid.Invalidate();
        }

        private async void ClearFiles()
        {
            var selected = preview;
            if (selected == null || selected.Files.Count == 0) return;
            if (!Confirm("Apagar permanentemente os " + selected.Files.Count.ToString("N0") +
                " arquivos desta prévia (" + Disk.Size(selected.Bytes) + " estimados)?")) return;
            preview = null;
            cleanButton.Enabled = false;
            ShowCleanupRows(null);
            cleanupSummary.Text = "Processando arquivos da prévia…";
            await Work("Limpando arquivos…", true, async delegate(CancellationToken token)
            {
                var result = await Task.Run(() =>
                {
                    int removed = 0;
                    int skipped = 0;
                    long bytes = 0;
                    foreach (var item in selected.Files)
                    {
                        if (token.IsCancellationRequested) break;
                        try
                        {
                            if (Disk.Delete(item)) { removed++; bytes += item.Bytes; }
                            else skipped++;
                        }
                        catch (Exception error)
                        {
                            if (!Disk.FileError(error)) throw;
                            skipped++;
                        }
                    }
                    return removed.ToString("N0") + " removidos   ·   " + Disk.Size(bytes) +
                        " em arquivos   ·   " + skipped.ToString("N0") + " preservados"
                        + (token.IsCancellationRequested ? "   ·   cancelado" : "");
                });
                cleanupSummary.Text = result;
                RefreshVolume();
                return "Gere uma nova prévia para continuar.";
            });
        }

        private sealed class Choice<T>
        {
            public readonly T Value;
            private readonly string caption;
            public Choice(T value, string caption) { Value = value; this.caption = caption; }
            public override string ToString() { return caption; }
        }

        private static List<T> Selected<T>(CheckedListBox list)
        {
            return list.CheckedItems.Cast<Choice<T>>().Select(choice => choice.Value).ToList();
        }

        private void BuildDebloat()
        {
            var page = CreatePage("Debloat", "Selecione apps pré-instalados como Copilot, Xbox, Teams e Outlook.");
            deepScope = new CheckBox { AutoSize = true, Text = "Modo avançado · perfis existentes e novos usuários",
                Margin = new Padding(0, 5, 0, 0) };
            deepScope.CheckedChanged += delegate { RenderApps(); };
            AddRow(page, Bar(deepScope), 36);
            appsSummary = Summary("Consultando os aplicativos da conta…");
            AddRow(page, appsSummary, 37);
            appList = Checklist();
            AddRow(page, appList, -1);
            removeApps = ButtonFor("Desinstalar marcados", RemoveApps, true);
            removeApps.Enabled = false;
            AddRow(page, Bar(ButtonFor("Atualizar lista", RefreshApps, false), removeApps,
                ButtonFor("Desinstalar Edge", RemoveEdge, false),
                ButtonFor("Aplicativos instalados", delegate { OpenSettings("ms-settings:appsfeatures"); }, false)), 44);
            AddRow(page, Summary("O Edge usa o desinstalador oficial via WinGet quando disponível. WebView2 é preservado."), 34);
        }

        private async void RemoveEdge()
        {
            if (!Confirm("Solicitar ao Windows a desinstalação do Microsoft Edge?")) return;
            await Work("Executando a desinstalação oficial do Edge…", false, async delegate(CancellationToken token)
            {
                var result = await Task.Run(() => WindowsTools.RemoveEdge(), token);
                if (result.ExitCode != 0)
                    throw new InvalidOperationException("O WinGet não concluiu a desinstalação. Confira se o Windows oferece " +
                        "a opção Desinstalar em Aplicativos instalados.\n\nCódigo 0x" + result.ExitCode.ToString("X8") + ".");
                return "O WinGet concluiu a desinstalação do Microsoft Edge.";
            });
        }

        private async Task LoadApps(CancellationToken token)
        {
            var found = await Task.Run(() => WindowsTools.PowerShell(
                "Get-AppxPackage -PackageTypeFilter Main | Select-Object -ExpandProperty Name", false), token);
            if (found.ExitCode != 0) throw new InvalidOperationException(found.Output);
            detectedApps = new HashSet<string>(found.Output.Split(new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries).Select(name => name.Trim()), StringComparer.OrdinalIgnoreCase);
            loadedApps = true;
            RenderApps();
        }

        private void RenderApps()
        {
            appList.Items.Clear();
            foreach (var app in WindowsTools.OptionalApps)
            {
                bool installed = detectedApps != null && detectedApps.Contains(app.Key);
                if (installed || deepScope.Checked)
                    appList.Items.Add(new Choice<string>(app.Key, app.Value + (deepScope.Checked
                        ? (detectedApps == null ? "  ·  catálogo" : (installed ? "  ·  detectado nesta conta" : "  ·  ausente nesta conta"))
                        : "")));
            }
            removeApps.Text = deepScope.Checked ? "Remover dos perfis" : "Desinstalar marcados";
            removeApps.Enabled = appList.Items.Count != 0;
            if (deepScope.Checked)
                appsSummary.Text = "Catálogo de apps opcionais. A remoção exige permissão administrativa.";
            else if (detectedApps == null)
                appsSummary.Text = "Não foi possível consultar esta conta. Atualize a lista ou abra os apps do Windows.";
            else
                appsSummary.Text = appList.Items.Count == 0 ? "Nenhum app opcional da lista está instalado."
                : appList.Items.Count + " apps opcionais encontrados. Marque os que deseja desinstalar.";
        }

        private async void RefreshApps()
        {
            if (busy) return;
            loadedApps = false;
            appsSummary.Text = "Consultando os aplicativos da conta…";
            await Work("Consultando aplicativos…", false, async delegate(CancellationToken token)
            {
                try
                {
                    await LoadApps(token);
                    return "Lista atualizada.";
                }
                catch (InvalidOperationException error)
                {
                    detectedApps = null;
                    RenderApps();
                    return "Consulta indisponível. " + error.Message;
                }
            });
        }

        private async void RemoveApps()
        {
            var marked = Selected<string>(appList);
            if (marked.Count == 0) { Alert("Marque pelo menos um aplicativo."); return; }
            var apps = WindowsTools.OptionalApps.Where(app => marked.Contains(app.Key)).ToList();
            bool deep = deepScope.Checked;
            string scope = deep ? "Desinstalar dos perfis existentes e retirar da imagem usada para novas contas?"
                : "Desinstalar da sua conta?";
            if (!Confirm(scope + "\nDados locais desses apps podem ser removidos.\n\n"
                + string.Join("\n", apps.Select(app => app.Value)))) return;
            await Work("Desinstalando aplicativos…", false, async delegate(CancellationToken token)
            {
                var notes = new List<string>();
                if (deep)
                {
                    var result = await Task.Run(() => WindowsTools.RemoveProvisionedApps(apps.Select(app => app.Key)));
                    if (result.ExitCode < 0 || (result.ExitCode & (1 << 29)) == 0)
                        throw new InvalidOperationException("A remoção avançada terminou sem verificação. Código " + result.ExitCode + ".");
                    for (int i = 0; i < apps.Count; i++)
                        notes.Add(apps[i].Value + ((result.ExitCode & (1 << i)) == 0
                            ? " · removido ou já ausente" : " · remoção incompleta ou bloqueada"));
                }
                else
                {
                    foreach (var app in apps)
                    {
                        var result = await Task.Run(() => WindowsTools.PowerShell("Get-AppxPackage -Name '" + app.Key
                            + "' | ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName -Confirm:$false }; "
                            + "if (Get-AppxPackage -Name '" + app.Key + "') { exit 2 }", false));
                        notes.Add(app.Value + (result.ExitCode == 0 ? " · removido ou já ausente"
                            : " · falhou. " + result.Output));
                    }
                }
                Alert(string.Join("\n", notes));
                try { await LoadApps(token); }
                catch (InvalidOperationException) { detectedApps = null; RenderApps(); }
                return "Desinstalação concluída. Confira o resultado exibido.";
            });
        }

        private void BuildStartup()
        {
            var page = CreatePage("Inicialização", "Pause programas da sua conta no logon e reative as entradas quando quiser.");
            AddRow(page, Summary("Entradas da chave Run do usuário. Mudanças valem no próximo logon."), 38);
            startupList = Checklist();
            AddRow(page, startupList, -1);
            AddRow(page, Bar(ButtonFor("Aplicar aos marcados", ApplyStartup, true),
                ButtonFor("Atualizar", RefreshStartup, false),
                ButtonFor("Configurações do Windows", delegate { OpenSettings("ms-settings:startupapps"); }, false)), 44);
        }

        private void RefreshStartup()
        {
            try
            {
                var items = Startup.Read();
                startupList.Items.Clear();
                foreach (var item in items) startupList.Items.Add(new Choice<StartupItem>(item,
                    (item.Paused ? "Pausado" : "Registrado") + "  ·  " + item.Name));
                status.Text = items.Count == 0 ? "Nenhuma entrada Run do usuário foi encontrada."
                    : "Marque entradas registradas para pausar e entradas pausadas para reativar.";
            }
            catch (Exception error) { Alert(error.Message); }
        }

        private void ApplyStartup()
        {
            var items = Selected<StartupItem>(startupList);
            if (items.Count == 0) { Alert("Marque pelo menos uma entrada."); return; }
            if (!Confirm("Aplicar no próximo logon?\n\n" + string.Join("\n", items.Select(
                item => (item.Paused ? "Reativar " : "Pausar ") + item.Name)))) return;
            var failures = new List<string>();
            foreach (var item in items)
            {
                try { Startup.Toggle(item); }
                catch (Exception error) { failures.Add(item.Name + " • " + error.Message); }
            }
            RefreshStartup();
            status.Text = (items.Count - failures.Count) + " entradas atualizadas.";
            if (failures.Count > 0) Alert(string.Join("\n", failures));
        }

        private void BuildMaintenance()
        {
            var page = CreatePage("Manutenção", "Crie um ponto de restauração e use a otimização de unidades do Windows.");
            AddRow(page, LabelFor("Restauração do sistema", 15, Ink, true), 39);
            AddRow(page, Summary("Requer permissão administrativa e Proteção do Sistema ativa."), 36);
            AddRow(page, Bar(ButtonFor("Criar ponto de restauração", RestorePoint, true),
                ButtonFor("Proteção do Sistema", delegate { LaunchSystem("SystemPropertiesProtection.exe"); }, false)), 67);
            AddRow(page, LabelFor("Otimização de unidades", 15, Ink, true), 39);
            AddRow(page, Summary("O Windows escolhe a otimização adequada para o tipo de unidade."), 36);
            var options = Combo(115);
            options.AccessibleName = "Unidade para otimizar";
            foreach (var drive in DriveInfo.GetDrives())
                if (drive.DriveType == DriveType.Fixed) options.Items.Add(drive.Name);
            if (options.Items.Count > 0) options.SelectedIndex = 0;
            AddRow(page, Bar(options, ButtonFor("Otimizar unidade", delegate
            {
                if (options.SelectedItem != null) Optimize((string)options.SelectedItem);
            }, true), ButtonFor("Abrir otimizador do Windows", delegate { LaunchSystem("dfrgui.exe"); }, false)), 45);
        }

        private async void RestorePoint()
        {
            await Work("Criando ponto de restauração…", false, async delegate(CancellationToken token)
            {
                var result = await Task.Run(() => WindowsTools.PowerShell(
                    "$name='Windows em Dia ' + [Guid]::NewGuid().ToString('N').Substring(0,8); "
                    + "Checkpoint-Computer -Description $name -RestorePointType MODIFY_SETTINGS; "
                    + "if (!(Get-ComputerRestorePoint | Where-Object { $_.Description -eq $name })) { exit 2 }", true));
                if (result.ExitCode != 0) throw new InvalidOperationException(
                    "O Windows não confirmou a criação. Verifique a Proteção do Sistema e se já foi criado "
                    + "um ponto nas últimas 24 horas. Código " + result.ExitCode + ".");
                Alert("Ponto de restauração criado e verificado.");
                return "Ponto de restauração criado.";
            });
        }

        private async void Optimize(string root)
        {
            if (root.Length != 3 || root[1] != ':' || root[2] != '\\' || root[0] < 'A' || root[0] > 'Z') return;
            if (!Confirm("Executar a otimização na unidade " + root + "?")) return;
            await Work("Otimizando " + root + "…", false, async delegate(CancellationToken token)
            {
                var result = await Task.Run(() => WindowsTools.Run("defrag.exe", root.Substring(0, 2) + " /O", true));
                if (result.ExitCode != 0) throw new InvalidOperationException(
                    "O Windows retornou o código " + result.ExitCode + ". Abra o otimizador do Windows para consultar a unidade.");
                return "Otimização concluída na unidade " + root;
            });
        }

        private void OpenSettings(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
            catch (Exception error) { Alert(error.Message); }
        }

        private void LaunchSystem(string name)
        {
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, name))
                    { UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory });
            }
            catch (Exception error) { Alert(error.Message); }
        }

        private async Task Work(string message, bool cancellable, Func<CancellationToken, Task<string>> operation)
        {
            if (busy) return;
            busy = true;
            using (var token = new CancellationTokenSource())
            {
                active = cancellable ? token : null;
                status.Text = message;
                cancel.Visible = cancellable;
                content.Enabled = false;
                foreach (var button in navigation) button.Enabled = false;
                try { status.Text = await operation(token.Token); }
                catch (OperationCanceledException error)
                {
                    status.Text = cancellable ? "Operação cancelada." : error.Message;
                }
                catch (Exception error)
                {
                    status.Text = "A operação encontrou um erro.";
                    Alert(error.Message);
                }
                finally
                {
                    active = null;
                    cancel.Visible = false;
                    content.Enabled = true;
                    foreach (var button in navigation) button.Enabled = true;
                    busy = false;
                }
            }
        }

        private bool Confirm(string message)
        {
            return MessageBox.Show(this, message, Text, MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tooltips.Dispose();
            base.Dispose(disposing);
        }

        private void Alert(string message)
        {
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
