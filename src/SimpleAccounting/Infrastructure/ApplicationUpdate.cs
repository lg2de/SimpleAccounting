// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Infrastructure;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using Caliburn.Micro;
using lg2de.SimpleAccounting.Abstractions;
using lg2de.SimpleAccounting.Extensions;
using lg2de.SimpleAccounting.Model;
using lg2de.SimpleAccounting.Presentation;
using lg2de.SimpleAccounting.Properties;
using Octokit;

/// <summary>
///     Implements the application update.
/// </summary>
[SuppressMessage(
    "Major Code Smell", "S1200:Classes should not be coupled to too many other classes",
    Justification = "Only interfaces and github API DTOs are referenced.")]
internal class ApplicationUpdate : IApplicationUpdate
{
    private readonly IDialogs dialogs;
    private readonly IWindowManager windowManager;
    private readonly IFileSystem fileSystem;
    private readonly IHttpClient httpClient;
    private readonly IProcess process;
    private readonly IClipboard clipboard;

    private Release? newRelease;

    public ApplicationUpdate(
        IDialogs dialogs, IWindowManager windowManager, IFileSystem fileSystem, IHttpClient httpClient,
        IProcess process, IClipboard clipboard)
    {
        this.dialogs = dialogs;
        this.windowManager = windowManager;
        this.fileSystem = fileSystem;
        this.httpClient = httpClient;
        this.process = process;
        this.clipboard = clipboard;
    }

    internal const string ScriptResourceName = "lg2de.SimpleAccounting.Scripts.UpdateApplication.ps1";

    internal static string PowerShellPath => Environment.ExpandEnvironmentVariables(
        @"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe");

    internal int WaitTimeMilliseconds { get; init; } = 5000;

    internal string StatusFilePath { get; init; } =
        Path.Combine(Path.GetTempPath(), "SimpleAccounting-UpdateStatus.json");

    internal string LogFilePath { get; init; } = Path.Combine(Path.GetTempPath(), "SimpleAccounting-Update.log");

    internal static string BuildScriptArguments(UpdateScriptParameters parameters)
    {
        var arguments = new List<string>
        {
            "-NoProfile",
            "-NonInteractive",
            "-ExecutionPolicy Bypass",
            $"-File \"{parameters.ScriptPath}\""
        };

        if (parameters.AssetUrl != null)
        {
            arguments.Add($"-assetUrl \"{parameters.AssetUrl.AbsoluteUri}\"");
        }

        arguments.AddRange(
        [
            $"-targetFolder \"{parameters.TargetFolder}\"",
            $"-processId {parameters.ProcessId}",
            $"-statusFile \"{parameters.StatusFile}\"",
            $"-logFile \"{parameters.LogFile}\"",
            $"-dryRun {(parameters.DryRun ? "1" : "0")}"
        ]);

        if (!string.IsNullOrEmpty(parameters.ExpectedVersion))
        {
            // Windows PowerShell drops empty arguments, so we must not pass it at all.
            arguments.Add($"-expectedVersion \"{parameters.ExpectedVersion}\"");
        }

        return string.Join(" ", arguments);
    }

    public async Task<string> GetUpdatePackageAsync(bool userInvoked, string currentVersion, CultureInfo cultureInfo)
    {
        IReadOnlyList<Release> releases = await this.GetAllReleasesAsync();
        return releases.Any()
            ? await this.AskForUpdateAsync(userInvoked, releases, currentVersion, cultureInfo)
            : string.Empty;
    }

    public bool StartUpdateProcess(string packageName, bool dryRun)
    {
        // load script from resources and write into a temporary file
        var stream = this.GetType().Assembly.GetManifestResourceStream(ScriptResourceName);
        if (stream == null)
        {
            // script wasn't found :(
            return false;
        }

        using var reader = new StreamReader(stream);
        var script = reader.ReadToEnd();
        string scriptPath = Path.Combine(Path.GetTempPath(), "UpdateApplication.ps1");
        this.fileSystem.WriteAllTextIntoFile(scriptPath, script);

        // a status file of a previous update must not be reported again
        if (this.fileSystem.FileExists(this.StatusFilePath))
        {
            this.fileSystem.FileDelete(this.StatusFilePath);
        }

        // select the new version, for dry run the current version is re-installed
        var asset = this.newRelease?.Assets.FirstOrDefault(x => x.Name == packageName);
        string expectedVersion = dryRun
            ? this.GetType().GetInformationalVersion()
            : this.newRelease?.TagName ?? string.Empty;
        var parameters = new UpdateScriptParameters(
            scriptPath,
            asset == null ? null : new Uri(asset.BrowserDownloadUrl),
            Path.GetDirectoryName(this.GetType().Assembly.Location)!,
            Environment.ProcessId,
            expectedVersion,
            this.StatusFilePath,
            this.LogFilePath,
            dryRun);
        var info = new ProcessStartInfo(PowerShellPath, BuildScriptArguments(parameters));
        using var updateProcess = this.process.Start(info);
        if (updateProcess != null && !updateProcess.WaitForExit(this.WaitTimeMilliseconds))
        {
            // The script is running and waiting for this application to exit.
            // The result of the update will be reported after restart, see ReportLastUpdateResult.
            return true;
        }

        // The script exited before this application - it failed.
        var status = this.TryReadStatus();
        var message = string.Format(
            CultureInfo.CurrentUICulture, Resources.Update_ProcessFailedX3, updateProcess?.ExitCode ?? -1,
            status?.Message ?? string.Empty, this.LogFilePath);
        this.dialogs.ShowMessageBox(message, Resources.Header_CheckForUpdates, icon: MessageBoxImage.Error);
        return false;
    }

