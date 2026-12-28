// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Presentation;

using System;
using System.Globalization;
using lg2de.SimpleAccounting.Model;

/// <summary>
///     Implements the matching of accounts against the filter text entered by the user.
/// </summary>
internal static class AccountFilter
{
    /// <summary>
    ///     Checks whether the account matches all (space separated) terms of the filter text.
    /// </summary>
    /// <param name="account">The account to be checked.</param>
    /// <param name="filterText">The filter text.</param>
    /// <returns>
    ///     <c>true</c> if for each term the account number starts with or the account name contains the term.
    /// </returns>
    public static bool IsMatch(AccountDefinition account, string filterText)
    {
        var accountNumber = account.ID.ToString(CultureInfo.InvariantCulture);
        var terms = filterText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Array.TrueForAll(
            terms,
            term => accountNumber.StartsWith(term, StringComparison.Ordinal)
                    || account.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase));
    }
}
