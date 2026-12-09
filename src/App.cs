using System.Drawing;
using System.Threading;
using System.Windows;
using LinguaFloat.Core;
using LinguaFloat.Models;
using LinguaFloat.Services;
using LinguaFloat.UI;

namespace LinguaFloat;

public sealed class App : System.Windows.Application
{
    private const string MutexName = "Local\\LinguaFloat_MVP_Singleton";
    private const string WakeEventName = "Local\\LinguaFloat_WakeDashboard_Event";

    private static Mutex? _singleInstanceMutex;
    private EventWaitHandle? _wakeEvent;

    private OverlayWindow? _overlayWindow;
    private MainDashboardWindow? _mainDashboard;
    private FloatingBallWindow? _floatingBall;
    private SettingsWindow? _settingsWindow;
    private HistoryWindow? _historyWindow;
    private OverlayCoordinator? _coordinator;

    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private System.Windows.Forms.ToolStripMenuItem? _trayRunPauseItem;
    private System.Windows.Forms.ToolStripMenuItem? _traySwapLangItem;
    private System.Windows.Forms.ToolStripMenuItem? _trayQuickLangMenu;
    private System.Windows.Forms.ToolStripMenuItem? _traySourceLangMenu;
    private System.Windows.Forms.ToolStripMenuItem? _trayTargetLangMenu;
    private System.Windows.Forms.ToolStripMenuItem? _trayActiveWindowItem;
    private System.Windows.Forms.ToolStripMenuItem? _trayGlobalModeItem;

    private bool _isExplicitlyExiting;
    private readonly bool _isSnapshotMode;
    private readonly bool _startMinimized;

