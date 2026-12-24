using System.Net;
using System.Text;
using AgentX.Core.Helpers;
using Serilog;

namespace AgentX.Core.Services.OAuth;

/// <summary>
/// Waits on this computer for the browser to come back from a provider's sign-in page.
/// </summary>
internal sealed class OAuthCallbackListener : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Uri _redirectUri;
    private readonly ILogger _log;

    public OAuthCallbackListener(Uri redirectUri, ILogger log)
    {
        _redirectUri = redirectUri;
        _log = log;
        _listener.Prefixes.Add(redirectUri.GetLeftPart(UriPartial.Authority) + "/");
    }

    /// <exception cref="HttpListenerException">The port is in use.</exception>
    public void Start() => _listener.Start();

    /// <summary>
    /// Returns the code or the error the provider sent for the sign-in with this
    /// <paramref name="state"/>. Browsers ask for other things here too, such as a site icon or a
    /// tab left over from an earlier attempt; those are answered, and the wait goes on.
    /// </summary>
    public async Task<(string? Code, string? Error)> WaitForRedirectAsync(string state, CancellationToken cancellationToken)
    {
        while (true)
        {
            var context = await _listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            var query = context.Request.QueryString;

            if (!string.Equals(context.Request.Url?.AbsolutePath, _redirectUri.AbsolutePath, StringComparison.OrdinalIgnoreCase))
            {
                await RespondAsync(context.Response, HttpStatusCode.NotFound, page: string.Empty).ConfigureAwait(false);
                continue;
            }

            // Only a redirect that carries the state sent with this request may end it (RFC 6749, section 10.12)
            if (!string.Equals(query["state"], state, StringComparison.Ordinal))
            {
                _log.Warning("OAuth redirect with another state than the one asked for; still waiting");
                await RespondAsync(context.Response, HttpStatusCode.BadRequest, Page(
                    LocalizedWords.Current.GetString("OAuth_NotSignedInTitle", "Not signed in"),
                    LocalizedWords.Current.GetString("OAuth_OldTabBody", "This page belongs to an earlier sign-in. Go on in the newest tab, or start again in Agent-X.")))
                    .ConfigureAwait(false);
                continue;
            }

            var error = query["error"];
            await RespondAsync(context.Response, HttpStatusCode.OK, string.IsNullOrEmpty(error)
                ? Page(
                    LocalizedWords.Current.GetString("OAuth_SignedInTitle", "Signed in"),
                    LocalizedWords.Current.GetString("OAuth_SignedInBody", "You can close this tab and go back to Agent-X."))
                : Page(
                    LocalizedWords.Current.GetString("OAuth_NotSignedInTitle", "Not signed in"),
                    LocalizedWords.Current.GetString("OAuth_RefusedBody", "The provider answered: {0}. Go back to Agent-X to try again.", error)))
                .ConfigureAwait(false);

            return (query["code"], error);
        }
    }

    public void Dispose() => _listener.Close();

    private static string Page(string title, string body) =>
        "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Agent-X</title></head><body>" +
        $"<h1>{WebUtility.HtmlEncode(title)}</h1><p>{WebUtility.HtmlEncode(body)}</p></body></html>";

    /// <summary>The page is a courtesy: a browser that has gone away does not undo the sign-in.</summary>
    private async Task RespondAsync(HttpListenerResponse response, HttpStatusCode status, string page)
    {
        try
        {
            response.StatusCode = (int)status;
            response.ContentType = "text/html; charset=utf-8";
            await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(page)).ConfigureAwait(false);
            response.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException)
        {
            _log.Debug(ex, "The browser did not take the answer to its OAuth redirect");
        }
    }
}
