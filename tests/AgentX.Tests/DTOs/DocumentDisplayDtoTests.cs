using AgentX.Core.DTOs;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.DTOs;

/// <summary>
/// Covers the display projection every document list binds to.
/// </summary>
public sealed class DocumentDisplayDtoTests
{
    [Fact]
    public void FileSizeFormatted_RendersHumanReadableBytes()
    {
        // 1 MiB. The exact unit string comes from FormatHelper; what this pins is that
        // the DTO formats the byte count rather than echoing the raw number.
        var formatted = Dto(fileSizeBytes: 1024L * 1024L).FileSizeFormatted;

        formatted.Should().NotBe("1048576");
        formatted.Should().Contain("1");
        formatted.Should().MatchRegex("[A-Za-z]");
    }

    [Fact]
    public void ImportedAgo_DescribesTheImportTimeRelatively()
    {
        var ago = Dto(importedAtUtc: DateTime.UtcNow.AddHours(-3)).ImportedAgo;

        ago.Should().NotBeNullOrWhiteSpace();
        ago.Should().NotBe(DateTime.UtcNow.AddHours(-3).ToString());
    }

    [Fact]
    public void Tags_DefaultToEmptyRatherThanNull()
    {
        Dto().Tags.Should().NotBeNull().And.BeEmpty();
    }

    [Fact]
    public void CollectionName_IsOptional()
    {
        Dto().CollectionName.Should().BeNull();
    }

    [Fact]
    public void RecordEquality_ComparesByValue()
    {
        var id = Guid.NewGuid();
        var imported = new DateTime(2026, 8, 24, 9, 0, 0, DateTimeKind.Utc);

        Dto(id: id, importedAtUtc: imported).Should().Be(Dto(id: id, importedAtUtc: imported));
    }

    private static DocumentDisplayDto Dto(
        Guid? id = null,
        string fileType = ".txt",
        long fileSizeBytes = 1024,
        DateTime? importedAtUtc = null) => new()
        {
            Id = id ?? Guid.Empty,
            FileName = "report.txt",
            FilePath = @"C:\docs\report.txt",
            FileType = fileType,
            FileSizeBytes = fileSizeBytes,
            ImportedAtUtc = importedAtUtc ?? new DateTime(2026, 8, 24, 9, 0, 0, DateTimeKind.Utc),
            IndexingStatus = "indexed",
            ChunkCount = 4,
            WordCount = 900,
            PageCount = 2,
        };
}
