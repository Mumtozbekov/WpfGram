using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

// Pure link validation, no WPF or TDLib types: WpfGram.Tests links this file.
namespace WpfGram.Rendering;

/// <summary>Decides which links from message text may be opened.</summary>
public static class LinkPolicy
{
    private static readonly string[] AllowedSchemes = { "http", "https", "tg", "mailto", "tel" };

    /// <summary>
    /// Returns an absolute URI with an allowed scheme (http, https, tg, mailto, tel), or false.
    /// Anything else (javascript:, file:, UNC and local paths, ftp:, ...) is rejected.
    /// </summary>
    /// <param name="addHttpsIfMissing">
    /// For TDLib Url entities, whose text may be a bare domain such as "example.com/page".
    /// </param>
    public static bool TryGetSafeUri(string? raw, bool addHttpsIfMissing, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string candidate = raw.Trim();
        if (Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) && IsAllowed(parsed))
        {
            uri = parsed;
            return true;
        }

        if (addHttpsIfMissing && !candidate.Contains("://", StringComparison.Ordinal)
            && Uri.TryCreate("https://" + candidate, UriKind.Absolute, out parsed) && IsAllowed(parsed))
        {
            uri = parsed;
            return true;
        }

        return false;
    }

    public static string ForEmail(string address) => "mailto:" + address.Trim();

    /// <summary>"tel:" plus the digits (and a leading +) of a phone number as written in the text.</summary>
    public static string ForPhone(string phone)
    {
        string trimmed = phone.Trim();
        string digits = new(trimmed.Where(char.IsDigit).ToArray());
        return "tel:" + (trimmed.StartsWith('+') ? "+" : "") + digits;
    }

    private static bool IsAllowed(Uri uri) =>
        AllowedSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase)
        // http(s) without a host (e.g. "http:foo") is not a usable web link.
        && (!(uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) || !string.IsNullOrEmpty(uri.Host));
}
