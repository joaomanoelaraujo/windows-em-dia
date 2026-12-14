using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: System.Reflection.AssemblyTitle("Windows em Dia")]
[assembly: System.Reflection.AssemblyProduct("Windows em Dia")]
[assembly: System.Reflection.AssemblyDescription("Utilitário portátil de espaço, limpeza e desempenho do Windows")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.0.0")]

namespace WindowsEmDia
{
    internal sealed class DiskItem
    {
        public string Path;
        public long Bytes;
        public bool Folder;
        public int DuplicateGroup;
    }

    internal sealed class ScanResult
    {
        public readonly List<DiskItem> Items = new List<DiskItem>();
        public readonly List<DiskItem> Large = new List<DiskItem>();
        public readonly List<DiskItem> Review = new List<DiskItem>();
        public readonly Dictionary<string, long> Categories = new Dictionary<string, long>();
        public long Bytes;
        public long Files;
        public long Skipped;
    }

    internal sealed class CleanupTarget
    {
        public readonly string Name;
        public readonly string Description;
        public readonly string[] Paths;
        public CleanupTarget(string name, string description, params string[] paths)
        {
            Name = name;
            Description = description;
            Paths = paths;
        }
    }

    internal sealed class CleanupFile
    {
        public string Path;
        public string Root;
        public DateTime Modified;
        public long Bytes;
    }

    internal sealed class CleanupPreview
    {
        public readonly List<CleanupFile> Files = new List<CleanupFile>();
        public readonly HashSet<string> Paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public long Bytes;
        public long Skipped;
    }

    internal static class Disk
    {
        private static readonly HashSet<string> ReviewExtensions = new HashSet<string>(
            new[] { ".msi", ".msix", ".appx", ".iso", ".zip", ".rar", ".7z", ".cab" },
            StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> Categories = ExtensionCategories();
        private static readonly string[] SystemFolders = new[]
        {
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData
        }.Select(Environment.GetFolderPath).Where(folder => !string.IsNullOrEmpty(folder))
            .Select(folder => folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).ToArray();

        private static Dictionary<string, string> ExtensionCategories()
        {
            var groups = new Dictionary<string, string>
            {
                { "Vídeos", ".mp4 .mkv .avi .mov .wmv .webm .m4v" },
                { "Fotos", ".jpg .jpeg .png .webp .gif .heic .bmp .tiff .raw .dng" },
                { "Áudio", ".mp3 .wav .flac .ogg .m4a .aac .wma" },
                { "Documentos", ".pdf .doc .docx .xls .xlsx .ppt .pptx .txt .csv .odt .ods .epub" },
                { "Compactados", ".zip .7z .rar .gz .tar .cab .xz .bz2" },
                { "Instaladores", ".msi .msix .appx .appxbundle .msixbundle .iso" },
                { "Programas", ".exe .dll .sys .ocx .lib .jar .pyd" }
            };
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in groups)
                foreach (string extension in entry.Value.Split(' ')) map.Add(extension, entry.Key);
            return map;
        }

        private static bool SystemPath(string path)
        {
            string directoryPath = path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return SystemFolders.Any(folder => directoryPath.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
        }

        public static string Size(long bytes)
        {
            double value = bytes;
            string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
            int index = 0;
            while (value >= 1024 && index < units.Length - 1)
            {
                value /= 1024;
                index++;
            }
            return value.ToString(index == 0 ? "0" : "0.0", CultureInfo.GetCultureInfo("pt-BR"))
                + " " + units[index];
        }

        public static bool FileError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException ||
                error is SecurityException || error is ArgumentException ||
                error is NotSupportedException;
        }

        public static bool PlainPath(string path)
        {
            for (string current = path; current != null; current = Path.GetDirectoryName(current))
            {
                FileAttributes attrs = File.GetAttributes(current);
                if ((attrs & FileAttributes.ReparsePoint) != 0) return false;
            }
            return true;
        }

        private static IEnumerable<DiskItem> Entries(string path, CancellationToken token, Action skipped)
        {
            IEnumerator<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator(); }
            catch (Exception error) { if (!FileError(error)) throw; skipped(); yield break; }
            using (entries)
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    string entry;
                    try
                    {
                        if (!entries.MoveNext()) yield break;
                        entry = entries.Current;
                    }
                    catch (Exception error)
                    {
                        if (!FileError(error)) throw;
                        skipped();
                        yield break;
                    }
                    DiskItem item;
                    try
                    {
                        FileAttributes attrs = File.GetAttributes(entry);
                        if ((attrs & FileAttributes.ReparsePoint) != 0)
                        {
                            skipped();
                            continue;
                        }
                        bool folder = (attrs & FileAttributes.Directory) != 0;
                        item = new DiskItem { Path = entry, Folder = folder,
                            Bytes = folder ? 0 : new FileInfo(entry).Length };
                    }
                    catch (Exception error)
                    {
                        if (!FileError(error)) throw;
                        skipped();
                        continue;
                    }
                    yield return item;
                }
            }
        }

        private static IEnumerable<DiskItem> Files(string path, CancellationToken token, Action skipped, bool excludeSystem = false)
        {
            var directories = new Stack<string>();
            if (excludeSystem && SystemPath(path)) yield break;
            directories.Push(path);
            while (directories.Count > 0)
            {
                foreach (var item in Entries(directories.Pop(), token, skipped))
                {
                    if (item.Folder)
                    {
                        if (!excludeSystem || !SystemPath(item.Path)) directories.Push(item.Path);
                    }
                    else yield return item;
                }
            }
        }

        private sealed class SizeComparer : IComparer<DiskItem>
        {
            public int Compare(DiskItem a, DiskItem b)
            {
                int size = a.Bytes.CompareTo(b.Bytes);
                return size == 0 ? StringComparer.Ordinal.Compare(a.Path, b.Path) : size;
            }
        }

        public static ScanResult Scan(string path, CancellationToken token, IProgress<long> progress)
        {
            if (!PlainPath(path)) throw new IOException("A pasta selecionada passa por um link ou ponto de montagem.");
            var result = new ScanResult();
            var largest = new SortedSet<DiskItem>(new SizeComparer());
            var review = new SortedSet<DiskItem>(largest.Comparer);
            DateTime reviewCutoff = DateTime.UtcNow.AddDays(-90);
            Action skipped = delegate { result.Skipped++; };
            Action<DiskItem> count = delegate(DiskItem item)
            {
                result.Files++;
                result.Bytes += item.Bytes;
                string extension = Path.GetExtension(item.Path);
                string category;
                if (!Categories.TryGetValue(extension, out category)) category = "Outros";
                long previous;
                result.Categories.TryGetValue(category, out previous);
                result.Categories[category] = previous + item.Bytes;
                if (largest.Count < 250 || largest.Comparer.Compare(item, largest.Min) > 0)
                {
                    largest.Add(item);
                    if (largest.Count > 250) largest.Remove(largest.Min);
                }
                if (item.Bytes >= 1024 * 1024 && ReviewExtensions.Contains(extension) && !SystemPath(item.Path))
                {
                    try
                    {
                        var candidate = new FileInfo(item.Path);
                        if (candidate.Exists && candidate.LastWriteTimeUtc < reviewCutoff &&
                            (candidate.Attributes & (FileAttributes.System | FileAttributes.Hidden)) == 0 &&
                            (review.Count < 250 || review.Comparer.Compare(item, review.Min) > 0))
                        {
                            review.Add(item);
                            if (review.Count > 250) review.Remove(review.Min);
                        }
                    }
                    catch (Exception error) { if (!FileError(error)) throw; }
                }
                if (result.Files % 2048 == 0 && progress != null) progress.Report(result.Files);
            };
            foreach (var child in Entries(path, token, skipped))
            {
                if (child.Folder)
                {
                    foreach (var item in Files(child.Path, token, skipped))
                    {
                        count(item);
                        child.Bytes += item.Bytes;
                    }
                }
                else count(child);
                result.Items.Add(child);
            }
            result.Items.Sort(new SizeComparer());
            result.Items.Reverse();
            result.Large.AddRange(largest.Reverse());
            result.Review.AddRange(review.Reverse());
            return result;
        }

        public static List<DiskItem> FindDuplicates(string path, CancellationToken token, IProgress<long> progress)
        {
            if (!PlainPath(path)) throw new IOException("Selecione uma pasta local sem redirecionamento.");
            if (SystemPath(path)) throw new IOException("Escolha uma pasta de dados para procurar cópias.");
            var bySize = new Dictionary<long, List<DiskItem>>();
            foreach (var file in Files(path, token, delegate { }, true))
            {
                if (file.Bytes < 1024 * 1024) continue;
                List<DiskItem> group;
                if (!bySize.TryGetValue(file.Bytes, out group)) bySize[file.Bytes] = group = new List<DiskItem>();
                group.Add(file);
            }

            var result = new List<DiskItem>();
            var buffer = new byte[128 * 1024];
            var identities = new HashSet<string>();
            int groupNumber = 0;
            long processed = 0;
            using (var hash = SHA256.Create())
            foreach (var sizeGroup in bySize.Where(entry => entry.Value.Count > 1).OrderByDescending(entry => entry.Key))
            {
                var matches = new Dictionary<string, List<DiskItem>>();
                foreach (var file in sizeGroup.Value)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (!PlainPath(file.Path)) continue;
                        FileAttributes attributes = File.GetAttributes(file.Path);
                        if ((attributes & (FileAttributes.Offline | FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        using (var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                            buffer.Length, FileOptions.SequentialScan))
                        {
                            FileData data;
                            if (stream.Length != file.Bytes || !GetFileInformationByHandle(stream.SafeFileHandle, out data)) continue;
                            string id = data.Volume + ":" + data.IndexHigh + ":" + data.IndexLow;
                            if (data.Links > 1 && !identities.Add(id)) continue;
                            hash.Initialize();
                            int count;
                            while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                token.ThrowIfCancellationRequested();
                                hash.TransformBlock(buffer, 0, count, null, 0);
                            }
                            hash.TransformFinalBlock(buffer, 0, 0);
                            string fingerprint = Convert.ToBase64String(hash.Hash);
                            List<DiskItem> identical;
                            if (!matches.TryGetValue(fingerprint, out identical)) matches[fingerprint] = identical = new List<DiskItem>();
                            identical.Add(file);
                        }
                    }
                    catch (Exception error) { if (!FileError(error)) throw; }
                    processed++;
                    if (progress != null && processed % 16 == 0) progress.Report(processed);
                }
                foreach (var group in matches.Values.Where(group => group.Count > 1))
                {
                    groupNumber++;
                    foreach (var item in group)
                    {
                        item.DuplicateGroup = groupNumber;
                        result.Add(item);
                    }
                }
            }
            return result;
        }

        public static List<CleanupTarget> Targets()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var targets = new List<CleanupTarget>
            {
                new CleanupTarget("Temporários do usuário", "Arquivos antigos na pasta Temp do perfil.",
                    Path.Combine(local, "Temp")),
                new CleanupTarget("Temporários do Windows", "Arquivos antigos em Windows\\Temp. Sujeito a permissões.",
                    Path.Combine(windows, "Temp")),
                new CleanupTarget("Cache de shaders DirectX", "Shaders antigos que o Windows pode recompilar.",
                    Path.Combine(local, "D3DSCache")),
                new CleanupTarget("Cache do Windows Update", "Pacotes de atualização já baixados. Exige administrador.",
                    Path.Combine(windows, "SoftwareDistribution", "Download")),
                new CleanupTarget("Relatórios de erro e dumps", "Relatórios do Windows e despejos de falhas de aplicativos.",
                    Path.Combine(local, "CrashDumps"), Path.Combine(local, "Microsoft", "Windows", "WER"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                        "Microsoft", "Windows", "WER", "ReportArchive")),
                new CleanupTarget("Cache do npm", "Pacotes antigos do cache local padrão do npm.",
                    Path.Combine(local, "npm-cache", "_cacache"))
            };
            string[,] browsers = { { "Chrome", @"Google\Chrome" }, { "Edge", @"Microsoft\Edge" },
                { "Brave", @"BraveSoftware\Brave-Browser" } };
            for (int i = 0; i < browsers.GetLength(0); i++)
            {
                string profile = Path.Combine(local, browsers[i, 1], "User Data", "Default");
                targets.Add(new CleanupTarget("Cache do " + browsers[i, 0], "Cache antigo do perfil Default.",
                    Path.Combine(profile, "Cache", "Cache_Data"),
                    Path.Combine(profile, "Code Cache")));
            }
            return targets;
        }

        public static CleanupPreview Preview(IEnumerable<CleanupTarget> targets, CancellationToken token)
        {
            var result = new CleanupPreview();
            var cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (var target in targets)
            foreach (string root in target.Paths)
            {
                token.ThrowIfCancellationRequested();
                try { if (!PlainPath(root)) { result.Skipped++; continue; } }
                catch (FileNotFoundException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                catch (Exception error) { if (!FileError(error)) throw; result.Skipped++; continue; }
                foreach (var item in Files(root, token, delegate { result.Skipped++; }))
                {
                    try
                    {
                        var file = new FileInfo(item.Path);
                        if (Eligible(file, cutoff) && result.Paths.Add(item.Path))
                        {
                            result.Files.Add(new CleanupFile { Root = root, Path = item.Path,
                                Bytes = file.Length, Modified = file.LastWriteTimeUtc });
                            result.Bytes += file.Length;
                        }
                    }
                    catch (Exception error) { if (!FileError(error)) throw; result.Skipped++; }
                }
            }
            return result;
        }

        private const FileAttributes Excluded = FileAttributes.Directory | FileAttributes.ReparsePoint |
            FileAttributes.System | FileAttributes.ReadOnly | FileAttributes.Offline;

        private static bool Eligible(FileInfo file, DateTime cutoff)
        {
            return file.Exists && (file.Attributes & Excluded) == 0 && file.LastWriteTimeUtc <= cutoff;
        }

        public static bool Delete(CleanupFile candidate)
        {
            string prefix = Path.GetFullPath(candidate.Root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string path = Path.GetFullPath(candidate.Path);
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !PlainPath(path)) return false;
            const uint deleteAndReadAttributes = 0x10080;
            const uint openExisting = 3;
            const uint openReparsePoint = 0x00200000;
            using (var handle = CreateFile(path, deleteAndReadAttributes, 0, IntPtr.Zero,
                openExisting, openReparsePoint, IntPtr.Zero))
            {
                if (handle.IsInvalid) return false;
                var resolved = new StringBuilder(32768);
                uint length = GetFinalPathNameByHandle(handle, resolved, (uint)resolved.Capacity, 0);
                if (length == 0 || length >= resolved.Capacity ||
                    !string.Equals(@"\\?\" + path, resolved.ToString(), StringComparison.OrdinalIgnoreCase)) return false;
                FileData data;
                if (!GetFileInformationByHandle(handle, out data) || (data.Attributes & Excluded) != 0) return false;
                long size = ((long)data.SizeHigh << 32) | data.SizeLow;
                long time = ((long)(uint)data.Write.dwHighDateTime << 32) | (uint)data.Write.dwLowDateTime;
                if (size != candidate.Bytes || time != candidate.Modified.ToFileTimeUtc() ||
                    time > DateTime.UtcNow.AddDays(-7).ToFileTimeUtc()) return false;
                // Mark the verified handle for deletion. The same path may resolve to different data later.
                var disposition = new FileDisposition { Delete = true };
                return SetFileInformationByHandle(handle, 4, ref disposition, Marshal.SizeOf(typeof(FileDisposition)));
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileData
        {
            public FileAttributes Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileDisposition
        {
            [MarshalAs(UnmanagedType.Bool)] public bool Delete;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share,
            IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint capacity, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileData data);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind,
            ref FileDisposition data, int size);
    }

    internal sealed class StartupItem
    {
        public string Name;
        public string Command;
        public bool Paused;
        public RegistryValueKind Kind;
    }

    internal static class Startup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string BackupKey = @"Software\WindowsEmDia\Startup";
        private const RegistryValueOptions Raw = RegistryValueOptions.DoNotExpandEnvironmentNames;

        public static List<StartupItem> Read()
        {
            var items = new List<StartupItem>();
            ReadKey(RunKey, false, items);
            ReadKey(BackupKey, true, items);
            return items.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Paused).ToList();
        }

        private static void ReadKey(string path, bool paused, List<StartupItem> items)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(path))
            {
                if (key == null) return;
                foreach (var name in key.GetValueNames())
                {
                    if (name.Length == 0) continue;
                    var value = key.GetValue(name, null, Raw) as string;
                    if (value == null) continue;
                    items.Add(new StartupItem { Name = name, Command = value, Paused = paused,
                        Kind = key.GetValueKind(name) });
                }
            }
        }

        public static void Toggle(StartupItem item)
        {
            using (var run = Registry.CurrentUser.CreateSubKey(RunKey))
            using (var backup = Registry.CurrentUser.CreateSubKey(BackupKey))
            {
                var source = item.Paused ? backup : run;
                var target = item.Paused ? run : backup;
                if (!Equals(source.GetValue(item.Name, null, Raw), item.Command) ||
                    source.GetValueKind(item.Name) != item.Kind)
                    throw new InvalidOperationException("A entrada mudou. Atualize a lista.");
                object existing = target.GetValue(item.Name, null, Raw);
                if (existing != null &&
                    (!Equals(existing, item.Command) || target.GetValueKind(item.Name) != item.Kind))
                    throw new InvalidOperationException("Já existe uma entrada diferente com o mesmo nome.");
                if (existing == null) target.SetValue(item.Name, item.Command, item.Kind);
                source.DeleteValue(item.Name, true);
            }
        }
    }

    internal sealed class ToolResult
    {
        public int ExitCode;
        public string Output;
    }

    internal static class WindowsTools
    {
        public static readonly KeyValuePair<string, string>[] OptionalApps =
        {
            new KeyValuePair<string, string>("Microsoft.Copilot", "Microsoft Copilot"),
            new KeyValuePair<string, string>("Microsoft.549981C3F5F10", "Cortana"),
            new KeyValuePair<string, string>("Microsoft.OutlookForWindows", "Outlook (novo)"),
            new KeyValuePair<string, string>("MSTeams", "Microsoft Teams"),
            new KeyValuePair<string, string>("Microsoft.GamingApp", "Xbox"),
            new KeyValuePair<string, string>("Microsoft.XboxGamingOverlay", "Xbox Game Bar"),
            new KeyValuePair<string, string>("Microsoft.YourPhone", "Vincular ao Celular"),
            new KeyValuePair<string, string>("Microsoft.Windows.DevHome", "Dev Home"),
            new KeyValuePair<string, string>("Microsoft.Todos", "Microsoft To Do"),
            new KeyValuePair<string, string>("Microsoft.ZuneVideo", "Filmes e TV"),
            new KeyValuePair<string, string>("Microsoft.WindowsMaps", "Mapas do Windows"),
            new KeyValuePair<string, string>("Microsoft.MicrosoftSolitaireCollection", "Microsoft Solitaire Collection"),
            new KeyValuePair<string, string>("Microsoft.BingNews", "Microsoft Notícias"),
            new KeyValuePair<string, string>("Microsoft.BingWeather", "Microsoft Clima"),
            new KeyValuePair<string, string>("Microsoft.GetHelp", "Obter Ajuda"),
            new KeyValuePair<string, string>("Microsoft.Getstarted", "Introdução / Dicas"),
            new KeyValuePair<string, string>("Microsoft.WindowsFeedbackHub", "Hub de Comentários"),
            new KeyValuePair<string, string>("Microsoft.People", "Pessoas"),
            new KeyValuePair<string, string>("Microsoft.MicrosoftOfficeHub", "Hub do Microsoft 365"),
            new KeyValuePair<string, string>("Clipchamp.Clipchamp", "Microsoft Clipchamp"),
            new KeyValuePair<string, string>("Microsoft.BingSearch", "Pesquisa do Bing no Iniciar"),
            new KeyValuePair<string, string>("Microsoft.MixedReality.Portal", "Portal de Realidade Misturada"),
            new KeyValuePair<string, string>("Microsoft.Microsoft3DViewer", "Visualizador 3D"),
            new KeyValuePair<string, string>("Microsoft.Print3D", "Print 3D"),
            new KeyValuePair<string, string>("Microsoft.SkypeApp", "Skype"),
            new KeyValuePair<string, string>("Microsoft.OneConnect", "Planos Móveis"),
            new KeyValuePair<string, string>("Microsoft.Wallet", "Microsoft Pay"),
            new KeyValuePair<string, string>("MicrosoftCorporationII.MicrosoftFamily", "Microsoft Family"),
            new KeyValuePair<string, string>("Microsoft.MicrosoftStickyNotes", "Notas Autoadesivas"),
            new KeyValuePair<string, string>("Microsoft.Whiteboard", "Microsoft Whiteboard"),
            new KeyValuePair<string, string>("Microsoft.PowerAutomateDesktop", "Power Automate"),
            new KeyValuePair<string, string>("MicrosoftCorporationII.QuickAssist", "Assistência Rápida"),
            new KeyValuePair<string, string>("microsoft.windowscommunicationsapps", "Email e Calendário"),
            new KeyValuePair<string, string>("SpotifyAB.SpotifyMusic", "Spotify"),
            new KeyValuePair<string, string>("Disney.37853FC22B2CE", "Disney+"),
            new KeyValuePair<string, string>("4DF9E0F8.Netflix", "Netflix"),
            new KeyValuePair<string, string>("AmazonVideo.PrimeVideo", "Prime Video"),
            new KeyValuePair<string, string>("BytedancePte.Ltd.TikTok", "TikTok"),
            new KeyValuePair<string, string>("king.com.CandyCrushSaga", "Candy Crush Saga"),
            new KeyValuePair<string, string>("king.com.CandyCrushSodaSaga", "Candy Crush Soda Saga")
        };

        // Apps that the "Desempenho e trabalho" removal profile keeps.
        public static readonly HashSet<string> WorkApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft.OutlookForWindows", "MSTeams", "Microsoft.Todos", "Microsoft.MicrosoftOfficeHub",
            "Microsoft.MicrosoftStickyNotes", "Microsoft.Whiteboard", "Microsoft.PowerAutomateDesktop",
            "MicrosoftCorporationII.QuickAssist", "microsoft.windowscommunicationsapps"
        };

        public static ToolResult PowerShell(string code, bool elevated)
        {
            string script = "$ErrorActionPreference='Stop'; try { " + code +
                " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
            string arguments = "-NoLogo -NoProfile -NonInteractive -EncodedCommand " +
                Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            return Run(@"WindowsPowerShell\v1.0\powershell.exe", arguments, elevated);
        }

        public static ToolResult RemoveProvisionedApps(IEnumerable<string> selected)
        {
            var apps = selected.ToList();
            var allowed = new HashSet<string>(OptionalApps.Select(app => app.Key), StringComparer.Ordinal);
            if (apps.Count < 1 || apps.Count > 29 || apps.Any(app => !allowed.Contains(app)))
                throw new ArgumentException("Escolha apps do catálogo.");
            string names = string.Join(",", apps.Select(app => "'" + app + "'"));
            return PowerShell("$apps=@(" + names + "); $result=536870912; " +
                "for($i=0;$i -lt $apps.Count;$i++) { $name=$apps[$i]; $failed=$false; " +
                "try { Get-AppxProvisionedPackage -Online | Where-Object DisplayName -eq $name | ForEach-Object { " +
                "Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName | Out-Null } } catch { $failed=$true }; " +
                "try { $installed=@(Get-AppxPackage -AllUsers -PackageTypeFilter Bundle -Name $name); " +
                "$installed | ForEach-Object { Remove-AppxPackage -AllUsers -Package $_.PackageFullName -Confirm:$false }; " +
                "Get-AppxPackage -AllUsers -PackageTypeFilter Main -Name $name | Where-Object { " +
                "$_.PackageUserInformation | Where-Object InstallState -eq 'Installed' } | ForEach-Object { " +
                "Remove-AppxPackage -AllUsers -Package $_.PackageFullName -Confirm:$false }; " +
                "if ((Get-AppxPackage -AllUsers -PackageTypeFilter Main -Name $name | Where-Object { " +
                "$_.PackageUserInformation | Where-Object InstallState -eq 'Installed' }) -or " +
                "(Get-AppxProvisionedPackage -Online | Where-Object DisplayName -eq $name)) { $failed=$true } " +
                "} catch { $failed=$true }; if($failed) { $result=$result -bor (1 -shl $i) } }; exit $result", true);
        }

        // Exit: 0 ok, 2 not confirmed, 3 System Protection could not be enabled.
        // Lifts the Windows 24h throttle only for this call, then restores the previous value.
        public static ToolResult CreateRestorePoint()
        {
            return PowerShell("$drive=$env:SystemDrive+'\\'; $name='Windows em Dia ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'); "
                + "$key='HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\SystemRestore'; $freq='SystemRestorePointCreationFrequency'; "
                + "$old=(Get-ItemProperty $key -ErrorAction SilentlyContinue).$freq; "
                + "try { try { Enable-ComputerRestore -Drive $drive } catch { exit 3 }; "
                + "Set-ItemProperty $key $freq 0 -Type DWord; "
                + "Checkpoint-Computer -Description $name -RestorePointType MODIFY_SETTINGS } "
                + "finally { if ($old -eq $null) { Remove-ItemProperty $key $freq -ErrorAction SilentlyContinue } "
                + "else { Set-ItemProperty $key $freq $old -Type DWord } }; "
                + "if (!(Get-ComputerRestorePoint | Where-Object { $_.Description -eq $name })) { exit 2 }", true);
        }

        private const string EdgePolicy = @"Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Edge";
        private const string EdgeUpdatePolicy = @"Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\EdgeUpdate";
        private const string EdgeStableUpdate = "Update{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}";

        // Stops Edge from running in the background and updating, without uninstalling it (WebView2 stays).
        public static ToolResult DisableEdge(bool disable)
        {
            return PowerShell(EdgeScript(disable), true);
        }

        internal static string EdgeScript(bool disable)
        {
            string services = "foreach($n in 'edgeupdate','edgeupdatem','MicrosoftEdgeElevationService'){ "
                + "if(Get-Service -Name $n -ErrorAction SilentlyContinue){ ";
            string script;
            if (disable)
                script = "$p='" + EdgePolicy + "'; $u='" + EdgeUpdatePolicy + "'; "
                    + "foreach($k in $p,$u){ if(!(Test-Path $k)){ New-Item -Path $k -Force | Out-Null } }; "
                    + "New-ItemProperty -Path $p -Name StartupBoostEnabled -Value 0 -PropertyType DWord -Force | Out-Null; "
                    + "New-ItemProperty -Path $p -Name BackgroundModeEnabled -Value 0 -PropertyType DWord -Force | Out-Null; "
                    + "New-ItemProperty -Path $u -Name '" + EdgeStableUpdate + "' -Value 0 -PropertyType DWord -Force | Out-Null; "
                    + services + "Set-Service -Name $n -StartupType Disabled; Stop-Service -Name $n -Force -ErrorAction SilentlyContinue } }; "
                    + "Get-ScheduledTask -TaskName 'MicrosoftEdgeUpdate*' -ErrorAction SilentlyContinue | Disable-ScheduledTask | Out-Null; "
                    + RemoveEdgeAutoLaunch + "Stop-Process -Name msedge -Force -ErrorAction SilentlyContinue";
            else
                script = "Remove-ItemProperty -Path '" + EdgePolicy + "' -Name StartupBoostEnabled,BackgroundModeEnabled -ErrorAction SilentlyContinue; "
                    + "Remove-ItemProperty -Path '" + EdgeUpdatePolicy + "' -Name '" + EdgeStableUpdate + "' -ErrorAction SilentlyContinue; "
                    + services + "Set-Service -Name $n -StartupType Manual } }; "
                    + "Set-Service -Name edgeupdate -StartupType Automatic -ErrorAction SilentlyContinue; "
                    + "Get-ScheduledTask -TaskName 'MicrosoftEdgeUpdate*' -ErrorAction SilentlyContinue | Enable-ScheduledTask | Out-Null";
            return script;
        }

        private const string RemoveEdgeAutoLaunch =
            "foreach($run in 'Registry::HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Run',"
            + "'Registry::HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run'){ "
            + "$item=Get-ItemProperty -Path $run -ErrorAction SilentlyContinue; if($item){ "
            + "$item.PSObject.Properties | Where-Object { $_.Name -like 'MicrosoftEdgeAutoLaunch*' } | ForEach-Object { "
            + "Remove-ItemProperty -Path $run -Name $_.Name -ErrorAction SilentlyContinue } } }; ";

        // True when the Edge policy and updater services show it is disabled.
        public static bool EdgeDisabled()
        {
            object boost = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", null);
            object start = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\edgeupdate", "Start", null);
            return boost != null && Convert.ToInt32(boost) == 0 && (start == null || Convert.ToInt32(start) == 4);
        }

        public static ToolResult RemoveEdge()
        {
            string winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WindowsApps", "winget.exe");
            var info = new FileInfo(winget);
            if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) == 0)
                throw new InvalidOperationException("O atalho do WinGet não está disponível. Confira o Edge em Aplicativos instalados.");
            return Run(winget, "uninstall --id Microsoft.Edge --exact --source winget --disable-interactivity", false);
        }

        public static ToolResult Run(string executable, string arguments, bool elevated)
        {
            return Run(executable, arguments, elevated, false);
        }

        // visible: show the console window so long jobs (DISM, SFC) display their progress.
        public static ToolResult Run(string executable, string arguments, bool elevated, bool visible)
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, executable), arguments)
            {
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = elevated,
                CreateNoWindow = !elevated && !visible,
                WindowStyle = visible ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden
            };
            if (elevated) info.Verb = "runas";
            else { info.RedirectStandardOutput = true; info.RedirectStandardError = true; }
            try
            {
                using (var process = Process.Start(info))
                {
                    if (elevated) { process.WaitForExit(); return new ToolResult { ExitCode = process.ExitCode, Output = "" }; }
                    var output = process.StandardOutput.ReadToEndAsync();
                    var errors = process.StandardError.ReadToEndAsync();
                    process.WaitForExit();
                    return new ToolResult { ExitCode = process.ExitCode, Output = (output.Result + errors.Result).Trim() };
                }
            }
            catch (Win32Exception error)
            {
                if (error.NativeErrorCode == 1223) throw new OperationCanceledException("Permissão administrativa cancelada.");
                throw;
            }
        }
    }
}
