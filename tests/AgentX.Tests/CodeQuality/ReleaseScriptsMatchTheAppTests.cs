using System.Text.RegularExpressions;
using AgentX.Core.AI;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the release scripts against drifting from what the app and the installer actually use.
/// <para>
/// build-installers.ps1 signed <c>AgentX.exe</c> while publish produces <c>AgentX.App.exe</c> (the
/// name the Inno Setup script ships), so every signed build failed on a missing file.
/// download-model.ps1 fetched a different model build than the app downloads, under the same file
/// name, so the OFFLINE installer bundled a model the app itself never uses. Neither mistake is
/// visible to the compiler. A full run needs the signing certificate and a 2 GB download, and
/// security software may forbid a test process to start PowerShell at all, so the contract is
/// checked structurally here.
/// </para>
/// </summary>
public sealed class ReleaseScriptsMatchTheAppTests
{
    [Fact]
    public void BuildInstallers_SignsTheExecutableTheInstallerShips()
    {
        var iss = Read("installer", "AgentX-Setup.iss");
        var script = Read("scripts", "build-installers.ps1");

        var exeName = Regex.Match(iss, @"#define\s+MyAppExeName\s+""([^""]+)""").Groups[1].Value;

        exeName.Should().Be("AgentX.App.exe", "publish names the executable after the AgentX.App project");
        script.Should().Contain($"$appExe = Join-Path $publishDir \"{exeName}\"",
            "the script must sign the executable the installer ships");
    }

    [Fact]
    public void DownloadModel_ReadsTheModelTheAppDownloads()
    {
        var script = Read("scripts", "download-model.ps1");
        var source = Read("src", "AgentX.Core", "AI", "BuiltInModelBootstrap.cs");

        script.Should().Contain(@"src\AgentX.Core\AI\BuiltInModelBootstrap.cs",
            "the script reads its defaults from the app's constants");
        script.Should().NotContain("huggingface.co",
            "a URL of the script's own would let the bundled model drift from the downloaded one");

        // Same pattern as Get-BootstrapConstant in the script: if the constants are ever reshaped
        // (concatenation, interpolation), this fails before the script does.
        ReadConstant(source, "DefaultDownloadUrl").Should().Be(BuiltInModelBootstrap.DefaultDownloadUrl);
        ReadConstant(source, "DefaultModelFileName").Should().Be(BuiltInModelBootstrap.DefaultModelFileName);
    }

    /// <summary>
    /// Windows PowerShell takes a connection that closed early for the end of the file. A model cut
    /// off that way stood under its real name, was bundled into the OFFLINE installer and loaded by
    /// the app, so a download may get that name only after it was checked.
    /// </summary>
    [Fact]
    public void DownloadModel_NamesAFileOnlyAfterCheckingIt()
    {
        var script = Read("scripts", "download-model.ps1");

        script.Should().NotContain("-OutFile", "Invoke-WebRequest does not notice a download that was cut off");
        Regex.Matches(script, @"^\s*Save-Url .*$", RegexOptions.Multiline).Select(call => call.Value.Trim())
            .Should().Equal("Save-Url $ModelUrl $partialPath");

        var check = script.IndexOf("$fault = Get-ModelFault $partialPath", StringComparison.Ordinal);
        var rename = script.IndexOf("Move-Item -LiteralPath $partialPath -Destination $buildDestPath", StringComparison.Ordinal);
        check.Should().BePositive();
        rename.Should().BeGreaterThan(check);
    }

    /// <summary>The script reads the size below which the app refuses a model from the app's catalog.</summary>
    [Fact]
    public void DownloadModel_FindsTheSmallestSizeInTheCatalog()
    {
        var catalog = Read("src", "AgentX.Core", "AI", "BuiltInModelCatalog.cs");
        Read("scripts", "download-model.ps1").Should().Contain(
            @"[regex]::Match($text, ""FileName: """"$([regex]::Escape($FileName))""""[\s\S]*?MinimumValidBytes: ([\d_]+)L"")");

        foreach (var model in BuiltInModelCatalog.All)
        {
            var entry = Regex.Match(catalog, $@"FileName: ""{Regex.Escape(model.FileName)}""[\s\S]*?MinimumValidBytes: ([\d_]+)L");

            long.Parse(entry.Groups[1].Value.Replace("_", "", StringComparison.Ordinal))
                .Should().Be(model.MinimumValidBytes, model.FileName);
        }
    }

