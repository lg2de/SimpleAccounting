// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.UnitTests.Infrastructure;

using System;
using System.Collections.Generic;
using lg2de.SimpleAccounting.Infrastructure;
using lg2de.SimpleAccounting.Model;
using lg2de.SimpleAccounting.Presentation;
using Xunit;

public class RemoteAccountMatcherTests
{
    private static readonly List<AccountDefinition> Accounts =
    [
        new() { ID = 1, Name = "Müller", Type = AccountDefinitionType.Credit },
        new() { ID = 2, Name = "Stadtwerke", Type = AccountDefinitionType.Credit },
        new() { ID = 3, Name = "Müller", Type = AccountDefinitionType.Debit },
        new() { ID = 4, Name = "Porto", Type = AccountDefinitionType.Expense }
    ];

    [Fact]
    public void Assign_UniqueValueWithUnknownName_AssignedByOpenItem()
    {
        var entry = CreateEntry("Unbekannt AG", -50);
        var item = new OpenItem(2, 2025_0101, 1, "Strom", -5000);

        Assign([item], entry);

        entry.RemoteAccount!.ID.Should().Be(2);
        entry.OpenItem.Should().Be(item);
        entry.OpenItemText.Should().EndWith(" - Strom");
    }

    [Fact]
    public void Assign_OppositeDirection_NotAssigned()
    {
        var entry = CreateEntry("Unbekannt AG", 50);

        Assign([new OpenItem(2, 2025_0101, 1, "Strom", -5000)], entry);

        entry.RemoteAccount.Should().BeNull();
    }

    [Fact]
    public void Assign_SameValueInSeveralAccounts_SelectedByName()
    {
        var entry = CreateEntry("MUELLER GmbH & Co. KG Berlin", -50);

        Assign(
            [new OpenItem(2, 2025_0101, 1, "Strom", -5000), new OpenItem(1, 2025_0102, 2, "Holz", -5000)], entry);

        entry.OpenItem!.BookingId.Should().Be(2);
    }

    [Fact]
    public void Assign_SameValueInSeveralAccounts_SelectedByReference()
    {
        var entry = CreateEntry("Unbekannt AG", -50, "Rechnung RE 2025 017");

        Assign(
            [new OpenItem(1, 2025_0101, 1, "RE-2025-016", -5000), new OpenItem(2, 2025_0102, 2, "RE-2025-017", -5000)],
            entry);

        entry.OpenItem!.BookingId.Should().Be(2);
    }

    [Fact]
    public void Assign_SameValueInSeveralAccountsWithoutHint_RemainsEmpty()
    {
        var entry = CreateEntry("Unbekannt AG", -50);

        Assign(
            [new OpenItem(1, 2025_0101, 1, "Holz", -5000), new OpenItem(2, 2025_0102, 2, "Strom", -5000)], entry);

        entry.RemoteAccount.Should().BeNull();
    }

    [Fact]
    public void Assign_SameValueInSeveralAccounts_SelectedByDate()
    {
        var first = CreateEntry("Unbekannt AG", -50, day: 10);
        var second = CreateEntry("Unbekannt AG", -50, day: 20);

        Assign(
            [new OpenItem(1, 2025_0615, 1, "Holz", -5000), new OpenItem(2, 2025_0605, 2, "Strom", -5000)],
            second, first);

        first.OpenItem!.BookingId.Should().Be(2);
        second.OpenItem!.BookingId.Should().Be(1);
    }

    [Fact]
    public void Assign_MorePaymentsThanItemsWithoutHint_RemainsEmpty()
    {
        var first = CreateEntry("Unbekannt AG", -50);
        var second = CreateEntry("Andere AG", -50);

        Assign([new OpenItem(2, 2025_0101, 1, "Strom", -5000)], first, second);

        first.RemoteAccount.Should().BeNull();
        second.RemoteAccount.Should().BeNull();
    }

    [Fact]
    public void Assign_AccountAlreadySelected_ItemReserved()
    {
        var mapped = CreateEntry("Irgendwer", -50);
        mapped.RemoteAccount = Accounts[1];
        var other = CreateEntry("Unbekannt AG", -50);

        Assign([new OpenItem(2, 2025_0101, 1, "Strom", -5000)], other, mapped);

        mapped.OpenItem.Should().NotBeNull();
        other.RemoteAccount.Should().BeNull();
    }

    [Theory]
    [InlineData("Müller GmbH & Co. KG", -10, 1)]
    [InlineData("Müller GmbH & Co. KG", 10, 3)]
    [InlineData("Stadtwerke Musterstadt", -10, 2)]
    public void Assign_NoOpenItem_SelectedByNameAndDirection(string name, double value, ulong expected)
    {
        var entry = CreateEntry(name, value);

        Assign([], entry);

        entry.RemoteAccount!.ID.Should().Be(expected);
        entry.OpenItem.Should().BeNull();
    }

    [Fact]
    public void RemoteAccount_Changed_OpenItemReset()
    {
        var entry = CreateEntry("Unbekannt AG", -50);
        Assign([new OpenItem(2, 2025_0101, 1, "Strom", -5000)], entry);

        entry.RemoteAccount = Accounts[0];

        entry.OpenItem.Should().BeNull();
        entry.OpenItemText.Should().BeEmpty();
    }

    private static void Assign(IEnumerable<OpenItem> items, params ImportEntryViewModel[] entries) =>
        new RemoteAccountMatcher(Accounts, items).Assign(entries);

    private static ImportEntryViewModel CreateEntry(string name, double value, string text = "", int day = 1) =>
        new(Accounts)
        {
            Name = name,
            Value = value,
            Text = text,
            Date = new DateTime(2025, 6, day, 0, 0, 0, DateTimeKind.Local)
        };
}
