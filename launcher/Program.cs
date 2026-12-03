using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RecXLauncher
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new LauncherForm());
        }
    }

    public class LauncherForm : Form
    {
        const string Repo = "retrorecgwp-lgtm/Rec-X-Launcher";
        const string PartPrefix = "RecRoom2023April.zip.part";
        static string BaseUrl => $"https://github.com/{Repo}/releases/latest/download/";

        readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RecX");
        string GameDir => Path.Combine(root, "Game");
        string TempDir => Path.Combine(root, "Download");
        string VersionFile => Path.Combine(root, "version.txt");

        enum Mode { Install, Update, Play }
        Mode mode = Mode.Install;
        string remoteVersion = "";

        readonly HttpClient http = new HttpClient();
        readonly Label status = new Label();
        readonly ProgressBar bar = new ProgressBar();
        readonly Button action = new Button();

        public LauncherForm()
        {
            Text = "RecX Launcher";
            ClientSize = new Size(520, 200);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 24, 28);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 10);

            var title = new Label { Text = "RecX", Font = new Font("Segoe UI", 22, FontStyle.Bold), AutoSize = true, Location = new Point(20, 15) };
            status.SetBounds(22, 70, 476, 24);
            status.Text = "Checking for updates...";
            bar.SetBounds(22, 100, 476, 18);
            action.SetBounds(22, 135, 476, 45);
            action.FlatStyle = FlatStyle.Flat;
            action.FlatAppearance.BorderSize = 0;
            action.BackColor = Color.FromArgb(255, 120, 40);
            action.ForeColor = Color.White;
            action.Font = new Font("Segoe UI", 12, FontStyle.Bold);
            action.Text = "...";
            action.Enabled = false;
            action.Click += OnClick;
            Controls.AddRange(new Control[] { title, status, bar, action });

            http.Timeout = Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RecXLauncher/1.0");
            Directory.CreateDirectory(root);
            Shown += async (_, _) => await CheckAsync();
        }

        async Task CheckAsync()
        {
            string local = File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : "";
            bool installed = FindExe() != null;
            try
            {
                remoteVersion = (await http.GetStringAsync(BaseUrl + "version.txt")).Trim();
            }
            catch
            {
                if (installed) SetMode(Mode.Play, "Offline - playing installed version.");
                else status.Text = "Can't reach update server. Check your internet.";
                return;
            }

            if (!installed) SetMode(Mode.Install, $"Game not installed. (Version {remoteVersion})");
            else if (local != remoteVersion) SetMode(Mode.Update, $"Update available: {local} -> {remoteVersion}");
            else SetMode(Mode.Play, $"Up to date. (Version {remoteVersion})");
        }

        void SetMode(Mode m, string text)
        {
            mode = m;
            action.Text = m == Mode.Play ? "PLAY" : m == Mode.Update ? "UPDATE" : "INSTALL";
            status.Text = text;
            action.Enabled = true;
        }

        async void OnClick(object? sender, EventArgs e)
        {
            if (mode == Mode.Play) { Launch(); return; }
            action.Enabled = false;
            try
            {
                await InstallAsync();
                File.WriteAllText(VersionFile, remoteVersion);
                bar.Value = 100;
                SetMode(Mode.Play, "Ready to play!");
            }
            catch (Exception ex)
            {
                SetMode(mode, "Error: " + ex.Message);
            }
        }

        async Task InstallAsync()
        {
            string tempVer = Path.Combine(TempDir, "version.txt");
            if (Directory.Exists(TempDir) && (!File.Exists(tempVer) || File.ReadAllText(tempVer).Trim() != remoteVersion))
                Directory.Delete(TempDir, true);
            Directory.CreateDirectory(TempDir);
            File.WriteAllText(tempVer, remoteVersion);

            var parts = new List<string>();
            for (int i = 1; ; i++)
            {
                string name = PartPrefix + i;
                using var resp = await http.GetAsync(BaseUrl + name, HttpCompletionOption.ResponseHeadersRead);
                if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    if (i == 1) throw new Exception("No game files found in the latest release.");
                    break;
                }
                resp.EnsureSuccessStatusCode();

                long total = resp.Content.Headers.ContentLength ?? -1;
                string path = Path.Combine(TempDir, name);
                parts.Add(path);

                if (total > 0 && File.Exists(path) && new FileInfo(path).Length == total) continue;

                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var dst = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true);
                var buf = new byte[1 << 20];
                long done = 0;
                int n, last = -1;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (total > 0)
                    {
                        int pct = (int)(done * 100 / total);
                        if (pct != last)
                        {
                            last = pct;
                            bar.Value = pct;
                            status.Text = $"Downloading part {i}... {pct}% ({done / 1048576} / {total / 1048576} MB)";
                        }
                    }
                }
            }

            status.Text = "Installing...";
            bar.Value = 0;
            if (Directory.Exists(GameDir)) Directory.Delete(GameDir, true);
            Directory.CreateDirectory(GameDir);

            var prog = new Progress<int>(p => { bar.Value = p; status.Text = $"Installing... {p}%"; });
            await Task.Run(() => Extract(parts, GameDir, prog));

            Directory.Delete(TempDir, true);
        }

        static void Extract(List<string> parts, string dest, IProgress<int> prog)
        {
            using var ms = new MultiPartStream(parts);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            string full = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
            int count = zip.Entries.Count, i = 0, last = -1;
            foreach (var entry in zip.Entries)
            {
                string target = Path.GetFullPath(Path.Combine(dest, entry.FullName));
                if (!target.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;
                if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                    Directory.CreateDirectory(target);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, true);
                }
                int pct = (int)(++i * 100L / count);
                if (pct != last) { last = pct; prog.Report(pct); }
            }
        }

        string? FindExe()
        {
            if (!Directory.Exists(GameDir)) return null;
            var exes = Directory.GetFiles(GameDir, "*.exe", SearchOption.AllDirectories)
                .Where(f => !Path.GetFileName(f).Contains("UnityCrashHandler", StringComparison.OrdinalIgnoreCase))
                .ToList();
            return exes.FirstOrDefault(f => Path.GetFileName(f).Contains("recroom", StringComparison.OrdinalIgnoreCase))
                ?? exes.FirstOrDefault();
        }

        void Launch()
        {
            var exe = FindExe();
            if (exe == null) { SetMode(Mode.Install, "Game files missing - click INSTALL."); return; }
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = true });
            Close();
        }
    }

    class MultiPartStream : Stream
    {
        readonly List<FileStream> parts;
        readonly long[] starts;
        readonly long length;
        long pos;

        public MultiPartStream(IEnumerable<string> files)
        {
            parts = files.Select(f => new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)).ToList();
            starts = new long[parts.Count];
            long s = 0;
            for (int i = 0; i < parts.Count; i++) { starts[i] = s; s += parts[i].Length; }
            length = s;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => pos; set => pos = value; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (pos >= length) return 0;
            int i = Array.BinarySearch(starts, pos);
            if (i < 0) i = ~i - 1;
            var fs = parts[i];
            long local = pos - starts[i];
            int toRead = (int)Math.Min(count, fs.Length - local);
            fs.Position = local;
            int n = fs.Read(buffer, offset, toRead);
            pos += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            pos = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => pos + offset,
                _ => length + offset
            };
            return pos;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) foreach (var p in parts) p.Dispose();
            base.Dispose(disposing);
        }
    }
}
