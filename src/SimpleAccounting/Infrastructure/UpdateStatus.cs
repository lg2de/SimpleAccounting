// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Infrastructure;

using System.Text.Json;

/// <summary>
///     Represents the result of the update script, written into the status file.
/// </summary>
/// <param name="Success">Gets a value indicating whether the update succeeded.</param>
/// <param name="Version">
///     Gets the version contained in the package, or the expected version if the package was not extracted.
///     It is empty if the update failed before extraction without expected version.
/// </param>
/// <param name="Message">Gets the error message in case of failure.</param>
/// <param name="LogFile">Gets the path to the log file of the update script.</param>
internal sealed record UpdateStatus(bool Success, string? Version, string? Message, string? LogFile)
{
    public static UpdateStatus? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<UpdateStatus>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
