using System.IO;
using CefSharp;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Konteks 26 alat agen untuk Windows (v0.7.0 Batch B): tab + WebView
/// dari MainWindow, unduhan dari DownloadManager, cookie dari CefSharp
/// (hanya nama/domain/path/masa berlaku — nilai tidak pernah dibaca).
/// API Tester belum ada (Batch C) — alat API melaporkan belum tersedia.
/// </summary>
public partial class MainWindow
{
    private sealed class WindowsAiToolContext(MainWindow window) : IAiToolContext
    {
        public string DocumentsDir => DownloadPaths.AppDataFolder;
        public string Version => MdmVersion.Current;

        public IReadOnlyList<AiDownloadInfo> Downloads =>
            window._downloads.Jobs.Select(j =>
                new AiDownloadInfo(j.Id, j.Title, j.Status.ToString(), j.Progress, j.Received, j.Size, j.Url)).ToList();

        public IReadOnlyList<AiTabInfo> Tabs =>
            window.Dispatcher.Invoke(() => window._tabs.Select(t =>
                new AiTabInfo(t.Id.ToString(), t.Title, t.Browser.Address ?? "",
                    t == window._activeTab, t.IsIncognito)).ToList());

        public IReadOnlyList<AiBookmarkInfo> Bookmarks =>
            MdmSettings.Load().Bookmarks.Select(b => new AiBookmarkInfo(b.Title, b.Url)).ToList();

        public IReadOnlyList<AiHistoryInfo> BrowserHistory =>
            BrowserHistoryStore.Load().Select(e => new AiHistoryInfo(e.Title, e.Url)).ToList();

        public IApiTester? ApiTester => new ApiTesterToolAdapter(new ApiTesterStore());

        public string ManageDownload(AiDownloadInfo job, string action)
        {
            var target = window._downloads.Jobs.FirstOrDefault(j => j.Id == job.Id);
            if (target == null) return "Download tidak ditemukan: " + job.Title + ".";
            switch (action)
            {
                case "start":
                case "retry":
                    window._downloads.Resume(target);
                    return job.Title + ": Queued.";
                case "pause":
                    window._downloads.Pause(target);
                    return "Dijeda: " + job.Title;
                case "remove":
                    window._downloads.RemoveFromList(target);
                    return "Download " + job.Title + " dihapus dari daftar (file-nya tetap ada).";
                default:
                    return "Aksi tidak dikenal: " + action + ".";
            }
        }

        public string AddDownload(string url, string? fileName)
        {
            var settings = MdmSettings.Load();
            var result = LinkResolver.ResolveLinkAsync(url, settings.TeraboxNdus, settings.CobaltInstance)
                .GetAwaiter().GetResult();
            var c = result.Candidates.FirstOrDefault();
            if (c == null) return "Tidak ada media yang bisa diunduh dari link itu.";
            var job = window._downloads.Enqueue(fileName ?? c.Title, c.Url, c.Ext, c.Size,
                LinkResolver.PlatformLabel(result.Platform), c.Quality);
            return $"Diantre: {job.Title} ({LinkResolver.PlatformLabel(result.Platform)})";
        }

        public string OpenUrl(string url)
        {
            window.Dispatcher.Invoke(() => window.NewTab(url));
            return "Dibuka di tab baru: " + url;
        }

        public string CloseTab(string tabId)
        {
            var title = window.Dispatcher.Invoke(() =>
            {
                var tab = window._tabs.FirstOrDefault(t => t.Id.ToString() == tabId);
                if (tab == null) return null;
                window.CloseTab(tab);
                return tab.Title;
            });
            return title == null ? "Tab tidak ditemukan: " + tabId + "." : "Tab ditutup: " + title + ".";
        }

        public string SwitchTab(string tabId)
        {
            var title = window.Dispatcher.Invoke(() =>
            {
                var tab = window._tabs.FirstOrDefault(t => t.Id.ToString() == tabId);
                if (tab == null) return null;
                window.ActivateTab(tab);
                return tab.Title;
            });
            return title == null ? "Tab tidak ditemukan: " + tabId + "." : "Pindah ke tab: " + title + ".";
        }

        public string AppInfo()
        {
            var jobs = window._downloads.Jobs;
            var files = Directory.Exists(DownloadPaths.DownloadFolder)
                ? Directory.GetFiles(DownloadPaths.DownloadFolder).Length : 0;
            var tabs = window.Dispatcher.Invoke(() => window._tabs.Count);
            return $"MJR Browser v{MdmVersion.Current}. Download: {jobs.Count} total " +
                $"(aktif {jobs.Count(j => j.Status == DownloadStatus.Downloading)}, " +
                $"antre {jobs.Count(j => j.Status == DownloadStatus.Queued)}, " +
                $"selesai {jobs.Count(j => j.Status == DownloadStatus.Completed)}, " +
                $"gagal {jobs.Count(j => j.Status == DownloadStatus.Failed)}). " +
                $"File di folder unduhan: {files}. Tab browser terbuka: {tabs}.";
        }

        public async Task<string> EvalPageAsync(string script)
        {
            var browser = window.Dispatcher.Invoke(() => window._activeTab?.Browser);
            if (browser == null) return "";
            try
            {
                var resp = await browser.GetMainFrame().EvaluateScriptAsync(script);
                if (resp.Success) return resp.Result?.ToString() ?? "";
                return "Error: " + (resp.Message ?? "evaluasi gagal");
            }
            catch
            {
                return "";
            }
        }

        public string ConsoleLogs()
        {
            var scope = window.Dispatcher.Invoke(() => window._activeTab?.Id.ToString() ?? "");
            var entries = DevToolsLog.Recent(scope);
            if (entries.Count == 0) return "Belum ada log console di tab ini (log direkam sejak halaman dimuat).";
            return string.Join("\n", entries.Select(e => $"[{e.Level}] {e.Text}"));
        }

        public string NetworkRequests(int limit)
        {
            var events = ForensicStore.Instance.NetEvents.TakeLast(limit).ToList();
            if (events.Count == 0) return "Belum ada request jaringan yang terekam di tab ini.";
            return string.Join("\n", events.Select(e => e.Summary + " " + e.Url));
        }

        public async Task<string> GetCookiesAsync()
        {
            var url = window.Dispatcher.Invoke(() => window._activeTab?.Browser.Address ?? "");
            if (string.IsNullOrEmpty(url)) return "Tab aktif belum memuat halaman.";
            try
            {
                var cookies = await Cef.GetGlobalCookieManager().VisitUrlCookiesAsync(url, true);
                if (cookies == null || cookies.Count == 0) return "Tidak ada cookie di tab aktif.";
                var lines = cookies.Select(c =>
                    $"{c.Name} — {c.Domain}{c.Path} " +
                    (c.Expires.HasValue ? $"(berlaku s.d. {c.Expires.Value:yyyy-MM-dd})" : "(cookie sesi)"));
                return string.Join("\n", lines) + "\n(Nilai cookie tidak pernah dikirim ke model.)";
            }
            catch
            {
                return "Cookie tidak bisa dibaca.";
            }
        }
    }
}
