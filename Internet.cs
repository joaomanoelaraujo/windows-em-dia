using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WindowsEmDia
{
    internal sealed partial class MainWindow
    {
        private TabBar internetTabs;
        private readonly Panel[] internetPanes = new Panel[3];
        private StatTile tileDown, tileUp, tileLatency, tileJitter;
        private Label speedInfo;
        private DataGridView pingGrid;
        private List<PingResult> pingRows = new List<PingResult>();
        private TextBox hostBox, traceBox, dnsBox;
        private Label pingSummary;
        private Dropdown dnsPicker;

        private static readonly string[][] DnsChoices =
        {
            new[] { "Automático (do provedor)" },
            new[] { "Cloudflare (1.1.1.1)", "1.1.1.1", "1.0.0.1" },
            new[] { "Google (8.8.8.8)", "8.8.8.8", "8.8.4.4" },
            new[] { "Quad9 (9.9.9.9)", "9.9.9.9", "149.112.112.112" },
            new[] { "OpenDNS (208.67.222.222)", "208.67.222.222", "208.67.220.220" }
        };

        private static TableLayoutPanel NewTable()
        {
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return table;
        }

        // Bordered, read-only text area for command output.
        private static Panel OutputBox(out TextBox box)
        {
            box = new TextBox { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None,
                ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9.5f), Dock = DockStyle.Fill };
            var field = new Panel { Tag = "field", Padding = new Padding(12, 10, 12, 8), Dock = DockStyle.Fill };
            field.Controls.Add(box);
            var frame = new Panel { Tag = "frame", Padding = new Padding(1), Margin = new Padding(0, 4, 0, 8) };
            frame.Controls.Add(field);
            return frame;
        }

        private void BuildInternet()
        {
            var page = CreatePage("Internet", "Teste a velocidade, meça o ping até servidores de jogos, trace a rota e corrija problemas de conexão.");
            internetTabs = new TabBar();
            internetTabs.Tabs.AddRange(new[] { "Velocidade", "Ping e rota", "Reparos de rede" });
            internetTabs.AccessibleName = "Seções de Internet";
            AddRow(page, internetTabs, 44);
            var host = new Panel { Margin = Padding.Empty };
            AddRow(page, host, -1);
            var tables = new TableLayoutPanel[3];
            for (int i = 0; i < 3; i++)
            {
                internetPanes[i] = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0), Visible = i == 0 };
                tables[i] = NewTable();
                internetPanes[i].Controls.Add(tables[i]);
                host.Controls.Add(internetPanes[i]);
            }
            internetTabs.Changed += delegate
            {
                for (int i = 0; i < 3; i++) internetPanes[i].Visible = i == internetTabs.SelectedIndex;
                internetPanes[internetTabs.SelectedIndex].BringToFront();
            };
            BuildSpeedPane(tables[0]);
            BuildPingPane(tables[1]);
            BuildRepairPane(tables[2]);
        }

        // ---- speed ---------------------------------------------------------

        private void BuildSpeedPane(TableLayoutPanel table)
        {
            speedInfo = Summary("O teste mostra em qual servidor você está e mede latência, download e upload.");
            AddRow(table, speedInfo, 34);
            AddRow(table, Bar(ButtonFor("Iniciar teste", RunSpeedTest, true)), 46);
            var tiles = new TableLayoutPanel { ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            for (int i = 0; i < 4; i++) tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            tileDown = new StatTile { Caption = "Download", Margin = new Padding(0, 0, 12, 0), Dock = DockStyle.Fill };
            tileUp = new StatTile { Caption = "Upload", Margin = new Padding(0, 0, 12, 0), Dock = DockStyle.Fill };
            tileLatency = new StatTile { Caption = "Latência", Margin = new Padding(0, 0, 12, 0), Dock = DockStyle.Fill };
            tileJitter = new StatTile { Caption = "Oscilação (jitter)", Margin = Padding.Empty, Dock = DockStyle.Fill };
            tiles.Controls.Add(tileDown, 0, 0);
            tiles.Controls.Add(tileUp, 1, 0);
            tiles.Controls.Add(tileLatency, 2, 0);
            tiles.Controls.Add(tileJitter, 3, 0);
            AddRow(table, tiles, 92);
            AddRow(table, Summary("Usa os servidores públicos da Cloudflare e transfere algumas centenas de MB em cerca de 20 segundos."), 40);
            AddRow(table, Summary("Para um resultado justo, feche downloads e streaming e prefira cabo de rede ao Wi-Fi."), 28);
            AddRow(table, new Panel(), -1);
        }

        private async void RunSpeedTest()
        {
            if (busy) return;
            tileDown.Set("—", ""); tileUp.Set("—", ""); tileLatency.Set("—", ""); tileJitter.Set("—", "");
            await Work("Testando a conexão…", true, async delegate(CancellationToken token)
            {
                try
                {
                    speedInfo.Text = "Procurando o servidor mais próximo…";
                    var info = await Net.Info(token);
                    speedInfo.Text = "Servidor: " + info.Server + (info.Isp.Length > 0 ? "   ·   Operadora: " + info.Isp : "")
                        + (info.Ip.Length > 0 ? "   ·   Seu IP: " + info.Ip : "");
                    status.Text = "Medindo latência…";
                    var latency = await Net.Latency(token);
                    tileLatency.Set(latency[0].ToString("0"), "ms");
                    tileJitter.Set(latency[1].ToString("0.0"), "ms");
                    var down = new Progress<double>(speed => { tileDown.Set(speed.ToString("0.0"), "Mbps"); status.Text = "Medindo download…"; });
                    double download = await Net.Download(down, token);
                    tileDown.Set(download.ToString("0.0"), "Mbps");
                    var up = new Progress<double>(speed => { tileUp.Set(speed.ToString("0.0"), "Mbps"); status.Text = "Medindo upload…"; });
                    double upload = await Net.Upload(up, token);
                    tileUp.Set(upload.ToString("0.0"), "Mbps");
                    return "Teste concluído: " + download.ToString("0.0") + " Mbps de download, " + upload.ToString("0.0") + " Mbps de upload.";
                }
                catch (HttpRequestException)
                {
                    throw new InvalidOperationException("Não foi possível falar com o servidor de teste. Confira sua conexão e tente de novo.");
                }
            });
        }

        // ---- ping and route -----------------------------------------------

        private void BuildPingPane(TableLayoutPanel table)
        {
            hostBox = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = "Servidor ou IP", Font = Ui.Font(9.5f, false) };
            AddRow(table, Bar(ButtonFor("Testar todos", PingAll, true),
                FieldFor(hostBox, 250, "Servidor ou IP (opcional)"),
                ButtonFor("Testar endereço", PingOne, false), ButtonFor("Traçar rota", TraceRoute, false)), 48);
            pingSummary = Summary("Sites de serviços medem o caminho até a rede deles. Para um servidor específico, digite o endereço.");
            AddRow(table, pingSummary, 30);
            pingRows = Net.Targets.Select(target => new PingResult { Target = target }).ToList();
            pingGrid = Grid("Destino", "Latência", "Detalhes");
            pingGrid.VirtualMode = true;
            pingGrid.RowCount = pingRows.Count;
            pingGrid.Columns[0].Width = 280;
            pingGrid.CellValueNeeded += delegate(object sender, DataGridViewCellValueEventArgs args)
            {
                if (args.RowIndex >= pingRows.Count) return;
                var row = pingRows[args.RowIndex];
                if (args.ColumnIndex == 0) args.Value = row.Target.Name;
                else if (args.ColumnIndex == 1) args.Value = !row.Done ? "" : (row.Received > 0 ? row.Avg.ToString("0") + " ms" : "—");
                else args.Value = Net.Describe(row);
            };
            pingGrid.CellFormatting += delegate(object sender, DataGridViewCellFormattingEventArgs args)
            {
                if (args.ColumnIndex != 1 || args.RowIndex < 0 || args.RowIndex >= pingRows.Count || !pingRows[args.RowIndex].Done) return;
                var row = pingRows[args.RowIndex];
                args.CellStyle.ForeColor = row.Received == 0 || row.Avg > 150 ? Ui.P.Danger : (row.Avg > 80 ? Ui.P.Warn : Ui.P.Text);
            };
            pingGrid.CellDoubleClick += delegate(object sender, DataGridViewCellEventArgs args)
            {
                if (args.RowIndex >= 0 && args.RowIndex < pingRows.Count) hostBox.Text = pingRows[args.RowIndex].Target.Host;
            };
            AddRow(table, pingGrid, -1);
            var output = OutputBox(out traceBox);
            AddRow(table, output, 150);
        }

        private async void PingAll()
        {
            if (busy) return;
            foreach (var row in pingRows) { row.Done = false; row.Received = 0; }
            pingGrid.Invalidate();
            await Work("Medindo latência dos destinos…", true, async delegate(CancellationToken token)
            {
                var gate = new SemaphoreSlim(2);
                var jobs = pingRows.Select(async delegate(PingResult row)
                {
                    await gate.WaitAsync(token);
                    try
                    {
                        var done = await Task.Run(() => Net.Probe(row.Target, 5, token), token);
                        row.Sent = done.Sent; row.Received = done.Received; row.Avg = done.Avg; row.Min = done.Min;
                        row.Max = done.Max; row.Jitter = done.Jitter; row.Done = true;
                        pingGrid.Invalidate();
                    }
                    finally { gate.Release(); }
                }).ToList();
                await Task.WhenAll(jobs);
                var best = pingRows.Where(row => row.Received > 0 && row.Target.Tcp).OrderBy(row => row.Avg).FirstOrDefault();
                pingSummary.Text = best == null ? "Nenhum destino respondeu. Verifique a conexão."
                    : "Menor latência entre os serviços: " + best.Target.Name + ", " + best.Avg.ToString("0") + " ms. Clique duas vezes em uma linha para usar o endereço.";
                return "Medição concluída.";
            });
        }

        private async void PingOne()
        {
            if (busy) return;
            string host = hostBox.Text.Trim();
            if (!Net.ValidHost(host)) { Alert("Digite um nome de servidor ou endereço IP válido."); return; }
            IPAddress ip;
            var row = new PingResult { Target = new PingTarget(host, host, !IPAddress.TryParse(host, out ip)) };
            pingRows.Insert(0, row);
            pingGrid.RowCount = pingRows.Count;
            await Work("Medindo " + host + "…", true, async delegate(CancellationToken token)
            {
                var done = await Task.Run(() => Net.Probe(row.Target, 8, token), token);
                row.Sent = done.Sent; row.Received = done.Received; row.Avg = done.Avg; row.Min = done.Min;
                row.Max = done.Max; row.Jitter = done.Jitter; row.Done = true;
                pingGrid.Invalidate();
                return row.Received > 0 ? host + ": " + row.Avg.ToString("0") + " ms em média." : host + " não respondeu.";
            });
        }

        private async void TraceRoute()
        {
            if (busy) return;
            string host = hostBox.Text.Trim();
            if (host.Length == 0 && pingGrid.CurrentRow != null && pingGrid.CurrentRow.Index < pingRows.Count)
                host = pingRows[pingGrid.CurrentRow.Index].Target.Host;
            if (!Net.ValidHost(host)) { Alert("Digite um servidor ou escolha uma linha da lista para traçar a rota."); return; }
            traceBox.Clear();
            var lines = new List<string>();
            await Work("Traçando a rota até " + host + "…", true, async delegate(CancellationToken token)
            {
                await Task.Run(() => Net.Trace(host, delegate(string line)
                {
                    lock (lines) lines.Add(line);
                    BeginInvoke(new Action(delegate { traceBox.AppendText(line + "\r\n"); }));
                }, token), token);
                traceBox.AppendText("\r\n" + Net.Analyze(lines));
                return "Rota concluída.";
            });
        }

        // ---- repairs -------------------------------------------------------

        private void BuildRepairPane(TableLayoutPanel table)
        {
            AddRow(table, Section("Servidor DNS"), 40);
            AddRow(table, Summary("O DNS traduz nomes em endereços. Um DNS mais rápido acelera sites e a entrada em jogos."), 30);
            dnsPicker = Combo(300);
            dnsPicker.AccessibleName = "Servidor DNS";
            foreach (var choice in DnsChoices) dnsPicker.Items.Add(choice[0]);
            dnsPicker.SelectedIndex = 0;
            AddRow(table, Bar(dnsPicker, ButtonFor("Aplicar DNS", ApplyDns, true),
                ButtonFor("Descobrir o DNS mais rápido", BenchDns, false)), 46);
            AddRow(table, OutputBox(out dnsBox), 150);
            AddRow(table, Section("Reparos de conexão"), 50);
            AddRow(table, Bar(
                ButtonFor("Limpar cache DNS", delegate
                {
                    RunTool("Limpar o cache DNS", "ipconfig.exe", "/flushdns", false, "Cache DNS limpo.");
                }, false),
                ButtonFor("Renovar IP", delegate
                {
                    RunTool("Renovar o endereço IP (a conexão cai por alguns segundos)", "cmd.exe",
                        "/c ipconfig /release & ipconfig /renew", true, "Endereço IP renovado.");
                }, false),
                ButtonFor("Redefinir Winsock", delegate
                {
                    RunTool("Redefinir o Winsock (exige reiniciar o PC)", "netsh.exe", "winsock reset", true,
                        "Winsock redefinido. Reinicie o PC para concluir.");
                }, false),
                ButtonFor("Redefinir TCP/IP", delegate
                {
                    RunTool("Redefinir a pilha TCP/IP (exige reiniciar o PC)", "netsh.exe", "int ip reset", true,
                        "Pilha TCP/IP redefinida. Reinicie o PC para concluir.");
                }, false)), 46);
            AddRow(table, Summary("Winsock e TCP/IP resolvem conexão instável sem causa aparente, mas só valem depois de reiniciar."), 30);
            AddRow(table, new Panel(), -1);
        }

        private async void BenchDns()
        {
            if (busy) return;
            dnsBox.Text = "";
            await Work("Comparando servidores DNS…", true, async delegate(CancellationToken token)
            {
                var results = Net.DnsCandidates();
                foreach (var result in results)
                {
                    status.Text = "Testando " + result.Name + "…";
                    await Task.Run(() => Net.DnsBenchmark(result, token), token);
                }
                var ranked = results.OrderBy(item => double.IsNaN(item.Avg) ? double.MaxValue : item.Avg).ToList();
                var lines = new List<string>();
                for (int i = 0; i < ranked.Count; i++)
                    lines.Add((i + 1) + ". " + ranked[i].Name.PadRight(34)
                        + (double.IsNaN(ranked[i].Avg) ? "sem resposta" : ranked[i].Avg.ToString("0") + " ms")
                        + (ranked[i].Failed > 0 ? "   (" + ranked[i].Failed + " falhas)" : ""));
                var best = ranked.First();
                if (!double.IsNaN(best.Avg))
                {
                    lines.Add("");
                    lines.Add("Mais rápido nesta rede: " + best.Name + ".");
                    int pick = Array.FindIndex(DnsChoices, choice => choice.Length > 1 && choice[1] == best.Address);
                    if (pick > 0) dnsPicker.SelectedIndex = pick;
                    else if (best.Name.StartsWith("Atual", StringComparison.Ordinal)) lines.Add("O DNS atual já é o melhor. Não precisa trocar.");
                }
                dnsBox.Text = string.Join("\r\n", lines);
                return "Comparação de DNS concluída.";
            });
        }

        private async void ApplyDns()
        {
            var choice = DnsChoices[Math.Max(0, dnsPicker.SelectedIndex)];
            if (!Confirm("Usar " + choice[0] + " nos adaptadores de rede ativos?")) return;
            string servers = choice.Length > 1 ? "-ServerAddresses ('" + choice[1] + "','" + choice[2] + "')" : "-ResetServerAddresses";
            await Work("Aplicando o DNS…", false, async delegate(CancellationToken token)
            {
                var result = await Task.Run(() => WindowsTools.PowerShell(
                    "Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | ForEach-Object { "
                    + "Set-DnsClientServerAddress -InterfaceIndex $_.ifIndex " + servers + " }; Clear-DnsClientCache", true), token);
                if (result.ExitCode != 0) throw new InvalidOperationException("O Windows não aplicou o DNS. Código " + result.ExitCode + ".");
                return "DNS aplicado: " + choice[0] + ".";
            });
        }
    }
}
