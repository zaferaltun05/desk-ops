using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using DeskOps.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace DeskOps.App;

/// <summary>The window: hosts the page, passes messages to <see cref="Desk"/>, owns the tray icon and the global keys.</summary>
internal sealed class MainForm : Form, IHost
{
    private const string AppHost = "app.deskops.invalid";
    private const int FirstKey = 100;

    private readonly Desk _desk;
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly NotifyIcon _tray = new() { Text = "DeskOps" };
    private readonly List<string> _keys = [];
    private bool _exiting, _hinted, _hidden;

    public MainForm(Store store, string data, bool startHidden)
    {
        DataFolder = data;
        _hidden = startHidden;
        Text = "DeskOps";
        using (var ico = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")!) Icon = new Icon(ico);
        MinimumSize = LogicalToDeviceUnits(new Size(1000, 640));
        Size = LogicalToDeviceUnits(new Size(1240, 800));
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_web);
        _desk = new Desk(store, this, new Autostart(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.ProcessPath!));
        _ = Handle; // global keys and BeginInvoke need the window handle, also when the window stays hidden
        SettingsChanged();
        _tray.Icon = Icon;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
        _tray.Visible = true;
        SystemEvents.UserPreferenceChanged += PreferenceChanged;
        BeginInvoke(async () => await _desk.StartAsync());
    }

    // ---- window ----------------------------------------------------------------------------------

    private bool Turkish => _desk.Setting("language") switch { "tr" => true, "en" => false, _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" };
    private string T(string en, string tr) => Turkish ? tr : en;

    /// <summary>With --tray the first request to become visible is ignored.</summary>
    protected override void SetVisibleCore(bool value) => base.SetVisibleCore(value && !_hidden);

    private void PreferenceChanged(object sender, UserPreferenceChangedEventArgs e) { if (e.Category == UserPreferenceCategory.General) SettingsChanged(); }

    public void SettingsChanged() => OnUi(() =>
    {
        var dark = _desk.Setting("theme") switch
        {
            "dark" => true, "light" => false,
            _ => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0,
        };
        BackColor = _web.DefaultBackgroundColor = ColorTranslator.FromHtml(dark ? "#11222A" : "#E3EBEC");
        var value = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(Handle, 20 /* dark title bar */, ref value, sizeof(int));
        _tray.Text = _desk.Paused ? T("DeskOps (paused)", "DeskOps (duraklatıldı)") : "DeskOps";
        if (_tray.ContextMenuStrip is null)
        {
            _tray.ContextMenuStrip = new();
            _tray.ContextMenuStrip.Opening += (_, e) => { FillMenu(_tray.ContextMenuStrip.Items); e.Cancel = false; };
        }
        return true;
    });

    private void FillMenu(ToolStripItemCollection items)
    {
        items.Clear();
        items.Add(T("Open DeskOps", "DeskOps'u aç"), null, (_, _) => ShowWindow());
        var quick = _desk.Quick();
        foreach (var (kind, title) in new[] { ("profile", T("Start profile", "Profil başlat")), ("layout", T("Arrange windows", "Pencereleri yerleştir")) })
        {
            var menu = new ToolStripMenuItem(title);
            foreach (var (action, name) in quick.Where(q => q.Action.Kind == kind)) menu.DropDownItems.Add(name.Replace("&", "&&"), null, (_, _) => _ = _desk.RunAsync(action, "tray"));
            if (menu.DropDownItems.Count > 0) items.Add(menu);
        }
        items.Add(new ToolStripSeparator());
        var pause = new ToolStripMenuItem(T("Pause shortcuts and schedules", "Kısayolları ve zamanlamaları duraklat")) { Checked = _desk.Paused };
        pause.Click += async (_, _) => await _desk.SetPausedAsync(!_desk.Paused);
        items.Add(pause);
        items.Add(T("Exit", "Çıkış"), null, (_, _) => Exit());
    }

    public void ShowWindow() => OnUi(() =>
    {
        _hidden = false;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        return true;
    });

    private void Exit()
    {
        if (_desk.Busy && MessageBox.Show(T("Something is still running. Stop it and exit?", "Hâlâ çalışan bir iş var. Durdurulup çıkılsın mı?"), "DeskOps", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _exiting = true;
        Close();
        if (!IsDisposed) Application.Exit(); // a window that was never shown does not end the program by closing
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            if (_desk.Setting("closeToTray") == "true")
            {
                Hide();
                if (!_hinted) Notify("DeskOps", T("Shortcuts and schedules keep working. Right-click the icon to exit.", "Kısayollar ve zamanlamalar çalışmayı sürdürüyor. Çıkmak için simgeye sağ tıklayın."));
                _hinted = true;
            }
            else BeginInvoke(Exit);
            return;
        }
        _tray.Visible = false;
        _desk.Dispose();
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref System.Windows.Forms.Message m)
    {
        if (m.Msg == 0x312 /* WM_HOTKEY */ && (int)m.WParam - FirstKey is >= 0 and var i && i < _keys.Count) _desk.Hotkey(_keys[i]);
        base.WndProc(ref m);
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(DataFolder, "webview"));
            await _web.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, T("Microsoft Edge WebView2 Runtime is required. It is free from the Microsoft website.", "Microsoft Edge WebView2 gerekli. Microsoft'un sitesinden ücretsiz kurulabilir."), "DeskOps", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _exiting = true;
            Close();
            return;
        }
        var cw = _web.CoreWebView2;
        cw.Settings.AreDevToolsEnabled = false;
        cw.Settings.AreDefaultContextMenusEnabled = false;
        cw.Settings.IsStatusBarEnabled = false;
        cw.Settings.IsZoomControlEnabled = false;
        cw.Settings.AreBrowserAcceleratorKeysEnabled = false;
        cw.Settings.IsGeneralAutofillEnabled = false;
        cw.Settings.IsPasswordAutosaveEnabled = false;
        cw.SetVirtualHostNameToFolderMapping(AppHost, Path.Combine(AppContext.BaseDirectory, "wwwroot"), CoreWebView2HostResourceAccessKind.Deny);
        cw.NewWindowRequested += (_, a) => a.Handled = true;
        cw.NavigationStarting += (_, a) => a.Cancel = !a.Uri.StartsWith($"https://{AppHost}/", StringComparison.OrdinalIgnoreCase);
        cw.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny;
        cw.DownloadStarting += (_, a) => a.Cancel = true;
        cw.WebMessageReceived += (_, a) => { if (a.Source.StartsWith($"https://{AppHost}/", StringComparison.OrdinalIgnoreCase)) _ = AnswerAsync(a.WebMessageAsJson); };
        cw.Navigate($"https://{AppHost}/index.html");
    }

