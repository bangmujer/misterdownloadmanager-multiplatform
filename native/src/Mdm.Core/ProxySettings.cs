namespace Mdm.Core;

/// <summary>Jenis proxy (port iOS Models.swift: HTTP | SOCKS).</summary>
public enum ProxyType { Http, Socks5 }

/// <summary>
/// Pengaturan proxy + DNS kustom (Batch C, port iOS Models.swift):
/// proxyEnabled / proxyHost / proxyPort (8080) / proxyType.
/// DNS kustom HANYA tersimpan — mesin browser (CEF/WebView) memakai
/// DNS sistem, tidak bisa di-override per aplikasi (batas jujur,
/// sama seperti catatan di UI iOS).
/// </summary>
public sealed class ProxySettings
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "";
    public int Port { get; set; } = 8080;
    public ProxyType Type { get; set; } = ProxyType.Http;
    /// <summary>DNS kustom, dipisah koma (mis. "1.1.1.1, 8.8.8.8") — hanya tersimpan.</summary>
    public string CustomDns { get; set; } = "";

    /// <summary>Nilai argumen --proxy-server CEF, atau null bila proxy mati.</summary>
    public string? ProxyServerArg => !Enabled || string.IsNullOrWhiteSpace(Host) || Port <= 0
        ? null
        : Type == ProxyType.Socks5
            ? $"socks5://{Host}:{Port}"
            : $"{Host}:{Port}";

    public ProxySettings Clone() => new()
    {
        Enabled = Enabled, Host = Host, Port = Port, Type = Type, CustomDns = CustomDns,
    };
}
