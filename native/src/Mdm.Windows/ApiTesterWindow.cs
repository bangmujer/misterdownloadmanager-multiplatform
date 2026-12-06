using System.IO;
using System.Windows;
using System.Windows.Controls;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// API Tester (port iOS ApiTesterView, Batch C): daftar request tersimpan
/// + editor (method, URL, query, header, auth, body, cookie) + kirim +
/// respons. Password/token/kunci API disimpan di SecretStore, tidak
/// pernah ditulis ke mdm-api-requests.json (lihat ApiTesterStore).
/// </summary>
public sealed class ApiTesterWindow : Window
{
    private readonly ApiTesterStore _store = new();
    private readonly ListBox _list = new() { Width = 260, Margin = new Thickness(0, 0, 12, 0) };
    private ApiRequest? _current;

    private readonly TextBox _nameBox = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly ComboBox _methodBox = new() { Margin = new Thickness(0, 4, 0, 0), Width = 120 };
    private readonly TextBox _urlBox = new() { Margin = new Thickness(0, 4, 0, 0), FontFamily = new System.Windows.Media.FontFamily("Consolas") };
    private readonly StackPanel _queryRows = new();
    private readonly StackPanel _headerRows = new();
    private readonly ComboBox _authBox = new() { Margin = new Thickness(0, 4, 0, 0), Width = 140 };
    private readonly StackPanel _authFields = new();
    private readonly TextBox _authUser = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly PasswordBox _authPass = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly PasswordBox _authToken = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox _authHeaderName = new() { Margin = new Thickness(0, 4, 0, 0), Text = "X-API-Key" };
    private readonly PasswordBox _authKey = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly ComboBox _bodyKindBox = new() { Margin = new Thickness(0, 4, 0, 0), Width = 140 };
    private readonly TextBox _bodyBox = new()
    {
        Margin = new Thickness(0, 4, 0, 0), AcceptsReturn = true, Height = 100,
        FontFamily = new System.Windows.Media.FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    private readonly CheckBox _cookiesCheck = new() { Content = "Pakai cookie (sesi bersama)", Margin = new Thickness(0, 8, 0, 0), IsChecked = true };
    private readonly TextBlock _statusText = new() { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _respBox = new()
    {
        Margin = new Thickness(0, 4, 0, 0), IsReadOnly = true, AcceptsReturn = true, Height = 180,
        FontFamily = new System.Windows.Media.FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    public ApiTesterWindow()
    {
        Title = "API Tester";
        Width = 900;
        Height = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        foreach (var m in Enum.GetNames<ApiMethod>()) _methodBox.Items.Add(m);
        foreach (var k in new[] { "None", "Basic", "Bearer", "API Key" }) _authBox.Items.Add(k);
        foreach (var k in new[] { "JSON", "Text", "Form" }) _bodyKindBox.Items.Add(k);
        _methodBox.SelectedIndex = 0;
        _authBox.SelectedIndex = 0;
        _bodyKindBox.SelectedIndex = 0;
        _authBox.SelectionChanged += (_, _) => RefreshAuthFields();
        _list.SelectionChanged += (_, _) => LoadSelected();

        var left = new StackPanel();
        left.Children.Add(new TextBlock { Text = "Request tersimpan", FontWeight = FontWeights.Bold });
        left.Children.Add(_list);
        var newBtn = new Button { Content = "＋ Baru", Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        newBtn.Click += (_, _) =>
        {
            var req = ApiRequest.Fresh(_store.NextNumber());
            _store.Upsert(req);
            RefreshList();
            _list.SelectedItem = _list.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((ApiRequest)i.Tag).Id == req.Id);
        };
        left.Children.Add(newBtn);
        var delBtn = new Button { Content = "Hapus", Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        delBtn.Click += (_, _) =>
        {
            if (_current == null) return;
            _store.Remove(_current.Id);
            _current = null;
            RefreshList();
        };
        left.Children.Add(delBtn);

        var right = new StackPanel();
        right.Children.Add(new TextBlock { Text = "Nama", FontWeight = FontWeights.Bold });
        right.Children.Add(_nameBox);
        right.Children.Add(new TextBlock { Text = "Method + URL", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0) });
        var methodRow = new StackPanel { Orientation = Orientation.Horizontal };
        methodRow.Children.Add(_methodBox);
        methodRow.Children.Add(new TextBlock { Text = "  " });
        _urlBox.Width = 480;
        methodRow.Children.Add(_urlBox);
        right.Children.Add(methodRow);
        right.Children.Add(new TextBlock { Text = "Query (key = value, satu per baris)", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0) });
        right.Children.Add(_queryRows);
        right.Children.Add(new TextBlock { Text = "Header (key: value, satu per baris)", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0) });
        right.Children.Add(_headerRows);
        right.Children.Add(new TextBlock { Text = "Auth", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0) });
        right.Children.Add(_authBox);
        right.Children.Add(_authFields);
        right.Children.Add(new TextBlock { Text = "Body", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0) });
        right.Children.Add(_bodyKindBox);
        right.Children.Add(_bodyBox);
        right.Children.Add(_cookiesCheck);
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var saveBtn = new Button { Content = "Simpan", Padding = new Thickness(16, 4, 16, 4) };
        saveBtn.Click += (_, _) => { SaveCurrent(); RefreshList(); _statusText.Text = "Tersimpan."; };
        var sendBtn = new Button { Content = "Kirim", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        sendBtn.Click += async (_, _) => await SendCurrentAsync();
        btnRow.Children.Add(saveBtn);
        btnRow.Children.Add(sendBtn);
        right.Children.Add(btnRow);
        right.Children.Add(_statusText);
        right.Children.Add(new TextBlock { Text = "Respons", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0) });
        right.Children.Add(_respBox);

