// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.UnitTests.Model;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using lg2de.SimpleAccounting.Infrastructure;
using lg2de.SimpleAccounting.Model;
using lg2de.SimpleAccounting.UnitTests.Presentation;
using Xunit;

public class AccountingDataTests
{
    [Fact]
    public void Migrate_DataWithEmptyProperties_EmptyPropertiesRemoved()
    {
        var sut = new AccountingData
        {
            Accounts =
            [
                new AccountingDataAccountsAccountGroup
                {
                    Account =
                    [
                        new AccountDefinition { Name = "1" },
                        new AccountDefinition { Name = "2", ImportMapping = new AccountDefinitionImportMapping() },
                        new AccountDefinition
                        {
                            Name = "3",
                            ImportMapping =
                                new AccountDefinitionImportMapping { Columns = [], Patterns = [] }
                        },
                        new AccountDefinition
                        {
                            Name = "4",
                            ImportMapping = new AccountDefinitionImportMapping
                            {
                                Columns = [new AccountDefinitionImportMappingColumnsColumn { Source = "A" }],
                                Patterns =
                                [
                                    new AccountDefinitionImportMappingPatternsPattern { Expression = "A" }
                                ]
                            }
                        }
                    ]
                }
            ]
        };

        sut.Migrate().Should().BeTrue();

        var expectation = new AccountingData
        {
            Accounts =
            [
                new AccountingDataAccountsAccountGroup
                {
                    Account =
                    [
                        new AccountDefinition { Name = "1" },
                        new AccountDefinition { Name = "2" },
                        new AccountDefinition { Name = "3" },
                        new AccountDefinition
                        {
                            Name = "4",
                            ImportMapping = new AccountDefinitionImportMapping
                            {
                                Columns = [new AccountDefinitionImportMappingColumnsColumn { Source = "A" }],
                                Patterns =
                                [
                                    new AccountDefinitionImportMappingPatternsPattern { Expression = "A" }
                                ]
                            }
                        }
                    ]
                }
            ]
        };
        sut.Should().BeEquivalentTo(
            expectation,
            o => o.Excluding(info => info.Path.EndsWith(
                nameof(AccountDefinitionImportMappingPatternsPattern.Regex), StringComparison.Ordinal)));
    }

    [Fact]
    public void Migrate_Empty_Unchanged()
    {
        var sut = new AccountingData();

        sut.Migrate().Should().BeFalse("no (relevant) changes made");

        sut.Should().BeEquivalentTo(new AccountingData());
    }

    [Fact]
    public void Deserialize_EmptyAccountGroup_AccountListEmpty()
    {
        var original = new AccountingData
        {
            Accounts = [new AccountingDataAccountsAccountGroup { Name = "Empty", Account = [] }]
        };

        var sut = AccountingData.Deserialize(original.Serialize());

        sut.Accounts.Should().BeEquivalentTo([new { Name = "Empty", Account = Array.Empty<object>() }]);
    }

    [Fact]
    public void Deserialize_CurrencyWithoutShow_ShowDisabled()
    {
        var original = new AccountingData();
        string xml = original.Serialize();

        var sut = AccountingData.Deserialize(xml);

        using var _ = new AssertionScope();
        xml.Should().Contain("<Currency>€</Currency>", "the default value is not serialized");
        sut.Setup.Currency.Value.Should().Be("€");
        sut.Setup.Currency.Show.Should().BeFalse();
    }

    [Fact]
    public void Deserialize_CurrencyWithShow_ShowEnabled()
    {
        var original = new AccountingData
        {
            Setup = { Currency = new AccountingDataSetupCurrency { Value = "$", Show = true } }
        };
        string xml = original.Serialize();

        var sut = AccountingData.Deserialize(xml);

        using var _ = new AssertionScope();
        xml.Should().Contain("<Currency Show=\"true\">$</Currency>");
        sut.Setup.Currency.Value.Should().Be("$");
        sut.Setup.Currency.Show.Should().BeTrue();
    }

    [Fact]
    public void Migrate_EmptyCurrency_DefaultCurrencySet()
    {
        var sut = new AccountingData { Setup = { Currency = new AccountingDataSetupCurrency { Show = true } } };

        sut.Migrate().Should().BeTrue();

        sut.Setup.Currency.Should().BeEquivalentTo(new { Value = "€", Show = true });
    }

    [Fact]
    public void Migrate_EmptyYears_YearsNodeRemoved()
    {
        var sut = new AccountingData { Years = [] };

        sut.Migrate().Should().BeFalse("just removing the empty not is not a relevant change");

        sut.Should().BeEquivalentTo(new AccountingData());
        sut.Years.Should().BeNull();
    }