    /// <summary>The model inside the OFFLINE installer is never downloaded by the app, so only the script can check it.</summary>
    [Fact]
    public void DownloadModel_ComparesTheFileWithTheHashInTheCatalog()
    {
        var catalog = Read("src", "AgentX.Core", "AI", "BuiltInModelCatalog.cs");
        var script = Read("scripts", "download-model.ps1");

        script.Should().Contain(
            @"[regex]::Match($text, ""FileName: """"$([regex]::Escape($FileName))""""[\s\S]*?Sha256: """"([0-9a-f]{64})"""""")");
        script.Should().Contain("(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $expectedHash");

        foreach (var model in BuiltInModelCatalog.All)
        {
            Regex.Match(catalog, $@"FileName: ""{Regex.Escape(model.FileName)}""[\s\S]*?Sha256: ""([0-9a-f]{{64}})""")
                .Groups[1].Value.Should().Be(model.Sha256, model.FileName);
        }
    }

    [Fact]
    public void OfflineInstaller_BundlesTheModelFileTheAppLoads()
    {
        var iss = Read("installer", "AgentX-Setup.iss");

        Regex.Match(iss, @"#define\s+BuiltInModelFile\s+""([^""]+)""").Groups[1].Value
            .Should().Be(BuiltInModelBootstrap.DefaultModelFileName);
    }

    /// <summary>
    /// The script signed and listed every installer in installer-output, last year's included, and
    /// packed whatever an earlier publish had left in the folder.
    /// </summary>
    [Fact]
    public void BuildInstallers_SignsAndListsOnlyWhatItBuilt()
    {
        var script = Read("scripts", "build-installers.ps1");

        var emptied = script.IndexOf("Remove-Item $publishDir -Recurse", StringComparison.Ordinal);
        emptied.Should().BePositive();
        script.IndexOf("& dotnet publish", StringComparison.Ordinal).Should().BeGreaterThan(emptied);

        script.Should().NotContain("-Filter \"AgentX-Setup-*.exe\"", "that finds the installers of earlier runs too");
        Regex.Matches(script, @"\$installers \+?= (.*)").Select(assignment => assignment.Groups[1].Value)
            .Should().Equal("@()", "Build-Installer", "Build-Installer -Suffix '-offline' -Defines '/DAgentXOffline=1'");
    }

    /// <summary>
    /// AgentX.App.exe only starts the program, which is in the two libraries. Windows would have
    /// named the publisher of the starter and of nothing it runs.
    /// </summary>
    [Fact]
    public void BuildInstallers_SignsTheProgramAndNotOnlyItsStarter()
    {
        var script = Read("scripts", "build-installers.ps1");

        script.Should().Contain("$appFiles = @($appExe) + @('AgentX.App.dll', 'AgentX.Core.dll' | ForEach-Object { Join-Path $publishDir $_ })");
        script.Should().Contain("Invoke-Sign -Files $appFiles");
        script.Should().Contain("Confirm-Signature -Files ($appFiles + $installers)");
    }

    /// <summary>
    /// A certificate of Azure Artifact Signing is valid for three days, so a signature without a time
    /// stamp ends with it. The key stays in Azure: signtool reaches it through a library and a file
    /// that names the account.
    /// </summary>
    /// <summary>
    /// With the index under another name an upgraded copy shows the pages of the version before, and
    /// the parts of the SDK the app does not use add 60 MB. The project file sees to both, and neither
    /// breaks the build when it stops doing so.
    /// </summary>
    [Fact]
    public void BuildInstallers_ChecksWhatTheWindowsAppSdkPutInTheFolder_BeforeItSignsOrPacks()
    {
        var script = Read("scripts", "build-installers.ps1");
        var index = Regex.Match(Read("src", "AgentX.App", "AgentX.App.csproj"), "<ProjectPriFileName>([^<]+)<").Groups[1].Value;

        var check = script.IndexOf("Confirm-SdkFiles -Folder $publishDir", StringComparison.Ordinal);

        index.Should().NotBeEmpty();
        script.Should().Contain($"Join-Path $Folder '{index}'");
        script.Should().ContainAll("'AgentX.App.pri'", "'onnxruntime.dll'", "'DirectML.dll'");
        check.Should().BeGreaterThan(script.IndexOf("& dotnet publish", StringComparison.Ordinal));
        check.Should().BeLessThan(script.IndexOf("Invoke-Sign -Files $appFiles", StringComparison.Ordinal));
        check.Should().BeLessThan(script.IndexOf("$installers += Build-Installer", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildInstallers_CanSignWithAzure_AndAlwaysStampsTheTime()
    {
        var script = Read("scripts", "build-installers.ps1");

        script.Should().Contain("$signArgs += @('/dlib', $AzureSigningLibrary, '/dmdf', $AzureSigningMetadata)");
        script.Should().Contain("$TimestampUrl = 'http://timestamp.acs.microsoft.com'");
        Regex.Match(script, @"\$signArgs = @\((.*)\)").Groups[1].Value.Should().Contain("'/tr', $TimestampUrl");
        Regex.Match(script, @"\$signingConfigured = ([\s\S]*?)\r?\nif").Groups[1].Value.Should().Contain("$AzureSigningMetadata");
    }

    /// <summary>The names the script expects are the names Inno Setup writes, for both profiles.</summary>
    [Fact]
    public void BuildInstallers_LooksForTheFilesTheInstallerScriptWrites()
    {
        var iss = Read("installer", "AgentX-Setup.iss");

        iss.Should().Contain("OutputBaseFilename=AgentX-Setup-{#MyAppVersion}-x64{#OutputSuffix}")
            .And.Contain("#define OutputSuffix \"-offline\"")
            .And.Contain(@"OutputDir=..\installer-output");
        Read("scripts", "build-installers.ps1").Should().Contain("\"AgentX-Setup-$version-x64$Suffix.exe\"");
        Read("scripts", "publish-offline-installer.ps1").Should().Contain("\"AgentX-Setup-$Version-x64-offline.exe\"");
    }

    /// <summary>Every place that states the version states the same one.</summary>
    [Fact]
    public void TheInstallerCarriesTheVersionOfTheApp()
    {
        var app = Regex.Match(Read("Directory.Build.props"), "<Version>([^<]+)</Version>").Groups[1].Value;

        Regex.Match(Read("installer", "AgentX-Setup.iss"), @"#define MyAppVersion ""([^""]+)""").Groups[1].Value
            .Should().Be(app);
    }

    /// <summary>
    /// The upload took any file of the right name, signed or not, and passed the storage secret on
    /// the command line, which every program on the computer can read.
    /// </summary>
    [Fact]
    public void PublishOfflineInstaller_ChecksTheFileBeforeItUploads_AndKeepsTheSecretOffTheCommandLine()
    {
        var script = Read("scripts", "publish-offline-installer.ps1");

        var upload = script.IndexOf("& rclone @rcloneArgs", StringComparison.Ordinal);
        upload.Should().BePositive();
        foreach (var check in new[] { "if ($signature -ne 'Valid')", "-cnotcontains \"$hash  $assetName\"" })
        {
            script.IndexOf(check, StringComparison.Ordinal).Should().BeInRange(1, upload, check);
        }

        var arguments = Regex.Match(script, @"\$rcloneArgs = @\(([\s\S]*?)\n\)").Groups[1].Value;
        arguments.Should().Contain("copyto").And.NotContain("R2_").And.NotContain("access-key");
    }

    private static string ReadConstant(string source, string name)
    {
        var match = Regex.Match(source, $@"const\s+string\s+{name}\s*=\s*""([^""]+)""");
        match.Success.Should().BeTrue($"{name} must stay a single string literal the script can read");
        return match.Groups[1].Value;
    }

    [Fact]
    public void TheInstaller_LetsTheUserCloseTheApp()
    {
        // Ending the process from the setup script comes before the page that asks, takes the copies
        // of other accounts too, and cuts off whatever is being written.
        var iss = Read("installer", "AgentX-Setup.iss");

        iss.Should().NotContain("taskkill");
        iss.Should().Contain("\nCloseApplications=force\n");
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([RepositoryFiles.Root, .. path]));
}
