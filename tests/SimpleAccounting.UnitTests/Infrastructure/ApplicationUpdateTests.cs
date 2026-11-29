// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.UnitTests.Infrastructure;

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using lg2de.SimpleAccounting.Abstractions;
using lg2de.SimpleAccounting.Infrastructure;
using lg2de.SimpleAccounting.Properties;
using lg2de.SimpleAccounting.UnitTests.Extensions;
using NSubstitute;
using Xunit;

public class ApplicationUpdateTests
{
    [CulturedFact(["en"])]
    public void StartUpdateProcess_UpdateProcessFailed_ProcessStartedOnceAndFailureDetailsShown()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var processApi = Substitute.For<IProcess>();
        processApi.Start(Arg.Any<ProcessStartInfo>())
            .Returns(Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 5") { CreateNoWindow = true }));
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, processApi, null!, Substitute.For<IClock>())
        {
            WaitTimeMilliseconds = 5000,
            StatusFilePath = "C:\\status.json",
            LogFilePath = "C:\\update.log",
            CurrentVersion = "2.0"
        };
        var releases = GithubReleaseExtensionTests.CreateRelease("2.1", "SimpleAccounting.zip");
        sut.AskForUpdate(userInvoked: false, releases);
        fileSystem.FileExists("C:\\status.json").Returns(false, true);
        fileSystem.ReadAllTextFromFile("C:\\status.json").Returns(
            """{ "Success": false, "Version": "2.1", "Message": "download failed", "LogFile": "C:\\update.log" }""");

        sut.StartUpdateProcess("SimpleAccounting.zip", dryRun: false).Should().BeFalse();

