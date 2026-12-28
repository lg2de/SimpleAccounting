// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.UnitTests.Presentation;

using lg2de.SimpleAccounting.Model;
using lg2de.SimpleAccounting.Presentation;
using Xunit;

public class AccountFilterTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1")]
    [InlineData("1200")]
    [InlineData("bank")]
    [InlineData("KONTO")]
    [InlineData("über")]
    [InlineData("Überw")]
    [InlineData("24")]
    [InlineData("12 bank")]
    [InlineData(" bank  12 ")]
    public void IsMatch_MatchingText_True(string filterText)
    {
        var account = new AccountDefinition { ID = 1200, Name = "Bankkonto Überweisung 24" };

        AccountFilter.IsMatch(account, filterText).Should().BeTrue();
    }

    [Theory]
    [InlineData("200", "the number must start with the term")]
    [InlineData("12000", "the term is longer than the number")]
    [InlineData("kasse", "the name does not contain the term")]
    [InlineData("12 kasse", "all terms must match")]
    [InlineData("13 bank", "all terms must match")]
    public void IsMatch_OtherText_False(string filterText, string reason)
    {
        var account = new AccountDefinition { ID = 1200, Name = "Bankkonto Überweisung 24" };

        AccountFilter.IsMatch(account, filterText).Should().BeFalse(reason);
    }
}
