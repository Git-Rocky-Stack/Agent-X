using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Annotations;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Sync;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class AnnotationsViewModelTests
{
    [Fact]
    public async Task ExportAnnotationsCommand_SendsGeneratedMarkdownToSaveHandler()
    {
        var annotations = new Mock<IAnnotationService>();
        annotations
            .Setup(service => service.ExportAnnotationsAsMarkdownAsync(It.IsAny<long?>()))
            .ReturnsAsync("# Agent-X Annotations");

        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>())
        {
            TotalCount = 3,
        };

        AnnotationMarkdownExportRequest? capturedRequest = null;
        vm.SaveMarkdownExportAsync = request =>
        {
            capturedRequest = request;
            return Task.FromResult(AnnotationMarkdownExportResult.Saved(@"C:\Exports\annotations.md"));
        };

        await vm.ExportAnnotationsCommand.ExecuteAsync(null);

        capturedRequest.Should().NotBeNull();
        capturedRequest!.Markdown.Should().Be("# Agent-X Annotations");
        capturedRequest.SuggestedFileName.Should().StartWith("agent-x-annotations-");
        capturedRequest.SuggestedFileName.Should().EndWith(".md");
        vm.Outcome.Should().Be(Outcome.Done("Annotations exported to annotations.md: 3"));
    }

    [Fact]
    public async Task ExportAnnotationsCommand_DoesNotClaimSuccessWhenSaveIsCancelled()
    {
        var annotations = new Mock<IAnnotationService>();
        annotations
            .Setup(service => service.ExportAnnotationsAsMarkdownAsync(It.IsAny<long?>()))
            .ReturnsAsync("# Agent-X Annotations");

        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>())
        {
            TotalCount = 2,
            SaveMarkdownExportAsync = _ => Task.FromResult(AnnotationMarkdownExportResult.Cancelled()),
        };

        await vm.ExportAnnotationsCommand.ExecuteAsync(null);

        vm.Outcome.Should().BeNull("the user closed the dialog and knows it");
    }

    // --- Deleting ---
    // Delete removed the annotation on the first click, where every other delete in the app
    // asks first.

    [Fact]
    public async Task DeletingANote_SaysThatSyncDeletesItElsewhereToo_OnBothPages()
    {
        var sync = new Mock<ISyncService>();
        sync.Setup(s => s.DeletionReachesOthersAsync(DeletedKinds.Annotation, new long[] { 7 })).ReturnsAsync(true);
        var messages = new List<string>();
        Task<bool> Decline(ConfirmationRequest request)
        {
            messages.Add(request.Message);
            return Task.FromResult(false);
        }

        await new AnnotationsViewModel(Mock.Of<IAnnotationService>(), ReswLocalization.For(), sync.Object)
        {
            ConfirmDestructiveActionAsync = Decline,
        }.DeleteAnnotationCommand.ExecuteAsync(7L);
        await new DocumentNotesViewModel(Mock.Of<IAnnotationService>(), ReswLocalization.For(), sync.Object)
        {
            ConfirmDestructiveActionAsync = Decline,
        }.DeleteAnnotationCommand.ExecuteAsync(7L);

        messages.Should().HaveCount(2).And.OnlyContain(message =>
            message.EndsWith("\n\n" + ReswLocalization.For().GetString("Sync_DeletionNote")));
    }

    [Fact]
    public async Task DeleteAnnotationCommand_AsksFirstNamingTheDocument_AndDeletesOnYes()
    {
        var annotations = new Mock<IAnnotationService>();
        annotations.Setup(service => service.GetColorDistributionAsync()).ReturnsAsync(new Dictionary<string, int>());
        ConfirmationRequest? asked = null;
        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>())
        {
            ConfirmDestructiveActionAsync = request =>
            {
                asked = request;
                return Task.FromResult(true);
            },
        };
        vm.Annotations.Add(new AnnotationDisplayItem { Id = 7, DocumentName = "Q3 plan.md" });

        await vm.DeleteAnnotationCommand.ExecuteAsync(7L);

        asked.Should().Be(new ConfirmationRequest(
            "Delete annotation?",
            "The highlight and note on \"Q3 plan.md\" will be deleted. The document itself is not changed. This cannot be undone.",
            "Delete",
            "Cancel"));
        annotations.Verify(service => service.DeleteAnnotationAsync(7), Times.Once);
        vm.Annotations.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteAnnotationCommand_WhenTheUserSaysNo_KeepsTheAnnotation()
    {
        var annotations = new Mock<IAnnotationService>();
        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>())
        {
            ConfirmDestructiveActionAsync = _ => Task.FromResult(false),
        };
        vm.Annotations.Add(new AnnotationDisplayItem { Id = 7, DocumentName = "Q3 plan.md" });

        await vm.DeleteAnnotationCommand.ExecuteAsync(7L);

        annotations.Verify(service => service.DeleteAnnotationAsync(It.IsAny<long>()), Times.Never);
        vm.Annotations.Should().ContainSingle();
        vm.Outcome.Should().BeNull();
    }

    [Fact]
    public async Task DeleteAnnotationCommand_WithoutAnAnswer_DeletesNothing()
    {
        // No dialog attached, or one that cannot open, is not a yes.
        var annotations = new Mock<IAnnotationService>();
        var unattached = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>());
        var failing = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>())
        {
            ConfirmDestructiveActionAsync = _ => throw new InvalidOperationException("No XamlRoot"),
        };

        await unattached.DeleteAnnotationCommand.ExecuteAsync(7L);
        await failing.DeleteAnnotationCommand.ExecuteAsync(7L);

        annotations.Verify(service => service.DeleteAnnotationAsync(It.IsAny<long>()), Times.Never);
    }

    [Fact]
    public async Task DeleteAnnotationCommand_AsksInTheUsersLanguage()
    {
        ConfirmationRequest? asked = null;
        var vm = new AnnotationsViewModel(Mock.Of<IAnnotationService>(), ReswLocalization.For("de"), Mock.Of<ISyncService>())
        {
            ConfirmDestructiveActionAsync = request =>
            {
                asked = request;
                return Task.FromResult(false);
            },
        };
        vm.Annotations.Add(new AnnotationDisplayItem { Id = 7, DocumentName = "Q3-Plan.md" });

        await vm.DeleteAnnotationCommand.ExecuteAsync(7L);

        asked!.Title.Should().Be("Annotation löschen?");
        asked.Message.Should().StartWith("Die Hervorhebung und die Notiz zu „Q3-Plan.md“ werden gelöscht.");
        asked.ConfirmText.Should().Be("Löschen");
        asked.CancelText.Should().Be("Abbrechen");
    }

    // -- Editing --------------------------------------------------------------
    // The colour picker for editing must not offer the "All" filter sentinel as a colour.

    [Fact]
    public void EditColorOptions_OfferRealColoursOnly()
    {
        var vm = new AnnotationsViewModel(Mock.Of<IAnnotationService>(), ReswLocalization.For(), Mock.Of<ISyncService>());

        vm.EditColorOptions.Select(option => option.Value).Should().Equal("yellow", "green", "blue", "red", "purple");
        vm.EditColorOptions.Select(option => option.Value).Should().NotContain("All");
    }

    // --- Colour names ---
    // The pickers and the distribution showed the stored English colour words in every
    // language. The stored words stay: existing rows and the Markdown export use them.

    [Fact]
    public void ColorOptions_AreNamedInTheUsersLanguage_AndKeepTheStoredValues()
    {
        var english = new AnnotationsViewModel(Mock.Of<IAnnotationService>(), ReswLocalization.For(), Mock.Of<ISyncService>());
        var german = new AnnotationsViewModel(Mock.Of<IAnnotationService>(), ReswLocalization.For("de"), Mock.Of<ISyncService>());

        english.ColorOptions.Select(option => option.Label)
            .Should().Equal("All", "Yellow", "Green", "Blue", "Red", "Purple");
        german.ColorOptions.Select(option => option.Label)
            .Should().Equal("Alle", "Gelb", "Grün", "Blau", "Rot", "Lila");
        german.ColorOptions.Select(option => option.Value)
            .Should().Equal("All", "yellow", "green", "blue", "red", "purple");
        german.EditColorOptions.Select(option => option.Label)
            .Should().Equal("Gelb", "Grün", "Blau", "Rot", "Lila");
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("ja")]
    [InlineData("zh-CN")]
    public void Every_language_names_each_colour_and_no_two_alike(string locale)
    {
        var vm = new AnnotationsViewModel(Mock.Of<IAnnotationService>(), ReswLocalization.For(locale), Mock.Of<ISyncService>());

        var labels = vm.ColorOptions.Select(option => option.Label).ToList();

        labels.Should().OnlyContain(label => !string.IsNullOrWhiteSpace(label) && !label.StartsWith("Annot_", StringComparison.Ordinal));
        labels.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task FilterByColorCommand_FiltersByTheStoredValueBehindTheName()
    {
        var annotations = new Mock<IAnnotationService>();
        annotations.Setup(service => service.GetAnnotationsByColorAsync(It.IsAny<string>()))
            .ReturnsAsync(Array.Empty<AnnotationEntity>());
        annotations.Setup(service => service.GetAllAnnotationsAsync(0, int.MaxValue))
            .ReturnsAsync(Array.Empty<AnnotationEntity>());
        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For("de"), Mock.Of<ISyncService>());

        await vm.FilterByColorCommand.ExecuteAsync(vm.ColorOptions.Single(o => o.Label == "Grün").Value);
        vm.SelectedColorFilter.Should().Be("green");
        annotations.Verify(service => service.GetAnnotationsByColorAsync("green"), Times.Once);

        await vm.FilterByColorCommand.ExecuteAsync(vm.ColorOptions.Single(o => o.Label == "Alle").Value);
        vm.SelectedColorFilter.Should().Be("All");
        annotations.Verify(service => service.GetAllAnnotationsAsync(0, int.MaxValue), Times.Once);
    }

    [Fact]
    public async Task ColorOptions_SayHowManyAnnotationsEachColorHas()
    {
        var annotations = new Mock<IAnnotationService>();
        annotations.Setup(service => service.GetAllAnnotationsAsync(0, int.MaxValue))
            .ReturnsAsync(Array.Empty<AnnotationEntity>());
        annotations.Setup(service => service.GetColorDistributionAsync())
            .ReturnsAsync(new Dictionary<string, int> { ["yellow"] = 3, ["purple"] = 1 });
        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For("ja"), Mock.Of<ISyncService>());

        await vm.InitializeAsync();

        vm.ColorOptions.Select(option => (option.Value, option.Count)).Should().Equal(
            ("All", 4), ("yellow", 3), ("green", 0), ("blue", 0), ("red", 0), ("purple", 1));
        vm.ColorOptions[1].SpokenName.Should().Be("黄色: 3");
    }

    [Fact]
    public async Task EditAnnotationCommand_OffersTheAnnotationAndStoresWhatComesBack()
    {
        var annotations = AnnotationsWith([]);
        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>());
        var item = new AnnotationDisplayItem { Id = 7, NoteText = "Check this against Q3", Color = "blue" };
        AnnotationEdit? offered = null;
        vm.AskForEditAsync = (edit, _) =>
        {
            offered = edit;
            return Task.FromResult<AnnotationEdit?>(new AnnotationEdit("Checked", "purple"));
        };

        await vm.EditAnnotationCommand.ExecuteAsync(item);

        offered.Should().Be(new AnnotationEdit("Check this against Q3", "blue"));
        annotations.Verify(service => service.UpdateAnnotationAsync(7, "Checked", "purple"), Times.Once);
        (item.NoteText, item.Color).Should().Be(("Checked", "purple"));
    }

    [Fact]
    public async Task EditAnnotationCommand_WhenTheUserCancels_StoresNothing()
    {
        var annotations = AnnotationsWith([]);
        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>())
        {
            AskForEditAsync = (_, _) => Task.FromResult<AnnotationEdit?>(null)
        };

        await vm.EditAnnotationCommand.ExecuteAsync(new AnnotationDisplayItem { Id = 7, NoteText = "note", Color = "red" });

        annotations.Verify(
            service => service.UpdateAnnotationAsync(It.IsAny<long>(), It.IsAny<string?>(), It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task ANoteThatCouldNotBeSaved_IsOfferedAgainWithTheReason()
    {
        var annotations = AnnotationsWith([]);
        annotations.SetupSequence(service => service.UpdateAnnotationAsync(7, "A long note", "red"))
            .ThrowsAsync(new InvalidOperationException("locked"))
            .ReturnsAsync(new AnnotationEntity());
        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>());
        var asked = new List<(string Note, string? Problem)>();
        vm.AskForEditAsync = (edit, problem) =>
        {
            asked.Add((edit.NoteText, problem));
            return Task.FromResult<AnnotationEdit?>(edit with { NoteText = "A long note" });
        };
        var item = new AnnotationDisplayItem { Id = 7, NoteText = "note", Color = "red" };

        await vm.EditAnnotationCommand.ExecuteAsync(item);

        asked.Should().Equal(
            ("note", null),
            ("A long note", "The annotation was not saved. Try again; the log has the reason."));
        item.NoteText.Should().Be("A long note");
    }

    // -- What the list says when it is empty -----------------------------------

    [Fact]
    public async Task ASearch_StaysWithinTheChosenColour()
    {
        var annotations = AnnotationsWith(
            [new AnnotationEntity { Id = 1, Color = "green" }, new AnnotationEntity { Id = 2, Color = "blue" }]);
        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>())
        {
            SearchQuery = "weld",
            SelectedColorFilter = "blue"
        };

        await vm.SearchCommand.ExecuteAsync(null);

        vm.Annotations.Should().ContainSingle().Which.Id.Should().Be(2);
    }

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(5, false, true)]
    public async Task NothingFound_IsNotTheSameAsNothingAnnotated(int stored, bool isEmpty, bool hasNoMatch)
    {
        var annotations = AnnotationsWith([]);
        annotations.Setup(service => service.GetAnnotationCountAsync(null)).ReturnsAsync(stored);
        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>()) { SearchQuery = "weld" };

        await vm.SearchCommand.ExecuteAsync(null);

        (vm.IsEmpty, vm.HasNoMatch).Should().Be((isEmpty, hasNoMatch));
    }

    [Fact]
    public async Task AListThatCannotBeRead_SaysSoInsteadOfLookingEmpty()
    {
        var annotations = AnnotationsWith([]);
        annotations.Setup(service => service.GetAllAnnotationsAsync(0, int.MaxValue)).ThrowsAsync(new InvalidOperationException("locked"));
        var vm = new AnnotationsViewModel(annotations.Object, ReswLocalization.For(), Mock.Of<ISyncService>());

        await vm.InitializeAsync();

        vm.Outcome!.IsFailure.Should().BeTrue();
        vm.Outcome.Text.Should().StartWith("The annotations could not be loaded.");
        vm.IsEmpty.Should().BeFalse();
    }

    private static Mock<IAnnotationService> AnnotationsWith(IReadOnlyList<AnnotationEntity> found)
    {
        var annotations = new Mock<IAnnotationService>();
        annotations.Setup(service => service.SearchAnnotationsAsync(It.IsAny<string>())).ReturnsAsync(found);
        annotations.Setup(service => service.GetAllAnnotationsAsync(0, int.MaxValue)).ReturnsAsync(found);
        annotations.Setup(service => service.GetColorDistributionAsync()).ReturnsAsync(new Dictionary<string, int>());
        return annotations;
    }
}