    public void ReportLastUpdateResult()
    {
        var status = this.TryReadStatus();
        if (status == null)
        {
            return;
        }

        if (status.Success)
        {
            this.dialogs.ShowMessageBox(
                string.Format(CultureInfo.CurrentUICulture, Resources.Update_SucceededX1, status.Version),
                Resources.Header_CheckForUpdates, icon: MessageBoxImage.Information);
            return;
        }

        this.dialogs.ShowMessageBox(
            string.Format(
                CultureInfo.CurrentUICulture, Resources.Update_FailedX3, status.Version, status.Message,
                status.LogFile ?? this.LogFilePath),
            Resources.Header_CheckForUpdates, icon: MessageBoxImage.Error);
    }

    [SuppressMessage(
        "Minor Code Smell", "S2221:\"Exception\" should not be caught when not required by called methods",
        Justification = "catch exceptions from external library")]
    internal async Task<IReadOnlyList<Release>> GetAllReleasesAsync()
    {
        try
        {
            var queryTask = Task.Run(async () =>
            {
                var productInformation = new ProductHeaderValue(Defines.ProjectName);
                var client = new GitHubClient(productInformation);

                var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
                if (!string.IsNullOrEmpty(token))
                {
                    client.Credentials = new Credentials(token);
                }

                return await client.Repository.Release.GetAll(Defines.OrganizationName, Defines.ProjectName);
            });
            return await queryTask;
        }
        catch (Exception exception)
        {
            var vm = new ErrorMessageViewModel(this.process, this.clipboard)
            {
                DisplayName = Resources.Header_CheckForUpdates,
                Introduction = Resources.Update_QueryVersionsFailed,
                ErrorMessage = exception.Message,
                CallStack = exception.StackTrace ?? string.Empty
            };
            await this.windowManager.ShowDialogAsync(vm);
            return new List<Release>();
        }
    }

    [SuppressMessage("Minor Code Smell", "S1075:URIs should not be hardcoded", Justification = "Checked.")]
    internal async Task<string> AskForUpdateAsync(
        bool userInvoked, IEnumerable<Release> releases, string currentVersion, CultureInfo cultureInfo)
    {
        this.newRelease = releases.GetNewRelease(currentVersion);
        string caption = Resources.Header_CheckForUpdates;
        if (this.newRelease == null)
        {
            if (userInvoked)
            {
                this.dialogs.ShowMessageBox(Resources.Update_UpToDate, caption);
            }

            return string.Empty;
        }

        string releaseDataXml;
        try
        {
            releaseDataXml = await this.httpClient.GetStringAsync(
                new Uri("https://lg2de.github.io/SimpleAccounting/ReleaseData.xml"));
        }
        catch (HttpRequestException exception)
        {
            this.dialogs.ShowMessageBox(exception.Message, caption, icon: MessageBoxImage.Error);
            return string.Empty;
        }

        var releaseData = ReleaseData.Deserialize(releaseDataXml);
        var releaseMap = releaseData.Releases?.ToDictionary(
            x => x.FileName?.ToUpperInvariant() ?? "<unknown>",
            x => cultureInfo.Parent.TwoLetterISOLanguageName == "de" ? x.GermanDescription : x.EnglishDescription);
        var vm = new UpdateOptionsViewModel(
            string.Format(cultureInfo, Resources.Question_UpdateToVersionX, this.newRelease.TagName))
        {
            DisplayName = caption
        };
        string selectedPackage = string.Empty;
        foreach (string assetName in this.newRelease.Assets.Select(x => x.Name))
        {
            vm.AddOption(
                releaseMap?.GetValueOrDefault(assetName.ToUpperInvariant(), assetName) ?? "<unknown>",
                new AsyncCommand(() =>
                {
                    selectedPackage = assetName;
                    return vm.TryCloseAsync(dialogResult: true);
                }));
        }

        var result = await this.windowManager.ShowDialogAsync(vm);
        return result == true ? selectedPackage : string.Empty;
    }

    /// <summary>
    ///     Reads and deletes the status file written by the update script.
    /// </summary>
    private UpdateStatus? TryReadStatus()
    {
        if (!this.fileSystem.FileExists(this.StatusFilePath))
        {
            return null;
        }

        try
        {
            return UpdateStatus.Parse(this.fileSystem.ReadAllTextFromFile(this.StatusFilePath));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try
            {
                this.fileSystem.FileDelete(this.StatusFilePath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // ignore, the status may be reported again
            }
        }
    }
}