    // ---- bridge ----------------------------------------------------------------------------------

    private async Task AnswerAsync(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var id = doc.RootElement.GetProperty("id").GetInt32();
        try
        {
            var method = doc.RootElement.GetProperty("method").GetString()!;
            var args = doc.RootElement.GetProperty("params").Clone();
            Send(new { id, result = await Task.Run(() => _desk.CallAsync(method, args)) });
        }
        catch (Exception ex) { Send(new { id, error = DeskException.Describe(ex) }); }
    }

    private void Send(object message)
    {
        var json = Json.Write(message);
        OnUi(() => { if (!IsDisposed && _web.CoreWebView2 is { } cw) cw.PostWebMessageAsJson(json); return true; });
    }

    private Task<TResult> OnUi<TResult>(Func<TResult> f)
    {
        if (!InvokeRequired) return Task.FromResult(f());
        var done = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { BeginInvoke(() => { try { done.SetResult(f()); } catch (Exception ex) { done.SetException(ex); } }); }
        catch (InvalidOperationException) { done.SetCanceled(); } // the window is closing
        return done.Task;
    }

    // ---- IHost -----------------------------------------------------------------------------------

    public string Version { get; } = typeof(MainForm).Assembly.GetName().Version!.ToString(3);
    public string DataFolder { get; }
    public void Post(string name, object data) => Send(new { @event = name, data });
    public void Notify(string title, string text) => OnUi(() => { _tray.ShowBalloonTip(5000, title, text.Length > 250 ? text[..250] : text, ToolTipIcon.None); return true; });

    public Task<List<string>> SetHotkeysAsync(List<(string Id, KeyChord Keys)> keys) => OnUi(() =>
    {
        for (var i = 0; i < _keys.Count; i++) UnregisterHotKey(Handle, FirstKey + i);
        _keys.Clear();
        var refused = new List<string>();
        foreach (var (id, chord) in keys)
        {
            // 0x4000: holding the keys down does not repeat the action.
            if (!RegisterHotKey(Handle, FirstKey + _keys.Count, chord.Modifiers | 0x4000, chord.Key)) refused.Add(id);
            _keys.Add(id);
        }
        return refused;
    });

    public Task<string?> PickAsync(string kind, string name) => OnUi(() =>
    {
        const string own = "DeskOps (*.deskops.json)|*.deskops.json";
        if (kind == "folder")
        {
            using var f = new FolderBrowserDialog();
            return f.ShowDialog(this) == DialogResult.OK ? f.SelectedPath : null;
        }
        using FileDialog d = kind == "save" ? new SaveFileDialog { FileName = name, Filter = own }
            : new OpenFileDialog { CheckFileExists = true, DereferenceLinks = false, Filter = kind switch { "app" => T("Programs", "Programlar") + "|*.exe;*.lnk;*.bat;*.cmd", "import" => own, _ => T("All files", "Bütün dosyalar") + "|*.*" } };
        return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    });

    protected override void Dispose(bool disposing)
    {
        if (disposing) { SystemEvents.UserPreferenceChanged -= PreferenceChanged; _tray.Dispose(); _desk.Dispose(); }
        base.Dispose(disposing);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