    [Fact]
    public void Migrate_ObsoleteYears_YearsMigratedToJournal()
    {
        var sut = new AccountingData
        {
            Years =
            [
                new AccountingDataYearsYear { Name = 2001, DateStart = 2001_0101, DateEnd = 2001_1231, Closed = true },

                new AccountingDataYearsYear { Name = 2002, DateStart = 2002_0101, DateEnd = 2002_1231, Closed = false }
            ]
        };

        sut.Migrate().Should().BeTrue();

        var expectation = new
        {
            Journal = new[]
            {
                new { Year = "2001", DateStart = 2001_0101, DateEnd = 2001_1231, Closed = true },
                new { Year = "2002", DateStart = 2002_0101, DateEnd = 2002_1231, Closed = false }
            }
        };
        sut.Should().BeEquivalentTo(expectation);
    }

    [Fact]
    public void SafeGetLatest_EmptyList_BookingsInitialized()
    {
        var sut = new List<AccountingDataJournal>();

        var latest = sut.GetOrCreateLatest(DateTime.Today);

        latest.Booking.Should().BeEmpty();
    }

    [Fact]
    public void SafeGetLatest_MissingBookings_BookingsInitialized()
    {
        var sut = new List<AccountingDataJournal> { new() { Year = "Year" } };

        var latest = sut.GetOrCreateLatest(DateTime.Today);

        latest.Booking.Should().BeEmpty();
    }

    [CulturedFact(["en"])]
    public void CloseYear_SampleDataEnglish_AllRelevantDataCorrect()
    {
        var sut = Samples.SampleProject;
        var currentYear = sut.Journal[^1];
        currentYear.Booking.AddRange(Samples.SampleBookings);
        var carryforwardAccount =
            sut.AllAccounts.First(x => x is { Active: true, Type: AccountDefinitionType.Carryforward });

        sut.CloseYear(currentYear, carryforwardAccount, OpeningTextOption.Numbered);

        var newYear = sut.Journal[^1];
        newYear.Should().NotBeEquivalentTo(currentYear);
        currentYear.Closed.Should().BeTrue();
        newYear.Closed.Should().BeFalse();
        newYear.Booking.Should().BeEquivalentTo(
        [
            new
            {
                ID = 1,
                Opening = true,
                Credit = new[] { new { Account = Samples.Carryforward, Text = "Opening balance 1", Value = 65100 } },
                Debit = new[] { new { Account = Samples.BankAccount, Text = "Opening balance 1", Value = 65100 } }
            },
            new
            {
                ID = 2,
                Opening = true,
                Credit = new[] { new { Account = Samples.BankCredit, Text = "Opening balance 2", Value = 260000 } },
                Debit = new[] { new { Account = Samples.Carryforward, Text = "Opening balance 2", Value = 260000 } }
            },
            new
            {
                ID = 3,
                Opening = true,
                Credit = new[] { new { Account = Samples.Carryforward, Text = "Opening balance 3", Value = 9900 } },
                Debit = new[] { new { Account = Samples.FriendsDebit, Text = "Opening balance 3", Value = 9900 } }
            }
        ]);
    }

    [CulturedFact(["de"])]
    [SuppressMessage("ReSharper", "StringLiteralTypo", Justification = "german test text")]
    public void CloseYear_SampleDataGerman_TextCorrect()
    {
        var sut = Samples.SampleProject;
        var currentYear = sut.Journal[^1];
        currentYear.Booking.AddRange(Samples.SampleBookings);
        var carryforwardAccount =
            sut.AllAccounts.First(x => x is { Active: true, Type: AccountDefinitionType.Carryforward });

        sut.CloseYear(currentYear, carryforwardAccount, OpeningTextOption.Numbered);

        var newYear = sut.Journal[^1];
        newYear.Should().NotBeEquivalentTo(currentYear);
        currentYear.Closed.Should().BeTrue();
        newYear.Closed.Should().BeFalse();
        newYear.Booking.Should().BeEquivalentTo(
        [
            new
            {
                ID = 1,
                Credit = new[] { new { Account = 990, Text = "Eröffnungsbetrag 1" } },
                Debit = new[] { new { Account = 100, Text = "Eröffnungsbetrag 1" } }
            },
            new
            {
                ID = 2,
                Credit = new[] { new { Account = 5000, Text = "Eröffnungsbetrag 2" } },
                Debit = new[] { new { Account = 990, Text = "Eröffnungsbetrag 2" } }
            },
            new
            {
                ID = 3,
                Credit = new[] { new { Account = 990, Text = "Eröffnungsbetrag 3" } },
                Debit = new[] { new { Account = 6000, Text = "Eröffnungsbetrag 3" } }
            }
        ]);
    }