        var grid = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(272) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        Content = new ScrollViewer { Content = grid };
        RefreshList();
        RefreshAuthFields();
    }

    private void RefreshList()
    {
        var selectedId = _current?.Id;
        _list.Items.Clear();
        foreach (var r in _store.Load())
        {
            var item = new ListBoxItem
            {
                Tag = r,
                Content = $"{r.Method.ToString().ToUpperInvariant()} {r.Name}" +
                    (r.LastResponse is { } lr ? $"  —  {lr.StatusText}" : ""),
            };
            _list.Items.Add(item);
            if (r.Id == selectedId) _list.SelectedItem = item;
        }
    }

    private void LoadSelected()
    {
        if (_list.SelectedItem is not ListBoxItem { Tag: ApiRequest r }) return;
        _current = r;
        _nameBox.Text = r.Name;
        _methodBox.SelectedItem = r.Method.ToString();
        _urlBox.Text = r.Url;
        RebuildPairs(_queryRows, r.Query, "=");
        RebuildPairs(_headerRows, r.Headers, ":");
        _authBox.SelectedIndex = (int)r.Auth.Kind;
        _authUser.Text = r.Auth.Username;
        _authPass.Password = r.Auth.Password;
        _authToken.Password = r.Auth.Token;
        _authHeaderName.Text = r.Auth.HeaderName;
        _authKey.Password = r.Auth.Key;
        _bodyKindBox.SelectedIndex = (int)r.BodyKind;
        _bodyBox.Text = r.Body;
        _cookiesCheck.IsChecked = r.CookiesEnabled;
        _statusText.Text = r.LastResponse is { } lr
            ? $"Terakhir: {lr.StatusText} • {lr.DurationMs} ms • {AiToolFiles.FormatBytes(lr.Size)}"
            : "Belum pernah dikirim.";
        _respBox.Text = r.LastResponse?.Body ?? "";
        RefreshAuthFields();
    }

    private void RefreshAuthFields()
    {
        _authFields.Children.Clear();
        var kind = (ApiAuthKind)_authBox.SelectedIndex;
        if (kind == ApiAuthKind.Basic)
        {
            _authFields.Children.Add(new TextBlock { Text = "Username", Margin = new Thickness(0, 4, 0, 0) });
            _authFields.Children.Add(_authUser);
            _authFields.Children.Add(new TextBlock { Text = "Password (disimpan terenkripsi)", Margin = new Thickness(0, 4, 0, 0) });
            _authFields.Children.Add(_authPass);
        }
        else if (kind == ApiAuthKind.Bearer)
        {
            _authFields.Children.Add(new TextBlock { Text = "Token (disimpan terenkripsi)", Margin = new Thickness(0, 4, 0, 0) });
            _authFields.Children.Add(_authToken);
        }
        else if (kind == ApiAuthKind.ApiKey)
        {
            _authFields.Children.Add(new TextBlock { Text = "Nama header", Margin = new Thickness(0, 4, 0, 0) });
            _authFields.Children.Add(_authHeaderName);
            _authFields.Children.Add(new TextBlock { Text = "Kunci (disimpan terenkripsi)", Margin = new Thickness(0, 4, 0, 0) });
            _authFields.Children.Add(_authKey);
        }
    }

    private void RebuildPairs(StackPanel panel, List<ApiKeyValue> pairs, string sep)
    {
        panel.Children.Clear();
        var box = new TextBox
        {
            AcceptsReturn = true, Height = 64, Margin = new Thickness(0, 4, 0, 0),
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            Text = string.Join("\n", pairs.Where(p => p.Key.Length > 0).Select(p => $"{p.Key}{sep} {p.Value}")),
            Tag = pairs,
        };
        panel.Children.Add(box);
    }

    private static List<ApiKeyValue> ParsePairs(StackPanel panel, string sep)
    {
        var outList = new List<ApiKeyValue>();
        if (panel.Children.Count == 0 || panel.Children[0] is not TextBox box) return outList;
        foreach (var line in box.Text.Split('\n'))
        {
            var idx = line.IndexOf(sep, StringComparison.Ordinal);
            if (idx <= 0) continue;
            var key = line[..idx].Trim();
            var value = line[(idx + sep.Length)..].Trim();
            if (key.Length == 0) continue;
            outList.Add(new ApiKeyValue(Guid.NewGuid().ToString(), true, key, value));
        }
        return outList;
    }

    private void SaveCurrent()
    {
        if (_current == null) return;
        var r = _current;
        r.Name = _nameBox.Text.Trim();
        if (string.IsNullOrEmpty(r.Name)) r.Name = "New Request";
        r.Method = (ApiMethod)_methodBox.SelectedIndex;
        r.Url = _urlBox.Text.Trim();
        r.Query = ParsePairs(_queryRows, "=");
        r.Headers = ParsePairs(_headerRows, ":");
        r.Auth.Kind = (ApiAuthKind)_authBox.SelectedIndex;
        r.Auth.Username = _authUser.Text;
        r.Auth.Password = _authPass.Password;
        r.Auth.Token = _authToken.Password;
        r.Auth.HeaderName = _authHeaderName.Text.Trim();
        if (string.IsNullOrEmpty(r.Auth.HeaderName)) r.Auth.HeaderName = "X-API-Key";
        r.Auth.Key = _authKey.Password;
        r.BodyKind = (ApiBodyKind)_bodyKindBox.SelectedIndex;
        r.Body = _bodyBox.Text;
        r.CookiesEnabled = _cookiesCheck.IsChecked == true;
        _store.Upsert(r);
    }

    private async Task SendCurrentAsync()
    {
        if (_current == null)
        {
            _statusText.Text = "Buat request dulu (＋ Baru).";
            return;
        }
        SaveCurrent();
        var req = _current;
        _statusText.Text = "Mengirim…";
        _respBox.Text = "";
        var resp = await Task.Run(() => ApiTesterSender.SendAsync(req, _store));
        _statusText.Text = $"Respons: {resp.StatusText} • {resp.DurationMs} ms • {AiToolFiles.FormatBytes(resp.Size)}";
        var headers = resp.Headers.Count > 0
            ? string.Join("\n", resp.Headers.Select(h => $"{h.Key}: {h.Value}")) + "\n\n"
            : "";
        _respBox.Text = headers + resp.BodyText;
        if (resp.Error != null) _respBox.Text = "Error: " + resp.Error;
        RefreshList();
    }
}
