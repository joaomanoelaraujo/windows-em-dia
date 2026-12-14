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
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs error)
            {
                MessageBox.Show("Ocorreu um erro inesperado, mas o programa continua aberto.\n\n" + error.Exception.Message,
                    "Windows em Dia", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainWindow());
        }
    }

    internal sealed partial class MainWindow : Form
    {
        private readonly Panel content = new Panel();
        private readonly Label status = new Txt();
        private readonly Btn cancel = new Btn();
        private readonly List<NavItem> navigation = new List<NavItem>();
        private readonly List<Panel> pages = new List<Panel>();
        private readonly Activity activity = new Activity();
        private TableLayoutPanel shell;
        private Panel sideFoot;
        private BrandMark brand;
        private Label themeCaption;
        private bool compact;
        private CancellationTokenSource active;
        private bool busy;
        private Dropdown drives;
        private Label volumeText;
        private VolumeMeter volumeMeter;
        private Label scanSummary;
        private DataGridView diskGrid;
        private TextBox filter;
        private Dropdown view;
        private Button openItem;
        private Button parent;
        private Button findDuplicates;
        private string scanPath;
        private ScanResult scan;
        private List<DiskItem> diskRows = new List<DiskItem>();
        private List<CleanupFile> cleanupRows = new List<CleanupFile>();
        private CheckList cleanupList;
        private Label cleanupSummary;
        private Button cleanButton;
        private DataGridView cleanupGrid;
        private CleanupPreview preview;
        private CheckList appList;
        private Label appsSummary;
        private Button removeApps;
        private bool loadedApps;
        private HashSet<string> detectedApps;
        private CheckList startupList;
        private readonly ToolTip tooltips = new ToolTip();

        private sealed class VolumeMeter : Control
        {
            public double UsedFraction { get; private set; }

            public VolumeMeter() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }

            public void SetFraction(double fraction)
            {
                UsedFraction = Math.Min(1, Math.Max(0, fraction));
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                var g = args.Graphics;
                var p = Ui.P;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Parent == null ? p.Canvas : Parent.BackColor);
                float height = 6 * g.DpiY / 96f;
                var track = new RectangleF(0, (Height - height) / 2, Width, height);
                Ui.FillRound(g, track, height / 2, p.Border, null, 0);
                if (UsedFraction <= 0) return;
                Color color = UsedFraction > .95 ? p.Danger : (UsedFraction > .85 ? p.Warn : p.Accent);
                Ui.FillRound(g, new RectangleF(track.X, track.Y, (float)Math.Max(height, Width * UsedFraction), height),
                    height / 2, color, null, 0);
            }
        }

        public MainWindow()
        {
            Text = "Windows em Dia";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ClientSize = new Size(1200, 790);
            MinimumSize = new Size(980, 660);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Ui.Font(9.5f, false);

            shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 248));
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(shell);
            sideHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            sidebar = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12, 18, 12, 0) };
            sideFoot = new Panel { Dock = DockStyle.Bottom, Height = 78 };
            var edge = new Panel { Dock = DockStyle.Right, Width = 1, Tag = "edge" };
            sideHost.Controls.Add(sidebar);
            sideHost.Controls.Add(sideFoot);
            sideHost.Controls.Add(edge);
            sidebar.BringToFront();
            shell.Controls.Add(sideHost, 0, 0);
            brand = new BrandMark { Size = new Size(224, 40), Margin = new Padding(0, 0, 0, 18) };
            sidebar.Controls.Add(brand);
            string[] names = { "Gerenciador de espaço", "Limpeza", "Debloat", "Inicialização", "Manutenção", "Desempenho", "Internet" };
            string[] icons = { "disk", "clean", "apps", "startup", "tools", "gauge", "wifi" };
            for (int index = 0; index < names.Length; index++)
            {
                int selected = index;
                var item = new NavItem { Text = names[index], Icon = icons[index], Size = new Size(224, 38) };
                item.Click += delegate { ShowPage(selected); };
                navigation.Add(item);
                sidebar.Controls.Add(item);
            }

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1, RowCount = 3 };
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 2));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            shell.Controls.Add(right, 1, 0);
            content.Dock = DockStyle.Fill;
            content.Margin = Padding.Empty;
            right.Controls.Add(content, 0, 0);
            activity.Dock = DockStyle.Fill;
            activity.Margin = Padding.Empty;
            right.Controls.Add(activity, 0, 1);
            footer = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2,
                Padding = new Padding(32, 0, 24, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true;
            status.Font = Ui.Font(9f, false);
            status.Tag = Role.Muted;
            footer.Controls.Add(status, 0, 0);
            cancel.Text = "Cancelar";
            cancel.Tag = false;
            cancel.Font = Ui.Font(9f, false);
            cancel.Dock = DockStyle.Fill;
            cancel.Margin = new Padding(0, 7, 0, 7);
            cancel.Visible = false;
            cancel.Click += delegate { if (active != null) active.Cancel(); };
            footer.Controls.Add(cancel, 1, 0);
            right.Controls.Add(footer, 0, 2);

            BuildDisk();
            BuildCleanup();
            BuildDebloat();
            BuildStartup();
            BuildMaintenance();
            BuildPerformance();
            BuildInternet();
            ShowPage(0);
            BuildThemePicker();
            SizeChanged += delegate { ApplyCompact(); };
            FormClosing += delegate(object sender, FormClosingEventArgs args)
            {
                if (!busy) return;
                if (active != null) active.Cancel();
                args.Cancel = true;
                status.Text = "Aguarde a operação terminar antes de fechar.";
            };
        }

        private int Scaled(int value) { return (int)Math.Round(value * DeviceDpi / 96.0); }

        // Below ~1100 px the sidebar collapses to icons so content keeps its room.
        private void ApplyCompact()
        {
            bool small = ClientSize.Width < Scaled(1100);
            if (small == compact) return;
            compact = small;
            int wide = Scaled(small ? 44 : 224);
            shell.ColumnStyles[0].Width = Scaled(small ? 68 : 248);
            brand.Compact = small;
            brand.Width = wide;
            foreach (var item in navigation)
            {
                item.Compact = small;
                item.Width = wide;
                tooltips.SetToolTip(item, small ? item.Text : null);
            }
            themePicker.IconOnly = small;
            themePicker.Width = wide;
            themeCaption.Visible = !small;
            sidebar.Invalidate(true);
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

        private static Label LabelFor(string text, float size, Role role, bool semibold)
        {
            return new Txt { Text = text, AutoSize = true, Tag = role, Font = Ui.Font(size, semibold),
                Margin = new Padding(0, 0, 0, 6) };
        }

        private static Label Section(string text)
        {
            var label = LabelFor(text, 11.5f, Role.Text, true);
            label.AutoSize = false;
            label.TextAlign = ContentAlignment.BottomLeft;
            label.Margin = new Padding(0, 0, 0, 6);
            return label;
        }

        private static Button ButtonFor(string text, Action action, bool primary)
        {
            var button = new Btn { Text = text, Tag = primary, Font = Ui.Font(9.5f, primary) };
            button.Click += delegate { action(); };
            return button;
        }

        private TableLayoutPanel CreatePage(string title, string subtitle)
        {
            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(32, 26, 32, 10) };
            pages.Add(page);
            content.Controls.Add(page);
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            page.Controls.Add(table);
            var heading = LabelFor(title, 20, Role.Text, true);
            heading.AutoSize = false;
            heading.TextAlign = ContentAlignment.BottomLeft;
            heading.Margin = new Padding(0, 0, 0, 4);
            AddRow(table, heading, 48);
            var description = LabelFor(subtitle, 9.5f, Role.Muted, false);
            description.AutoSize = false;
            description.Margin = new Padding(0, 0, 0, 6);
            AddRow(table, description, 34);
            return table;
        }

        private static void AddRow(TableLayoutPanel parent, Control control, int height)
        {
            int row = parent.RowCount++;
            parent.RowStyles.Add(height < 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
            if (control is CheckList || control is DataGridView) control = Framed(control);
            control.Dock = DockStyle.Fill;
            parent.Controls.Add(control, 0, row);
        }

        // One-pixel border around lists and tables, drawn by the wrapper.
        private static Panel Framed(Control inner)
        {
            var frame = new Panel { Padding = new Padding(1), Margin = new Padding(0, 4, 0, 8), Tag = "frame" };
            inner.Dock = DockStyle.Fill;
            frame.Controls.Add(inner);
            return frame;
        }

        private static FlowLayoutPanel Bar(params Control[] controls)
        {
            var row = new FlowLayoutPanel { Margin = Padding.Empty, WrapContents = false };
            row.Controls.AddRange(controls);
            return row;
        }

        private static Label Summary(string text)
        {
            var label = LabelFor(text, 9.5f, Role.Muted, false);
            label.AutoSize = false;
            label.AutoEllipsis = true;
            label.Margin = new Padding(0, 0, 0, 6);
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        private static Dropdown Combo(int width) { return new Dropdown(width); }

        private static CheckList Checklist() { return new CheckList(); }

        private static DataGridView Grid(string first, string second, string third)
        {
            var grid = new DataGridView { ReadOnly = true, AllowUserToAddRows = false,
                AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                EnableHeadersVisualStyles = false, ColumnHeadersHeight = 38,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                RowTemplate = { Height = 36 }, Font = Ui.Font(9.5f, false) };
            grid.ColumnHeadersDefaultCellStyle.Font = Ui.Font(9f, true);
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(12, 0, 8, 0);
            grid.DefaultCellStyle.Padding = new Padding(12, 0, 8, 0);
            grid.Columns.Add("name", first);
            grid.Columns.Add("size", second);
            grid.Columns.Add("path", third);
            grid.Columns[0].Width = 260;
            grid.Columns[1].Width = 110;
            grid.Columns[1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            grid.Columns[1].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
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
            volumeText.Font = Ui.Font(12f, true);
            volumeText.Tag = Role.Text;
            volumeMeter = new VolumeMeter();
            AddRow(page, volumeText, 34);
            AddRow(page, volumeMeter, 16);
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
            }, false), parent, findDuplicates), 50);
            scanSummary = Summary("Escolha uma unidade ou pasta para começar.");
            AddRow(page, scanSummary, 30);
            breakdown = new SpaceBreakdown { Margin = new Padding(0, 4, 0, 6) };
            AddRow(page, breakdown, 78);
            view = Combo(195);
            view.AccessibleName = "Tipo de resultado";
            view.Items.AddRange(new object[] { "Pastas e arquivos", "250 maiores arquivos", "Arquivos para revisar", "Duplicados" });
            view.SelectedIndex = 0;
            filter = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = "Filtro", Font = Ui.Font(9.5f, false) };
            openItem = ButtonFor("Mostrar no Explorer", OpenDiskItem, false);
            openItem.Enabled = false;
            AddRow(page, Bar(view, FieldFor(filter, 220, "Filtrar por nome ou local"), openItem), 46);
            diskGrid = Grid("Nome", "Tamanho", "Local");
            diskGrid.VirtualMode = true;
            diskGrid.CellValueNeeded += delegate(object sender, DataGridViewCellValueEventArgs args)
            {
                if (args.RowIndex >= diskRows.Count) return;
                var item = diskRows[args.RowIndex];
                if (args.ColumnIndex == 0) args.Value = (item.DuplicateGroup > 0 ? "Grupo " + item.DuplicateGroup + " · " : "")
                    + Path.GetFileName(item.Path);
                else if (args.ColumnIndex == 1) args.Value = Disk.Size(item.Bytes);
                else args.Value = item.Path;
            };
            diskGrid.CellPainting += PaintDiskName;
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

        private void PaintDiskName(object sender, DataGridViewCellPaintingEventArgs args)
        {
            if (args.ColumnIndex != 0 || args.RowIndex < 0 || args.RowIndex >= diskRows.Count) return;
            args.Paint(args.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.Border
                | DataGridViewPaintParts.SelectionBackground);
            var item = diskRows[args.RowIndex];
            var bounds = args.CellBounds;
            int icon = (int)(16 * args.Graphics.DpiX / 96f);
            Ui.DrawIcon(args.Graphics, item.Folder ? "folder" : "file",
                new RectangleF(bounds.X + 12, bounds.Y + (bounds.Height - icon) / 2f, icon, icon),
                item.Folder ? Ui.P.Accent : Ui.P.Muted);
            TextRenderer.DrawText(args.Graphics, Convert.ToString(args.FormattedValue), args.CellStyle.Font,
                new Rectangle(bounds.X + 12 + icon + 8, bounds.Y, bounds.Width - icon - 24, bounds.Height), Ui.P.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            args.Handled = true;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);

        // Bordered text field with placeholder text, matching the framed lists and tables.
        private static Control FieldFor(TextBox box, int width, string placeholder)
        {
            var field = new Panel { Tag = "field", Padding = new Padding(11, 7, 8, 0), Dock = DockStyle.Fill };
            box.Dock = DockStyle.Fill;
            field.Controls.Add(box);
            var frame = new Panel { Tag = "frame", Padding = new Padding(1), Size = new Size(width, 34), Margin = new Padding(0, 0, 8, 0) };
            frame.Controls.Add(field);
            box.HandleCreated += delegate { SendMessage(box.Handle, 0x1501, new IntPtr(1), placeholder); };
            return frame;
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
            cleanupList.RowHeight = 36;
            cleanupList.DetailColumn = 230;
            AddRow(page, cleanupList, 190);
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

        private static List<T> Selected<T>(CheckList list)
        {
            return list.CheckedItems.Cast<Choice<T>>().Select(choice => choice.Value).ToList();
        }

        private Dropdown debloatProfile;

        private void BuildDebloat()
        {
            var page = CreatePage("Debloat", "Remova apps pré-instalados. Os perfis marcam a lista para você; dá para ajustar à mão antes de desinstalar.");
            deepScope = new Check { AutoSize = true, Text = "Modo avançado · perfis existentes e novos usuários",
                Margin = new Padding(8, 7, 0, 0) };
            deepScope.CheckedChanged += delegate { RenderApps(); };
            debloatProfile = Combo(340);
            debloatProfile.AccessibleName = "Perfil de remoção";
            debloatProfile.Items.AddRange(new object[] { "Perfil: escolher à mão", "Perfil: desempenho (marca tudo)",
                "Perfil: desempenho e trabalho (preserva apps de trabalho)" });
            debloatProfile.SelectedIndex = 0;
            debloatProfile.SelectedIndexChanged += delegate { ApplyDebloatProfile(); };
            AddRow(page, Bar(debloatProfile, deepScope), 44);
            appsSummary = Summary("Consultando os aplicativos da conta…");
            AddRow(page, appsSummary, 34);
            appList = Checklist();
            appList.DetailColumn = 280;
            AddRow(page, appList, -1);
            removeApps = ButtonFor("Desinstalar marcados", RemoveApps, true);
            removeApps.Enabled = false;
            AddRow(page, Bar(ButtonFor("Atualizar lista", RefreshApps, false), removeApps,
                ButtonFor("Aplicativos instalados", delegate { OpenSettings("ms-settings:appsfeatures"); }, false)), 46);
            AddRow(page, Bar(ButtonFor("Desativar Edge", delegate { SetEdge(true); }, false),
                ButtonFor("Reativar Edge", delegate { SetEdge(false); }, false),
                ButtonFor("Desinstalar Edge", RemoveEdge, false)), 46);
            AddRow(page, Summary("Desativar o Edge para o segundo plano e as atualizações, sem removê-lo. O WebView2 é preservado."), 30);
        }

        // Pre-checks the list for the chosen profile. Work apps stay unchecked in the work profile.
        private void ApplyDebloatProfile()
        {
            if (appList == null || debloatProfile.SelectedIndex <= 0) return;
            bool keepWork = debloatProfile.SelectedIndex == 2;
            for (int i = 0; i < appList.Items.Count; i++)
            {
                string key = ((Choice<string>)appList.Items[i]).Value;
                appList.SetItemChecked(i, !(keepWork && WindowsTools.WorkApps.Contains(key)));
            }
        }

        private async void SetEdge(bool disable)
        {
            if (!Confirm(disable ? "Desativar o Edge sem desinstalar?\n\nIsso para o Edge em segundo plano, o início acelerado, as "
                + "tarefas e serviços de atualização dele. Você ainda pode abri-lo. Dá para reverter em Reativar Edge."
                : "Reativar as atualizações e o funcionamento normal do Edge?")) return;
            await Work(disable ? "Desativando o Edge…" : "Reativando o Edge…", false, async delegate(CancellationToken token)
            {
                var result = await Task.Run(() => WindowsTools.DisableEdge(disable), token);
                if (result.ExitCode != 0) throw new InvalidOperationException("O Windows não concluiu a alteração. Código " + result.ExitCode + ".");
                if (disable && !WindowsTools.EdgeDisabled()) throw new InvalidOperationException("O Windows não confirmou a desativação do Edge.");
                return disable ? "Edge desativado em segundo plano e nas atualizações." : "Edge reativado.";
            });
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
                if (!installed && !deepScope.Checked) continue;
                string detail = deepScope.Checked
                    ? (detectedApps == null ? "catálogo" : (installed ? "detectado nesta conta" : "ausente nesta conta")) : "";
                if (WindowsTools.WorkApps.Contains(app.Key)) detail = detail.Length == 0 ? "usado em trabalho" : detail + ", usado em trabalho";
                appList.Items.Add(new Choice<string>(app.Key, app.Value + (detail.Length == 0 ? "" : "  ·  " + detail)));
            }
            ApplyDebloatProfile();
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
            bool restore = MessageBox.Show(this, "Criar um ponto de restauração antes? (recomendado)", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            await Work("Desinstalando aplicativos…", false, async delegate(CancellationToken token)
            {
                if (restore) RequireRestorePoint(await Task.Run(() => WindowsTools.CreateRestorePoint()));
                var notes = new List<string>();
                if (deep)
                {
                    // The helper reports one bit per app, so it takes at most 28 apps per elevated run.
                    for (int start = 0; start < apps.Count; start += 28)
                    {
                        var batch = apps.Skip(start).Take(28).ToList();
                        var result = await Task.Run(() => WindowsTools.RemoveProvisionedApps(batch.Select(app => app.Key)));
                        if (result.ExitCode < 0 || (result.ExitCode & (1 << 29)) == 0)
                            throw new InvalidOperationException("A remoção avançada terminou sem verificação. Código " + result.ExitCode + ".");
                        for (int i = 0; i < batch.Count; i++)
                            notes.Add(batch[i].Value + ((result.ExitCode & (1 << i)) == 0
                                ? " · removido ou já ausente" : " · remoção incompleta ou bloqueada"));
                    }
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
            AddRow(page, Summary("Entradas da chave Run do usuário. Mudanças valem no próximo logon."), 34);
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
                    item.Name + "  ·  " + (item.Paused ? "Pausado" : "Registrado")));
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
            AddRow(page, Section("Restauração do sistema"), 40);
            AddRow(page, Summary("Ativa a Proteção do Sistema se preciso e ignora o limite de 1 ponto por 24 h do Windows."), 36);
            AddRow(page, Bar(ButtonFor("Criar ponto de restauração", RestorePoint, true),
                ButtonFor("Restaurar sistema", delegate { LaunchSystem("rstrui.exe"); }, false),
                ButtonFor("Proteção do Sistema", delegate { LaunchSystem("SystemPropertiesProtection.exe"); }, false)), 52);
            AddRow(page, Section("Reparo e limpeza do Windows"), 56);
            AddRow(page, Summary("Corrige arquivos corrompidos e libera espaço. Reparos podem levar vários minutos."), 36);
            AddRow(page, Bar(
                ButtonFor("Reparar o Windows (DISM + SFC)", delegate
                {
                    RunTool("Reparar o Windows (DISM e depois SFC)", "cmd.exe", ConsoleArgs("DISM /Online /Cleanup-Image /RestoreHealth && sfc /scannow"),
                        true, "Reparo concluído.", true);
                }, false),
                ButtonFor("Verificar disco (chkdsk)", delegate
                {
                    RunTool("Verificar o disco do Windows", "cmd.exe", ConsoleArgs("chkdsk " + Environment.GetEnvironmentVariable("SystemDrive") + " /scan"),
                        true, "Verificação concluída.", true);
                }, false),
                ButtonFor("Limpar componentes antigos", delegate
                {
                    RunTool("Limpar componentes antigos do Windows", "dism.exe",
                        "/Online /Cleanup-Image /StartComponentCleanup", true, "Componentes antigos removidos.");
                }, false)), 48);
            AddRow(page, Bar(
                ButtonFor("Esvaziar lixeira", delegate
                {
                    RunTool("Esvaziar a lixeira (permanente)", @"WindowsPowerShell\v1.0\powershell.exe",
                        "-NoProfile -Command Clear-RecycleBin -Force -ErrorAction SilentlyContinue", false, "Lixeira esvaziada.");
                }, false),
                ButtonFor("Limpar cache DNS", delegate
                {
                    RunTool("Limpar o cache DNS", "ipconfig.exe", "/flushdns", false, "Cache DNS limpo.");
                }, false),
                ButtonFor("Desativar hibernação", delegate
                {
                    RunTool("Desativar a hibernação (libera o hiberfil.sys e a inicialização rápida)",
                        "powercfg.exe", "/hibernate off", true, "Hibernação desativada.");
                }, false)), 48);
            AddRow(page, Section("Otimização de unidades"), 56);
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
                RequireRestorePoint(await Task.Run(() => WindowsTools.CreateRestorePoint()));
                Alert("Ponto de restauração criado e verificado.");
                return "Ponto de restauração criado.";
            });
        }

        private static void RequireRestorePoint(ToolResult result)
        {
            if (result.ExitCode == 0) return;
            throw new InvalidOperationException(result.ExitCode == 3
                ? "Não foi possível ativar a Proteção do Sistema na unidade do Windows. Ative em Proteção do Sistema e tente de novo."
                : "O Windows não confirmou a criação do ponto de restauração. Código " + result.ExitCode + ".");
        }

        // Runs the commands in a visible console that waits for a key and still returns the real exit code.
        private static string ConsoleArgs(string commands)
        {
            return "/v:on /c \"" + commands + " & set R=!errorlevel! & echo. & echo Concluido. Pressione uma tecla para fechar. & pause >nul & exit !R!\"";
        }

        private async void RunTool(string title, string executable, string arguments, bool elevated, string done, bool visible = false)
        {
            if (!Confirm(title + "?")) return;
            await Work(title + "…", false, async delegate(CancellationToken token)
            {
                var result = await Task.Run(() => WindowsTools.Run(executable, arguments, elevated, visible));
                if (result.ExitCode != 0) throw new InvalidOperationException(
                    "O Windows retornou o código " + result.ExitCode + ".");
                return done;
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
                activity.Running = true;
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
                    activity.Running = false;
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
