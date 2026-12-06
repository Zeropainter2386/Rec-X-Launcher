using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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
        const string ServerHost = "api.recx.lol";
        static string BaseUrl => $"https://github.com/{Repo}/releases/latest/download/";
        static string LauncherUrl => $"https://github.com/{Repo}/releases/download/launcher/";
        static string FilesUrl => $"https://github.com/{Repo}/releases/download/files/";

        readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RecX");
        string GameDir => Path.Combine(root, "Game");
        string TempDir => Path.Combine(root, "Download");
        string VersionFile => Path.Combine(root, "version.txt");

        enum Mode { Install, Update, Play }
        Mode mode = Mode.Install;
        string remoteVersion = "";
        bool busy;

        readonly HttpClient http = new HttpClient();
        readonly Label title = new Label();
        readonly Label status = new Label();
        readonly ProgressBar bar = new ProgressBar();
        readonly CheckBox launchInVr = new CheckBox();
        readonly Button action = new Button();
        readonly Button uninstall = new Button();

        public LauncherForm()
        {
            Text = "RecX Launcher";
            ClientSize = new Size(640, 400);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 24, 28);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 10);
            DoubleBuffered = true;

            var bg = LoadBackground();
            if (bg != null) { BackgroundImage = bg; BackgroundImageLayout = ImageLayout.None; }

            title.Text = "RecX";
            title.Font = new Font("Segoe UI", 22, FontStyle.Bold);
            title.AutoSize = true;
            title.Location = new Point(22, 16);
            title.BackColor = Color.Transparent;

            launchInVr.Text = "Launch in VR";
            launchInVr.SetBounds(24, 254, 142, 28);
            launchInVr.BackColor = BackColor;
            launchInVr.Checked = false;
            launchInVr.Visible = false;

            status.SetBounds(24, 288, 592, 24);
            status.BackColor = Color.Transparent;
            status.Text = "Checking for updates...";

            bar.SetBounds(24, 316, 592, 16);

            action.SetBounds(24, 342, 440, 44);
            StyleButton(action, Color.FromArgb(255, 120, 40));
            action.Font = new Font("Segoe UI", 12, FontStyle.Bold);
            action.Text = "...";
            action.Enabled = false;
            action.Click += OnClick;

            uninstall.SetBounds(474, 342, 142, 44);
            StyleButton(uninstall, Color.FromArgb(70, 70, 78));
            uninstall.Text = "UNINSTALL";
            uninstall.Visible = false;
            uninstall.Click += OnUninstall;

            Controls.AddRange(new Control[] { title, status, bar, launchInVr, action, uninstall });

            http.Timeout = Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RecXLauncher/1.0");
            Directory.CreateDirectory(root);
            Shown += async (_, _) =>
            {
                if (await SelfUpdateAsync()) return;
                await CheckAsync();
            };
        }

        static void StyleButton(Button b, Color c)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = c;
            b.ForeColor = Color.White;
            b.Cursor = Cursors.Hand;
        }

        Image? LoadBackground()
        {
            using var s = typeof(LauncherForm).Assembly.GetManifestResourceStream("logo.png");
            if (s == null) return null;
            using var logo = Image.FromStream(s);
            var bmp = new Bitmap(ClientSize.Width, ClientSize.Height);
            using var g = Graphics.FromImage(bmp);
            g.Clear(BackColor);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float scale = Math.Min((float)bmp.Width / logo.Width, (float)bmp.Height / logo.Height);
            int w = (int)(logo.Width * scale), h = (int)(logo.Height * scale);
            g.DrawImage(logo, (bmp.Width - w) / 2, (bmp.Height - h) / 2, w, h);
            using var shade = new SolidBrush(Color.FromArgb(110, 0, 0, 0));
            g.FillRectangle(shade, 0, 0, bmp.Width, bmp.Height);
            return bmp;
        }

        static int LocalLauncherVersion()
        {
            using var s = typeof(LauncherForm).Assembly.GetManifestResourceStream("launcher_version.txt");
            if (s == null) return 0;
            using var r = new StreamReader(s);
            return int.TryParse(r.ReadToEnd().Trim(), out var v) ? v : 0;
        }

        async Task<bool> SelfUpdateAsync()
        {
            string exe = Environment.ProcessPath ?? "";
            if (exe == "" || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            string old = exe + ".old";
            string tmp = exe + ".new";
            try { if (File.Exists(old)) File.Delete(old); } catch { }

            try
            {
                string text = (await http.GetStringAsync(LauncherUrl + "launcher_version.txt")).Trim();
                if (!int.TryParse(text, out int remote) || remote <= LocalLauncherVersion()) return false;

                status.Text = "Updating launcher...";
                using (var resp = await http.GetAsync(LauncherUrl + "RecXLauncher.exe", HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    await DownloadFileAsync(resp.Content, tmp, "Updating launcher");
                }

                try
                {
                    File.Move(exe, old, true);
                    File.Move(tmp, exe, true);
                }
                catch
                {
                    if (!File.Exists(exe) && File.Exists(old)) File.Move(old, exe);
                    throw;
                }

                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
                Close();
                return true;
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                bar.Value = 0;
                status.Text = "Checking for updates...";
                return false;
            }
        }

        async Task DownloadFileAsync(HttpContent content, string path, string label)
        {
            long? total = content.Headers.ContentLength;
            status.Text = label + "...";
            bar.Value = 0;
            await using var source = await content.ReadAsStreamAsync();
            await using var destination = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true);
            long received = 0, previous = 0;
            var clock = Stopwatch.StartNew();
            var buffer = new byte[1 << 20];

            // Both the read loop and the timer run on the form's UI context.
            // The timer also refreshes the rate when the connection stalls.
            using var timer = new System.Windows.Forms.Timer { Interval = 1000 };
            void UpdateRate(object? sender, EventArgs e)
            {
                double seconds = clock.Elapsed.TotalSeconds;
                double rate = seconds > 0 ? (received - previous) / seconds : 0;
                previous = received;
                clock.Restart();
                string speed = rate >= 1_000_000 ? $"{rate / 1_000_000:F1} MB/s" : $"{rate / 1000:F0} kB/s";
                string progress = $"{received / 1_000_000d:F1} MB";
                if (total is > 0)
                {
                    bar.Value = (int)Math.Min(100, 100d * received / total.Value);
                    progress = $"{bar.Value}% ({received / 1_000_000d:F1} / {total.Value / 1_000_000d:F1} MB)";
                }
                status.Text = $"{label}... {progress} · {speed}";
            }

            timer.Tick += UpdateRate;
            timer.Start();
            int count;
            while ((count = await source.ReadAsync(buffer)) > 0)
            {
                received += count;
                await destination.WriteAsync(buffer.AsMemory(0, count));
            }
            timer.Stop();
            if (previous == 0 || received != previous)
                UpdateRate(null, EventArgs.Empty);
        }

        async Task CheckAsync()
        {
            string local = File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : "";
            bool installed = FindExe() != null;
            if (installed) EnsureServerConfig();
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

        void EnsureServerConfig()
        {
            try
            {
                var exe = FindExe();
                if (exe == null) return;
                string cfgDir = Path.Combine(Path.GetDirectoryName(exe)!, "BepInEx", "config");
                Directory.CreateDirectory(cfgDir);
                string cfg = Path.Combine(cfgDir, "rec.patcher2023.cfg");
                string line = "Address = " + ServerHost;

                if (!File.Exists(cfg))
                {
                    File.WriteAllText(cfg, "[Server]\r\n\r\n" + line + "\r\n");
                    return;
                }

                var lines = File.ReadAllLines(cfg).ToList();
                bool inServer = false;
                int idx = -1, serverHeader = -1;
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        inServer = t.Equals("[Server]", StringComparison.OrdinalIgnoreCase);
                        if (inServer) serverHeader = i;
                        continue;
                    }
                    int equals = t.IndexOf('=');
                    if (inServer && equals >= 0 && t.Substring(0, equals).Trim().Equals("Address", StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }

                if (idx >= 0)
                {
                    string address = lines[idx].Substring(lines[idx].IndexOf('=') + 1).Trim();
                   if (address.Equals(ServerHost, StringComparison.OrdinalIgnoreCase)) return;
                    lines[idx] = line;
                }
                else if (serverHeader >= 0)
                {
                    lines.Insert(serverHeader + 1, line);
                }
                else
                {
                    lines.Add("");
                    lines.Add("[Server]");
                    lines.Add(line);
                }
                File.WriteAllLines(cfg, lines);
            }
            catch { }
        }

        static void InstallBundledUiFile(string directory, string fileName)
        {
            string target = Path.Combine(directory, fileName);
            if (File.Exists(target)) return;

            using var resource = typeof(LauncherForm).Assembly.GetManifestResourceStream("RecXUiSwap." + fileName)
                ?? throw new InvalidDataException("Missing bundled UI file: " + fileName);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Path.GetRandomFileName());
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    resource.CopyTo(output);
                try { File.Move(temporary, target); }
                catch (IOException) when (File.Exists(target)) { } // Another launcher installed it first.
            }
            finally { File.Delete(temporary); }
        }

        // Downloads small game files listed in files.txt on the "files" release (the plugin)
        // and replaces any that changed. Each line: AssetName|path/inside/game/folder
        async Task SyncFilesAsync()
        {
            var exe = FindExe();
            if (exe == null) return;
            string gameRoot = Path.GetFullPath(Path.GetDirectoryName(exe)!);
            string uiDirectory = Path.Combine(gameRoot, "BepInEx", "plugins", "RecXUiSwap");
            InstallBundledUiFile(uiDirectory, "RecXUiSwap.dll");
            InstallBundledUiFile(uiDirectory, "logo.png");

            string manifest;
            try { manifest = await http.GetStringAsync(FilesUrl + "files.txt"); }
            catch { return; }

            foreach (var raw in manifest.Split('\n'))
            {
                string line = raw.Trim();
                if (line == "" || line.StartsWith("#")) continue;
                var parts = line.Split('|');
                if (parts.Length != 2) continue;
                string asset = parts[0].Trim();
                string rel = parts[1].Trim().Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                string target = Path.GetFullPath(Path.Combine(gameRoot, rel));
                if (!target.StartsWith(gameRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;

                try
                {
                    status.Text = "Checking " + asset + "...";
                    byte[] data = await http.GetByteArrayAsync(FilesUrl + Uri.EscapeDataString(asset));
                    if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(data)) continue;
                    status.Text = "Updating " + asset + "...";
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target, data);
                }
                catch { }
            }
        }

        void SetMode(Mode m, string text)
        {
            mode = m;
            launchInVr.Visible = m == Mode.Play;
            action.Text = m == Mode.Play ? "PLAY" : m == Mode.Update ? "UPDATE" : "INSTALL";
            status.Text = text;
            action.Enabled = true;
            uninstall.Visible = FindExe() != null;
            uninstall.Enabled = true;
        }

        async void OnClick(object? sender, EventArgs e)
        {
            if (busy) return;
            busy = true;
            action.Enabled = false;
            uninstall.Enabled = false;
            try
            {
                if (mode == Mode.Play)
                {
                    await LaunchAsync();
                    return;
                }
                await InstallAsync();
                File.WriteAllText(VersionFile, remoteVersion);
                EnsureServerConfig();
                await SyncFilesAsync();
                bar.Value = 100;
                SetMode(Mode.Play, "Ready to play!");
            }
            catch (Exception ex)
            {
                SetMode(mode, "Error: " + ex.Message);
            }
            finally { busy = false; }
        }

        void OnUninstall(object? sender, EventArgs e)
        {
            if (busy) return;
            var answer = MessageBox.Show("Uninstall RecX? This deletes all game files.", "Uninstall",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes) return;
            try
            {
                if (Directory.Exists(GameDir)) Directory.Delete(GameDir, true);
                if (Directory.Exists(TempDir)) Directory.Delete(TempDir, true);
                if (File.Exists(VersionFile)) File.Delete(VersionFile);
                bar.Value = 0;
                SetMode(Mode.Install, "Uninstalled.");
            }
            catch (Exception ex)
            {
                status.Text = "Uninstall failed (close the game first): " + ex.Message;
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

                await DownloadFileAsync(resp.Content, path, $"Downloading part {i}");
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

        async Task LaunchAsync()
        {
            var exe = FindExe();
            if (exe == null) { SetMode(Mode.Install, "Game files missing - click INSTALL."); return; }
            status.Text = "Checking game files...";
            await SyncFilesAsync();
            EnsureServerConfig();
            status.Text = "Starting RecX...";
            Process.Start(new ProcessStartInfo(exe)
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = true,
                Arguments = launchInVr.Checked ? "+forcemode:vr" : "+forcemode:screen"
            });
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
