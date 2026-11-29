// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Infrastructure;

using System;

/// <summary>
///     Defines the parameters for the update script.
/// </summary>
/// <param name="ScriptPath">The path to the script file.</param>
/// <param name="AssetUrl">The URL to download the package from, not required for dry run.</param>
/// <param name="TargetFolder">The installation folder to be updated.</param>
/// <param name="ProcessId">The ID of the application process to wait for.</param>
/// <param name="ExpectedVersion">The version which is expected to be installed by the package.</param>
/// <param name="StatusFile">The path of the status file to be written by the script.</param>
/// <param name="LogFile">The path of the log file to be written by the script.</param>
/// <param name="DryRun">A value indicating whether the current installation should be re-installed.</param>
internal sealed record UpdateScriptParameters(
    string ScriptPath,
    Uri? AssetUrl,
    string TargetFolder,
    int ProcessId,
    string ExpectedVersion,
    string StatusFile,
    string LogFile,
    bool DryRun);
