using System.Net;
using System.Xml;
using AgentX.Core.Documents;
using AgentX.Core.Services.Web;
using AgentX.Core.Services.Web.Models;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services.Web;

public sealed class WebImportProblemTests
{
    public static TheoryData<Exception, WebImportProblem> Exceptions => new()
    {
        { new HttpRequestException("gone", null, HttpStatusCode.Gone), WebImportProblem.NotFound },
        { new HttpRequestException("no", null, HttpStatusCode.Forbidden), WebImportProblem.AccessRefused },
        { new HttpRequestException("busy", null, HttpStatusCode.ServiceUnavailable), WebImportProblem.SiteError },
        { new HttpRequestException("no such host"), WebImportProblem.Unreachable },
        { new IOException("connection reset"), WebImportProblem.Unreachable },
        { new TaskCanceledException("client timeout"), WebImportProblem.TooSlow },
        { new TimeoutException(), WebImportProblem.TooSlow },
        { new XmlException("not xml"), WebImportProblem.UnexpectedFormat },
        { new DuplicateDocumentException(4, "page.md"), WebImportProblem.AlreadyInVault },
        { new WebImportException(WebImportProblem.TooLarge, "11 MB"), WebImportProblem.TooLarge },
        { new HttpRequestException("connect failed", new PrivateAddressException("Blocked")), WebImportProblem.PrivateAddress },
        { new InvalidOperationException("anything else"), WebImportProblem.Other },
    };

    [Theory]
    [MemberData(nameof(Exceptions))]
    public void Every_failure_is_told_apart_by_what_the_reader_can_do(Exception exception, WebImportProblem problem) =>
        WebImportException.ProblemOf(exception).Should().Be(problem);
}
