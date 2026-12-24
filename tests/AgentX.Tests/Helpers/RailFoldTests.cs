using AgentX.App.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

/// <summary>When the navigation rail stands beside the page and when it gives its room away.</summary>
public sealed class RailFoldTests
{
    private const double Wide = RailFold.FoldsBelow;
    private const double Narrow = RailFold.FoldsBelow - 1;

    private readonly RailFold _rail = new();

    [Fact]
    public void Rail_StandsWhereThePageKeepsTheRoomOfTheSmallestWindow()
    {
        _rail.Resize(Wide);
        _rail.IsShown.Should().BeTrue();

        _rail.Resize(Narrow);
        _rail.IsShown.Should().BeFalse();
    }

    [Fact]
    public void MenuKey_InAWideWindow_HidesTheRailUntilItIsPressedAgain()
    {
        _rail.Resize(Wide);

        _rail.Toggle();
        _rail.PageOpened();
        _rail.IsShown.Should().BeFalse("opening a page does not undo the choice");

        _rail.Toggle();
        _rail.IsShown.Should().BeTrue();
    }

    [Fact]
    public void MenuKey_InANarrowWindow_OpensTheRailForOneChoice()
    {
        _rail.Resize(Narrow);

        _rail.Toggle();
        _rail.IsShown.Should().BeTrue();

        _rail.PageOpened();
        _rail.IsShown.Should().BeFalse();
    }

    [Fact]
    public void WhatTheMenuKeyDidInANarrowWindow_DoesNotOutliveIt()
    {
        _rail.Resize(Narrow);
        _rail.Toggle();

        _rail.Resize(Wide);
        _rail.IsShown.Should().BeTrue();

        _rail.Resize(Narrow);
        _rail.IsShown.Should().BeFalse();
    }

    [Fact]
    public void ARailHiddenInAWideWindow_IsStillHiddenAfterTheWindowWasNarrow()
    {
        _rail.Resize(Wide);
        _rail.Toggle();

        _rail.Resize(Narrow);
        _rail.Resize(Wide);

        _rail.IsShown.Should().BeFalse();
    }

    [Fact]
    public void RailWidth_IsTheOneTheShellGivesIt()
    {
        var shell = File.ReadAllText(Path.Combine(RepositoryFiles.Source, "AgentX.App", "MainWindow.xaml"));

        shell.Should().Contain($"OpenPaneLength=\"{RailFold.RailWidth}\"");
    }
}
