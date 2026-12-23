using System.Net;
using System.Xml;
using AgentX.Core.Documents;
using AgentX.Core.Services.Web.Models;

namespace AgentX.Core.Services.Web;

/// <summary>Something on the web could not be imported, for a reason that is known.</summary>
public sealed class WebImportException(WebImportProblem problem, string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
    public WebImportProblem Problem { get; } = problem;

    /// <summary>The kind of problem any exception of a web import stands for.</summary>
    public static WebImportProblem ProblemOf(Exception exception)
    {
        // The connection guard's refusal reaches the caller wrapped by HttpClient.
        for (var current = exception; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case WebImportException known:
                    return known.Problem;
                case PrivateAddressException:
                    return WebImportProblem.PrivateAddress;
                case DuplicateDocumentException:
                    return WebImportProblem.AlreadyInVault;
            }
        }

        return exception switch
        {
            HttpRequestException { StatusCode: { } status } => ProblemOf(status),
            HttpRequestException or IOException => WebImportProblem.Unreachable,
            TimeoutException or OperationCanceledException => WebImportProblem.TooSlow,
            XmlException => WebImportProblem.UnexpectedFormat,
            _ => WebImportProblem.Other,
        };
    }

    private static WebImportProblem ProblemOf(HttpStatusCode status) => status switch
    {
        HttpStatusCode.NotFound or HttpStatusCode.Gone => WebImportProblem.NotFound,
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.PaymentRequired => WebImportProblem.AccessRefused,
        _ => WebImportProblem.SiteError,
    };
}

/// <summary>A request was refused because it led to this computer, a private network or a metadata endpoint.</summary>
public sealed class PrivateAddressException(string message) : HttpRequestException(message);
