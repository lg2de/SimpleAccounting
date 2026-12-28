// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.UnitTests.Model;

using System.Linq;
using lg2de.SimpleAccounting.Infrastructure;
using lg2de.SimpleAccounting.Model;
using Xunit;

public class OpenItemsCalculatorTests
{
    private const ulong Bank = 100;
    private const ulong Expense = 600;
    private const ulong Carryforward = 990;
    private const ulong Creditor = 7000;
    private const ulong Debitor = 8000;

    [Fact]
    public void Calculate_InvoicesWithoutPayment_AllOpenWithDirection()
    {
        var data = CreateData(
            Book(1, 2025_0110, Expense, Creditor, 5000), Book(2, 2025_0111, Debitor, Expense, 7000));

        OpenItemsCalculator.Calculate(data, data.Journal[0]).Should().BeEquivalentTo(
        [
            new OpenItem(Creditor, 2025_0110, 1, "Text 1", -5000),
            new OpenItem(Debitor, 2025_0111, 2, "Text 2", 7000)
        ]);
    }

    [Fact]
    public void Calculate_PaymentWithSameValue_MatchingInvoiceSettled()
    {
        var data = CreateData(
            Book(1, 2025_0110, Expense, Creditor, 5000),
            Book(2, 2025_0111, Expense, Creditor, 3000),
            Book(3, 2025_0112, Creditor, Bank, 3000));

        OpenItemsCalculator.Calculate(data, data.Journal[0]).Should().BeEquivalentTo(
            [new { BookingId = 1, Value = -5000 }]);
    }

    [Fact]
    public void Calculate_PartialPayment_OldestInvoiceReduced()
    {
        var data = CreateData(
            Book(1, 2025_0110, Expense, Creditor, 5000),
            Book(2, 2025_0111, Expense, Creditor, 3000),
            Book(3, 2025_0112, Creditor, Bank, 6000));

        OpenItemsCalculator.Calculate(data, data.Journal[0]).Should().BeEquivalentTo(
            [new { BookingId = 2, Value = -2000 }]);
    }

    [Fact]
    public void Calculate_YearClosed_IndividualItemsOfPreviousYearKept()
    {
        var data = CreateData(
            Book(1, 2025_0110, Expense, Creditor, 5000), Book(2, 2025_0111, Expense, Creditor, 3000));
        var newYear = data.CloseYear(
            data.Journal[0], data.AllAccounts.Single(x => x.ID == Carryforward), OpeningTextOption.Numbered);
        newYear.Booking.Add(Book(2, 2026_0105, Creditor, Bank, 5000));

        OpenItemsCalculator.Calculate(data, newYear).Should().BeEquivalentTo(
            [new { BookingId = 2, Date = 2025_0111, Value = -3000 }]);
    }

    [Fact]
    public void Calculate_OpeningInconsistentToPreviousYear_OpeningUsed()
    {
        var data = CreateData(Book(1, 2025_0110, Expense, Creditor, 5000));
        var newYear = data.CloseYear(
            data.Journal[0], data.AllAccounts.Single(x => x.ID == Carryforward), OpeningTextOption.Numbered);
        data.Journal[0].Booking.Add(Book(2, 2025_0111, Expense, Creditor, 3000));

        OpenItemsCalculator.Calculate(data, newYear).Should().BeEquivalentTo(
            [new { BookingId = 1, Date = 2026_0101, Value = -5000 }]);
    }

    private static AccountingDataJournalBooking Book(ulong id, uint date, ulong debit, ulong credit, long value) =>
        new()
        {
            ID = id,
            Date = date,
            Debit = [new BookingValue { Account = debit, Text = $"Text {id}", Value = value }],
            Credit = [new BookingValue { Account = credit, Text = $"Text {id}", Value = value }]
        };

    private static AccountingData CreateData(params AccountingDataJournalBooking[] bookings) =>
        new()
        {
            Accounts =
            [
                new AccountingDataAccountsAccountGroup
                {
                    Account =
                    [
                        new AccountDefinition { ID = Bank, Name = "Bank", Type = AccountDefinitionType.Asset },
                        new AccountDefinition { ID = Expense, Name = "Any", Type = AccountDefinitionType.Expense },
                        new AccountDefinition
                        {
                            ID = Carryforward, Name = "Carry", Type = AccountDefinitionType.Carryforward
                        },
                        new AccountDefinition { ID = Creditor, Name = "C", Type = AccountDefinitionType.Credit },
                        new AccountDefinition { ID = Debitor, Name = "D", Type = AccountDefinitionType.Debit }
                    ]
                }
            ],
            Journal =
            [
                new AccountingDataJournal
                {
                    Year = "2025", DateStart = 2025_0101, DateEnd = 2025_1231, Booking = [.. bookings]
                }
            ]
        };
}
