using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsEmDia
{
    internal sealed class PingTarget
    {
        public string Name, Host;
        public bool Tcp;
        public PingTarget(string name, string host, bool tcp) { Name = name; Host = host; Tcp = tcp; }
    }

    internal sealed class PingResult
    {
        public PingTarget Target;
        public int Sent, Received;
        public double Avg, Min, Max, Jitter;
        public bool Done;
        public int Loss { get { return Sent == 0 ? 0 : (Sent - Received) * 100 / Sent; } }
    }

    internal sealed class SpeedInfo
    {
        public string Server = "", Isp = "", Ip = "";
    }

    internal sealed class DnsResult
    {
        public string Name, Address;
        public double Avg = double.NaN;
        public int Failed;
    }

    internal static class Net
    {
        public static readonly PingTarget[] Targets =
        {
            new PingTarget("Cloudflare DNS", "1.1.1.1", false),
            new PingTarget("Google DNS", "8.8.8.8", false),
            new PingTarget("Quad9 DNS", "9.9.9.9", false),
            new PingTarget("AWS São Paulo (região de jogos)", "dynamodb.sa-east-1.amazonaws.com", true),
            new PingTarget("AWS Virgínia, EUA Leste", "dynamodb.us-east-1.amazonaws.com", true),
            new PingTarget("AWS Oregon, EUA Oeste", "dynamodb.us-west-2.amazonaws.com", true),
            new PingTarget("AWS Frankfurt, Europa", "dynamodb.eu-central-1.amazonaws.com", true),
            new PingTarget("AWS Tóquio, Ásia", "dynamodb.ap-northeast-1.amazonaws.com", true),
            new PingTarget("Steam", "store.steampowered.com", true),
            new PingTarget("Riot Games (LoL, Valorant)", "www.riotgames.com", true),
            new PingTarget("Epic Games (Fortnite)", "www.epicgames.com", true),
            new PingTarget("Battle.net (Blizzard)", "www.battle.net", true),
            new PingTarget("Xbox Live", "www.xbox.com", true),
            new PingTarget("PlayStation Network", "www.playstation.com", true),
            new PingTarget("Discord", "discord.com", true),
            new PingTarget("Roblox", "www.roblox.com", true),
            new PingTarget("Minecraft", "www.minecraft.net", true),
            new PingTarget("EA", "www.ea.com", true)
        };

        public static bool ValidHost(string host)
        {
            return !string.IsNullOrEmpty(host) && host.Length < 254 && host[0] != '-'
                && Uri.CheckHostName(host) != UriHostNameType.Unknown;
        }

        private static void Fill(PingResult result, List<double> samples)
        {
            result.Received = samples.Count;
            result.Done = true;
            if (samples.Count == 0) return;
            result.Avg = samples.Average();
            result.Min = samples.Min();
            result.Max = samples.Max();
            double sum = 0;
            for (int i = 1; i < samples.Count; i++) sum += Math.Abs(samples[i] - samples[i - 1]);
            result.Jitter = samples.Count > 1 ? sum / (samples.Count - 1) : 0;
        }

        // ICMP for address literals, TCP 443 handshake time for names (most game hosts drop ICMP).
        public static PingResult Probe(PingTarget target, int count, CancellationToken token)
        {
            var result = new PingResult { Target = target, Sent = count };
            var samples = new List<double>();
            try
            {
                if (!target.Tcp)
                {
                    using (var ping = new Ping())
                        for (int i = 0; i < count; i++)
                        {
                            token.ThrowIfCancellationRequested();
                            var reply = ping.Send(target.Host, 1500);
                            if (reply != null && reply.Status == IPStatus.Success) samples.Add(reply.RoundtripTime);
                            Thread.Sleep(120);
                        }
                }
                else
                {
                    var address = Dns.GetHostAddresses(target.Host).FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork);
                    if (address == null) { Fill(result, samples); return result; }
                    for (int i = 0; i < count; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        var timer = Stopwatch.StartNew();
                        using (var client = new TcpClient())
                        {
                            var pending = client.BeginConnect(address, 443, null, null);
                            if (pending.AsyncWaitHandle.WaitOne(2000))
                            {
                                try { client.EndConnect(pending); samples.Add(timer.Elapsed.TotalMilliseconds); }
                                catch (SocketException) { }
                            }
                        }
                        Thread.Sleep(120);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { }
            Fill(result, samples);
            return result;
        }

        public static string Describe(PingResult result)
        {
            if (!result.Done) return "";
            string method = result.Target.Tcp ? "TCP 443" : "ICMP";
            if (result.Received == 0) return "Sem resposta  ·  " + method;
            return "Perda " + result.Loss + "%  ·  oscilação " + result.Jitter.ToString("0") + " ms  ·  mín " + result.Min.ToString("0")
                + " / máx " + result.Max.ToString("0") + " ms  ·  " + method;
        }

        // ---- speed test (Cloudflare public endpoints) ----------------------

        private const string Base = "https://speed.cloudflare.com/";
        private static readonly Dictionary<string, string> Cities = new Dictionary<string, string>
        {
            { "GRU", "São Paulo" }, { "GIG", "Rio de Janeiro" }, { "CWB", "Curitiba" }, { "POA", "Porto Alegre" },
            { "FOR", "Fortaleza" }, { "BSB", "Brasília" }, { "SSA", "Salvador" }, { "REC", "Recife" }, { "EZE", "Buenos Aires" },
            { "SCL", "Santiago" }, { "MIA", "Miami" }, { "IAD", "Ashburn" }, { "LIS", "Lisboa" }, { "MAD", "Madri" }
        };

        private static HttpClient NewClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 16;
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("WindowsEmDia");
            return client;
        }

        public static async Task<SpeedInfo> Info(CancellationToken token)
        {
            var info = new SpeedInfo();
            using (var client = NewClient())
            {
                string trace = await client.GetStringAsync(Base + "cdn-cgi/trace");
                var colo = Regex.Match(trace, @"colo=(\w+)");
                var country = Regex.Match(trace, @"loc=(\w+)");
                var ip = Regex.Match(trace, @"ip=([^\s]+)");
                string code = colo.Success ? colo.Groups[1].Value : "?";
                string city;
                info.Server = "Cloudflare " + (Cities.TryGetValue(code, out city) ? city + " (" + code + ")" : code)
                    + (country.Success ? ", " + country.Groups[1].Value : "");
                info.Ip = ip.Success ? ip.Groups[1].Value : "";
                try
                {
                    string meta = await client.GetStringAsync(Base + "meta");
                    var isp = Regex.Match(meta, "\"asOrganization\"\\s*:\\s*\"([^\"]*)\"");
                    if (isp.Success) info.Isp = isp.Groups[1].Value;
                }
                catch (HttpRequestException) { }
            }
            return info;
        }

        public static async Task<double[]> Latency(CancellationToken token)
        {
            var samples = new List<double>();
            using (var client = NewClient())
                for (int i = 0; i < 11; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var timer = Stopwatch.StartNew();
                    using (var response = await client.GetAsync(Base + "__down?bytes=0", token)) { }
                    if (i > 0) samples.Add(timer.Elapsed.TotalMilliseconds);   // first request pays the TLS handshake
                }
            double jitter = 0;
            for (int i = 1; i < samples.Count; i++) jitter += Math.Abs(samples[i] - samples[i - 1]);
            return new[] { samples.Min(), jitter / Math.Max(1, samples.Count - 1) };
        }

        private sealed class CountingContent : HttpContent
        {
            private readonly long size;
            private readonly long[] counter;
            private readonly byte[] chunk = new byte[65536];

            public CountingContent(long size, long[] counter)
            {
                this.size = size; this.counter = counter;
                new Random().NextBytes(chunk);
            }

            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context)
            {
                long left = size;
                while (left > 0)
                {
                    int n = (int)Math.Min(chunk.Length, left);
                    await stream.WriteAsync(chunk, 0, n);
                    Interlocked.Add(ref counter[0], n);
                    left -= n;
                }
            }

            protected override bool TryComputeLength(out long length) { length = size; return true; }
        }

        // Runs `streams` parallel transfers for `seconds`, ignoring the first 1.5 s of ramp-up. Returns Mbps.
        private static async Task<double> Transfer(bool download, int seconds, IProgress<double> progress, CancellationToken token)
        {
            const int Streams = 4;
            var counter = new long[1];
            using (var client = NewClient())
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                client.Timeout = TimeSpan.FromSeconds(seconds + 20);
                var workers = new List<Task>();
                for (int i = 0; i < Streams; i++)
                    workers.Add(Task.Run(async delegate
                    {
                        try
                        {
                            while (!stop.IsCancellationRequested)
                            {
                                if (download)
                                {
                                    using (var response = await client.GetAsync(Base + "__down?bytes=25000000", HttpCompletionOption.ResponseHeadersRead, stop.Token))
                                    using (var body = await response.Content.ReadAsStreamAsync())
                                    {
                                        var buffer = new byte[65536];
                                        int n;
                                        while ((n = await body.ReadAsync(buffer, 0, buffer.Length, stop.Token)) > 0)
                                            Interlocked.Add(ref counter[0], n);
                                    }
                                }
                                else
                                {
                                    var content = new CountingContent(4000000, counter);
                                    using (var response = await client.PostAsync(Base + "__up", content, stop.Token)) { }
                                }
                            }
                        }
                        catch (OperationCanceledException) { }
                        catch (HttpRequestException) { }
                        catch (IOException) { }
                    }));

                var clock = Stopwatch.StartNew();
                long markBytes = 0;
                double markTime = 0;
                bool marked = false;
                while (clock.Elapsed.TotalSeconds < seconds && !token.IsCancellationRequested)
                {
                    await Task.Delay(250);
                    double now = clock.Elapsed.TotalSeconds;
                    long bytes = Interlocked.Read(ref counter[0]);
                    if (!marked && now >= 1.5) { marked = true; markBytes = bytes; markTime = now; }
                    double window = marked ? (now - markTime) : now;
                    long moved = marked ? bytes - markBytes : bytes;
                    if (window > 0.3) progress.Report(moved * 8 / window / 1e6);
                }
                double end = clock.Elapsed.TotalSeconds;
                long total = Interlocked.Read(ref counter[0]);
                stop.Cancel();
                try { await Task.WhenAll(workers); } catch (Exception) { }
                token.ThrowIfCancellationRequested();
                double span = end - markTime;
                return span > 0.5 ? (total - markBytes) * 8 / span / 1e6 : 0;
            }
        }

        public static Task<double> Download(IProgress<double> progress, CancellationToken token) { return Transfer(true, 8, progress, token); }
        public static Task<double> Upload(IProgress<double> progress, CancellationToken token) { return Transfer(false, 8, progress, token); }

        // ---- route ---------------------------------------------------------

        public static void Trace(string host, Action<string> line, CancellationToken token)
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tracert.exe"), "-d -h 25 -w 1500 " + host)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
            };
            using (var process = Process.Start(info))
            using (token.Register(delegate { try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } }))
            {
                string text;
                while ((text = process.StandardOutput.ReadLine()) != null) line(text);
                process.WaitForExit();
            }
            token.ThrowIfCancellationRequested();
        }

        // Plain-language reading of a tracert output.
        public static string Analyze(List<string> lines)
        {
            var hops = new List<KeyValuePair<int, double>>();
            int silent = 0, total = 0;
            bool lastSilent = false;
            foreach (string text in lines)
            {
                var head = Regex.Match(text, @"^\s*(\d+)\s+(.*)$");
                if (!head.Success) continue;
                total++;
                var times = Regex.Matches(head.Groups[2].Value, @"(<?\d+)\s*ms").Cast<Match>()
                    .Select(m => double.Parse(m.Groups[1].Value.TrimStart('<'), CultureInfo.InvariantCulture)).ToList();
                lastSilent = times.Count == 0;
                if (lastSilent) silent++;
                else hops.Add(new KeyValuePair<int, double>(int.Parse(head.Groups[1].Value), times.Average()));
            }
            if (total == 0) return "Não foi possível ler a rota.";
            var notes = new List<string>();
            notes.Add(total + " saltos, " + silent + " sem resposta (roteadores intermediários costumam ignorar o teste e isso não indica falha).");
            if (lastSilent) notes.Add("O destino final não respondeu: pode estar bloqueando o teste ou haver perda no caminho.");
            for (int i = 1; i < hops.Count; i++)
                if (hops[i].Value - hops[i - 1].Value > 60)
                {
                    notes.Add("Salto " + hops[i].Key + " soma " + (hops[i].Value - hops[i - 1].Value).ToString("0") + " ms de uma vez. Se o atraso continua nos saltos seguintes, o gargalo está aí (provedor ou trecho internacional).");
                    break;
                }
            if (hops.Count > 0) notes.Add("Latência no último salto que respondeu: " + hops[hops.Count - 1].Value.ToString("0") + " ms.");
            return string.Join("\r\n", notes);
        }

        // ---- DNS benchmark -------------------------------------------------

        private static readonly string[] Domains = { "google.com", "youtube.com", "cloudflare.com", "microsoft.com", "wikipedia.org" };

        public static List<DnsResult> DnsCandidates()
        {
            var list = new List<DnsResult>();
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces()
                .Where(item => item.OperationalStatus == OperationalStatus.Up && item.NetworkInterfaceType != NetworkInterfaceType.Loopback))
                foreach (var address in adapter.GetIPProperties().DnsAddresses.Where(ip => ip.AddressFamily == AddressFamily.InterNetwork))
                    if (!list.Any(item => item.Address == address.ToString()))
                        list.Add(new DnsResult { Name = "Atual (" + address + ")", Address = address.ToString() });
            string[][] known = { new[] { "Cloudflare", "1.1.1.1" }, new[] { "Google", "8.8.8.8" }, new[] { "Quad9", "9.9.9.9" },
                new[] { "OpenDNS", "208.67.222.222" } };
            foreach (var item in known) if (!list.Any(have => have.Address == item[1])) list.Add(new DnsResult { Name = item[0] + " (" + item[1] + ")", Address = item[1] });
            return list;
        }

        private static byte[] DnsQuery(string domain, ushort id)
        {
            var bytes = new List<byte> { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (string label in domain.Split('.'))
            {
                bytes.Add((byte)label.Length);
                bytes.AddRange(Encoding.ASCII.GetBytes(label));
            }
            bytes.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            return bytes.ToArray();
        }

        public static void DnsBenchmark(DnsResult result, CancellationToken token)
        {
            var times = new List<double>();
            var random = new Random();
            foreach (string domain in Domains)
                for (int round = 0; round < 2; round++)
                {
                    token.ThrowIfCancellationRequested();
                    ushort id = (ushort)random.Next(1, 65535);
                    try
                    {
                        using (var udp = new UdpClient())
                        {
                            udp.Client.ReceiveTimeout = 1500;
                            udp.Connect(IPAddress.Parse(result.Address), 53);
                            var packet = DnsQuery(domain, id);
                            var timer = Stopwatch.StartNew();
                            udp.Send(packet, packet.Length);
                            IPEndPoint remote = null;
                            var reply = udp.Receive(ref remote);
                            if (reply.Length > 2 && reply[0] == (byte)(id >> 8) && reply[1] == (byte)id) times.Add(timer.Elapsed.TotalMilliseconds);
                            else result.Failed++;
                        }
                    }
                    catch (SocketException) { result.Failed++; }
                }
            times.Sort();
            if (times.Count > 0) result.Avg = times[times.Count / 2];
        }
    }
}
