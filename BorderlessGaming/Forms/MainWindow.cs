// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.System;
using BorderlessGaming.Logic.Windows;
using BorderlessGaming.Services;
using Microsoft.Web.WebView2.Core;

namespace BorderlessGaming.Forms
{
    public partial class MainWindow : Form
    {
        private const int WM_GETMINMAXINFO = 0x0024;
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 0x02;
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int HTTOP = 12;
        private const int HTTOPLEFT = 13;
        private const int HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15;
        private const int HTBOTTOMLEFT = 16;
        private const int HTBOTTOMRIGHT = 17;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private readonly BorderlessController _controller;
        private readonly SingleInstanceService _singleInstance;
        private CoreWebView2 _attachedCore;
        private Icon _appIcon;
        private bool _closingFromExitMenu;
        private bool _explicitlyActivatedBySecondInstance;
        private bool _suppressNextMinimizeBalloon;
        private FormWindowState _lastNonMinimizedWindowState = FormWindowState.Normal;
        private volatile bool _webViewBridgeReady;
        private volatile bool _webViewReady;
        private volatile bool _webViewNavigationCompleted;
        private volatile bool _webViewAppInitialized;
        private volatile bool _webViewSuspended;
        private volatile bool _stateDirtyWhileSuspended;
        private volatile bool _libraryDirtyWhileSuspended;
        private int _suspendGeneration;
        private int _navigationRetryCount;
        private int _processRecoveryAttempts;

        public MainWindow() : this(null)
        {
        }

