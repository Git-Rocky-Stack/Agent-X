using System.Globalization;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the type system: text takes its size, weight and face from the named styles in
/// <c>Styles/Typography.xaml</c>, not from numbers typed onto the element.
/// <para>
/// Two defects led here. More than a hundred and fifty text blocks carried their own size or
/// weight, so the same kind of label was 10, 11, 12 or 13 pixels depending on the page. And
/// the font files are single-weight: asking the Regular file for SemiBold makes the renderer
/// smear it into a fake bold, so a heavy weight is only right next to a face that has one.
/// </para>
/// </summary>
public sealed class TypographyComesFromStylesTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>Every size DESIGN.md allows, including the 13px stream wells.</summary>
    private static readonly HashSet<double> Scale = [10, 11, 12, 13, 14, 16, 20, 24, 28, 32, 40];

    private static readonly string[] HeavyWeights = ["SemiBold", "Bold", "ExtraBold", "Black"];

    [Fact]
    public void TextBlocks_DoNotOverridePartOfAStyle()
    {
        var offenders = Scan(element =>
            element.Name.LocalName == "TextBlock" &&
            (element.Attribute("FontSize") is not null || element.Attribute("FontWeight") is not null) &&
            !OwnsItsWholeSpecification(element));

        offenders.Should().BeEmpty(
            "a text block either takes a named style or, for a drawn mark, states face, size and weight " +
            "together. Offenders:\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void HeavyWeights_AreSetTogetherWithAFaceThatHasThem()
    {
        var offenders = Scan(element => element.Name.LocalName == "Style"
            ? HeavyWeights.Contains(SetterValue(element, "FontWeight")) &&
              !IsHeavyFace(SetterValue(element, "FontFamily"))
            : HeavyWeights.Contains(element.Attribute("FontWeight")?.Value) &&
              !IsHeavyFace(element.Attribute("FontFamily")?.Value));

        offenders.Should().BeEmpty(
            "the font files are single-weight, so a heavy weight on the Regular file is a synthetic bold. " +
            "Offenders:\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void FontSizes_ComeFromTheScale()
    {
        var offenders = Scan(element =>
            OffScale(element.Attribute("FontSize")?.Value) ||
            (element.Name.LocalName == "Style" && OffScale(SetterValue(element, "FontSize"))));

        offenders.Should().BeEmpty(
            "DESIGN.md fixes the type scale. Offenders:\n  " + string.Join("\n  ", offenders));
    }

    private static bool OwnsItsWholeSpecification(XElement element) =>
        element.Attribute("FontFamily") is not null &&
        element.Attribute("FontSize") is not null &&
        element.Attribute("FontWeight") is not null &&
        element.Attribute("Style") is null;

    /// <summary>Archivo ships only in heavy cuts, so every FontDisplay key counts.</summary>
    private static bool IsHeavyFace(string? family) =>
        family is not null && (family.Contains("Bold") || family.Contains("FontDisplay"));

    private static bool OffScale(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) && !Scale.Contains(size);

    private static string? SetterValue(XElement style, string property) => style.Elements()
        .FirstOrDefault(setter => setter.Name.LocalName == "Setter" && setter.Attribute("Property")?.Value == property)
        ?.Attribute("Value")?.Value;

    private static List<string> Scan(Func<XElement, bool> isOffender)
    {
        var root = Path.Combine(ResolveSourceRoot(), "AgentX.App");
        var files = Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();

        files.Should().HaveCountGreaterThan(30, "the scan must find the app's markup, otherwise this guard passes forever");

        return files
            .SelectMany(file => XDocument.Load(file, LoadOptions.SetLineInfo)
                .Descendants()
                // The tray icon is drawn from text by GeneratedIconSource; it is a bitmap, not type.
                .Where(element => element.Name.LocalName != "GeneratedIconSource" && isOffender(element))
                .Select(element =>
                    $"{Path.GetRelativePath(root, file)}:{((System.Xml.IXmlLineInfo)element).LineNumber} " +
                    $"<{element.Name.LocalName}> {element.Attribute(X + "Key")?.Value ?? element.Attribute("Text")?.Value}"))
            .ToList();
    }

    private static string ResolveSourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src");
            if (Directory.Exists(Path.Combine(candidate, "AgentX.App")))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the src directory from " + AppContext.BaseDirectory);
    }
}