        processApi.Received(1).Start(Arg.Any<ProcessStartInfo>());
        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s =>
                s.Contains("code 5.", StringComparison.InvariantCulture)
                && s.Contains("download failed", StringComparison.InvariantCulture)
                && s.Contains("C:\\update.log", StringComparison.InvariantCulture)),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Error);
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [CulturedFact(["en"])]
    public void StartUpdateProcess_UpdateProcessFailedWithoutStatus_ExitCodeAndLogFileShown()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var processApi = Substitute.For<IProcess>();
        processApi.Start(Arg.Any<ProcessStartInfo>())
            .Returns(Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 5") { CreateNoWindow = true }));
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, processApi, null!, Substitute.For<IClock>())
        {
            WaitTimeMilliseconds = 5000, StatusFilePath = "C:\\status.json", LogFilePath = "C:\\update.log"
        };

        sut.StartUpdateProcess(string.Empty, dryRun: true).Should().BeFalse();

        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s =>
                s.Contains("code 5.", StringComparison.InvariantCulture)
                && s.Contains("C:\\update.log", StringComparison.InvariantCulture)
                && s.Split('\n', StringSplitOptions.None).All(line => line.Trim().Length > 0)),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Error);
    }

    [Fact]
    public void StartUpdateProcess_NewVersionConfirmed_StartUpdate()
    {
        var dialogs = Substitute.For<IDialogs>();
        dialogs.ShowMessageBox(
                Arg.Any<string>(), Arg.Any<string>(), MessageBoxButton.YesNo, Arg.Any<MessageBoxImage>(),
                Arg.Any<MessageBoxResult>())
            .Returns(MessageBoxResult.Yes);
        var fileSystem = Substitute.For<IFileSystem>();
        var processApi = Substitute.For<IProcess>();
        processApi.Start(Arg.Any<ProcessStartInfo>())
            .Returns(Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1") { CreateNoWindow = true }));
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, processApi, null!, Substitute.For<IClock>())
        {
            WaitTimeMilliseconds = 0,
            StatusFilePath = "C:\\status.json",
            LogFilePath = "C:\\update.log",
            ApplicationFolder = "C:\\App",
            CurrentVersion = "2.0"
        };
        fileSystem.FileExists("C:\\status.json").Returns(true);
        var releases = GithubReleaseExtensionTests.CreateRelease("2.1", "SimpleAccounting.zip");
        var packageName = sut.AskForUpdate(userInvoked: false, releases);

        sut.StartUpdateProcess(packageName, dryRun: false).Should().BeTrue();

        fileSystem.Received(1).WriteAllTextIntoFile(
            Arg.Is<string>(x => x.Contains(Path.GetTempPath(), StringComparison.InvariantCulture)), Arg.Any<string>());
        processApi.Received(1).Start(
            Arg.Is<ProcessStartInfo>(i =>
                i.FileName.EndsWith("powershell.exe")
                && i.Arguments.Contains("-File \"")
                && i.Arguments.Contains("-targetFolder \"C:\\App\"")
                && i.Arguments.Contains("-assetUrl \"https://github.com/download/SimpleAccounting.zip\"")
                && i.Arguments.Contains("-expectedVersion \"2.1\"")
                && i.Arguments.Contains("-statusFile \"C:\\status.json\"")
                && i.Arguments.Contains("-logFile \"C:\\update.log\"")
                && i.Arguments.Contains("-dryRun 0")));
        Received.InOrder(() =>
        {
            // a status file of a previous update must not be reported again
            fileSystem.FileDelete("C:\\status.json");
            processApi.Start(Arg.Any<ProcessStartInfo>());
        });
        dialogs.DidNotReceive().ShowMessageBox(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<MessageBoxButton>(), MessageBoxImage.Error,
            Arg.Any<MessageBoxResult>());
    }

    [Fact]
    public void StartUpdateProcess_DryRun_CurrentVersionReinstalled()
    {
        var fileSystem = Substitute.For<IFileSystem>();
        var processApi = Substitute.For<IProcess>();
        processApi.Start(Arg.Any<ProcessStartInfo>())
            .Returns(Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1") { CreateNoWindow = true }));
        var sut = new ApplicationUpdate(
            Substitute.For<IDialogs>(), null!, fileSystem, processApi, null!, Substitute.For<IClock>())
        {
            WaitTimeMilliseconds = 0, CurrentVersion = "9.8.7"
        };

        sut.StartUpdateProcess(string.Empty, dryRun: true).Should().BeTrue();

        processApi.Received(1).Start(
            Arg.Is<ProcessStartInfo>(i =>
                i.Arguments.Contains("-expectedVersion \"9.8.7\"")
                && i.Arguments.Contains("-dryRun 1")
                && !i.Arguments.Contains("-assetUrl")));
    }

    [Fact]
    public void BuildScriptArguments_PathsWithSpaces_AllValuesQuoted()
    {
        var parameters = new UpdateScriptParameters(
            @"C:\Temp Folder\script.ps1", new Uri("https://host/file.zip"), @"C:\Program Files\SimpleAccounting", 42,
            "2.1.0", @"C:\Temp Folder\status.json", @"C:\Temp Folder\update.log", DryRun: false);

        var arguments = ApplicationUpdate.BuildScriptArguments(parameters);

        arguments.Should().Be(
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"C:\\Temp Folder\\script.ps1\""
            + " -assetUrl \"https://host/file.zip\" -targetFolder \"C:\\Program Files\\SimpleAccounting\""
            + " -processId 42 -statusFile \"C:\\Temp Folder\\status.json\" -logFile \"C:\\Temp Folder\\update.log\""
            + " -dryRun 0 -expectedVersion \"2.1.0\"");
    }

    [Fact]
    public void BuildScriptArguments_DryRunWithoutAssetAndVersion_ParametersOmitted()
    {
        var parameters = new UpdateScriptParameters(
            "script.ps1", AssetUrl: null, "target", 42, string.Empty, "status.json", "update.log", DryRun: true);

        var arguments = ApplicationUpdate.BuildScriptArguments(parameters);

        arguments.Should().NotContain("-expectedVersion").And.NotContain("-assetUrl").And.Contain("-dryRun 1");
    }

    [Theory]
    [InlineData(false, "SimpleAccounting.zip")]
    [InlineData(true, "SimpleAccounting-self-contained.zip")]
    public void AskForUpdate_NewVersionConfirmed_PackageOfInstallationSelected(
        bool runtimeIncluded, string expectedPackage)
    {
        var dialogs = Substitute.For<IDialogs>();
        dialogs.ShowMessageBox(
                Arg.Any<string>(), Arg.Any<string>(), MessageBoxButton.YesNo, Arg.Any<MessageBoxImage>(),
                Arg.Any<MessageBoxResult>())
            .Returns(MessageBoxResult.Yes);
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.FileExists("C:\\App\\coreclr.dll").Returns(runtimeIncluded);
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, null!, null!, Substitute.For<IClock>())
        {
            ApplicationFolder = "C:\\App", CurrentVersion = "2.0"
        };
        var releases = GithubReleaseExtensionTests.CreateRelease(
            "2.1", "SimpleAccounting.zip", "SimpleAccounting-self-contained.zip");

        var result = sut.AskForUpdate(userInvoked: false, releases);

        result.Should().Be(expectedPackage);
        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s => s.Contains("2.1", StringComparison.InvariantCulture)),
            Resources.Header_CheckForUpdates, MessageBoxButton.YesNo, MessageBoxImage.Question,
            Arg.Any<MessageBoxResult>());
    }

    [Fact]
    public void AskForUpdate_NewVersionDeclined_NoUpdate()
    {
        var dialogs = Substitute.For<IDialogs>();
        dialogs.ShowMessageBox(
                Arg.Any<string>(), Arg.Any<string>(), MessageBoxButton.YesNo, Arg.Any<MessageBoxImage>(),
                Arg.Any<MessageBoxResult>())
            .Returns(MessageBoxResult.No);
        var sut = new ApplicationUpdate(
            dialogs, null!, Substitute.For<IFileSystem>(), null!, null!, Substitute.For<IClock>())
        {
            CurrentVersion = "2.0"
        };
        var releases = GithubReleaseExtensionTests.CreateRelease("2.1", "SimpleAccounting.zip");

        var result = sut.AskForUpdate(userInvoked: false, releases);

        result.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AskForUpdate_PackageOfInstallationNotAvailable_NoUpdateOffered(bool userInvoked)
    {
        // e.g. the packages are not yet uploaded to the release
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.FileExists("C:\\App\\coreclr.dll").Returns(true);
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, null!, null!, Substitute.For<IClock>())
        {
            ApplicationFolder = "C:\\App", CurrentVersion = "2.0"
        };
        var releases = GithubReleaseExtensionTests.CreateRelease("2.1", "SimpleAccounting.zip");

        var result = sut.AskForUpdate(userInvoked, releases);

        result.Should().BeEmpty();
        dialogs.DidNotReceive().ShowMessageBox(
            Arg.Any<string>(), Arg.Any<string>(), MessageBoxButton.YesNo, Arg.Any<MessageBoxImage>(),
            Arg.Any<MessageBoxResult>());
        dialogs.Received(userInvoked ? 1 : 0).ShowMessageBox(
            Resources.Update_UpToDate, Arg.Any<string>(), MessageBoxButton.OK, Arg.Any<MessageBoxImage>(),
            Arg.Any<MessageBoxResult>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AskForUpdate_NoNewVersion_UpToDateReportedIfUserInvoked(bool userInvoked)
    {
        var dialogs = Substitute.For<IDialogs>();
        var sut = new ApplicationUpdate(
            dialogs, null!, Substitute.For<IFileSystem>(), null!, null!, Substitute.For<IClock>())
        {
            CurrentVersion = "2.0"
        };
        var releases = GithubReleaseExtensionTests.CreateRelease("2.0", "SimpleAccounting.zip");

        var result = sut.AskForUpdate(userInvoked, releases);

        result.Should().BeEmpty();
        dialogs.Received(userInvoked ? 1 : 0).ShowMessageBox(
            Resources.Update_UpToDate, Arg.Any<string>(), MessageBoxButton.OK, Arg.Any<MessageBoxImage>(),
            Arg.Any<MessageBoxResult>());
        dialogs.DidNotReceive().ShowMessageBox(
            Arg.Any<string>(), Arg.Any<string>(), MessageBoxButton.YesNo, Arg.Any<MessageBoxImage>(),
            Arg.Any<MessageBoxResult>());
    }


    [Fact]
    public void ReportLastUpdateResult_NoStatusFile_NothingReported()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var sut = CreateSutForReport(dialogs, fileSystem, statusContent: null);

        sut.ReportLastUpdateResult();

        dialogs.ReceivedCalls().Should().BeEmpty();
        fileSystem.DidNotReceive().FileDelete(Arg.Any<string>());
    }

    [CulturedFact(["en"])]
    public void ReportLastUpdateResult_UpdateSucceeded_SuccessReportedAndStatusFileDeleted()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var sut = CreateSutForReport(
            dialogs, fileSystem,
            """{ "Success": true, "Version": "2.1.0", "Message": "", "LogFile": "C:\\update.log" }""");

        sut.ReportLastUpdateResult();

        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s => s.Contains("2.1.0", StringComparison.InvariantCulture)),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Information);
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [Fact]
    public void ReportLastUpdateResult_UpdateSucceededForOtherVersion_NothingReportedAndStatusFileDeleted()
    {
        // e.g. another installation was updated
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var sut = CreateSutForReport(
            dialogs, fileSystem,
            """{ "Success": true, "Version": "2.2.0", "Message": "", "LogFile": "C:\\update.log" }""");

        sut.ReportLastUpdateResult();

        dialogs.ReceivedCalls().Should().BeEmpty();
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [CulturedFact(["en"])]
    public void ReportLastUpdateResult_UpdateFailed_FailureWithLogFileReportedAndStatusFileDeleted()
    {
        // the previous version is running after failed update
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var sut = CreateSutForReport(
            dialogs, fileSystem,
            """{ "Success": false, "Version": "2.2.0", "Message": "access denied", "LogFile": "C:\\update.log" }""");

        sut.ReportLastUpdateResult();

        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s =>
                s.Contains("2.2.0", StringComparison.InvariantCulture)
                && s.Contains("access denied", StringComparison.InvariantCulture)
                && s.Contains("C:\\update.log", StringComparison.InvariantCulture)),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Error);
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [CulturedFact(["en"])]
    public void ReportLastUpdateResult_UpdateFailedWithoutVersion_FailureWithoutVersionReported()
    {
        // e.g. the download of the latest version failed
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var sut = CreateSutForReport(
            dialogs, fileSystem,
            """{ "Success": false, "Version": "", "Message": "download failed", "LogFile": "C:\\update.log" }""");

        sut.ReportLastUpdateResult();

        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s =>
                s.StartsWith("The update failed:", StringComparison.InvariantCulture)
                && s.Contains("download failed", StringComparison.InvariantCulture)
                && s.Contains("C:\\update.log", StringComparison.InvariantCulture)),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReportLastUpdateResult_OutdatedStatusFile_NothingReportedAndStatusFileDeleted(bool success)
    {
        // e.g. written by an update to a version which does not evaluate the status file
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var sut = CreateSutForReport(
            dialogs, fileSystem,
            $$"""{ "Success": {{(success ? "true" : "false")}}, "Version": "2.1.0", "Message": "", "LogFile": "" }""",
            statusAge: TimeSpan.FromHours(25));

        sut.ReportLastUpdateResult();

        dialogs.ReceivedCalls().Should().BeEmpty();
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [Fact]
    public void ReportLastUpdateResult_InvalidStatusFile_NothingReportedAndStatusFileDeleted()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var sut = CreateSutForReport(dialogs, fileSystem, "garbage");

        sut.ReportLastUpdateResult();

        dialogs.ReceivedCalls().Should().BeEmpty();
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [Fact]
    public void ReportLastUpdateResult_StatusFileNotReadable_NothingReportedAndDeletionTried()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var sut = CreateSutForReport(dialogs, fileSystem, "{}");
        fileSystem.ReadAllTextFromFile("C:\\status.json").Returns(_ => throw new IOException("locked"));

        sut.Invoking(x => x.ReportLastUpdateResult()).Should().NotThrow();

        dialogs.ReceivedCalls().Should().BeEmpty();
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [CulturedFact(["en"])]
    public void ReportLastUpdateResult_StatusFileNotDeletable_ResultReported()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var sut = CreateSutForReport(
            dialogs, fileSystem,
            """{ "Success": true, "Version": "2.1.0", "Message": "", "LogFile": "C:\\update.log" }""");
        fileSystem.When(x => x.FileDelete("C:\\status.json")).Throw(new UnauthorizedAccessException());

        sut.Invoking(x => x.ReportLastUpdateResult()).Should().NotThrow();

        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s => s.Contains("2.1.0", StringComparison.InvariantCulture)),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Information);
    }

    /// <summary>
    ///     Creates the instance running in version 2.1.0 with the specified status file.
    /// </summary>
    private static ApplicationUpdate CreateSutForReport(
        IDialogs dialogs, IFileSystem fileSystem, string statusContent, TimeSpan statusAge = default)
    {
        var now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Local);
        var clock = Substitute.For<IClock>();
        clock.Now().Returns(now);
        if (statusContent != null)
        {
            fileSystem.FileExists("C:\\status.json").Returns(true);
            fileSystem.ReadAllTextFromFile("C:\\status.json").Returns(statusContent);
            fileSystem.GetLastWriteTime("C:\\status.json").Returns(now - statusAge - TimeSpan.FromMinutes(1));
        }

        return new ApplicationUpdate(dialogs, null!, fileSystem, null!, null!, clock)
        {
            StatusFilePath = "C:\\status.json", CurrentVersion = "2.1.0"
        };
    }
}