        public MainWindow(SingleInstanceService singleInstance)
        {
            _singleInstance = singleInstance;
            InitializeComponent();
            SetStyle(ControlStyles.ResizeRedraw, true);

            _controller = new BorderlessController(this);
            _controller.ProcessesChanged += () => PushEvent("processes:updated", _controller.GetProcesses());
            _controller.ProfilesChanged += () => PushEvent("profiles:updated", _controller.GetProfiles());
            _controller.SettingsChanged += () =>
            {
                var settings = _controller.GetSettings();
                PushEvent("settings:updated", settings);
                if (!IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            if (!IsDisposed)
                            {
                                pauseAutoToolStripMenuItem.Checked = !settings.autoHandleFavorites;
                            }
                        }));
                    }
                    catch
                    {
                        // Ignored during teardown
                    }
                }
            };
            _controller.HotkeysNeedRebind += () =>
            {
                if (IsDisposed || !IsHandleCreated)
                {
                    return;
                }

                if (InvokeRequired)
                {
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            if (!IsDisposed && IsHandleCreated)
                            {
                                _controller.HotkeyService.RegisterAll(Handle);
                            }
                        }));
                    }
                    catch
                    {
                        // Ignored during teardown
                    }
                    return;
                }

                _controller.HotkeyService.RegisterAll(Handle);
            };
            _controller.LanguageChanged += lang => ApplyTrayLocalization(lang);
            _controller.GameLibraryUpdated += games => PushEvent("library:updated", games);
            _controller.UpdateStatusChanged += info => PushEvent("app:updateStatus", info);
        }

        private void ApplyTrayLocalization(string lang)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }
            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    return;
                }
                try
                {
                    BeginInvoke((Action)(() => ApplyTrayLocalization(lang)));
                }
                catch
                {
                    // Ignored during teardown
                }
                return;
            }

            openToolStripMenuItem.Text = NativeStrings.TrayOpen(lang);
            pauseAutoToolStripMenuItem.Text = NativeStrings.TrayPauseAutomation(lang);
            scanSteamToolStripMenuItem.Text = NativeStrings.TrayScanSteam(lang);
            exitToolStripMenuItem.Text = NativeStrings.TrayExit(lang);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _singleInstance?.AllowActivationMessageForWindow(Handle);
            RegisterHotkeys();
            try
            {
                int preference = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
            }
            catch
            {
                // Older Windows versions without DWMWA_WINDOW_CORNER_PREFERENCE
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (WindowState != FormWindowState.Maximized)
            {
                using (var pen = new Pen(Color.FromArgb(0x4A, 0x16, 0x17), 1))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
                }
            }
        }

        private void MainWindow_Load(object sender, EventArgs e)
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
            Text = "Borderless Gaming Modern " + version + (Uac.Elevated ? " [Administrator]" : string.Empty);
            ApplyTrayLocalization(_controller.CurrentLanguage);

            try
            {
                string customIconPath = Path.Combine(AppContext.BaseDirectory, "BorderlessGamingModern.ico");
                if (File.Exists(customIconPath))
                {
                    _appIcon = new Icon(customIconPath);
                }
                else
                {
                    _appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("MainWindow", "Failed loading application icon", ex);
            }

            if (_appIcon == null)
            {
                try
                {
                    _appIcon = (Icon)SystemIcons.Application.Clone();
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogWarning("MainWindow", "Failed cloning fallback system icon", ex);
                }
            }

            if (_appIcon != null)
            {
                Icon = _appIcon;
                trayIcon.Icon = _appIcon;
            }

            RegisterHotkeys();

            var settings = Config.Instance.AppSettings;
            if (!_explicitlyActivatedBySecondInstance &&
                (settings.StartMinimized || Config.Instance.StartupOptions.Minimize))
            {
                _suppressNextMinimizeBalloon = true;
                WindowState = FormWindowState.Minimized;
            }
            else
            {
                WindowState = FormWindowState.Normal;
            }
        }

        private async void MainWindow_Shown(object sender, EventArgs e)
        {
            if (!_explicitlyActivatedBySecondInstance &&
                (Config.Instance.AppSettings.StartMinimized || Config.Instance.StartupOptions.Minimize))
            {
                Hide();
            }

            _controller.Start();
            await InitializeWebViewAsync();
        }

        private async Task InitializeWebViewAsync()
        {
            try
            {
                _webViewBridgeReady = false;
                _webViewReady = false;
                _webViewNavigationCompleted = false;
                _webViewAppInitialized = false;
                _webViewSuspended = false;

                string userDataFolder = AppEnvironment.GetWebView2UserDataFolder();
                Directory.CreateDirectory(userDataFolder);

                var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
                if (IsDisposed || Disposing || webView == null || webView.IsDisposed)
                {
                    return;
                }

                await webView.EnsureCoreWebView2Async(env);
                if (IsDisposed || Disposing || webView == null || webView.IsDisposed)
                {
                    return;
                }

                var core = webView.CoreWebView2;
                DetachCoreWebView2Handlers(_attachedCore);
                _attachedCore = core;

                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;
                core.Settings.IsGeneralAutofillEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.Settings.IsSwipeNavigationEnabled = false;
                core.Settings.IsPinchZoomEnabled = false;
                core.Settings.AreDefaultScriptDialogsEnabled = false;
                core.Settings.IsBuiltInErrorPageEnabled = false;
#if DEBUG
                core.Settings.AreDevToolsEnabled = true;
#else
                core.Settings.AreDevToolsEnabled = false;
#endif

                core.WebMessageReceived += Core_WebMessageReceived;
                core.NavigationStarting += Core_NavigationStarting;
                core.NewWindowRequested += Core_NewWindowRequested;
                core.AddWebResourceRequestedFilter(IconHelper.VirtualIconHostPrefix + "*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += Core_WebResourceRequested;
                core.NavigationCompleted += Core_NavigationCompleted;
                core.ProcessFailed += Core_ProcessFailed;

                string uiDir = Path.Combine(AppContext.BaseDirectory, "UI");
                if (!Directory.Exists(uiDir))
                {
                    uiDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "UI");
                }

                core.SetVirtualHostNameToFolderMapping(
                    "app.borderless",
                    Path.GetFullPath(uiDir),
                    CoreWebView2HostResourceAccessKind.DenyCors);

                _webViewBridgeReady = true;
                core.Navigate("https://app.borderless/index.html");
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError("MainWindow", "WebView2 initialization failed", ex);
                _webViewBridgeReady = false;
                _webViewReady = false;
                if (IsDisposed || Disposing)
                {
                    return;
                }

                DialogResult choice = MessageBox.Show(
                    "Failed to initialize the WebView2 UI. Please ensure Microsoft Edge WebView2 Runtime is installed.\n\n" +
                    ex.Message +
                    "\n\nOpen the official Microsoft WebView2 Runtime download page now?",
                    "Borderless Gaming Modern",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Error);

                if (choice == DialogResult.Yes)
                {
                    Tools.GotoSite("https://developer.microsoft.com/en-us/microsoft-edge/webview2/");
                }

                _closingFromExitMenu = true;
                if (!IsDisposed)
                {
                    Close();
                }
            }
        }

        private void DetachCoreWebView2Handlers(CoreWebView2 core)
        {
            if (core == null)
            {
                return;
            }

            try
            {
                core.WebMessageReceived -= Core_WebMessageReceived;
                core.NavigationStarting -= Core_NavigationStarting;
                core.NewWindowRequested -= Core_NewWindowRequested;
                core.WebResourceRequested -= Core_WebResourceRequested;
                core.NavigationCompleted -= Core_NavigationCompleted;
                core.ProcessFailed -= Core_ProcessFailed;
            }
            catch
            {
                // Ignored during teardown or browser process crash
            }
        }

        private void Core_NavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e?.Uri))
            {
                return;
            }

            // Block dropped file:///*.json or external navigations from replacing the WebView2 UI
            if (!e.Uri.StartsWith("https://app.borderless/", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
            }
        }

        private void Core_NewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
        }

        private void Core_NavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            if (!e.IsSuccess)
            {
                if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
                {
                    return;
                }

                _webViewReady = false;
                _webViewNavigationCompleted = false;

                if (_navigationRetryCount < 1 && webView?.CoreWebView2 != null)
                {
                    _navigationRetryCount++;
                    try
                    {
                        webView.CoreWebView2.Navigate("https://app.borderless/index.html");
                        return;
                    }
                    catch
                    {
                        // Fall through to error notice
                    }
                }

                _webViewBridgeReady = false;
                MessageBox.Show(
                    this,
                    $"Failed to load the application UI (WebView2 error: {e.WebErrorStatus}).",
                    "Borderless Gaming Modern",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            _navigationRetryCount = 0;
            _webViewNavigationCompleted = true;
            CompleteWebViewBootIfReady();
        }

        private void CompleteWebViewBootIfReady()
        {
            if (IsDisposed || Disposing || !_webViewNavigationCompleted || !_webViewAppInitialized)
            {
                return;
            }

            _webViewReady = true;

            if (!Visible || WindowState == FormWindowState.Minimized)
            {
                _ = SuspendAfterInitialUiSettlesAsync();
            }
        }

        private async Task SuspendAfterInitialUiSettlesAsync()
        {
            await Task.Delay(50);
            if (!IsDisposed && !Disposing && (!Visible || WindowState == FormWindowState.Minimized))
            {
                await SuspendWebViewAsync();
            }
        }

        public static bool IsFatalProcessFailureKind(CoreWebView2ProcessFailedKind kind)
        {
            return kind == CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                   kind == CoreWebView2ProcessFailedKind.RenderProcessExited;
        }

        private async void Core_ProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            Debug.WriteLine($"WebView2 ProcessFailed: {e.ProcessFailedKind} ({e.Reason})");

            if (!IsFatalProcessFailureKind(e.ProcessFailedKind))
            {
                DiagnosticLogger.LogWarning("MainWindow", $"WebView2 non-fatal process event ignored: {e.ProcessFailedKind} ({e.Reason})");
                return;
            }

            _webViewReady = false;
            _webViewBridgeReady = false;
            _webViewNavigationCompleted = false;
            _webViewAppInitialized = false;
            _webViewSuspended = false;
            ++_suspendGeneration;

            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited &&
                _processRecoveryAttempts < 1 &&
                webView?.CoreWebView2 != null)
            {
                _processRecoveryAttempts++;
                try
                {
                    _webViewBridgeReady = true;
                    webView.CoreWebView2.Reload();
                    return;
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogWarning("MainWindow", "WebView2 reload after render process crash failed", ex);
                    _webViewBridgeReady = false;
                }
            }

            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited &&
                _processRecoveryAttempts < 1)
            {
                _processRecoveryAttempts++;
                DiagnosticLogger.LogWarning("MainWindow", $"WebView2 process exited ({e.ProcessFailedKind}); recreating control");
                await RecreateWebViewAsync();
                return;
            }

            DiagnosticLogger.LogError("MainWindow", $"WebView2 process failed unrecoverably ({e.ProcessFailedKind})");

            MessageBox.Show(
                this,
                $"The WebView2 UI process stopped unexpectedly ({e.ProcessFailedKind}). Please restart Borderless Gaming Modern.",
                "Borderless Gaming Modern",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private async Task RecreateWebViewAsync()
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            DetachCoreWebView2Handlers(_attachedCore);
            _attachedCore = null;

            if (webView != null)
            {
                try
                {
                    Controls.Remove(webView);
                    webView.Dispose();
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogWarning("MainWindow", "Failed disposing previous WebView2 instance", ex);
                }
                webView = null;
            }

            var replacement = new Microsoft.Web.WebView2.WinForms.WebView2
            {
                AllowExternalDrop = true,
                CreationProperties = null,
                DefaultBackgroundColor = Color.FromArgb(255, 11, 10, 12),
                Dock = DockStyle.Fill,
                Location = new Point(2, 2),
                Name = "webView",
                TabIndex = 0
            };
            webView = replacement;
            Controls.Add(replacement);

            await InitializeWebViewAsync();
        }

        private async Task SuspendWebViewAsync()
        {
            int gen = ++_suspendGeneration;
            if (IsDisposed || Disposing || !_webViewReady || !_webViewNavigationCompleted || !_webViewAppInitialized || _webViewSuspended)
            {
                return;
            }

            var core = webView?.CoreWebView2;
            if (core == null || (Visible && WindowState != FormWindowState.Minimized))
            {
                return;
            }

            try
            {
                // Mark suspended before awaiting TrySuspendAsync so events pushed mid-await set _stateDirtyWhileSuspended.
                _webViewSuspended = true;
                if (webView != null && !webView.IsDisposed)
                {
                    webView.Visible = false;
                }

                bool suspended = await core.TrySuspendAsync();
                if (IsDisposed || Disposing || gen != _suspendGeneration || (Visible && WindowState != FormWindowState.Minimized))
                {
                    if (!IsDisposed && !Disposing && (Visible && WindowState != FormWindowState.Minimized))
                    {
                        if (webView != null && !webView.IsDisposed)
                        {
                            webView.Visible = true;
                        }

                        try
                        {
                            webView?.CoreWebView2?.Resume();
                        }
                        catch (Exception ex)
                        {
                            DiagnosticLogger.LogWarning("MainWindow", "WebView2 resume after cancelled suspend failed", ex);
                        }
                    }

                    if (gen == _suspendGeneration)
                    {
                        _webViewSuspended = false;
                        ReplayDirtyStateIfNeeded();
                    }
                    return;
                }

                if (!suspended)
                {
                    _webViewSuspended = false;
                    if (webView != null && !webView.IsDisposed)
                    {
                        webView.Visible = true;
                    }
                    ReplayDirtyStateIfNeeded();
                    return;
                }

                _webViewSuspended = true;
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("MainWindow", "WebView2 suspend failed", ex);
                if (!IsDisposed && !Disposing && (Visible && WindowState != FormWindowState.Minimized) && webView != null && !webView.IsDisposed)
                {
                    webView.Visible = true;
                }
                if (gen == _suspendGeneration)
                {
                    _webViewSuspended = false;
                    ReplayDirtyStateIfNeeded();
                }
            }
        }

        private void ResumeWebView()
        {
            ++_suspendGeneration;
            if (IsDisposed || Disposing)
            {
                return;
            }

            bool wasSuspended = _webViewSuspended;
            try
            {
                if (webView != null && !webView.IsDisposed && !webView.Visible)
                {
                    webView.Visible = true;
                }

                if (wasSuspended && webView?.CoreWebView2 != null)
                {
                    webView.CoreWebView2.Resume();
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    DiagnosticLogger.LogWarning("MainWindow", "WebView2 resume failed", ex);
                }
            }
            finally
            {
                _webViewSuspended = false;
                if (wasSuspended)
                {
                    ReplayDirtyStateIfNeeded();
                }
            }
        }

        private void ReplayDirtyStateIfNeeded()
        {
            if (IsDisposed || Disposing || !_webViewReady || _webViewSuspended || !_stateDirtyWhileSuspended)
            {
                return;
            }

            _stateDirtyWhileSuspended = false;
            bool refreshLibrary = _libraryDirtyWhileSuspended;
            _libraryDirtyWhileSuspended = false;

            PushEvent("processes:updated", _controller.GetProcesses());
            PushEvent("profiles:updated", _controller.GetProfiles());
            PushEvent("settings:updated", _controller.GetSettings());
            PushEvent("app:updateStatus", _controller.GetUpdateInfo());
            PushEvent("window:state", new { isMaximized = WindowState == FormWindowState.Maximized });

            if (refreshLibrary)
            {
                _ = RefreshLibraryAfterResumeAsync();
            }
        }

        private async Task RefreshLibraryAfterResumeAsync()
        {
            try
            {
                var games = await _controller.ScanUnifiedLibraryAsync(forceRefresh: false);
                if (!IsDisposed && !Disposing)
                {
                    PushEvent("library:updated", games);
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("MainWindow", "Refreshing game library after resume failed", ex);
            }
        }

        private void Core_WebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            try
            {
                if (webView?.CoreWebView2 == null)
                {
                    return;
                }

                var uri = new Uri(e.Request.Uri);
                string key = uri.AbsolutePath.Trim('/');
                if (key.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    key = key.Substring(0, key.Length - 4);
                }

                byte[] bytes = null;
                bool isRealIcon = !string.IsNullOrEmpty(key) &&
                                  !string.Equals(key, "default", StringComparison.OrdinalIgnoreCase) &&
                                  IconHelper.TryGetIconPngBytes(key, out bytes);
                if (!isRealIcon)
                {
                    bytes = IconHelper.GetFallbackPngBytes();
                }

                string cacheControl = isRealIcon ? "public, max-age=3600" : "no-store";
                var stream = new MemoryStream(bytes, writable: false);
                e.Response = webView.CoreWebView2.Environment.CreateWebResourceResponse(
                    stream,
                    200,
                    "OK",
                    $"Content-Type: image/png\r\nCache-Control: {cacheControl}\r\nAccess-Control-Allow-Origin: https://app.borderless");
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("MainWindow", $"Failed serving virtual icon '{e?.Request?.Uri}'", ex);
            }
        }

        private void PushEvent(string eventName, object payload)
        {
            if (!_webViewReady || IsDisposed || Disposing)
            {
                return;
            }

            if (_webViewSuspended)
            {
                _stateDirtyWhileSuspended = true;
                if (string.Equals(eventName, "library:updated", StringComparison.Ordinal))
                {
                    _libraryDirtyWhileSuspended = true;
                }
                return;
            }

            try
            {
                if (InvokeRequired)
                {
                    if (!IsHandleCreated)
                    {
                        return;
                    }
                    BeginInvoke((Action)(() => PushEvent(eventName, payload)));
                    return;
                }

                if (_webViewSuspended)
                {
                    _stateDirtyWhileSuspended = true;
                    if (string.Equals(eventName, "library:updated", StringComparison.Ordinal))
                    {
                        _libraryDirtyWhileSuspended = true;
                    }
                    return;
                }

                if (webView?.CoreWebView2 != null)
                {
                    var envelope = new Dictionary<string, object>
                    {
                        { "event", eventName },
                        { "data", payload }
                    };
                    webView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(envelope, JsonOptions));
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    DiagnosticLogger.LogWarning("MainWindow", $"Failed pushing event '{eventName}'", ex);
                }
            }
        }

        private void SendResponse(string id, bool ok, object data = null, string error = null)
        {
            if (!_webViewBridgeReady || IsDisposed || Disposing || webView?.CoreWebView2 == null)
            {
                return;
            }

            try
            {
                var envelope = new Dictionary<string, object>
                {
                    { "id", id },
                    { "ok", ok },
                    { "data", data },
                    { "error", error }
                };
                webView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(envelope, JsonOptions));
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    DiagnosticLogger.LogWarning("MainWindow", $"Failed sending bridge response '{id}'", ex);
                }
            }
        }

        private async void Core_WebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!_webViewBridgeReady || IsDisposed || Disposing)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(e?.Source) ||
                !e.Source.StartsWith("https://app.borderless/", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string msgId = null;
            string action = null;
            try
            {
                JsonElement? payload = null;

                using (var doc = JsonDocument.Parse(e.WebMessageAsJson))
                {
                    JsonElement root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        return;
                    }

                    if (root.TryGetProperty("id", out JsonElement idElem) && idElem.ValueKind == JsonValueKind.String)
                    {
                        msgId = idElem.GetString();
                    }

                    if (root.TryGetProperty("action", out JsonElement actionElem) && actionElem.ValueKind == JsonValueKind.String)
                    {
                        action = actionElem.GetString();
                    }

                    if (root.TryGetProperty("payload", out JsonElement payloadElem) &&
                        payloadElem.ValueKind != JsonValueKind.Undefined &&
                        payloadElem.ValueKind != JsonValueKind.Null)
                    {
                        payload = payloadElem.Clone();
                    }
                }

                object result = await DispatchActionAsync(action, payload);
                if (!string.IsNullOrEmpty(msgId) && _webViewBridgeReady && !IsDisposed && !Disposing)
                {
                    SendResponse(msgId, true, result);
                }

                if (string.Equals(action, "app.init", StringComparison.Ordinal))
                {
                    CompleteWebViewBootIfReady();
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("MainWindow", "WebView2 message dispatch failed", ex);
                if (!string.IsNullOrEmpty(msgId) && _webViewBridgeReady && !IsDisposed && !Disposing)
                {
                    SendResponse(msgId, false, null, ex.Message);
                }
            }
        }

        private async Task<object> DispatchActionAsync(string action, JsonElement? payload)
        {
            switch (action)
            {
                case "app.init":
                {
                    AppStateDto state = _controller.GetFullState();
                    state.isMaximized = WindowState == FormWindowState.Maximized;
                    _webViewAppInitialized = true;
                    return state;
                }

                case "app:restartAsAdmin":
                {
                    string restartArgs = SingleInstanceService.BuildRestartArguments(Environment.GetCommandLineArgs());
                    bool restarted = Uac.RestartAsAdministrator(restartArgs);
                    if (restarted)
                    {
                        _webViewReady = false;
                        _webViewSuspended = false;
                        ++_suspendGeneration;
                        _closingFromExitMenu = true;

                        RestoreDesktopAndReleaseEngine();
                        _singleInstance?.Release();

                        if (!IsDisposed && IsHandleCreated)
                        {
                            try
                            {
                                BeginInvoke((Action)(() =>
                                {
                                    if (!IsDisposed)
                                    {
                                        Close();
                                    }
                                }));
                            }
                            catch
                            {
                                // Ignored during teardown
                            }
                        }
                    }
                    return new { restarted };
                }

                case "window.minimize":
                    WindowState = FormWindowState.Minimized;
                    return new { windowState = WindowState.ToString() };

                case "window.maximize":
                    ToggleMaximize();
                    return new { isMaximized = WindowState == FormWindowState.Maximized };

                case "window.close":
                    Close();
                    return true;

                case "window.drag":
                    if (WindowState == FormWindowState.Normal)
                    {
                        ReleaseCapture();
                        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
                    }
                    return true;

                case "process.refresh":
                    await _controller.RefreshProcessesAsync();
                    return _controller.GetProcesses();

                case "process.makeBorderless":
                {
                    string targetHwnd = GetString(payload, "hwnd");
                    bool ok = await _controller.MakeBorderlessAsync(
                        targetHwnd,
                        GetString(payload, "monitorId"));
                    return new
                    {
                        ok,
                        requiresAdmin = !ok && _controller.DoesWindowRequireAdmin(targetHwnd)
                    };
                }

                case "process.restore":
                {
                    string targetHwnd = GetString(payload, "hwnd");
                    bool ok = _controller.RestoreWindow(targetHwnd);
                    return new
                    {
                        ok,
                        requiresAdmin = !ok && _controller.DoesWindowRequireAdmin(targetHwnd)
                    };
                }

                case "process.setTitle":
                    return _controller.SetWindowTitle(
                        GetString(payload, "hwnd"),
                        GetString(payload, "title"));

                case "process.hide":
                    return await _controller.HideProcessAsync(GetString(payload, "hwnd"));

                case "profile.create":
                    return await _controller.CreateProfileAsync(
                        GetString(payload, "hwnd"),
                        GetString(payload, "matchType"),
                        GetString(payload, "customPattern"));

                case "profile.update":
                {
                    string key = GetString(payload, "key");
                    string origSearch = GetString(payload, "originalSearchText");
                    string origType = GetString(payload, "originalMatchType");
                    ProfileDto profileObj = null;
                    if (payload.HasValue &&
                        payload.Value.ValueKind == JsonValueKind.Object &&
                        payload.Value.TryGetProperty("profile", out JsonElement profileElem) &&
                        profileElem.ValueKind == JsonValueKind.Object)
                    {
                        profileObj = JsonSerializer.Deserialize<ProfileDto>(profileElem.GetRawText(), JsonOptions);
                    }
                    return await _controller.UpdateProfileAsync(origSearch, origType, profileObj, key);
                }

                case "profile.delete":
                    return _controller.DeleteProfile(
                        GetString(payload, "searchText"),
                        GetString(payload, "matchType"),
                        GetString(payload, "key"));

                case "profile.selectArea":
                    return await _controller.SelectDesktopAreaAsync(
                        GetString(payload, "searchText"),
                        GetString(payload, "matchType"),
                        GetString(payload, "key"));

                case "profile.pickImportFiles":
                    return _controller.PickImportProfileFiles();

                case "profile.importJson":
                    return _controller.ImportProfilesFromJson(
                        GetString(payload, "json"),
                        GetString(payload, "resolution"));

                case "profile.export":
                    return _controller.ExportProfileInteractive(
                        GetString(payload, "searchText"),
                        GetString(payload, "matchType"),
                        GetString(payload, "key"));

                case "profile.exportAll":
                    return _controller.ExportAllProfilesInteractive();

                case "library.scan":
                    return await _controller.ScanUnifiedLibraryAsync(GetBool(payload, "forceRefresh"));

                case "library.createProfile":
                    return await _controller.CreateProfileFromDiscoveredGameAsync(
                        GetString(payload, "launcher"),
                        GetString(payload, "appId"),
                        GetString(payload, "title"),
                        GetString(payload, "executablePath"));

                case "settings:updateLaunchers":
                {
                    EnabledLaunchersDto dto = payload.HasValue && payload.Value.ValueKind == JsonValueKind.Object
                        ? JsonSerializer.Deserialize<EnabledLaunchersDto>(payload.Value.GetRawText(), JsonOptions)
                        : null;
                    return _controller.UpdateEnabledLaunchers(dto);
                }

                case "updates:checkNow":
                    return await _controller.CheckForUpdatesNowAsync();

                case "updates:setAutoCheck":
                    return _controller.SetAutoUpdateCheck(GetBool(payload, "enabled"));

                case "app:setLanguage":
                    _controller.SetLanguage(GetString(payload, "language"));
                    return new
                    {
                        language = _controller.CurrentLanguage,
                        languageLocale = _controller.GetLanguageLocale(_controller.CurrentLanguage),
                        availableLanguages = _controller.GetAvailableLanguages(),
                        translations = _controller.GetTranslations(_controller.CurrentLanguage),
                        monitors = _controller.GetMonitors()
                    };

                case "app:listLanguages":
                    return new
                    {
                        language = _controller.CurrentLanguage,
                        languageLocale = _controller.GetLanguageLocale(_controller.CurrentLanguage),
                        availableLanguages = _controller.GetAvailableLanguages()
                    };

                case "app:openLanguagesFolder":
                    _controller.OpenLanguagesFolder();
                    return true;

                case "hotkeys:suspend":
                    _controller.HotkeyService.Suspend(Handle);
                    return true;

                case "hotkeys:resume":
                    _controller.HotkeyService.Resume(Handle);
                    return true;

                case "hotkeys:update":
                {
                    string actionId = GetString(payload, "actionId");
                    uint modifiers = unchecked((uint)GetInt(payload, "modifiers"));
                    uint virtualKey = unchecked((uint)GetInt(payload, "virtualKey"));
                    HotkeyUpdateResult result = _controller.HotkeyService.UpdateBinding(Handle, actionId, modifiers, virtualKey);
                    return new HotkeyUpdateResponseDto
                    {
                        ok = result.Ok,
                        errorCode = result.ErrorCode,
                        conflictingAction = result.ConflictingAction,
                        hotkeys = BorderlessController.ToHotkeyDtoDictionary(result.Bindings)
                    };
                }

                case "hotkeys:resetDefaults":
                {
                    HotkeyUpdateResult result = _controller.HotkeyService.ResetDefaults(Handle);
                    return new HotkeyUpdateResponseDto
                    {
                        ok = result.Ok,
                        errorCode = result.ErrorCode,
                        conflictingAction = result.ConflictingAction,
                        hotkeys = BorderlessController.ToHotkeyDtoDictionary(result.Bindings)
                    };
                }

                case "settings.update":
                {
                    AppSettingsDto dto = payload.HasValue && payload.Value.ValueKind == JsonValueKind.Object
                        ? JsonSerializer.Deserialize<AppSettingsDto>(payload.Value.GetRawText(), JsonOptions)
                        : null;
                    return _controller.UpdateSettings(dto);
                }

                case "tools.resetHidden":
                    await _controller.ResetHiddenProcessesAsync();
                    return true;

                case "tools.openDataFolder":
                    _controller.OpenDataFolder();
                    return true;

                case "tools.toggleTaskbar":
                    return new { taskbarHidden = _controller.ToggleTaskbarVisibility() };

                case "tools.toggleMouseCursor":
                    return new { mouseHidden = _controller.ToggleMouseCursorVisibility() };

                case "tools.toggleCursorClip":
                    return new { cursorClipped = _controller.ToggleActiveWindowCursorClip() };

                case "external.open":
                    _controller.OpenExternalLink(GetString(payload, "url"));
                    return true;

                case "app:openDocFile":
                    _controller.OpenBundledDocument(GetString(payload, "doc"));
                    return true;

                default:
                    throw new InvalidOperationException(NativeStrings.UnknownBridgeAction(_controller.CurrentLanguage, action));
            }
        }

        private static string GetString(JsonElement? payload, string key)
        {
            if (!payload.HasValue || payload.Value.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            if (!payload.Value.TryGetProperty(key, out JsonElement value))
            {
                return null;
            }
            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
            if (value.ValueKind == JsonValueKind.Null || value.ValueKind == JsonValueKind.Undefined)
            {
                return null;
            }
            return value.ToString();
        }

        private static int GetInt(JsonElement? payload, string key)
        {
            if (!payload.HasValue || payload.Value.ValueKind != JsonValueKind.Object)
            {
                return 0;
            }
            if (!payload.Value.TryGetProperty(key, out JsonElement value))
            {
                return 0;
            }
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int parsedNum))
            {
                return parsedNum;
            }
            if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out int parsedStr))
            {
                return parsedStr;
            }
            return 0;
        }

        private static bool GetBool(JsonElement? payload, string key)
        {
            if (!payload.HasValue || payload.Value.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
            if (!payload.Value.TryGetProperty(key, out JsonElement value))
            {
                return false;
            }
            if (value.ValueKind == JsonValueKind.True)
            {
                return true;
            }
            if (value.ValueKind == JsonValueKind.False)
            {
                return false;
            }
            if (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out bool parsedBool))
            {
                return parsedBool;
            }
            return false;
        }

        private void ToggleMaximize()
        {
            if (WindowState == FormWindowState.Maximized)
            {
                Padding = new Padding(2);
                WindowState = FormWindowState.Normal;
            }
            else
            {
                Padding = new Padding(0);
                WindowState = FormWindowState.Maximized;
            }
            PushEvent("window:state", new { isMaximized = WindowState == FormWindowState.Maximized });
        }

        private void RestoreDesktopAndReleaseEngine()
        {
            if (Manipulation.WindowsTaskbarIsHidden)
            {
                Manipulation.ToggleWindowsTaskbarVisibility(Boolstate.True);
            }

            Manipulation.ToggleMouseCursorVisibility(this, Boolstate.True);
            CursorClipService.ForceReleaseGlobalClip();
            UnregisterHotkeys();
            _controller.Dispose();
        }

        private void MainWindow_FormClosing(object sender, FormClosingEventArgs e)
        {
            bool isRealExit = _closingFromExitMenu ||
                              e.CloseReason == CloseReason.WindowsShutDown ||
                              e.CloseReason == CloseReason.TaskManagerClosing ||
                              e.CloseReason == CloseReason.ApplicationExitCall;

            if (!isRealExit && Config.Instance.AppSettings.CloseToTray)
            {
                WindowState = FormWindowState.Minimized;
                e.Cancel = true;
                return;
            }

            _webViewReady = false;
            _webViewBridgeReady = false;
            _webViewSuspended = false;
            ++_suspendGeneration;

            DetachCoreWebView2Handlers(_attachedCore);
            _attachedCore = null;

            RestoreDesktopAndReleaseEngine();
            _singleInstance?.Release();

            trayIcon.Visible = false;
            trayIcon.Dispose();
            _appIcon?.Dispose();
            _appIcon = null;
        }

        private void RestoreAndFocusFromTray()
        {
            if (IsDisposed)
            {
                return;
            }

            _explicitlyActivatedBySecondInstance = true;
            Show();
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = _lastNonMinimizedWindowState;
            }
            ResumeWebView();

            bool wasTopMost = TopMost;
            TopMost = true;
            TopMost = wasTopMost;
            Activate();
            Native.SetForegroundWindow(Handle);
        }

        private void trayIcon_DoubleClick(object sender, EventArgs e)
        {
            RestoreAndFocusFromTray();
        }

        private void pauseAutoToolStripMenuItem_Click(object sender, EventArgs e)
        {
            _controller.AutoHandleFavorites = !pauseAutoToolStripMenuItem.Checked;
        }

        private void scanSteamToolStripMenuItem_Click(object sender, EventArgs e)
        {
            RestoreAndFocusFromTray();
            PushEvent("ui:openSteamModal", true);
        }

        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            _closingFromExitMenu = true;
            Close();
        }

        private void MainWindow_Resize(object sender, EventArgs e)
        {
            if (WindowState == FormWindowState.Minimized)
            {
                bool suppressBalloon = _suppressNextMinimizeBalloon;
                _suppressNextMinimizeBalloon = false;
                trayIcon.Visible = true;
                if (!suppressBalloon &&
                    !Config.Instance.AppSettings.HideBalloonTips &&
                    !Config.Instance.StartupOptions.Silent)
                {
                    trayIcon.BalloonTipText = string.Format(
                        NativeStrings.TrayMinimizedFormat(_controller.CurrentLanguage),
                        "Borderless Gaming Modern");
                    trayIcon.ShowBalloonTip(2000);
                }

                if (!Manipulation.WindowsTaskbarIsHidden)
                {
                    Hide();
                }

                _ = SuspendWebViewAsync();
            }
            else
            {
                _lastNonMinimizedWindowState = WindowState;
                Padding = WindowState == FormWindowState.Maximized ? new Padding(0) : new Padding(2);
                ResumeWebView();
                PushEvent("window:state", new { isMaximized = WindowState == FormWindowState.Maximized });
            }
        }

        private void RegisterHotkeys()
        {
            _controller.HotkeyService.RegisterAll(Handle);
        }

        private void UnregisterHotkeys()
        {
            _controller.HotkeyService.UnregisterAll(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (_singleInstance != null &&
                _singleInstance.ActivateMessageId != 0 &&
                unchecked((uint)m.Msg) == _singleInstance.ActivateMessageId)
            {
                RestoreAndFocusFromTray();
                return;
            }

            if (m.Msg == WM_GETMINMAXINFO && IsHandleCreated)
            {
                base.WndProc(ref m);
                Rectangle mon = DpiHelper.GetPhysicalMonitorBounds(Handle);
                Rectangle work = DpiHelper.GetPhysicalMonitorWorkArea(Handle);
                if (!mon.IsEmpty && !work.IsEmpty)
                {
                    MINMAXINFO mmi = Marshal.PtrToStructure<MINMAXINFO>(m.LParam);
                    mmi.ptMaxPosition = new POINT { X = work.X - mon.X, Y = work.Y - mon.Y };
                    mmi.ptMaxSize = new POINT { X = work.Width, Y = work.Height };
                    if (MinimumSize.Width > 0)
                    {
                        mmi.ptMinTrackSize.X = Math.Max(mmi.ptMinTrackSize.X, MinimumSize.Width);
                    }
                    if (MinimumSize.Height > 0)
                    {
                        mmi.ptMinTrackSize.Y = Math.Max(mmi.ptMinTrackSize.Y, MinimumSize.Height);
                    }
                    Marshal.StructureToPtr(mmi, m.LParam, fDeleteOld: false);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }

            if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
            {
                const int grip = 6;
                long lp = m.LParam.ToInt64();
                int x = (short)(lp & 0xFFFF);
                int y = (short)((lp >> 16) & 0xFFFF);
                var pos = PointToClient(new Point(x, y));
                bool left = pos.X <= grip;
                bool right = pos.X >= ClientSize.Width - grip;
                bool top = pos.Y <= grip;
                bool bottom = pos.Y >= ClientSize.Height - grip;

                if (top && left) { m.Result = (IntPtr)HTTOPLEFT; return; }
                if (top && right) { m.Result = (IntPtr)HTTOPRIGHT; return; }
                if (bottom && left) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
                if (bottom && right) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
                if (left) { m.Result = (IntPtr)HTLEFT; return; }
                if (right) { m.Result = (IntPtr)HTRIGHT; return; }
                if (top) { m.Result = (IntPtr)HTTOP; return; }
                if (bottom) { m.Result = (IntPtr)HTBOTTOM; return; }
            }

            if (m.Msg == Native.WM_HOTKEY)
            {
                int hotkeyId = unchecked((int)m.WParam.ToInt64());
                if (_controller.HotkeyService.TryResolveAction(hotkeyId, out string actionId))
                {
                    switch (actionId)
                    {
                        case GlobalHotkeyService.ToggleBorderless:
                        {
                            var hCurrentActiveWindow = Native.GetForegroundWindow();
                            if (hCurrentActiveWindow != IntPtr.Zero &&
                                hCurrentActiveWindow != Handle &&
                                !BorderlessController.IsSystemDesktopOrTrayWindow(hCurrentActiveWindow))
                            {
                                HandleMakeBorderlessHotkeyAsync(hCurrentActiveWindow);
                            }
                            return;
                        }
                        case GlobalHotkeyService.ToggleCursorClip:
                            _controller.ToggleActiveWindowCursorClip();
                            return;
                        case GlobalHotkeyService.ToggleMuteGame:
                            _controller.ToggleForegroundProcessMute();
                            return;
                        case GlobalHotkeyService.TogglePauseEngine:
                            _controller.AutoHandleFavorites = !_controller.AutoHandleFavorites;
                            return;
                        case GlobalHotkeyService.CycleMonitor:
                            HandleCycleMonitorHotkeyAsync();
                            return;
                    }
                }
            }

            base.WndProc(ref m);
        }

        private async void HandleCycleMonitorHotkeyAsync()
        {
            try
            {
                await _controller.CycleForegroundMonitorAsync();
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("MainWindow", "Cycle monitor hotkey failed", ex);
            }
        }

        private async void HandleMakeBorderlessHotkeyAsync(IntPtr targetHwnd)
        {
            try
            {
                await _controller.ToggleWindowBorderlessAsync(targetHwnd);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("MainWindow", "Borderless hotkey failed", ex);
            }
        }
    }
}
