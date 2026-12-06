using System.IO;
using System.Windows;
using System.Windows.Controls;
using Mdm.Core;
using Microsoft.Win32;

namespace Mdm.Windows;

/// <summary>
/// Backup &amp; Restore (Batch E v0.7.0, port iOS BackupRestoreView):
/// satu file .tgz berisi semua JSON state + folder Downloads + vault
/// rahasia — SELURUH file disegel passphrase (envelope "MDM1", AES-GCM
/// per chunk 1 MiB, PBKDF2 100k putaran). Restore SELALU minta passphrase
/// untuk backup terenkripsi; .tgz polos lama tetap bisa di-restore.
/// </summary>
public sealed class BackupRestoreWindow : Window
{
    private readonly List<BackupTab> _tabs;
    private readonly Action<List<BackupTab>> _onRestored;

    private readonly PasswordBox _passBox = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly PasswordBox _confirmBox = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly CheckBox _includeFilesCheck = new()
    {
        Content = "Sertakan file unduhan (folder Downloads)",
        Margin = new Thickness(0, 8, 0, 0), IsChecked = true,
    };
    private readonly TextBlock _statusText = new()
    {
        Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap,
    };

    public BackupRestoreWindow(List<BackupTab> tabs, Action<List<BackupTab>> onRestored)
    {
        _tabs = tabs;
        _onRestored = onRestored;
        Title = "Backup & Restore";
        Width = 520;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = "Satu file .tgz berisi semua data app (pengaturan, riwayat, " +
                "daftar baca, tab, chat AI, request API, aturan intercept, kata " +
                "sandi) + file unduhan. Seluruh file dienkripsi passphrase — " +
                "tanpa passphrase, file tidak bisa dibuka sama sekali.",
            TextWrapping = TextWrapping.Wrap,
        });
        root.Children.Add(new TextBlock { Text = "Passphrase", Margin = new Thickness(0, 12, 0, 0), FontWeight = FontWeights.Bold });
        root.Children.Add(_passBox);
        root.Children.Add(new TextBlock { Text = "Ulangi passphrase (untuk backup baru)", Margin = new Thickness(0, 8, 0, 0), FontWeight = FontWeights.Bold });
        root.Children.Add(_confirmBox);
        root.Children.Add(_includeFilesCheck);

        var backupBtn = new Button { Content = "Buat backup…", Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        backupBtn.Click += (_, _) => DoBackup();
        root.Children.Add(backupBtn);
        var restoreBtn = new Button { Content = "Pulihkan backup…", Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        restoreBtn.Click += (_, _) => DoRestore();
        root.Children.Add(restoreBtn);
        root.Children.Add(_statusText);
        Content = new ScrollViewer { Content = root };
    }

    private void DoBackup()
    {
        var pass = _passBox.Password;
        if (pass.Length == 0) { _statusText.Text = "Isi dulu passphrase-nya."; return; }
        if (pass != _confirmBox.Password) { _statusText.Text = "Passphrase tidak sama dengan ulangannya."; return; }
        var dialog = new SaveFileDialog
        {
            FileName = "MJRBrowser-Backup-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".tgz",
            Filter = "Backup MDM (*.tgz)|*.tgz",
            DefaultExt = ".tgz",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var input = DesktopBackup.Collect("windows", _tabs, _includeFilesCheck.IsChecked == true, pass);
            var summary = BackupEngine.CreateBackup(input, dialog.FileName);
            _statusText.Text = $"Backup tersimpan: {summary.FileName} ({FormatBytes(summary.TotalBytes)}) — " +
                $"{summary.JsonFileCount} file JSON, {summary.DownloadsFileCount} file unduhan " +
                $"({FormatBytes(summary.DownloadsBytes)}), {summary.LoginCount} login, {summary.SecretCount} secret.";
        }
        catch (BackupException ex)
        {
            _statusText.Text = "Gagal membuat backup: " + ex.Message;
        }
        catch (Exception ex)
        {
            _statusText.Text = "Gagal membuat backup: " + ex.Message;
        }
    }

    private void DoRestore()
    {
        var dialog = new OpenFileDialog { Filter = "Backup MDM (*.tgz)|*.tgz" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var pass = _passBox.Password;
            using var data = BackupEngine.RestoreBackup(dialog.FileName, string.IsNullOrEmpty(pass) ? null : pass);
            var summary = DesktopBackup.Apply(data);
            _statusText.Text = $"Backup dipulihkan: {summary.JsonRestored} file JSON, " +
                $"{summary.DownloadsRestored} file unduhan, {summary.LoginsRestored} login, " +
                $"{summary.SecretsRestored} secret" + (summary.HadVault ? " (vault terbuka)." : " (tanpa vault).") +
                " Buka ulang tab dari backup…";
            _onRestored(summary.RestoredTabs);
        }
        catch (BackupException ex)
        {
            _statusText.Text = "Gagal memulihkan backup: " + ex.Message;
        }
        catch (Exception ex)
        {
            _statusText.Text = "Gagal memulihkan backup: " + ex.Message;
        }
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => bytes + " B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        _ => $"{bytes / 1024.0 / 1024.0:F1} MB",
    };
}
