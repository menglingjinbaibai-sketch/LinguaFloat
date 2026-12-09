using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("LinguaFloat 安装向导")]
[assembly: AssemblyDescription("LinguaFloat — Windows 屏幕原位悬浮翻译助手 安装与卸载程序")]
[assembly: AssemblyCompany("LinguaFloat Studio")]
[assembly: AssemblyProduct("LinguaFloat 实时屏幕原位翻译")]
[assembly: AssemblyCopyright("Copyright © 2026 LinguaFloat Studio")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

namespace LinguaFloat.Setup
{
    internal static class AppMeta
    {
        public const string AppId = "LinguaFloat";
        public const string AppName = "LinguaFloat";
        public const string DisplayName = "LinguaFloat 实时屏幕原位翻译";
        public const string Version = "1.2.0";
        public const string Publisher = "LinguaFloat Studio";
        public const string MainExeName = "LinguaFloat.exe";
        public const string UninstallExeName = "Uninstall.exe";
        public const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LinguaFloat";
        public const string AutoRunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string FooterMagic = "LFSFX120"; // 8 ASCII bytes
        public const int FooterSize = 24;             // int64 offset + int64 length + 8-byte magic
    }

    internal sealed class PayloadFooter
    {
        public long Offset;
        public long Length;
    }

    /// <summary>
    /// Read-only seekable slice over a FileStream so ZipArchive can stream directly from the appended payload without temp files.
    /// </summary>
    internal sealed class ReadOnlySubStream : Stream
    {
        private readonly Stream _baseStream;
        private readonly long _start;
        private readonly long _length;
        private long _position;

        public ReadOnlySubStream(Stream baseStream, long start, long length)
        {
            _baseStream = baseStream;
            _start = start;
            _length = length;
            _position = 0;
            _baseStream.Seek(_start, SeekOrigin.Begin);
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { return _length; } }

        public override long Position
        {
            get { return _position; }
            set { Seek(value, SeekOrigin.Begin); }
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = _length - _position;
            if (remaining <= 0)
                return 0;
            if (count > remaining)
                count = (int)remaining;

            _baseStream.Seek(_start + _position, SeekOrigin.Begin);
            int read = _baseStream.Read(buffer, offset, count);
            _position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long target;
            if (origin == SeekOrigin.Begin)
                target = offset;
            else if (origin == SeekOrigin.Current)
                target = _position + offset;
            else
                target = _length + offset;

            if (target < 0) target = 0;
            if (target > _length) target = _length;

            _position = target;
            _baseStream.Seek(_start + _position, SeekOrigin.Begin);
            return _position;
        }

        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }

    internal static class NativeDwm
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplyDarkThemeChrome(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
                int round = 2;
                DwmSetWindowAttribute(hwnd, 33, ref round, 4); // DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND
            }
            catch { }
        }
    }

    internal static class InstallerEngine
    {
        public static string GetCurrentExePath()
        {
            return Process.GetCurrentProcess().MainModule.FileName;
        }

        public static string GetDefaultInstallDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "Programs", AppMeta.AppName);
        }

        public static string GetExistingInstallDirOrDefault()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppMeta.UninstallRegKey, false))
                {
                    if (key != null)
                    {
                        string loc = key.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(loc))
                            return loc;
                    }
                }
            }
            catch { }
            return GetDefaultInstallDir();
        }

        public static PayloadFooter TryReadPayloadFooter(string exePath)
        {
            try
            {
                FileInfo fi = new FileInfo(exePath);
                if (!fi.Exists || fi.Length <= AppMeta.FooterSize)
                    return null;

                using (FileStream fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    fs.Seek(-AppMeta.FooterSize, SeekOrigin.End);
                    using (BinaryReader br = new BinaryReader(fs))
                    {
                        long offset = br.ReadInt64();
                        long length = br.ReadInt64();
                        byte[] magicBytes = br.ReadBytes(8);
                        string magic = Encoding.ASCII.GetString(magicBytes);
                        if (magic != AppMeta.FooterMagic)
                            return null;
                        if (offset <= 0 || length <= 0 || offset + length + AppMeta.FooterSize != fi.Length)
                            return null;

                        PayloadFooter footer = new PayloadFooter();
                        footer.Offset = offset;
                        footer.Length = length;
                        return footer;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        public static long EstimateUncompressedBytes(string exePath, PayloadFooter footer)
        {
            try
            {
                using (FileStream fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (ReadOnlySubStream sub = new ReadOnlySubStream(fs, footer.Offset, footer.Length))
                using (ZipArchive zip = new ZipArchive(sub, ZipArchiveMode.Read, false))
                {
                    long total = 0;
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        total += entry.Length;
                    }
                    return total;
                }
            }
            catch
            {
                return footer != null ? footer.Length * 2 : 150L * 1024 * 1024;
            }
        }

        public static void StopRunningInstances()
        {
            try
            {
                int selfPid = Process.GetCurrentProcess().Id;
                Process[] procs = Process.GetProcessesByName("LinguaFloat");
                foreach (Process p in procs)
                {
                    try
                    {
                        if (p.Id == selfPid) continue;
                        try
                        {
                            if (p.CloseMainWindow())
                            {
                                if (p.WaitForExit(1200))
                                    continue;
                            }
                        }
                        catch { }

                        if (!p.HasExited)
                        {
                            p.Kill();
                            p.WaitForExit(4000);
                        }
                    }
                    catch { }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }
            catch { }
        }

        public static void PerformInstall(
            string setupExePath,
            PayloadFooter footer,
            string installDir,
            bool createDesktopShortcut,
            bool createStartMenuShortcut,
            bool enableAutoStart,
            bool registerSystemUninstall,
            Action<int, string> onProgress)
        {
            if (onProgress != null) onProgress(3, "正在检测并关闭运行中的 LinguaFloat 实例...");
            StopRunningInstances();
            Thread.Sleep(250);

            Directory.CreateDirectory(installDir);

            long totalUncompressed = 0;
            using (FileStream fs = new FileStream(setupExePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (ReadOnlySubStream sub = new ReadOnlySubStream(fs, footer.Offset, footer.Length))
            using (ZipArchive zip = new ZipArchive(sub, ZipArchiveMode.Read, false))
            {
                int totalEntries = zip.Entries.Count;
                int index = 0;

                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    index++;
                    string relPath = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    string fullDest = Path.GetFullPath(Path.Combine(installDir, relPath));

                    // Zip-slip guard
                    string normalizedRoot = Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (!fullDest.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(fullDest);
                        continue;
                    }

                    string parentDir = Path.GetDirectoryName(fullDest);
                    if (!string.IsNullOrEmpty(parentDir))
                        Directory.CreateDirectory(parentDir);

                    int pct = 8 + (int)((double)index / Math.Max(1, totalEntries) * 76.0);
                    if (onProgress != null)
                        onProgress(pct, "正在释放文件: " + entry.Name);

                    ExtractEntryWithRetry(entry, fullDest);
                    totalUncompressed += entry.Length;
                }
            }

            if (onProgress != null) onProgress(88, "正在生成卸载程序...");
            string uninstallerPath = Path.Combine(installDir, AppMeta.UninstallExeName);
            WriteUninstallerStub(setupExePath, footer.Offset, uninstallerPath);

            string mainExePath = Path.Combine(installDir, AppMeta.MainExeName);

            if (createDesktopShortcut)
            {
                if (onProgress != null) onProgress(92, "正在创建桌面快捷方式...");
                string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(
                    Path.Combine(desktopDir, AppMeta.AppName + ".lnk"),
                    mainExePath,
                    "",
                    installDir,
                    mainExePath + ",0",
                    AppMeta.DisplayName);
            }

            if (createStartMenuShortcut)
            {
                if (onProgress != null) onProgress(95, "正在创建开始菜单快捷方式...");
                string startPrograms = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                string appMenuFolder = Path.Combine(startPrograms, AppMeta.AppName);
                Directory.CreateDirectory(appMenuFolder);

                CreateShortcut(
                    Path.Combine(appMenuFolder, AppMeta.AppName + ".lnk"),
                    mainExePath,
                    "",
                    installDir,
                    mainExePath + ",0",
                    AppMeta.DisplayName);

                CreateShortcut(
                    Path.Combine(appMenuFolder, "卸载 " + AppMeta.AppName + ".lnk"),
                    uninstallerPath,
                    "--uninstall",
                    installDir,
                    uninstallerPath + ",0",
                    "卸载 " + AppMeta.DisplayName);
            }

            if (registerSystemUninstall)
            {
                if (onProgress != null) onProgress(98, "正在注册 Windows 应用与卸载信息...");
                RegisterUninstallerInRegistry(installDir, mainExePath, uninstallerPath, totalUncompressed);
                ConfigureAutoStart(enableAutoStart, mainExePath);
            }

            if (onProgress != null) onProgress(100, "安装完成！");
        }

        private static void ExtractEntryWithRetry(ZipArchiveEntry entry, string destPath)
        {
            int attempts = 0;
            while (true)
            {
                attempts++;
                try
                {
                    if (File.Exists(destPath))
                    {
                        File.SetAttributes(destPath, FileAttributes.Normal);
                    }
                    entry.ExtractToFile(destPath, true);
                    return;
                }
                catch (IOException)
                {
                    if (attempts >= 6) throw;
                    StopRunningInstances();
                    Thread.Sleep(350);
                }
                catch (UnauthorizedAccessException)
                {
                    if (attempts >= 6) throw;
                    StopRunningInstances();
                    Thread.Sleep(350);
                }
            }
        }

        private static void WriteUninstallerStub(string setupExePath, long stubLength, string uninstallerPath)
        {
            byte[] buffer = new byte[65536];
            long remaining = stubLength;
            using (FileStream input = new FileStream(setupExePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream output = new FileStream(uninstallerPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                while (remaining > 0)
                {
                    int toRead = (int)Math.Min(buffer.Length, remaining);
                    int read = input.Read(buffer, 0, toRead);
                    if (read <= 0) break;
                    output.Write(buffer, 0, read);
                    remaining -= read;
                }
            }
        }

        private static void RegisterUninstallerInRegistry(string installDir, string mainExePath, string uninstallerPath, long totalBytes)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(AppMeta.UninstallRegKey))
            {
                if (key == null) return;
                key.SetValue("DisplayName", AppMeta.DisplayName, RegistryValueKind.String);
                key.SetValue("DisplayVersion", AppMeta.Version, RegistryValueKind.String);
                key.SetValue("Publisher", AppMeta.Publisher, RegistryValueKind.String);
                key.SetValue("DisplayIcon", mainExePath + ",0", RegistryValueKind.String);
                key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"), RegistryValueKind.String);
                key.SetValue("UninstallString", "\"" + uninstallerPath + "\" --uninstall", RegistryValueKind.String);
                key.SetValue("QuietUninstallString", "\"" + uninstallerPath + "\" --uninstall --silent", RegistryValueKind.String);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                int sizeKb = (int)Math.Max(1024L, totalBytes / 1024L);
                key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
            }
        }

        private static void ConfigureAutoStart(bool enable, string mainExePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(AppMeta.AutoRunRegKey))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        key.SetValue(AppMeta.AppId, "\"" + mainExePath + "\" --autostart", RegistryValueKind.String);
                    }
                    else
                    {
                        if (key.GetValue(AppMeta.AppId) != null)
                            key.DeleteValue(AppMeta.AppId, false);
                    }
                }
            }
            catch { }
        }

        public static void CreateShortcut(
            string shortcutPath,
            string targetPath,
            string arguments,
            string workingDirectory,
            string iconLocation,
            string description)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { shortcutPath });

                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                if (!string.IsNullOrEmpty(arguments))
                    scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { arguments });
                if (!string.IsNullOrEmpty(workingDirectory))
                    scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDirectory });
                if (!string.IsNullOrEmpty(iconLocation))
                    scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconLocation });
                if (!string.IsNullOrEmpty(description))
                    scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });

                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                Marshal.FinalReleaseComObject(shortcut);
                Marshal.FinalReleaseComObject(shell);
            }
            catch { }
        }

        public static void PerformUninstall(string installDir, bool purgeUserData, Action<int, string> onProgress)
        {
            if (onProgress != null) onProgress(10, "正在停止运行中的 LinguaFloat...");
            StopRunningInstances();
            Thread.Sleep(300);

            if (onProgress != null) onProgress(30, "正在移除快捷方式...");
            try
            {
                string desktopShortcut = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    AppMeta.AppName + ".lnk");
                if (File.Exists(desktopShortcut))
                    File.Delete(desktopShortcut);

                string startMenuFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    AppMeta.AppName);
                if (Directory.Exists(startMenuFolder))
                    Directory.Delete(startMenuFolder, true);
            }
            catch { }

            if (onProgress != null) onProgress(50, "正在清理注册表项...");
            try
            {
                ConfigureAutoStart(false, "");
                Registry.CurrentUser.DeleteSubKeyTree(AppMeta.UninstallRegKey, false);
            }
            catch { }

            if (purgeUserData)
            {
                if (onProgress != null) onProgress(65, "正在清除本地配置与翻译缓存...");
                try
                {
                    string userDataDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        AppMeta.AppName);
                    if (Directory.Exists(userDataDir))
                        Directory.Delete(userDataDir, true);
                }
                catch { }
            }

            if (onProgress != null) onProgress(82, "正在删除程序目录文件...");
            string selfPath = GetCurrentExePath();
            if (!string.IsNullOrWhiteSpace(installDir) && Directory.Exists(installDir))
            {
                foreach (string file in Directory.GetFiles(installDir, "*", SearchOption.AllDirectories))
                {
                    if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(selfPath), StringComparison.OrdinalIgnoreCase))
                        continue;
                    try
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                        File.Delete(file);
                    }
                    catch { }
                }

                // Delete subdirectories bottom-up
                string[] dirs = Directory.GetDirectories(installDir, "*", SearchOption.AllDirectories);
                Array.Sort(dirs, (a, b) => b.Length.CompareTo(a.Length));
                foreach (string d in dirs)
                {
                    try { Directory.Delete(d, true); } catch { }
                }

                // Try removing installDir itself if we're not running from inside it
                try
                {
                    if (!Path.GetFullPath(selfPath).StartsWith(
                        Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        Directory.Delete(installDir, true);
                    }
                }
                catch { }
            }

            if (onProgress != null) onProgress(100, "卸载已完成。");
        }

        public static void ScheduleSelfCleanup(string installDir)
        {
            try
            {
                string selfPath = GetCurrentExePath();
                if (string.IsNullOrWhiteSpace(installDir)) return;

                string normRoot = Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!Path.GetFullPath(selfPath).StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                    return;

                string cmdArgs = string.Format(
                    "/C ping 127.0.0.1 -n 3 > nul & del /f /q \"{0}\" & rmdir /s /q \"{1}\"",
                    selfPath,
                    installDir.TrimEnd(Path.DirectorySeparatorChar));

                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", cmdArgs);
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                Process.Start(psi);
            }
            catch { }
        }

        public static string FormatBytes(long bytes)
        {
            double mb = bytes / (1024.0 * 1024.0);
            if (mb >= 1024.0)
                return string.Format("{0:0.00} GB", mb / 1024.0);
            return string.Format("{0:0.0} MB", mb);
        }
    }

    internal static class UiPalette
    {
        public static readonly Color BgWindow = Color.FromArgb(18, 20, 24);
        public static readonly Color BgCard = Color.FromArgb(27, 30, 37);
        public static readonly Color BgInput = Color.FromArgb(22, 24, 30);
        public static readonly Color Line = Color.FromArgb(44, 49, 60);
        public static readonly Color Accent = Color.FromArgb(234, 94, 71);
        public static readonly Color AccentHover = Color.FromArgb(242, 112, 91);
        public static readonly Color Success = Color.FromArgb(52, 199, 123);
        public static readonly Color TextPrimary = Color.FromArgb(243, 244, 246);
        public static readonly Color TextSecondary = Color.FromArgb(156, 163, 175);
        public static readonly Color BtnSecondary = Color.FromArgb(36, 40, 49);
        public static readonly Color BtnSecondaryHover = Color.FromArgb(48, 53, 65);
    }

    internal sealed class SealBadgeBox : Control
    {
        public SealBadgeBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Size = new Size(48, 48);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            RectangleF rect = new RectangleF(1f, 1f, Width - 3f, Height - 3f);
            float r = Width * 0.24f;
            float d = r * 2f;

            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddArc(rect.X, rect.Y, d, d, 180, 90);
                path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
                path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
                path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
                path.CloseFigure();

                using (LinearGradientBrush brush = new LinearGradientBrush(
                    rect,
                    Color.FromArgb(234, 94, 71),
                    Color.FromArgb(200, 64, 44),
                    90f))
                {
                    g.FillPath(brush, path);
                }

                using (Pen pen = new Pen(Color.FromArgb(75, 255, 245, 238), 1.2f))
                {
                    g.DrawPath(pen, path);
                }
            }

            using (Font f = new Font("Microsoft YaHei UI", Height * 0.48f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(250, 248, 245)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString("译", f, tb, new RectangleF(0, 1f, Width, Height), sf);
            }
        }
    }

    internal sealed class ModernProgressBar : Control
    {
        private int _value;

        public int Value
        {
            get { return _value; }
            set
            {
                int clamped = Math.Max(0, Math.Min(100, value));
                if (_value != clamped)
                {
                    _value = clamped;
                    Invalidate();
                }
            }
        }

        public ModernProgressBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 10;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : UiPalette.BgWindow);

            using (SolidBrush trackBrush = new SolidBrush(UiPalette.BtnSecondary))
            {
                g.FillRectangle(trackBrush, 0, 0, Width, Height);
            }

            if (_value > 0)
            {
                int fillW = Math.Max(4, (int)(Width * (_value / 100.0)));
                using (SolidBrush fillBrush = new SolidBrush(UiPalette.Accent))
                {
                    g.FillRectangle(fillBrush, 0, 0, fillW, Height);
                }
            }
        }
    }

    internal sealed class SetupWizardForm : Form
    {
        private readonly string _exePath;
        private readonly PayloadFooter _footer;
        private readonly long _estimatedBytes;

        private Panel _configPanel;
        private Panel _progressPanel;
        private Panel _donePanel;

        private TextBox _pathBox;
        private Label _spaceInfoLabel;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkAutoStart;

        private ModernProgressBar _progressBar;
        private Label _progressPctLabel;
        private Label _progressStepLabel;

        private CheckBox _chkLaunchNow;
        private Label _donePathLabel;

        private Button _btnPrimary;
        private Button _btnCancel;

        private enum WizardStage { Configure, Installing, Completed }
        private WizardStage _stage = WizardStage.Configure;

        public SetupWizardForm(string exePath, PayloadFooter footer)
        {
            _exePath = exePath;
            _footer = footer;
            _estimatedBytes = InstallerEngine.EstimateUncompressedBytes(exePath, footer);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = AppMeta.DisplayName + " 安装向导 v" + AppMeta.Version;
            ClientSize = new Size(580, 415);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = UiPalette.BgWindow;
            ForeColor = UiPalette.TextPrimary;
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular);

            try
            {
                Icon assoc = Icon.ExtractAssociatedIcon(exePath);
                if (assoc != null) Icon = assoc;
            }
            catch { }

            BuildLayout();
            UpdateDiskSpaceLabel();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeDwm.ApplyDarkThemeChrome(Handle);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_stage == WizardStage.Installing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        private void BuildLayout()
        {
            // Top Brand Header
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 92;
            header.BackColor = UiPalette.BgCard;
            header.Padding = new Padding(24, 20, 24, 16);

            SealBadgeBox badge = new SealBadgeBox();
            badge.Location = new Point(26, 22);
            badge.Size = new Size(48, 48);
            badge.BackColor = UiPalette.BgCard;
            header.Controls.Add(badge);

            Label titleLbl = new Label();
            titleLbl.AutoSize = true;
            titleLbl.Location = new Point(88, 22);
            titleLbl.Text = AppMeta.DisplayName;
            titleLbl.Font = new Font("Microsoft YaHei UI", 13.5F, FontStyle.Bold);
            titleLbl.ForeColor = UiPalette.TextPrimary;
            header.Controls.Add(titleLbl);

            Label subLbl = new Label();
            subLbl.AutoSize = true;
            subLbl.Location = new Point(90, 51);
            subLbl.Text = "版本 v" + AppMeta.Version + " (Windows x64 自包含正式版 · 内置完整运行环境)";
            subLbl.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            subLbl.ForeColor = UiPalette.TextSecondary;
            header.Controls.Add(subLbl);

            Panel headerLine = new Panel();
            headerLine.Dock = DockStyle.Bottom;
            headerLine.Height = 1;
            headerLine.BackColor = UiPalette.Line;
            header.Controls.Add(headerLine);

            // Bottom Action Bar
            Panel footerBar = new Panel();
            footerBar.Dock = DockStyle.Bottom;
            footerBar.Height = 68;
            footerBar.BackColor = UiPalette.BgCard;

            Panel footerLine = new Panel();
            footerLine.Dock = DockStyle.Top;
            footerLine.Height = 1;
            footerLine.BackColor = UiPalette.Line;
            footerBar.Controls.Add(footerLine);

            _btnCancel = CreateStyledButton("取消", false);
            _btnCancel.Size = new Size(96, 36);
            _btnCancel.Location = new Point(340, 16);
            _btnCancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnCancel.Click += (s, e) => Close();
            footerBar.Controls.Add(_btnCancel);

            _btnPrimary = CreateStyledButton("立即安装", true);
            _btnPrimary.Size = new Size(124, 36);
            _btnPrimary.Location = new Point(448, 16);
            _btnPrimary.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnPrimary.Click += OnPrimaryClicked;
            footerBar.Controls.Add(_btnPrimary);

            Controls.Add(BuildConfigureStagePanel());
            Controls.Add(BuildProgressStagePanel());
            Controls.Add(BuildCompletedStagePanel());
            Controls.Add(footerBar);
            Controls.Add(header);

            _configPanel.Visible = true;
            _progressPanel.Visible = false;
            _donePanel.Visible = false;
        }

        private Panel BuildConfigureStagePanel()
        {
            _configPanel = new Panel();
            _configPanel.Location = new Point(0, 92);
            _configPanel.Size = new Size(580, 255);
            _configPanel.BackColor = UiPalette.BgWindow;

            Label dirTitle = new Label();
            dirTitle.AutoSize = true;
            dirTitle.Location = new Point(26, 20);
            dirTitle.Text = "安装位置";
            dirTitle.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            dirTitle.ForeColor = UiPalette.TextPrimary;
            _configPanel.Controls.Add(dirTitle);

            _pathBox = new TextBox();
            _pathBox.Location = new Point(28, 46);
            _pathBox.Size = new Size(432, 28);
            _pathBox.BackColor = UiPalette.BgInput;
            _pathBox.ForeColor = UiPalette.TextPrimary;
            _pathBox.BorderStyle = BorderStyle.FixedSingle;
            _pathBox.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular);
            _pathBox.Text = InstallerEngine.GetExistingInstallDirOrDefault();
            _pathBox.TextChanged += (s, e) => UpdateDiskSpaceLabel();
            _configPanel.Controls.Add(_pathBox);

            Button browseBtn = CreateStyledButton("浏览...", false);
            browseBtn.Location = new Point(468, 44);
            browseBtn.Size = new Size(84, 29);
            browseBtn.Click += OnBrowseClicked;
            _configPanel.Controls.Add(browseBtn);

            _spaceInfoLabel = new Label();
            _spaceInfoLabel.AutoSize = true;
            _spaceInfoLabel.Location = new Point(28, 80);
            _spaceInfoLabel.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
            _spaceInfoLabel.ForeColor = UiPalette.TextSecondary;
            _configPanel.Controls.Add(_spaceInfoLabel);

            Label optTitle = new Label();
            optTitle.AutoSize = true;
            optTitle.Location = new Point(26, 116);
            optTitle.Text = "快捷方式与启动项";
            optTitle.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            optTitle.ForeColor = UiPalette.TextPrimary;
            _configPanel.Controls.Add(optTitle);

            _chkDesktop = CreateStyledCheckBox("创建桌面快捷方式", true, new Point(30, 144));
            _chkStartMenu = CreateStyledCheckBox("创建开始菜单程序组（含快捷启动与卸载入口）", true, new Point(30, 174));
            _chkAutoStart = CreateStyledCheckBox("开机自动后台静默启动到系统托盘", false, new Point(30, 204));

            _configPanel.Controls.Add(_chkDesktop);
            _configPanel.Controls.Add(_chkStartMenu);
            _configPanel.Controls.Add(_chkAutoStart);

            return _configPanel;
        }

        private Panel BuildProgressStagePanel()
        {
            _progressPanel = new Panel();
            _progressPanel.Location = new Point(0, 92);
            _progressPanel.Size = new Size(580, 255);
            _progressPanel.BackColor = UiPalette.BgWindow;

            Label workingTitle = new Label();
            workingTitle.AutoSize = true;
            workingTitle.Location = new Point(28, 46);
            workingTitle.Text = "正在安装 LinguaFloat，请稍候...";
            workingTitle.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            workingTitle.ForeColor = UiPalette.TextPrimary;
            _progressPanel.Controls.Add(workingTitle);

            _progressPctLabel = new Label();
            _progressPctLabel.AutoSize = false;
            _progressPctLabel.TextAlign = ContentAlignment.MiddleRight;
            _progressPctLabel.Location = new Point(450, 48);
            _progressPctLabel.Size = new Size(100, 24);
            _progressPctLabel.Text = "0%";
            _progressPctLabel.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            _progressPctLabel.ForeColor = UiPalette.Accent;
            _progressPanel.Controls.Add(_progressPctLabel);

            _progressBar = new ModernProgressBar();
            _progressBar.Location = new Point(28, 86);
            _progressBar.Size = new Size(524, 10);
            _progressPanel.Controls.Add(_progressBar);

            _progressStepLabel = new Label();
            _progressStepLabel.AutoSize = false;
            _progressStepLabel.Location = new Point(28, 110);
            _progressStepLabel.Size = new Size(524, 42);
            _progressStepLabel.Text = "准备安装环境...";
            _progressStepLabel.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            _progressStepLabel.ForeColor = UiPalette.TextSecondary;
            _progressPanel.Controls.Add(_progressStepLabel);

            return _progressPanel;
        }

        private Panel BuildCompletedStagePanel()
        {
            _donePanel = new Panel();
            _donePanel.Location = new Point(0, 92);
            _donePanel.Size = new Size(580, 255);
            _donePanel.BackColor = UiPalette.BgWindow;

            Label okTitle = new Label();
            okTitle.AutoSize = true;
            okTitle.Location = new Point(28, 34);
            okTitle.Text = "✓ LinguaFloat 已安装完成";
            okTitle.Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
            okTitle.ForeColor = UiPalette.Success;
            _donePanel.Controls.Add(okTitle);

            Label descLbl = new Label();
            descLbl.AutoSize = false;
            descLbl.Location = new Point(30, 72);
            descLbl.Size = new Size(520, 44);
            descLbl.Text = "现在您可以直接启动 LinguaFloat 进行英语/日语等屏幕原位悬浮翻译。需要卸载时，可在「Windows 设置 → 应用 → 已安装的应用」中一键卸载。";
            descLbl.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            descLbl.ForeColor = UiPalette.TextSecondary;
            _donePanel.Controls.Add(descLbl);

            _donePathLabel = new Label();
            _donePathLabel.AutoSize = false;
            _donePathLabel.Location = new Point(30, 126);
            _donePathLabel.Size = new Size(520, 24);
            _donePathLabel.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
            _donePathLabel.ForeColor = UiPalette.TextSecondary;
            _donePanel.Controls.Add(_donePathLabel);

            _chkLaunchNow = CreateStyledCheckBox("立即启动 LinguaFloat 主控制面板", true, new Point(30, 168));
            _chkLaunchNow.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            _donePanel.Controls.Add(_chkLaunchNow);

            return _donePanel;
        }

        private static Button CreateStyledButton(string text, bool isPrimary)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = isPrimary ? 0 : 1;
            btn.FlatAppearance.BorderColor = UiPalette.Line;
            btn.BackColor = isPrimary ? UiPalette.Accent : UiPalette.BtnSecondary;
            btn.ForeColor = Color.White;
            btn.FlatAppearance.MouseOverBackColor = isPrimary ? UiPalette.AccentHover : UiPalette.BtnSecondaryHover;
            btn.Cursor = Cursors.Hand;
            btn.Font = new Font("Microsoft YaHei UI", 9.5F, isPrimary ? FontStyle.Bold : FontStyle.Regular);
            return btn;
        }

        private static CheckBox CreateStyledCheckBox(string text, bool isChecked, Point location)
        {
            CheckBox cb = new CheckBox();
            cb.AutoSize = true;
            cb.Text = " " + text;
            cb.Checked = isChecked;
            cb.Location = location;
            cb.ForeColor = UiPalette.TextPrimary;
            cb.BackColor = Color.Transparent;
            cb.Cursor = Cursors.Hand;
            return cb;
        }

        private void OnBrowseClicked(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择 LinguaFloat 安装目录";
                dlg.ShowNewFolderButton = true;
                if (Directory.Exists(_pathBox.Text))
                    dlg.SelectedPath = _pathBox.Text;

                if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    string chosen = dlg.SelectedPath.Trim();
                    if (!chosen.EndsWith(AppMeta.AppName, StringComparison.OrdinalIgnoreCase))
                        chosen = Path.Combine(chosen, AppMeta.AppName);
                    _pathBox.Text = chosen;
                }
            }
        }

        private void UpdateDiskSpaceLabel()
        {
            string needText = "预计占用空间: " + InstallerEngine.FormatBytes(_estimatedBytes);
            try
            {
                string root = Path.GetPathRoot(_pathBox.Text.Trim());
                if (!string.IsNullOrEmpty(root))
                {
                    DriveInfo di = new DriveInfo(root);
                    if (di.IsReady)
                    {
                        needText += "   |   目标磁盘可用空间: " + InstallerEngine.FormatBytes(di.AvailableFreeSpace);
                    }
                }
            }
            catch { }
            _spaceInfoLabel.Text = needText;
        }

        private void OnPrimaryClicked(object sender, EventArgs e)
        {
            if (_stage == WizardStage.Configure)
            {
                StartInstallationAsync();
            }
            else if (_stage == WizardStage.Completed)
            {
                if (_chkLaunchNow.Checked)
                {
                    try
                    {
                        string mainExe = Path.Combine(_pathBox.Text.Trim(), AppMeta.MainExeName);
                        if (File.Exists(mainExe))
                        {
                            ProcessStartInfo psi = new ProcessStartInfo(mainExe);
                            psi.WorkingDirectory = Path.GetDirectoryName(mainExe);
                            psi.UseShellExecute = true;
                            Process.Start(psi);
                        }
                    }
                    catch { }
                }
                Close();
            }
        }

        private void StartInstallationAsync()
        {
            string targetDir = _pathBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(targetDir))
            {
                MessageBox.Show(this, "请选择有效的安装目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                targetDir = Path.GetFullPath(targetDir);
            }
            catch
            {
                MessageBox.Show(this, "安装路径格式无效，请重新输入或浏览选择。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool desktop = _chkDesktop.Checked;
            bool startMenu = _chkStartMenu.Checked;
            bool autoStart = _chkAutoStart.Checked;

            _stage = WizardStage.Installing;
            _configPanel.Visible = false;
            _progressPanel.Visible = true;
            _btnPrimary.Enabled = false;
            _btnCancel.Enabled = false;

            Task.Run(() =>
            {
                try
                {
                    InstallerEngine.PerformInstall(
                        _exePath,
                        _footer,
                        targetDir,
                        desktop,
                        startMenu,
                        autoStart,
                        true,
                        (pct, step) =>
                        {
                            try
                            {
                                BeginInvoke(new Action(() =>
                                {
                                    _progressBar.Value = pct;
                                    _progressPctLabel.Text = pct + "%";
                                    _progressStepLabel.Text = step;
                                }));
                            }
                            catch { }
                        });

                    BeginInvoke(new Action(() =>
                    {
                        _stage = WizardStage.Completed;
                        _progressPanel.Visible = false;
                        _donePathLabel.Text = "安装目录: " + targetDir;
                        _donePanel.Visible = true;
                        _btnCancel.Visible = false;
                        _btnPrimary.Text = "完成";
                        _btnPrimary.Enabled = true;
                    }));
                }
                catch (Exception ex)
                {
                    BeginInvoke(new Action(() =>
                    {
                        _stage = WizardStage.Configure;
                        _progressPanel.Visible = false;
                        _configPanel.Visible = true;
                        _btnPrimary.Enabled = true;
                        _btnCancel.Enabled = true;
                        MessageBox.Show(
                            this,
                            "安装过程中遇到错误:\r\n" + ex.Message + "\r\n\r\n请确认目标目录有写入权限后重试。",
                            "安装失败",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }));
                }
            });
        }
    }

    internal sealed class UninstallForm : Form
    {
        private readonly string _installDir;
        private CheckBox _chkPurgeData;
        private ModernProgressBar _progressBar;
        private Label _statusLabel;
        private Button _btnUninstall;
        private Button _btnCancel;
        private bool _isWorking;
        private bool _isDone;

        public UninstallForm(string installDir)
        {
            _installDir = installDir;

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "卸载 " + AppMeta.DisplayName;
            ClientSize = new Size(500, 290);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = UiPalette.BgWindow;
            ForeColor = UiPalette.TextPrimary;
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular);

            try
            {
                Icon assoc = Icon.ExtractAssociatedIcon(InstallerEngine.GetCurrentExePath());
                if (assoc != null) Icon = assoc;
            }
            catch { }

            BuildLayout();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeDwm.ApplyDarkThemeChrome(Handle);
        }

        private void BuildLayout()
        {
            SealBadgeBox badge = new SealBadgeBox();
            badge.Location = new Point(26, 24);
            badge.Size = new Size(44, 44);
            badge.BackColor = UiPalette.BgWindow;
            Controls.Add(badge);

            Label title = new Label();
            title.AutoSize = true;
            title.Location = new Point(84, 24);
            title.Text = "确认卸载 " + AppMeta.DisplayName + "？";
            title.Font = new Font("Microsoft YaHei UI", 12.5F, FontStyle.Bold);
            title.ForeColor = UiPalette.TextPrimary;
            Controls.Add(title);

            Label pathLbl = new Label();
            pathLbl.AutoSize = false;
            pathLbl.Location = new Point(86, 54);
            pathLbl.Size = new Size(388, 38);
            pathLbl.Text = "将从您的电脑移除程序文件与快捷方式:\r\n" + _installDir;
            pathLbl.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
            pathLbl.ForeColor = UiPalette.TextSecondary;
            Controls.Add(pathLbl);

            _chkPurgeData = new CheckBox();
            _chkPurgeData.AutoSize = true;
            _chkPurgeData.Location = new Point(30, 112);
            _chkPurgeData.Text = " 同时清除个人配置、加密 API 密钥与本地翻译历史缓存";
            _chkPurgeData.ForeColor = UiPalette.TextPrimary;
            _chkPurgeData.Cursor = Cursors.Hand;
            Controls.Add(_chkPurgeData);

            _progressBar = new ModernProgressBar();
            _progressBar.Location = new Point(28, 160);
            _progressBar.Size = new Size(444, 8);
            _progressBar.Visible = false;
            Controls.Add(_progressBar);

            _statusLabel = new Label();
            _statusLabel.AutoSize = false;
            _statusLabel.Location = new Point(28, 176);
            _statusLabel.Size = new Size(444, 26);
            _statusLabel.ForeColor = UiPalette.TextSecondary;
            _statusLabel.Text = "";
            Controls.Add(_statusLabel);

            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = 64;
            footer.BackColor = UiPalette.BgCard;

            _btnCancel = new Button();
            _btnCancel.Text = "取消";
            _btnCancel.FlatStyle = FlatStyle.Flat;
            _btnCancel.FlatAppearance.BorderColor = UiPalette.Line;
            _btnCancel.BackColor = UiPalette.BtnSecondary;
            _btnCancel.ForeColor = Color.White;
            _btnCancel.Size = new Size(96, 34);
            _btnCancel.Location = new Point(262, 15);
            _btnCancel.Cursor = Cursors.Hand;
            _btnCancel.Click += (s, e) => { if (!_isWorking) Close(); };
            footer.Controls.Add(_btnCancel);

            _btnUninstall = new Button();
            _btnUninstall.Text = "立即卸载";
            _btnUninstall.FlatStyle = FlatStyle.Flat;
            _btnUninstall.FlatAppearance.BorderSize = 0;
            _btnUninstall.BackColor = UiPalette.Accent;
            _btnUninstall.ForeColor = Color.White;
            _btnUninstall.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            _btnUninstall.Size = new Size(112, 34);
            _btnUninstall.Location = new Point(368, 15);
            _btnUninstall.Cursor = Cursors.Hand;
            _btnUninstall.Click += OnUninstallClicked;
            footer.Controls.Add(_btnUninstall);

            Controls.Add(footer);
        }

        private void OnUninstallClicked(object sender, EventArgs e)
        {
            if (_isDone)
            {
                InstallerEngine.ScheduleSelfCleanup(_installDir);
                Close();
                return;
            }
            if (_isWorking) return;

            _isWorking = true;
            bool purge = _chkPurgeData.Checked;
            _chkPurgeData.Enabled = false;
            _btnUninstall.Enabled = false;
            _btnCancel.Enabled = false;
            _progressBar.Visible = true;

            Task.Run(() =>
            {
                InstallerEngine.PerformUninstall(_installDir, purge, (pct, msg) =>
                {
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            _progressBar.Value = pct;
                            _statusLabel.Text = msg;
                        }));
                    }
                    catch { }
                });

                BeginInvoke(new Action(() =>
                {
                    _isWorking = false;
                    _isDone = true;
                    _statusLabel.ForeColor = UiPalette.Success;
                    _statusLabel.Text = "✓ LinguaFloat 已成功卸载。";
                    _btnCancel.Visible = false;
                    _btnUninstall.Text = "完成";
                    _btnUninstall.Enabled = true;
                }));
            });
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_isDone)
            {
                InstallerEngine.ScheduleSelfCleanup(_installDir);
            }
            base.OnFormClosed(e);
        }
    }

    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string exePath = InstallerEngine.GetCurrentExePath();
            string exeFileName = Path.GetFileName(exePath) ?? "";

            bool isUninstall = exeFileName.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase);
            bool isSilent = false;
            bool createShortcuts = true;
            bool registerSystem = true;
            bool launchAfter = false;
            bool purgeData = false;
            string customDir = null;

            foreach (string rawArg in args)
            {
                if (string.IsNullOrWhiteSpace(rawArg)) continue;
                string a = rawArg.Trim();

                if (EqualsFlag(a, "--uninstall") || EqualsFlag(a, "/uninstall") || EqualsFlag(a, "/u"))
                    isUninstall = true;
                else if (EqualsFlag(a, "--silent") || EqualsFlag(a, "/S") || EqualsFlag(a, "/silent") || EqualsFlag(a, "/verysilent"))
                    isSilent = true;
                else if (EqualsFlag(a, "--no-shortcuts"))
                    createShortcuts = false;
                else if (EqualsFlag(a, "--no-register"))
                    registerSystem = false;
                else if (EqualsFlag(a, "--launch"))
                    launchAfter = true;
                else if (EqualsFlag(a, "--purge-data"))
                    purgeData = true;
                else if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
                    customDir = a.Substring(6).Trim('"');
                else if (a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))
                    customDir = a.Substring(3).Trim('"');
            }

            if (isUninstall)
            {
                string installDir = customDir;
                if (string.IsNullOrWhiteSpace(installDir))
                {
                    string selfDir = Path.GetDirectoryName(exePath);
                    if (!string.IsNullOrEmpty(selfDir) && File.Exists(Path.Combine(selfDir, AppMeta.MainExeName)))
                        installDir = selfDir;
                    else
                        installDir = InstallerEngine.GetExistingInstallDirOrDefault();
                }

                if (isSilent)
                {
                    InstallerEngine.PerformUninstall(installDir, purgeData, null);
                    InstallerEngine.ScheduleSelfCleanup(installDir);
                    return 0;
                }

                Application.Run(new UninstallForm(installDir));
                return 0;
            }

            PayloadFooter footer = InstallerEngine.TryReadPayloadFooter(exePath);
            if (footer == null)
            {
                if (!isSilent)
                {
                    MessageBox.Show(
                        "未在此安装程序中检测到有效的应用程序数据包 (Payload)。\r\n请通过 build-installer.ps1 构建完整的 Setup 安装包。",
                        AppMeta.DisplayName + " 安装向导",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                return 2;
            }

            if (isSilent)
            {
                string targetDir = string.IsNullOrWhiteSpace(customDir)
                    ? InstallerEngine.GetExistingInstallDirOrDefault()
                    : Path.GetFullPath(customDir);

                InstallerEngine.PerformInstall(
                    exePath,
                    footer,
                    targetDir,
                    createShortcuts,
                    createShortcuts,
                    false,
                    registerSystem,
                    null);

                if (launchAfter)
                {
                    string mainExe = Path.Combine(targetDir, AppMeta.MainExeName);
                    if (File.Exists(mainExe))
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(mainExe);
                        psi.WorkingDirectory = targetDir;
                        psi.UseShellExecute = true;
                        Process.Start(psi);
                    }
                }
                return 0;
            }

            Application.Run(new SetupWizardForm(exePath, footer));
            return 0;
        }

        private static bool EqualsFlag(string input, string flag)
        {
            return string.Equals(input, flag, StringComparison.OrdinalIgnoreCase);
        }
    }
}
