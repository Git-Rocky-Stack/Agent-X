using System.Globalization;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the type system: text takes its size, weight and face from the named styles in
/// <c>Styles/Typography.xaml</c>, not from numbers typed onto the element.
/// <para>
/// More than a hundred and fifty text blocks carried their own size or weight, so the same kind
/// of label was 10, 11, 12 or 13 pixels depending on the page. And a page could name any face:
/// the app now has two, both part of Windows, and a third is a mistake rather than a choice.
/// </para>
/// </summary>
public sealed class TypographyComesFromStylesTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>Every size DESIGN.md allows, on the metal and on the displays.</summary>
    private static readonly HashSet<double> Scale = [10, 11, 12, 13, 14, 15, 18, 20, 22, 24];

    /// <summary>The two faces, by token and by the names a control's own defaults have to spell out.</summary>
    private static readonly HashSet<string> Faces =
        ["{StaticResource FontPrimary}", "{StaticResource FontMono}", "Segoe UI", "Consolas"];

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
    public void Text_IsSetInOneOfTheTwoFaces()
    {
        var offenders = Scan(element =>
            IsAnotherFace(element.Attribute("FontFamily")?.Value) ||
            (element.Name.LocalName == "Style" && IsAnotherFace(SetterValue(element, "FontFamily"))));

        offenders.Should().BeEmpty(
            "DESIGN.md has one face for metal and one for displays. Offenders:\n  " + string.Join("\n  ", offenders));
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

    private static bool IsAnotherFace(string? family) =>
        family is not null && !family.StartsWith("{TemplateBinding", StringComparison.Ordinal) && !Faces.Contains(family);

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
