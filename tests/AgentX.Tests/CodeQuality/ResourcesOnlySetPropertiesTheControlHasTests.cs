using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards against a resource that sets a property its control does not have.
/// <para>
/// Every resource named <c>Uid.Property</c> is applied to the element that carries that
/// <c>x:Uid</c>. When the element has no such property the build still succeeds, and the page
/// throws a XamlParseException the moment it is opened. It happens when a control is replaced
/// and the old text stays in the resource files: a TextBlock's <c>.Text</c> left behind for the
/// readout that took its place stopped the sync page from opening at all.
/// </para>
/// </summary>
public sealed class ResourcesOnlySetPropertiesTheControlHasTests
{
    /// <summary>The properties a resource sets, and the controls that have them.</summary>
    private static readonly Dictionary<string, string[]> Owners = new(StringComparer.Ordinal)
    {
        ["Text"] =
        [
            "TextBlock", "Run", "TextBox", "MenuFlyoutItem", "MenuFlyoutSubItem", "ToggleMenuFlyoutItem",
            "EngravedLabel", "GlowText", "StatusLamp",
        ],
        ["Label"] = ["Readout", "AppBarButton", "AppBarToggleButton"],
        ["Code"] = ["LampTile"],
        ["PlaceholderText"] =
        [
            "TextBox", "PasswordBox", "ComboBox", "NumberBox", "AutoSuggestBox", "CalendarDatePicker",
        ],
        ["Header"] =
        [
            "TextBox", "PasswordBox", "ComboBox", "NumberBox", "AutoSuggestBox", "CalendarDatePicker",
            "ToggleSwitch", "Slider", "RadioButtons", "Expander", "TabViewItem", "PivotItem",
        ],
        ["Content"] =
        [
            "Button", "ToggleButton", "RepeatButton", "HyperlinkButton", "DropDownButton", "SplitButton",
            "RadioButton", "CheckBox", "ComboBoxItem", "ListViewItem", "NavigationViewItem",
            "NavigationViewItemHeader", "ToolTip", "CopyButton",
        ],
        ["OnContent"] = ["ToggleSwitch"],
        ["OffContent"] = ["ToggleSwitch"],
        ["Message"] = ["InfoBar"],
        ["Title"] = ["InfoBar", "ContentDialog", "Window", "TeachingTip"],
        ["PrimaryButtonText"] = ["ContentDialog"],
        ["SecondaryButtonText"] = ["ContentDialog"],
        ["CloseButtonText"] = ["ContentDialog"],
    };

    [Fact]
    public void EveryLocalizedProperty_ExistsOnTheElementItIsAppliedTo()
    {
        var appRoot = Path.Combine(ResolveSourceRoot(), "AgentX.App");
        var propertiesByUid = LoadPropertiesByUid(appRoot);

        var offenders = new List<string>();
        foreach (var path in EnumerateXamlFiles(appRoot))
        {
            var text = File.ReadAllText(path);
            foreach (Match match in Regex.Matches(
                text, @"<(?:\w+:)?(?<tag>\w+)\s(?<attrs>[^<>]*)", RegexOptions.Singleline))
            {
                var uid = Regex.Match(match.Groups["attrs"].Value, @"\bx:Uid\s*=\s*""(?<uid>[^""]+)""");
                if (!uid.Success || !propertiesByUid.TryGetValue(uid.Groups["uid"].Value, out var properties))
                {
                    continue;
                }

                var tag = match.Groups["tag"].Value;
                offenders.AddRange(properties
                    .Where(property => !Owners.TryGetValue(property, out var owners) || !owners.Contains(tag))
                    .Select(property =>
                        $"{Path.GetFileName(path)}: <{tag} x:Uid=\"{uid.Groups["uid"].Value}\"> has no {property}"));
            }
        }

        offenders.Should().BeEmpty(
            "opening the page throws. Remove the resource, or add the control to Owners when it does have " +
            "the property:\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>
    /// The plain properties each uid sets. Attached ones (<c>[using:...]</c>, <c>ToolTipService</c>)
    /// apply to any element.
    /// </summary>
    private static Dictionary<string, List<string>> LoadPropertiesByUid(string appRoot) =>
        XDocument.Load(Path.Combine(appRoot, "Strings", "en-US", "Resources.resw"))
            .Root!
            .Elements("data")
            .Select(data => ((string)data.Attribute("name")!).Split('.', 2))
            .Where(parts => parts.Length == 2 && !parts[1].Contains('.', StringComparison.Ordinal))
            .GroupBy(parts => parts[0], parts => parts[1], StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

    private static IEnumerable<string> EnumerateXamlFiles(string root) =>
        Directory
            .EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .Where(path =>
                !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

    private static string ResolveSourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src");
            if (Directory.Exists(Path.Combine(candidate, "AgentX.App")) &&
                Directory.Exists(Path.Combine(candidate, "AgentX.Core")))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Agent-X source root from test output directory.");
    }
}
