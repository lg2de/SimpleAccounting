// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Model;

/// <summary>
///     Defines a single open item of a creditor or debitor account.
/// </summary>
/// <param name="Account">The identifier of the creditor or debitor account.</param>
/// <param name="Date">The date of the booking which caused the open item.</param>
/// <param name="BookingId">The identifier of the booking which caused the open item.</param>
/// <param name="Text">The text of the booking which caused the open item.</param>
/// <param name="Value">
///     The value still open.
///     It is positive for debit values (incoming payment expected)
///     and negative for credit values (outgoing payment expected).
/// </param>
internal sealed record OpenItem(ulong Account, uint Date, ulong BookingId, string Text, long Value);
