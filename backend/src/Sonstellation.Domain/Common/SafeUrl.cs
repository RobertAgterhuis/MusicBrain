namespace Sonstellation.Domain.Common;

/// <summary>
/// NFR-05: the only gate through which a source URL may become a link in a response. Community-edited sources can hold any text; a link
/// is rendered only when it is an absolute http or https URL with a host and no credentials.
/// </summary>
public static class SafeUrl
{
    public static bool TryCreate(string? text, out Uri? url)
    {
        url = null;
        if (string.IsNullOrWhiteSpace(text) || !Uri.TryCreate(text.Trim(), UriKind.Absolute, out var candidate)) return false;
        var ok = (candidate.Scheme == Uri.UriSchemeHttps || candidate.Scheme == Uri.UriSchemeHttp)
                 && !string.IsNullOrEmpty(candidate.Host)
                 && string.IsNullOrEmpty(candidate.UserInfo);
        url = ok ? candidate : null;
        return ok;
    }
}
