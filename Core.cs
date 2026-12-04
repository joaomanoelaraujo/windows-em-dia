using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace WindowsEmDia
{
    internal sealed class DiskItem
    {
        public string Path;
        public long Bytes;
        public bool Folder;
    }

    internal sealed class ScanResult
    {
        public readonly List<DiskItem> Items = new List<DiskItem>();
        public readonly List<DiskItem> Large = new List<DiskItem>();
        public readonly List<DiskItem> Review = new List<DiskItem>();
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

        private static IEnumerable<DiskItem> Files(string path, CancellationToken token, Action skipped)
        {
            var directories = new Stack<string>();
            directories.Push(path);
            while (directories.Count > 0)
            {
                foreach (var item in Entries(directories.Pop(), token, skipped))
                {
                    if (item.Folder) directories.Push(item.Path);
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
            var systemFolders = new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.CommonApplicationData,
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData }
                .Select(Environment.GetFolderPath).Where(folder => !string.IsNullOrEmpty(folder))
                .Select(folder => folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).ToArray();
            Action skipped = delegate { result.Skipped++; };
            Action<DiskItem> count = delegate(DiskItem item)
            {
                result.Files++;
                result.Bytes += item.Bytes;
                if (largest.Count < 250 || largest.Comparer.Compare(item, largest.Min) > 0)
                {
                    largest.Add(item);
                    if (largest.Count > 250) largest.Remove(largest.Min);
                }
                if (item.Bytes >= 1024 * 1024 && ReviewExtensions.Contains(Path.GetExtension(item.Path)) &&
                    !systemFolders.Any(folder => item.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)))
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

        public static List<CleanupTarget> Targets()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var targets = new List<CleanupTarget>
            {
                new CleanupTarget("Temporários do usuário", "Arquivos antigos na pasta Temp do perfil.",
                    Path.Combine(local, "Temp")),
                new CleanupTarget("Temporários do Windows", "Arquivos antigos em Windows\\Temp. Sujeito a permissões.",
                    Path.Combine(windows, "Temp"))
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
            new KeyValuePair<string, string>("Microsoft.MicrosoftSolitaireCollection", "Microsoft Solitaire Collection"),
            new KeyValuePair<string, string>("Microsoft.BingNews", "Microsoft Notícias"),
            new KeyValuePair<string, string>("Microsoft.BingWeather", "Microsoft Clima"),
            new KeyValuePair<string, string>("Microsoft.GetHelp", "Obter Ajuda"),
            new KeyValuePair<string, string>("Microsoft.Getstarted", "Introdução / Dicas"),
            new KeyValuePair<string, string>("Microsoft.WindowsFeedbackHub", "Hub de Comentários"),
            new KeyValuePair<string, string>("Microsoft.People", "Pessoas"),
            new KeyValuePair<string, string>("Microsoft.MicrosoftOfficeHub", "Hub do Microsoft 365"),
            new KeyValuePair<string, string>("Clipchamp.Clipchamp", "Microsoft Clipchamp")
        };

        public static ToolResult PowerShell(string code, bool elevated)
        {
            string script = "$ErrorActionPreference='Stop'; try { " + code +
                " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
            string arguments = "-NoLogo -NoProfile -NonInteractive -EncodedCommand " +
                Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            return Run(@"WindowsPowerShell\v1.0\powershell.exe", arguments, elevated);
        }

        public static ToolResult Run(string executable, string arguments, bool elevated)
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, executable), arguments)
            {
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = elevated,
                CreateNoWindow = !elevated,
                WindowStyle = ProcessWindowStyle.Hidden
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
