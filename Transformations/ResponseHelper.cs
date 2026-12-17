using Microsoft.AspNetCore.Http;
using System.Text.Encodings.Web;

/// <summary>
/// Provides high-visibility extensions for <see cref="HttpResponse"/> to handle 
/// complex redirection scenarios, including client-side window management.
/// </summary>
public static class ResponseHelper
{
    /// <summary>
    /// Modern Redirect. 
    /// If a target or window features are provided, it writes a JS block to the response.
    /// Otherwise, it performs a standard 302 Redirect.
    /// </summary>
    public static async Task RedirectAsync(this HttpResponse response, string url, string? target = "_self", string? windowFeatures = null)
    {
        ValidateDestination(url);

        bool isStandardRedirect = (string.IsNullOrEmpty(target) ||
                                   target.Equals("_self", StringComparison.OrdinalIgnoreCase)) &&
                                   string.IsNullOrEmpty(windowFeatures);

        if (isStandardRedirect)
        {
            response.Redirect(url);
            return;
        }

        // High-Visibility: We are manually injecting the script because ScriptManager is gone.
        // We use JavaScriptEncoder to prevent XSS attacks via the URL or target name.
        var encodedUrl = JavaScriptEncoder.Default.Encode(url);
        var encodedTarget = JavaScriptEncoder.Default.Encode(target ?? "_blank");

        string script;
        if (!string.IsNullOrEmpty(windowFeatures))
        {
            var encodedFeatures = JavaScriptEncoder.Default.Encode(windowFeatures);
            script = $"<script>window.open(\"{encodedUrl}\", \"{encodedTarget}\", \"{encodedFeatures}\");</script>";
        }
        else
        {
            script = $"<script>window.open(\"{encodedUrl}\", \"{encodedTarget}\");</script>";
        }

        response.ContentType = "text/html";
        await response.WriteAsync(script);
    }

    private static void ValidateDestination(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        // Browsers normalize backslashes and control characters in URLs. Reject them
        // before checking the scheme, including in relative destinations.
        if (url != url.Trim() || url.Any(char.IsControl) || url.Contains('\\') || url.StartsWith("//", StringComparison.Ordinal))
            throw new ArgumentException("The redirect destination is invalid.", nameof(url));

        int colon = url.IndexOf(':');
        int pathEnd = url.IndexOfAny(new[] { '/', '?', '#' });
        if (colon >= 0 && (pathEnd < 0 || colon < pathEnd))
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var absolute)
                && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps)
                && !string.IsNullOrEmpty(absolute.Host) && absolute.IsWellFormedOriginalString())
                return;
            throw new ArgumentException("Only HTTP and HTTPS absolute destinations are allowed.", nameof(url));
        }

        // Root-relative paths are valid even on platforms that interpret them as file URIs.
        if (url[0] == '/' || url[0] == '?' || url[0] == '#') return;
        if (!Uri.TryCreate(url, UriKind.Relative, out _))
            throw new ArgumentException("The redirect destination is invalid.", nameof(url));
    }

}