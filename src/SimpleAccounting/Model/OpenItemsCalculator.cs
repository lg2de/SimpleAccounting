// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Model;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
///     Implements the calculation of open items for all creditor and debitor accounts based on the journal.
/// </summary>
/// <remarks>
///     The sum of the open items of an account is always equal to the balance of the account.
/// </remarks>
internal static class OpenItemsCalculator
{
    /// <summary>
    ///     Calculates the items being open at the end of the specified journal.
    /// </summary>
    public static IReadOnlyList<OpenItem> Calculate(AccountingData data, AccountingDataJournal journal)
    {
        var journals = data.Journal
            .Where(x => x.DateStart <= journal.DateStart)
            .OrderBy(x => x.DateStart)
            .ToList();
        return data.AllAccounts
            .Where(x => x.Type is AccountDefinitionType.Credit or AccountDefinitionType.Debit)
            .SelectMany(x => CalculateAccount(x.ID, journals))
            .ToList();
    }

    private static List<OpenItem> CalculateAccount(ulong account, IEnumerable<AccountingDataJournal> journals)
    {
        var openItems = new List<OpenItem>();
        foreach (var bookings in journals.Select(x => x.Booking ?? []))
        {
            var openings = GetItems(account, bookings.Where(x => x.Opening));

            // The opening booking contains the balance only.
            // So, continue with the individual items of the previous year if they are consistent.
            if (openItems.Sum(x => x.Value) != openings.Sum(x => x.Value))
            {
                openItems = openings;
            }

            openItems.AddRange(GetItems(account, bookings.Where(x => !x.Opening)));
            openItems = SettleByAge(SettleByValue(openItems));
        }

        return openItems;
    }

    private static List<OpenItem> GetItems(ulong account, IEnumerable<AccountingDataJournalBooking> bookings)
    {
        return bookings
            .OrderBy(x => x.Date).ThenBy(x => x.ID)
            .SelectMany(
                booking => booking.Debit.Where(x => x.Account == account).Select(x => ToItem(booking, x, x.Value))
                    .Concat(
                        booking.Credit.Where(x => x.Account == account).Select(x => ToItem(booking, x, -x.Value))))
            .Where(x => x.Value != 0)
            .ToList();

        OpenItem ToItem(AccountingDataJournalBooking booking, BookingValue entry, long value) =>
            new(account, booking.Date, booking.ID, entry.Text ?? string.Empty, value);
    }

    /// <summary>
    ///     Settles items with exactly the opposite value, oldest first.
    /// </summary>
    private static List<OpenItem> SettleByValue(List<OpenItem> items)
    {
        var result = new List<OpenItem>();
        foreach (var item in items)
        {
            var index = result.FindIndex(x => x.Value == -item.Value);
            if (index >= 0)
            {
                result.RemoveAt(index);
            }
            else
            {
                result.Add(item);
            }
        }

        return result;
    }

    /// <summary>
    ///     Settles the items partially, oldest first. All remaining items are at the same side.
    /// </summary>
    private static List<OpenItem> SettleByAge(List<OpenItem> items)
    {
        var balance = items.Sum(x => x.Value);
        var side = Math.Sign(balance);
        var toSettle = items.Where(x => Math.Sign(x.Value) != side).Sum(x => Math.Abs(x.Value));

        var result = new List<OpenItem>();
        foreach (var item in items.Where(x => Math.Sign(x.Value) == side))
        {
            var settled = Math.Min(toSettle, Math.Abs(item.Value));
            toSettle -= settled;
            if (settled < Math.Abs(item.Value))
            {
                result.Add(item with { Value = item.Value - side * settled });
            }
        }

        return result;
    }
}
