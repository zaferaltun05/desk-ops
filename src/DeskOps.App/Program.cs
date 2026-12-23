using DeskOps.Core;

namespace DeskOps.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // A "data" folder next to the program makes the installation portable.
        var portable = Path.Combine(AppContext.BaseDirectory, "data");
        var chosen = Environment.GetEnvironmentVariable("DESKOPS_DATA");
        var data = !string.IsNullOrEmpty(chosen) ? Path.GetFullPath(chosen)
            : Directory.Exists(portable) ? portable
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskOps");
        Directory.CreateDirectory(data);

        // One instance per data folder: two would run every schedule twice. A second start shows the first window.
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data.ToLowerInvariant())))[..16];
        using var mutex = new Mutex(true, $"Local\\DeskOps-{id}", out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\DeskOps-show-{id}");
        if (!first) { show.Set(); return 0; }

        ApplicationConfiguration.Initialize();
        Store store;
        try { store = new Store(Path.Combine(data, "deskops.db")); }
        catch (Exception ex)
        {
            MessageBox.Show($"DeskOps could not open its data file.\nDeskOps veri dosyasını açamadı.\n\n{data}\n{ex.Message}", "DeskOps", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        using (store)
        using (var form = new MainForm(store, data, args.Contains("--tray")))
        {
            var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => { try { form.BeginInvoke(form.ShowWindow); } catch (InvalidOperationException) { } }, null, -1, false);
            Application.Run(form);
            wait.Unregister(null);
        }
        return 0;
    }
}
