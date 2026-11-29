// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.UnitTests.Infrastructure;

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Caliburn.Micro;
using lg2de.SimpleAccounting.Abstractions;
using lg2de.SimpleAccounting.Infrastructure;
using lg2de.SimpleAccounting.Presentation;
using lg2de.SimpleAccounting.Properties;
using lg2de.SimpleAccounting.UnitTests.Extensions;
using NSubstitute;
using Xunit;

public class ApplicationUpdateTests
{
    [CulturedFact(["en"])]
    public async Task StartUpdateProcess_UpdateProcessFailed_ProcessStartedOnceAndFailureDetailsShown()
    {
        var dialogs = Substitute.For<IDialogs>();
        var windowsManager = Substitute.For<IWindowManager>();
        var fileSystem = Substitute.For<IFileSystem>();
        var httpClient = Substitute.For<IHttpClient>();
        httpClient.GetStringAsync(Arg.Any<Uri>()).Returns(
            "<ReleaseData><Release FileName=\"package-name.zip\"><EnglishDescription>eng</EnglishDescription></Release></ReleaseData>");
        var processApi = Substitute.For<IProcess>();
        processApi.Start(Arg.Any<ProcessStartInfo>())
            .Returns(Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 5") { CreateNoWindow = true }));
        var sut = new ApplicationUpdate(dialogs, windowsManager, fileSystem, httpClient, processApi, null!)
        {
            WaitTimeMilliseconds = 5000, StatusFilePath = "C:\\status.json", LogFilePath = "C:\\update.log"
        };
        var releases = GithubReleaseExtensionTests.CreateRelease("2.1", "package-name.zip");
        await sut.AskForUpdateAsync(userInvoked: false, releases, "2.0", CultureInfo.InvariantCulture);
        fileSystem.FileExists("C:\\status.json").Returns(false, true);
        fileSystem.ReadAllTextFromFile("C:\\status.json").Returns(
            """{ "Success": false, "Version": "2.1", "Message": "download failed", "LogFile": "C:\\update.log" }""");

        sut.StartUpdateProcess("package-name.zip", dryRun: false).Should().BeFalse();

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
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, null!, processApi, null!)
        {
            WaitTimeMilliseconds = 5000, StatusFilePath = "C:\\status.json", LogFilePath = "C:\\update.log"
        };

        sut.StartUpdateProcess(string.Empty, dryRun: true).Should().BeFalse();

        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s =>
                s.Contains("code 5.", StringComparison.InvariantCulture)
                && s.Contains("C:\\update.log", StringComparison.InvariantCulture)),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Error);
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

    [Fact]
    public void ReportLastUpdateResult_StatusFileNotReadable_NothingReportedAndDeletionTried()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.FileExists("C:\\status.json").Returns(true);
        fileSystem.ReadAllTextFromFile("C:\\status.json").Returns(_ => throw new IOException("locked"));
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, null!, null!, null!)
        {
            StatusFilePath = "C:\\status.json"
        };

        sut.Invoking(x => x.ReportLastUpdateResult()).Should().NotThrow();

        dialogs.ReceivedCalls().Should().BeEmpty();
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [CulturedFact(["en"])]
    public void ReportLastUpdateResult_StatusFileNotDeletable_ResultReported()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.FileExists("C:\\status.json").Returns(true);
        fileSystem.ReadAllTextFromFile("C:\\status.json").Returns(
            """{ "Success": true, "Version": "2.1.0", "Message": "", "LogFile": "C:\\update.log" }""");
        fileSystem.When(x => x.FileDelete("C:\\status.json")).Throw(new UnauthorizedAccessException());
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, null!, null!, null!)
        {
            StatusFilePath = "C:\\status.json"
        };

        sut.Invoking(x => x.ReportLastUpdateResult()).Should().NotThrow();

        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s => s.Contains("2.1.0", StringComparison.InvariantCulture)),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Information);
    }

    [Fact]
    public void ReportLastUpdateResult_NoStatusFile_NothingReported()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, null!, null!, null!)
        {
            StatusFilePath = "C:\\status.json"
        };

        sut.ReportLastUpdateResult();

        dialogs.ReceivedCalls().Should().BeEmpty();
        fileSystem.DidNotReceive().FileDelete(Arg.Any<string>());
    }

    [CulturedFact(["en"])]
    public void ReportLastUpdateResult_UpdateSucceeded_SuccessReportedAndStatusFileDeleted()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.FileExists("C:\\status.json").Returns(true);
        fileSystem.ReadAllTextFromFile("C:\\status.json").Returns(
            """{ "Success": true, "Version": "2.1.0", "Message": "", "LogFile": "C:\\update.log" }""");
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, null!, null!, null!)
        {
            StatusFilePath = "C:\\status.json"
        };

        sut.ReportLastUpdateResult();

        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s => s.Contains("2.1.0", StringComparison.InvariantCulture)),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Information);
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [CulturedFact(["en"])]
    public void ReportLastUpdateResult_UpdateFailed_FailureWithLogFileReportedAndStatusFileDeleted()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.FileExists("C:\\status.json").Returns(true);
        fileSystem.ReadAllTextFromFile("C:\\status.json").Returns(
            """{ "Success": false, "Version": "2.1.0", "Message": "access denied", "LogFile": "C:\\update.log" }""");
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, null!, null!, null!)
        {
            StatusFilePath = "C:\\status.json"
        };

        sut.ReportLastUpdateResult();

        dialogs.Received(1).ShowMessageBox(
            Arg.Is<string>(s =>
                s.Contains("2.1.0", StringComparison.InvariantCulture)
                && s.Contains("access denied", StringComparison.InvariantCulture)
                && s.Contains("C:\\update.log", StringComparison.InvariantCulture)),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Error);
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [Fact]
    public void ReportLastUpdateResult_InvalidStatusFile_NothingReportedAndStatusFileDeleted()
    {
        var dialogs = Substitute.For<IDialogs>();
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.FileExists("C:\\status.json").Returns(true);
        fileSystem.ReadAllTextFromFile("C:\\status.json").Returns("garbage");
        var sut = new ApplicationUpdate(dialogs, null!, fileSystem, null!, null!, null!)
        {
            StatusFilePath = "C:\\status.json"
        };

        sut.ReportLastUpdateResult();

        dialogs.ReceivedCalls().Should().BeEmpty();
        fileSystem.Received(1).FileDelete("C:\\status.json");
    }

    [Theory]
    [InlineData(0, "foo", "abc.zip")]
    [InlineData(1, "bar", "def.zip")]
    public async Task AskForUpdateAsync_NewVersionOptionSelection_StartUpdate(
        int selectedIndex, string expectedDescription, string expectedFileName)
    {
        var dialogs = Substitute.For<IDialogs>();
        var windowsManager = Substitute.For<IWindowManager>();
        windowsManager.ShowDialogAsync(Arg.Any<UpdateOptionsViewModel>()).Returns(true);
        UpdateOptionsViewModel.OptionItem option = null;
        windowsManager
            .When(x => x.ShowDialogAsync(Arg.Any<UpdateOptionsViewModel>()))
            .Do(
                x =>
                {
                    option = x.Arg<UpdateOptionsViewModel>().Options[selectedIndex];
                    option.Command.ExecuteAsync(null);
                });
        var fileSystem = Substitute.For<IFileSystem>();
        var httpClient = Substitute.For<IHttpClient>();
        httpClient.GetStringAsync(Arg.Any<Uri>()).Returns(
            "<ReleaseData>"
            + "<Release FileName=\"abc.zip\"><EnglishDescription>foo</EnglishDescription></Release>"
            + "<Release FileName=\"def.zip\"><EnglishDescription>bar</EnglishDescription></Release>"
            + "</ReleaseData>");
        var processApi = Substitute.For<IProcess>();
        var sut = new ApplicationUpdate(dialogs, windowsManager, fileSystem, httpClient, processApi, null!);
        var releases = GithubReleaseExtensionTests.CreateRelease("2.1", "abc.zip", "def.zip");

        var result = await sut.Awaiting(
                x => x.AskForUpdateAsync(userInvoked: false, releases, "2.0", CultureInfo.InvariantCulture))
            .Should().CompleteWithinAsync(10.Seconds());

        option.Text.Should().Be(expectedDescription);
        result.Subject.Should().Be(expectedFileName);
        await windowsManager.Received(1).ShowDialogAsync(Arg.Any<UpdateOptionsViewModel>());
        dialogs.DidNotReceive().ShowMessageBox(
            Arg.Any<string>(),
            Arg.Any<string>(),
            MessageBoxButton.OK, Arg.Any<MessageBoxImage>(),
            Arg.Any<MessageBoxResult>());
    }

    [Fact]
    public async Task AskForUpdateAsync_NoNewVersionInteractive_AppIsUpToDate()
    {
        var dialogs = Substitute.For<IDialogs>();
        var windowsManager = Substitute.For<IWindowManager>();
        var fileSystem = Substitute.For<IFileSystem>();
        var httpClient = Substitute.For<IHttpClient>();
        var processApi = Substitute.For<IProcess>();
        var sut = new ApplicationUpdate(dialogs, windowsManager, fileSystem, httpClient, processApi, null!);
        var releases = GithubReleaseExtensionTests.CreateRelease("2.0");

        var result = await sut.Awaiting(
                x => x.AskForUpdateAsync(userInvoked: true, releases, "2.0", CultureInfo.InvariantCulture))
            .Should().CompleteWithinAsync(10.Seconds());
        result.Subject.Should().BeEmpty();
        dialogs.Received(1).ShowMessageBox(
            Arg.Any<string>(),
            Arg.Any<string>(),
            MessageBoxButton.OK, Arg.Any<MessageBoxImage>(),
            Arg.Any<MessageBoxResult>());
        dialogs.DidNotReceive().ShowMessageBox(
            Arg.Any<string>(),
            Arg.Any<string>(),
            MessageBoxButton.YesNo, Arg.Any<MessageBoxImage>(),
            Arg.Any<MessageBoxResult>());
    }

    [Fact]
    public async Task AskForUpdateAsync_NoNewVersionBackground_AppIsUpToDate()
    {
        var dialogs = Substitute.For<IDialogs>();
        var windowsManager = Substitute.For<IWindowManager>();
        var fileSystem = Substitute.For<IFileSystem>();
        var httpClient = Substitute.For<IHttpClient>();
        var processApi = Substitute.For<IProcess>();
        var sut = new ApplicationUpdate(dialogs, windowsManager, fileSystem, httpClient, processApi, null!);
        var releases = GithubReleaseExtensionTests.CreateRelease("2.0");

        var result = await sut.Awaiting(
                x => x.AskForUpdateAsync(userInvoked: false, releases, "2.0", CultureInfo.InvariantCulture))
            .Should().CompleteWithinAsync(10.Seconds());
        result.Subject.Should().BeEmpty();
        dialogs.DidNotReceive().ShowMessageBox(
            Arg.Any<string>(),
            Arg.Any<string>(),
            MessageBoxButton.OK, Arg.Any<MessageBoxImage>(),
            Arg.Any<MessageBoxResult>());
        dialogs.DidNotReceive().ShowMessageBox(
            Arg.Any<string>(),
            Arg.Any<string>(),
            MessageBoxButton.YesNo, Arg.Any<MessageBoxImage>(),
            Arg.Any<MessageBoxResult>());
    }

    [Fact]
    public async Task AskForUpdateAsync_NewVersionNo_NoUpdate()
    {
        var dialogs = Substitute.For<IDialogs>();
        var windowsManager = Substitute.For<IWindowManager>();
        var fileSystem = Substitute.For<IFileSystem>();
        var httpClient = Substitute.For<IHttpClient>();
        httpClient.GetStringAsync(Arg.Any<Uri>()).Returns("<ReleaseData />");
        var processApi = Substitute.For<IProcess>();
        var sut = new ApplicationUpdate(dialogs, windowsManager, fileSystem, httpClient, processApi, null!);
        var releases = GithubReleaseExtensionTests.CreateRelease("2.1");
        dialogs.ShowMessageBox(
                Arg.Any<string>(),
                Arg.Any<string>(),
                MessageBoxButton.YesNo, Arg.Any<MessageBoxImage>(),
                Arg.Any<MessageBoxResult>())
            .Returns(MessageBoxResult.No);

        var result = await sut.Awaiting(
                x => x.AskForUpdateAsync(userInvoked: false, releases, "2.0", CultureInfo.InvariantCulture))
            .Should().CompleteWithinAsync(10.Seconds());

        result.Subject.Should().BeEmpty();
        await windowsManager.Received(1).ShowDialogAsync(Arg.Any<UpdateOptionsViewModel>());
        dialogs.DidNotReceive().ShowMessageBox(
            Arg.Any<string>(),
            Arg.Any<string>(),
            MessageBoxButton.OK, Arg.Any<MessageBoxImage>(),
            Arg.Any<MessageBoxResult>());
    }

    [Fact]
    public async Task StartUpdateProcess_NewVersionOptionSelected_StartUpdate()
    {
        var dialogs = Substitute.For<IDialogs>();
        var windowsManager = Substitute.For<IWindowManager>();
        windowsManager.ShowDialogAsync(Arg.Any<UpdateOptionsViewModel>()).Returns(true);
        windowsManager
            .When(x => x.ShowDialogAsync(Arg.Any<UpdateOptionsViewModel>()))
            .Do(x => x.Arg<UpdateOptionsViewModel>().Options[0].Command.ExecuteAsync(null));
        var fileSystem = Substitute.For<IFileSystem>();
        var httpClient = Substitute.For<IHttpClient>();
        httpClient.GetStringAsync(Arg.Any<Uri>()).Returns(
            "<ReleaseData><Release FileName=\"package-name.zip\"><EnglishDescription>eng</EnglishDescription></Release></ReleaseData>");
        var processApi = Substitute.For<IProcess>();
        processApi.Start(Arg.Any<ProcessStartInfo>())
            .Returns(Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1")));
        var sut = new ApplicationUpdate(dialogs, windowsManager, fileSystem, httpClient, processApi, null!)
        {
            WaitTimeMilliseconds = 0, StatusFilePath = "C:\\status.json", LogFilePath = "C:\\update.log"
        };
        fileSystem.FileExists("C:\\status.json").Returns(true);
        var releases = GithubReleaseExtensionTests.CreateRelease("2.1", "package-name.zip");
        dialogs.ShowMessageBox(
                Arg.Any<string>(),
                Arg.Any<string>(),
                MessageBoxButton.YesNo, Arg.Any<MessageBoxImage>(),
                Arg.Any<MessageBoxResult>())
            .Returns(MessageBoxResult.Yes);
        var result = await sut.Awaiting(
                x => x.AskForUpdateAsync(userInvoked: false, releases, "2.0", CultureInfo.InvariantCulture))
            .Should().CompleteWithinAsync(10.Seconds());
        result.Subject.Should().Be("package-name.zip");

        sut.StartUpdateProcess("package-name.zip", dryRun: false).Should().BeTrue();

        fileSystem.Received(1).WriteAllTextIntoFile(
            Arg.Is<string>(x => x.Contains(Path.GetTempPath(), StringComparison.InvariantCulture)), Arg.Any<string>());
        processApi.Received(1).Start(
            Arg.Is<ProcessStartInfo>(i =>
                i.FileName.EndsWith("powershell.exe")
                && i.Arguments.Contains("-File \"")
                && i.Arguments.Contains("-targetFolder \"")
                && i.Arguments.Contains("-assetUrl \"https://github.com/download/package-name.zip\"")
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
}