    [CulturedFact(["fr"])]
    [SuppressMessage("ReSharper", "StringLiteralTypo", Justification = "french test text")]
    public void CloseYear_SampleDataFrench_TextCorrect()
    {
        var sut = Samples.SampleProject;
        var currentYear = sut.Journal[^1];
        currentYear.Booking.AddRange(Samples.SampleBookings);
        var carryforwardAccount =
            sut.AllAccounts.First(x => x is { Active: true, Type: AccountDefinitionType.Carryforward });

        sut.CloseYear(currentYear, carryforwardAccount, OpeningTextOption.Numbered);

        var newYear = sut.Journal[^1];
        newYear.Should().NotBeEquivalentTo(currentYear);
        currentYear.Closed.Should().BeTrue();
        newYear.Closed.Should().BeFalse();
        newYear.Booking.Should().BeEquivalentTo(
        [
            new
            {
                ID = 1,
                Credit = new[] { new { Account = 990, Text = "Solde d'ouverture 1" } },
                Debit = new[] { new { Account = 100, Text = "Solde d'ouverture 1" } }
            },
            new
            {
                ID = 2,
                Credit = new[] { new { Account = 5000, Text = "Solde d'ouverture 2" } },
                Debit = new[] { new { Account = 990, Text = "Solde d'ouverture 2" } }
            },
            new
            {
                ID = 3,
                Credit = new[] { new { Account = 990, Text = "Solde d'ouverture 3" } },
                Debit = new[] { new { Account = 6000, Text = "Solde d'ouverture 3" } }
            }
        ]);
    }

    [CulturedFact(["en"])]
    public void CloseYear_TextOptionAccountName_TextCorrect()
    {
        var sut = Samples.SampleProject;
        var currentYear = sut.Journal[^1];
        currentYear.Booking.AddRange(Samples.SampleBookings);
        var carryforwardAccount =
            sut.AllAccounts.First(x => x is { Active: true, Type: AccountDefinitionType.Carryforward });

        sut.CloseYear(currentYear, carryforwardAccount, OpeningTextOption.AccountName);

        var newYear = sut.Journal[^1];
        newYear.Should().NotBeEquivalentTo(currentYear);
        currentYear.Closed.Should().BeTrue();
        newYear.Closed.Should().BeFalse();
        newYear.Booking.Should().BeEquivalentTo(
        [
            new
            {
                ID = 1,
                Credit = new[] { new { Account = 990, Text = "Opening balance Bank account" } },
                Debit = new[] { new { Account = 100, Text = "Opening balance Bank account" } }
            },
            new
            {
                ID = 2,
                Credit = new[] { new { Account = 5000, Text = "Opening balance Bank credit" } },
                Debit = new[] { new { Account = 990, Text = "Opening balance Bank credit" } }
            },
            new
            {
                ID = 3,
                Credit = new[] { new { Account = 990, Text = "Opening balance Friends debit" } },
                Debit = new[] { new { Account = 6000, Text = "Opening balance Friends debit" } }
            }
        ]);
    }

    [Fact]
    public void CloseYear_JournalWithInvalidBookings_EntryIgnored()
    {
        var sut = new AccountingData
        {
            Accounts =
            [
                new AccountingDataAccountsAccountGroup
                {
                    Account =
                    [
                        new AccountDefinition { ID = 100, Type = AccountDefinitionType.Asset },
                        new AccountDefinition { ID = 999, Type = AccountDefinitionType.Carryforward }
                    ]
                }
            ],
            Journal = [new AccountingDataJournal { Booking = null, DateStart = 2020_0101, DateEnd = 2020_1231 }]
        };

        sut.CloseYear(sut.Journal[^1], sut.Accounts[^1].Account[^1], OpeningTextOption.Numbered);

        sut.Journal[0].Closed.Should().BeTrue();
        sut.Journal[^1].Closed.Should().BeFalse();
    }

    [Fact]
    public void XsiSchemaLocation_DefaultConstructor_DefaultValue()
    {
        var sut = new AccountingData();

        sut.xsiSchemaLocation.Should().Be(AccountingData.DefaultXsiSchemaLocation);
    }

    [Fact]
    public void XsiSchemaLocation_SetDifferentValue_DefaultValue()
    {
        var sut = new AccountingData { xsiSchemaLocation = "foo" };

        sut.xsiSchemaLocation.Should().Be(AccountingData.DefaultXsiSchemaLocation);
    }
}
