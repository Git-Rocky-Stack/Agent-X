using AgentX.Core.Observability;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace AgentX.Tests.Observability;

public class UserTextLogEnricherTests
{
    private sealed class Lines : ILogEventSink
    {
        public List<string> Written { get; } = [];

        public void Emit(LogEvent logEvent) => Written.Add(logEvent.RenderMessage());
    }

    [Fact]
    public void WhatTheUserSearchedFor_IsLoggedAsItsLength()
    {
        var lines = new Lines();
        using var log = new LoggerConfiguration()
            .Enrich.With<UserTextLogEnricher>()
            .WriteTo.Sink(lines)
            .CreateLogger();

        log.Information("Search for '{Query}' returned {Count} conversations", "divorce lawyer", 3);
        log.Information("Parsed {FileName}", "plan.pdf");
        log.Information("Comparing with {FocusQuery}", (string?)null);

        lines.Written.Should().Equal(
            "Search for '\"[14 characters]\"' returned 3 conversations",
            "Parsed \"plan.pdf\"",
            "Comparing with null");
    }

    [Fact]
    public void TheAppsLogger_LeavesTheUsersWordsOut()
    {
        File.ReadAllText(Path.Combine(RepositoryFiles.Source, "AgentX.App", "App.xaml.cs")).Should().Contain(".Enrich.With<UserTextLogEnricher>()");
    }
}