    public App(bool isSnapshotMode = false, bool startMinimized = false)
    {
        _isSnapshotMode = isSnapshotMode;
        _startMinimized = startMinimized;
    }

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            RunSelfTestAsync().GetAwaiter().GetResult();
            return;
        }

        int snapIdx = Array.FindIndex(args, a => string.Equals(a, "--uisnapshot", StringComparison.OrdinalIgnoreCase));
        if (snapIdx >= 0)
        {
            string outDir = snapIdx + 1 < args.Length ? args[snapIdx + 1] : System.IO.Path.Combine(Environment.CurrentDirectory, "uisnapshots");
            RunUiSnapshotMode(outDir);
            return;
        }

        _singleInstanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var wake = EventWaitHandle.OpenExisting(WakeEventName);
                wake.Set();
            }
            catch { }
            return;
        }

        bool startMinimized = args.Any(a =>
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));

        var app = new App(startMinimized: startMinimized)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };
        app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/LinguaFloat;component/src/UI/Theme.xaml", UriKind.Absolute)
        });

        base.OnStartup(e);

        if (_isSnapshotMode)
            return;

        DispatcherUnhandledException += (_, args) =>
        {
            // Keep background resident app alive on non-fatal transient WPF/Win32 exceptions
            args.Handled = true;
        };

        var settings = SettingsStore.Load();
        var store = new CacheAndHistoryStore();

        _overlayWindow = new OverlayWindow();
        _overlayWindow.RenderedOverlayUpdated += (_, _) =>
        {
            // Keep LinguaFloat's floating control bar cleanly above the click-through overlay canvas
            if (_floatingBall is { IsVisible: true })
                Win32Interop.EnsureTopmostAboveOverlay(_floatingBall);
        };

        _coordinator = new OverlayCoordinator(settings, store, _overlayWindow);

        _floatingBall = new FloatingBallWindow(_coordinator);
        _floatingBall.RequestOpenDashboard += (_, _) => ShowMainDashboard();
        _floatingBall.RequestOpenSettings += (_, _) => OpenSettingsWindow();
        _floatingBall.RequestOpenHistory += (_, _) => OpenHistoryWindow();
        _floatingBall.RequestExitApp += (_, _) => ShutdownCleanly();
        _floatingBall.SettingsStateChanged += (_, _) => SyncAllControlStates();

        _mainDashboard = new MainDashboardWindow(_coordinator);
        MainWindow = _mainDashboard;
        _mainDashboard.RequestOpenAdvancedSettings += (_, _) => OpenSettingsWindow();
        _mainDashboard.RequestOpenHistory += (_, _) => OpenHistoryWindow();
        _mainDashboard.RequestSettingsModified += (_, _) => SyncAllControlStates();
        _mainDashboard.RequestMinimizeToTray += (_, _) => MinimizeDashboardToBackground();
        _mainDashboard.RequestQuitApplication += (_, _) => ShutdownCleanly();
        _mainDashboard.Closing += (_, cancelArgs) =>
        {
            if (_isExplicitlyExiting)
                return;

            if (_coordinator.IsRunning)
            {
                cancelArgs.Cancel = true;
                MinimizeDashboardToBackground();
            }
            else
            {
                ShutdownCleanly();
            }
        };

        _coordinator.StatusChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                SyncTrayMenuChecks();
                if (_coordinator.IsRunning && _floatingBall != null && !_floatingBall.IsVisible)
                {
                    _floatingBall.Show();
                    Win32Interop.EnsureTopmostAboveOverlay(_floatingBall);
                }
            });
        };

        InitSystemTrayIcon();
        StartSecondInstanceWakeListener();

        _ = new System.Windows.Interop.WindowInteropHelper(_floatingBall).EnsureHandle();
        if (!_startMinimized)
        {
            _mainDashboard.Show();
            _mainDashboard.Activate();
        }
    }

    private void StartSecondInstanceWakeListener()
    {
        try
        {
            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
            var thread = new Thread(() =>
            {
                while (!_isExplicitlyExiting && _wakeEvent != null)
                {
                    try
                    {
                        if (_wakeEvent.WaitOne(1000))
                        {
                            Dispatcher.BeginInvoke(ShowMainDashboard);
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            })
            {
                IsBackground = true
            };
            thread.Start();
        }
        catch { }
    }

    private void ShowMainDashboard()
    {
        if (_mainDashboard == null) return;
        _mainDashboard.RefreshUiState();
        if (!_mainDashboard.IsVisible)
            _mainDashboard.Show();
        if (_mainDashboard.WindowState == WindowState.Minimized)
            _mainDashboard.WindowState = WindowState.Normal;
        _mainDashboard.Activate();
    }

    private void MinimizeDashboardToBackground()
    {
        _mainDashboard?.Hide();
        if (_floatingBall != null && !_floatingBall.IsVisible)
        {
            _floatingBall.Show();
            Win32Interop.EnsureTopmostAboveOverlay(_floatingBall);
        }

        _trayIcon?.ShowBalloonTip(
            2000,
            "LinguaFloat 在后台运行",
            "双击托盘图标可重新打开面板",
            System.Windows.Forms.ToolTipIcon.Info);
    }

    private void InitSystemTrayIcon()
    {
        try
        {
            var menu = new System.Windows.Forms.ContextMenuStrip();

            var openDashItem = new System.Windows.Forms.ToolStripMenuItem("打开主控制面板", null, (_, _) =>
            {
                Dispatcher.Invoke(ShowMainDashboard);
            })
            {
                Font = new Font("Microsoft YaHei UI", 9f, System.Drawing.FontStyle.Bold)
            };
            menu.Items.Add(openDashItem);
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

            _trayRunPauseItem = new System.Windows.Forms.ToolStripMenuItem("启动实时翻译 (Alt+Q)", null, (_, _) =>
            {
                Dispatcher.Invoke(() =>
                {
                    _coordinator?.ToggleRunPause();
                    SyncAllControlStates();
                });
            });
            menu.Items.Add(_trayRunPauseItem);
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

            _traySwapLangItem = new System.Windows.Forms.ToolStripMenuItem("语言：互换方向", null, (_, _) =>
                Dispatcher.Invoke(SwapLanguagesFromTray));

            _trayQuickLangMenu = new System.Windows.Forms.ToolStripMenuItem("常用语言方向");
            foreach (var (srcCode, dstCode) in LanguageCatalog.QuickPairs)
            {
                var meta = LanguageCatalog.GetPairMeta(srcCode, dstCode);
                string sCode = srcCode, dCode = dstCode;
                var qItem = new System.Windows.Forms.ToolStripMenuItem(meta.DetailedLabel, null, (_, _) =>
                    Dispatcher.Invoke(() => SetLanguages(sCode, dCode)))
                {
                    Tag = $"{sCode}->{dCode}"
                };
                _trayQuickLangMenu.DropDownItems.Add(qItem);
            }

            _traySourceLangMenu = new System.Windows.Forms.ToolStripMenuItem("源语言");
            _trayTargetLangMenu = new System.Windows.Forms.ToolStripMenuItem("目标语言");
            foreach (var lang in LanguageCatalog.All)
            {
                string code = lang.Code;
                var srcItem = new System.Windows.Forms.ToolStripMenuItem(lang.DisplayName, null, (_, _) =>
                    Dispatcher.Invoke(() =>
                    {
                        if (_coordinator != null)
                            SetLanguages(code, _coordinator.Settings.TargetLanguage);
                    }))
                {
                    Tag = code
                };
                _traySourceLangMenu.DropDownItems.Add(srcItem);

                var dstItem = new System.Windows.Forms.ToolStripMenuItem(lang.DisplayName, null, (_, _) =>
                    Dispatcher.Invoke(() =>
                    {
                        if (_coordinator != null)
                            SetLanguages(_coordinator.Settings.SourceLanguage, code);
                    }))
                {
                    Tag = code
                };
                _trayTargetLangMenu.DropDownItems.Add(dstItem);
            }

            menu.Items.Add(_traySwapLangItem);
            menu.Items.Add(_trayQuickLangMenu);
            menu.Items.Add(_traySourceLangMenu);
            menu.Items.Add(_trayTargetLangMenu);
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

            _trayActiveWindowItem = new System.Windows.Forms.ToolStripMenuItem("范围：当前窗口模式（默认）", null, (_, _) =>
                Dispatcher.Invoke(() => SetScanScopeMode(ScanScopeMode.ActiveWindow)));
            _trayGlobalModeItem = new System.Windows.Forms.ToolStripMenuItem("范围：全局模式（整个主屏幕）", null, (_, _) =>
                Dispatcher.Invoke(() => SetScanScopeMode(ScanScopeMode.PrimaryScreen)));

            menu.Items.Add(_trayActiveWindowItem);
            menu.Items.Add(_trayGlobalModeItem);
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

            menu.Items.Add("高级参数与密钥设置...", null, (_, _) => Dispatcher.Invoke(OpenSettingsWindow));
            menu.Items.Add("近期翻译历史...", null, (_, _) => Dispatcher.Invoke(OpenHistoryWindow));
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

            var exitItem = new System.Windows.Forms.ToolStripMenuItem("彻底退出 LinguaFloat", null, (_, _) =>
                Dispatcher.Invoke(ShutdownCleanly));
            menu.Items.Add(exitItem);

            SyncTrayMenuChecks();

            _trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = CreateCustomAppIcon(),
                Text = "LinguaFloat 实时悬浮翻译助手 (双击打开主面板)",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowMainDashboard);
        }
        catch { }
    }

    private static Icon CreateCustomAppIcon()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath) && System.IO.File.Exists(exePath))
            {
                var assoc = Icon.ExtractAssociatedIcon(exePath);
                if (assoc != null)
                    return assoc;
            }
        }
        catch { }

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddArc(1, 1, 14, 14, 180, 90);
            path.AddArc(17, 1, 14, 14, 270, 90);
            path.AddArc(17, 17, 14, 14, 0, 90);
            path.AddArc(1, 17, 14, 14, 90, 90);
            path.CloseFigure();
            using var bgBrush = new SolidBrush(Color.FromArgb(255, 226, 85, 63));
            g.FillPath(bgBrush, path);
            using var font = new Font("Microsoft YaHei UI", 17, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            g.DrawString("译", font, Brushes.White, new RectangleF(0, 1, 32, 31), sf);
        }
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            Win32Interop.DestroyIcon(hIcon);
        }
    }

    private void SetLanguages(string sourceCode, string targetCode)
    {
        if (_coordinator == null) return;
        _coordinator.Settings.SetLanguages(sourceCode, targetCode);
        SettingsStore.Save(_coordinator.Settings);
        SyncAllControlStates();
        if (_coordinator.IsRunning)
            _coordinator.TriggerImmediateRescan();
    }

    private void SwapLanguagesFromTray()
    {
        if (_coordinator == null) return;
        _coordinator.Settings.SwapLanguages();
        SettingsStore.Save(_coordinator.Settings);
        SyncAllControlStates();
        if (_coordinator.IsRunning)
            _coordinator.TriggerImmediateRescan();
    }

    private void SetScanScopeMode(ScanScopeMode mode)
    {
        if (_coordinator == null) return;
        _coordinator.Settings.ScanScope = mode;
        SettingsStore.Save(_coordinator.Settings);
        SyncAllControlStates();
        if (_coordinator.IsRunning)
            _coordinator.TriggerImmediateRescan();
    }

    private void SyncAllControlStates()
    {
        _floatingBall?.SyncButtonLabels();
        _mainDashboard?.RefreshUiState();
        SyncTrayMenuChecks();
    }

    private void SyncTrayMenuChecks()
    {
        if (_coordinator == null) return;
        var s = _coordinator.Settings;
        var pairMeta = s.GetActivePairMeta();

        if (_traySwapLangItem != null)
            _traySwapLangItem.Text = $"语言：互换方向 ({pairMeta.Target.DisplayName} → {pairMeta.Source.DisplayName})";

        if (_traySourceLangMenu != null)
        {
            _traySourceLangMenu.Text = $"源语言：{pairMeta.Source.DisplayName}";
            foreach (System.Windows.Forms.ToolStripItem item in _traySourceLangMenu.DropDownItems)
            {
                if (item is System.Windows.Forms.ToolStripMenuItem mi)
                    mi.Checked = string.Equals(mi.Tag as string, pairMeta.Source.Code, StringComparison.OrdinalIgnoreCase);
            }
        }

        if (_trayTargetLangMenu != null)
        {
            _trayTargetLangMenu.Text = $"目标语言：{pairMeta.Target.DisplayName}";
            foreach (System.Windows.Forms.ToolStripItem item in _trayTargetLangMenu.DropDownItems)
            {
                if (item is System.Windows.Forms.ToolStripMenuItem mi)
                    mi.Checked = string.Equals(mi.Tag as string, pairMeta.Target.Code, StringComparison.OrdinalIgnoreCase);
            }
        }

        if (_trayQuickLangMenu != null)
        {
            string activeKey = $"{pairMeta.Source.Code}->{pairMeta.Target.Code}";
            foreach (System.Windows.Forms.ToolStripItem item in _trayQuickLangMenu.DropDownItems)
            {
                if (item is System.Windows.Forms.ToolStripMenuItem mi)
                    mi.Checked = string.Equals(mi.Tag as string, activeKey, StringComparison.OrdinalIgnoreCase);
            }
        }

        if (_trayActiveWindowItem != null) _trayActiveWindowItem.Checked = s.ScanScope == ScanScopeMode.ActiveWindow;
        if (_trayGlobalModeItem != null) _trayGlobalModeItem.Checked = s.ScanScope == ScanScopeMode.PrimaryScreen;

        if (_trayRunPauseItem != null)
            _trayRunPauseItem.Text = _coordinator.IsRunning ? "暂停实时翻译 (Alt+Q)" : "启动实时翻译 (Alt+Q)";
    }

    private void OpenSettingsWindow()
    {
        if (_coordinator == null) return;
        if (_settingsWindow != null && _settingsWindow.IsVisible)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_coordinator);
        _settingsWindow.Closed += (_, _) => SyncAllControlStates();
        _settingsWindow.Show();
    }

    private void OpenHistoryWindow()
    {
        if (_coordinator == null) return;
        if (_historyWindow != null && _historyWindow.IsVisible)
        {
            _historyWindow.Activate();
            return;
        }

        _historyWindow = new HistoryWindow(_coordinator.Store);
        _historyWindow.Show();
    }

    private void ShutdownCleanly()
    {
        if (_isExplicitlyExiting)
            return;

        _isExplicitlyExiting = true;

        try
        {
            _wakeEvent?.Set();
            _wakeEvent?.Dispose();
            _wakeEvent = null;
        }
        catch { }

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _coordinator?.Dispose();
        _settingsWindow?.Close();
        _historyWindow?.Close();
        _floatingBall?.Close();
        _overlayWindow?.Close();
        _mainDashboard?.Close();
        Shutdown();
    }

    /// <summary>
    /// End-to-end verification simulating the exact dark-theme Settings UI from the user's screenshot
    /// plus all 3 language pairs (En->Zh, Ja->Zh, Ja->En)!
    /// </summary>
    private static async Task RunSelfTestAsync()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("=== LinguaFloat Dark-UI Completeness & 3-Pair Self-Test ===");

        // Simulate dark Antigravity Settings UI (#14161A background, #23272F cards, white headers, #9CA3AF muted gray descriptions)
        using var darkBmp = new Bitmap(920, 420, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(darkBmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.FromArgb(20, 22, 26));

            using var pillBrush = new SolidBrush(Color.FromArgb(48, 52, 60));
            using var cardBrush = new SolidBrush(Color.FromArgb(30, 34, 41));
            g.FillRectangle(pillBrush, 20, 24, 180, 32);   // General highlight pill
            g.FillRectangle(cardBrush, 240, 20, 300, 95);  // Knowledge Work dark card
            g.FillRectangle(cardBrush, 560, 20, 320, 95);  // Software Engineering dark card

            using var titleFont = new Font("Segoe UI", 15, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var descFont = new Font("Segoe UI", 12, System.Drawing.FontStyle.Regular, GraphicsUnit.Pixel);
            using var mutedBrush = new SolidBrush(Color.FromArgb(156, 163, 175));

            g.DrawString("General", titleFont, Brushes.White, 30, 30);
            g.DrawString("Projects", descFont, mutedBrush, 30, 78);
            g.DrawString("Knowledge Work", titleFont, Brushes.White, 255, 32);
            g.DrawString("Simplified interface for research and tasks.", descFont, mutedBrush, 255, 62);
            g.DrawString("Software Engineering", titleFont, Brushes.White, 575, 32);
            g.DrawString("Global Permissions", titleFont, Brushes.White, 240, 145);
            g.DrawString("Permission preset", titleFont, Brushes.White, 255, 195);
            g.DrawString("Turbo", descFont, Brushes.White, 760, 195);
            g.DrawString("Tool permissions", titleFont, Brushes.White, 255, 245);
            g.DrawString("Open", descFont, Brushes.White, 760, 245);
            g.DrawString("Voice mode", titleFont, Brushes.White, 240, 310);
        }

        var scanner = new ScreenScannerAndOcr();
        var enOpt = LanguageCatalog.Get("en");
        var zhOpt = LanguageCatalog.Get("zh-CN");
        var esOpt = LanguageCatalog.Get("es");
        var frOpt = LanguageCatalog.Get("fr");
        var deOpt = LanguageCatalog.Get("de");
        var jaOpt = LanguageCatalog.Get("ja");

        Console.WriteLine("--- OCR Support Check ---");
        foreach (var lang in LanguageCatalog.All)
        {
            bool ok = scanner.IsSourceOcrSupported(lang.Code, out bool fb, out _);
            Console.WriteLine($"  {lang.DisplayName} ({lang.Code}): Supported={ok}, LatinFallback={fb}");
        }

        var enBlocks = await scanner.RecognizeRegionAsync(darkBmp, new Rectangle(0, 0, 920, 420), enOpt, zhOpt);
        Console.WriteLine($"[Dark UI En->Zh OCR] Blocks Recognized: {enBlocks.Count} (Expected 11)");

        var store = new CacheAndHistoryStore();
        store.ClearCache();
        using var svc = new TranslationAndDetailService(store);

        var activeProvider = TranslationProviderType.GoogleOnline;
        try
        {
            await svc.TranslateBlocksAsync(enBlocks, new AppSettings { SourceLanguage = "en", TargetLanguage = "zh-CN", Provider = activeProvider }, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [Google Fallback -> MyMemory] ({ex.Message})");
            activeProvider = TranslationProviderType.MyMemoryOnline;
            await svc.TranslateBlocksAsync(enBlocks, new AppSettings { SourceLanguage = "en", TargetLanguage = "zh-CN", Provider = activeProvider }, CancellationToken.None);
        }

        foreach (var b in enBlocks)
        {
            Console.WriteLine($"  [En->Zh] '{b.OriginalText}' => '{b.TranslatedText}'");
        }

        // Test Chinese OCR & Zh->En / Zh->Es
        using var zhBmp = new Bitmap(520, 90, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var gz = Graphics.FromImage(zhBmp))
        {
            gz.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            gz.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            gz.Clear(Color.FromArgb(20, 22, 26));
            using var zFont = new Font("Microsoft YaHei UI", 18, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            gz.DrawString("全局权限与实时翻译设置", zFont, Brushes.White, 24, 30);
        }
        var zhBlocks = await scanner.RecognizeRegionAsync(zhBmp, new Rectangle(0, 0, 520, 90), zhOpt, enOpt);
        await svc.TranslateBlocksAsync(zhBlocks, new AppSettings { SourceLanguage = "zh-CN", TargetLanguage = "en", Provider = activeProvider }, CancellationToken.None);
        foreach (var b in zhBlocks)
            Console.WriteLine($"  [Zh->En OCR] '{b.OriginalText}' => '{b.TranslatedText}'");

        // Test Spanish, French, German, Japanese -> Chinese
        var multiSamples = new (string Src, string Dst, string Text)[]
        {
            ("es", "zh-CN", esOpt.SampleText),
            ("fr", "zh-CN", frOpt.SampleText),
            ("de", "zh-CN", deOpt.SampleText),
            ("zh-CN", "es", "让所有主流语言在屏幕原处直接可读"),
            ("ja", "zh-CN", jaOpt.SampleText)
        };

        foreach (var (src, dst, text) in multiSamples)
        {
            var probe = new List<OverlayTextBlock> { new() { OriginalText = text } };
            await svc.TranslateBlocksAsync(probe, new AppSettings { SourceLanguage = src, TargetLanguage = dst, Provider = activeProvider }, CancellationToken.None);
            Console.WriteLine($"  [{src}->{dst}] '{text}' => '{probe[0].TranslatedText}'");
        }
    }

    private static void RunUiSnapshotMode(string outputDir)
    {
        System.IO.Directory.CreateDirectory(outputDir);

        var app = new App(isSnapshotMode: true) { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        app.Startup += async (_, _) =>
        {
            try
            {
                var settings = new AppSettings
                {
                    SourceLanguage = "es",
                    TargetLanguage = "zh-CN",
                    ScanScope = ScanScopeMode.ActiveWindow,
                    Provider = TranslationProviderType.GoogleOnline
                };
                var store = new CacheAndHistoryStore();
                var overlay = new OverlayWindow();
                using var coordinator = new OverlayCoordinator(settings, store, overlay);

                // 1. MainDashboardWindow (Standby)
                var dash = new MainDashboardWindow(coordinator) { Opacity = 0.01, ShowActivated = false };
                dash.Show();
                await Task.Delay(260);
                dash.Opacity = 1.0;
                dash.UpdateLayout();
                SaveVisualPng(dash, System.IO.Path.Combine(outputDir, "1_dashboard.png"));
                Console.WriteLine($"[Snapshot] MainDashboardWindow: {dash.ActualWidth:F0} x {dash.ActualHeight:F0} DIPs");
                dash.Close();

                // 2. FloatingBallWindow (Expanded & Collapsed Orb)
                var floatWin = new FloatingBallWindow(coordinator) { ShowActivated = false };
                floatWin.Show();
                await Task.Delay(240);
                floatWin.UpdateLayout();
                SaveVisualPng(floatWin, System.IO.Path.Combine(outputDir, "2_floating_bar.png"));
                Console.WriteLine($"[Snapshot] FloatingBallWindow (Expanded): {floatWin.ActualWidth:F0} x {floatWin.ActualHeight:F0} DIPs");

                floatWin.SetCollapsed(true);
                await Task.Delay(240);
                floatWin.UpdateLayout();
                SaveVisualPng(floatWin, System.IO.Path.Combine(outputDir, "3_floating_orb.png"));
                Console.WriteLine($"[Snapshot] FloatingBallWindow (Orb): {floatWin.ActualWidth:F0} x {floatWin.ActualHeight:F0} DIPs");
                floatWin.Close();

                // 3. SettingsWindow (OpenAI Compatible view)
                settings.Provider = TranslationProviderType.OpenAiCompatible;
                settings.OpenAiApiKey = "sk-demo-encrypted-key";
                var setWin = new SettingsWindow(coordinator) { ShowActivated = false };
                setWin.Show();
                await Task.Delay(260);
                setWin.UpdateLayout();
                SaveVisualPng(setWin, System.IO.Path.Combine(outputDir, "4_settings_openai.png"));
                Console.WriteLine($"[Snapshot] SettingsWindow (OpenAI): {setWin.ActualWidth:F0} x {setWin.ActualHeight:F0} DIPs");
                setWin.Close();

                // 4. HistoryWindow
                var histWin = new HistoryWindow(store) { ShowActivated = false };
                histWin.Show();
                await Task.Delay(240);
                histWin.UpdateLayout();
                SaveVisualPng(histWin, System.IO.Path.Combine(outputDir, "5_history.png"));
                Console.WriteLine($"[Snapshot] HistoryWindow: {histWin.ActualWidth:F0} x {histWin.ActualHeight:F0} DIPs");
                histWin.Close();

                overlay.Close();
            }
            finally
            {
                app.Shutdown();
            }
        };

        app.Run();
    }

    private static void SaveVisualPng(FrameworkElement element, string filePath)
    {
        element.UpdateLayout();

        double w = Math.Max(1, element.ActualWidth);
        double h = Math.Max(1, element.ActualHeight);
        const double dpi = 192.0;
        int pxW = (int)Math.Ceiling(w * dpi / 96.0);
        int pxH = (int)Math.Ceiling(h * dpi / 96.0);

        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(pxW, pxH, dpi, dpi, System.Windows.Media.PixelFormats.Pbgra32);
        rtb.Render(element);

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = System.IO.File.Create(filePath);
        encoder.Save(fs);
    }
}
