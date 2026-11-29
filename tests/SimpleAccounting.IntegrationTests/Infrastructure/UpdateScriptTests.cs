// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.IntegrationTests.Infrastructure;

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using lg2de.SimpleAccounting.Infrastructure;
using Xunit;

/// <summary>
///     Executes the real update script (UpdateApplication.ps1) with Windows PowerShell
///     against temporary folders and local packages.
/// </summary>
public sealed class UpdateScriptTests : IDisposable
{
    private const string ApplicationFileName = "SimpleAccounting.exe";

    private readonly string workFolder;
    private readonly string scriptPath;
    private readonly string targetFolder;
    private readonly string statusFile;
    private readonly string logFile;

    public UpdateScriptTests()
    {
        this.workFolder = Path.Combine(Path.GetTempPath(), "SA-UpdateTest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(this.workFolder);

        // folder names with spaces are the typical installation scenario ("Program Files")
        this.targetFolder = Path.Combine(this.workFolder, "Program Files", "Simple Accounting");
        Directory.CreateDirectory(this.targetFolder);
        File.WriteAllText(Path.Combine(this.targetFolder, ApplicationFileName), "old application");
        File.WriteAllText(Path.Combine(this.targetFolder, "old.txt"), "old");

        this.statusFile = Path.Combine(this.workFolder, "status.json");
        this.logFile = Path.Combine(this.workFolder, "update.log");

        this.scriptPath = Path.Combine(this.workFolder, "UpdateApplication.ps1");
        using var stream = typeof(ApplicationUpdate).Assembly.GetManifestResourceStream(
            ApplicationUpdate.ScriptResourceName)!;
        using var reader = new StreamReader(stream);
        File.WriteAllText(this.scriptPath, reader.ReadToEnd());
    }

    private static string CurrentApplicationPath => Path.Combine(AppContext.BaseDirectory, ApplicationFileName);

    private static string CurrentApplicationVersion =>
        FileVersionInfo.GetVersionInfo(CurrentApplicationPath).ProductVersion!.Split('+')[0];

    public void Dispose()
    {
        try
        {
            Directory.Delete(this.workFolder, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    [Fact]
    public void Update_TargetFolderWithSpaces_PackageInstalledAndSuccessReported()
    {
        string package = this.CreatePackage();

        int exitCode = this.RunScript(new Uri(package).AbsoluteUri, CurrentApplicationVersion);

        var status = this.ReadStatus();
        status.Success.Should().BeTrue(status.Message);
        exitCode.Should().Be(0);
        status.Version.Should().Be(CurrentApplicationVersion);
        File.ReadAllText(Path.Combine(this.targetFolder, "new.txt")).Should().Be("new");
        File.Exists(Path.Combine(this.targetFolder, "sub", "nested.txt")).Should().BeTrue();
        File.Exists(Path.Combine(this.targetFolder, "old.txt")).Should().BeTrue("existing files are not removed");
        FileVersionInfo.GetVersionInfo(Path.Combine(this.targetFolder, ApplicationFileName)).ProductVersion
            .Should().StartWith(CurrentApplicationVersion);
        File.ReadAllText(this.logFile).Should().Contain("Download new release");
    }

    [Fact]
    public void Update_SeparateInstallProcess_PackageInstalledAndSuccessReported()
    {
        // The separate process is used for installation with elevated privileges.
        // Here we enforce it without elevation to verify passing the arguments.
        string package = this.CreatePackage();

        int exitCode = this.RunScript(
            new Uri(package).AbsoluteUri, CurrentApplicationVersion, additionalArguments: "-forceInstallProcess");

        var status = this.ReadStatus();
        status.Success.Should().BeTrue(status.Message);
        exitCode.Should().Be(0);
        File.ReadAllText(Path.Combine(this.targetFolder, "new.txt")).Should().Be("new");
        File.ReadAllText(this.logFile).Should().Contain("separate process");
    }

    [Fact]
    public void Update_PackageWithUnexpectedVersion_TargetUnchangedAndFailureReported()
    {
        string package = this.CreatePackage();

        int exitCode = this.RunScript(new Uri(package).AbsoluteUri, "99.9.9");

        var status = this.ReadStatus();
        status.Success.Should().BeFalse();
        exitCode.Should().NotBe(0);
        status.Message.Should().Contain("99.9.9");
        status.LogFile.Should().Be(this.logFile);
        File.Exists(Path.Combine(this.targetFolder, "new.txt")).Should().BeFalse();
        File.ReadAllText(Path.Combine(this.targetFolder, ApplicationFileName)).Should().Be("old application");
    }

    [Fact]
    public void Update_DownloadFails_TargetUnchangedAndFailureReported()
    {
        string missingPackage = Path.Combine(this.workFolder, "missing.zip");

        int exitCode = this.RunScript(new Uri(missingPackage).AbsoluteUri, CurrentApplicationVersion);

        var status = this.ReadStatus();
        status.Success.Should().BeFalse();
        exitCode.Should().NotBe(0);
        status.Message.Should().NotBeNullOrWhiteSpace();
        File.ReadAllText(Path.Combine(this.targetFolder, ApplicationFileName)).Should().Be("old application");
        File.ReadAllText(this.logFile).Should().Contain(status.Message);
    }

    [Fact]
    public void Update_InvalidPackage_TargetUnchangedAndFailureReported()
    {
        string package = Path.Combine(this.workFolder, "invalid.zip");
        File.WriteAllText(package, "this is not a zip file");

        int exitCode = this.RunScript(new Uri(package).AbsoluteUri, CurrentApplicationVersion);

        var status = this.ReadStatus();
        status.Success.Should().BeFalse();
        exitCode.Should().NotBe(0);
        File.ReadAllText(Path.Combine(this.targetFolder, ApplicationFileName)).Should().Be("old application");
    }

    [Fact]
    public void Update_DryRun_CurrentInstallationReinstalledAndSuccessReported()
    {
        File.Copy(CurrentApplicationPath, Path.Combine(this.targetFolder, ApplicationFileName), overwrite: true);

        int exitCode = this.RunScript("dummy-asset", CurrentApplicationVersion, dryRun: true);

        var status = this.ReadStatus();
        status.Success.Should().BeTrue(status.Message);
        exitCode.Should().Be(0);
        File.Exists(Path.Combine(this.targetFolder, "old.txt")).Should().BeTrue();
        File.ReadAllText(this.logFile).Should().Contain("Simulating download");
    }

    private string CreatePackage()
    {
        string packageContent = Path.Combine(this.workFolder, "package");
        Directory.CreateDirectory(Path.Combine(packageContent, "sub"));
        File.Copy(CurrentApplicationPath, Path.Combine(packageContent, ApplicationFileName));
        File.WriteAllText(Path.Combine(packageContent, "new.txt"), "new");
        File.WriteAllText(Path.Combine(packageContent, "sub", "nested.txt"), "nested");

        string package = Path.Combine(this.workFolder, "package.zip");
        ZipFile.CreateFromDirectory(packageContent, package);
        return package;
    }

    private int RunScript(
        string assetUrl, string expectedVersion, bool dryRun = false, string additionalArguments = "")
    {
        // use a process which has already exited as "application" to wait for
        using var finishedProcess = Process.Start(
            new ProcessStartInfo("cmd.exe", "/c exit 0") { CreateNoWindow = true })!;
        finishedProcess.WaitForExit();

        var parameters = new UpdateScriptParameters(
            this.scriptPath, assetUrl, this.targetFolder, finishedProcess.Id, expectedVersion,
            this.statusFile, this.logFile, dryRun);
        string arguments = ApplicationUpdate.BuildScriptArguments(parameters) + " -noRestart " + additionalArguments;

        var info = new ProcessStartInfo(ApplicationUpdate.PowerShellPath, arguments)
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit(TimeSpan.FromMinutes(2)).Should().BeTrue("the update script should terminate");
        TestContext.Current.SendDiagnosticMessage(output.Result + Environment.NewLine + error.Result);
        return process.ExitCode;
    }

    private UpdateStatus ReadStatus()
    {
        File.Exists(this.statusFile).Should().BeTrue("the script should always write the status file");
        return UpdateStatus.Parse(File.ReadAllText(this.statusFile))!;
    }
}
