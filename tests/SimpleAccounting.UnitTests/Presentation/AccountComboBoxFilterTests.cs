// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.UnitTests.Presentation;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using lg2de.SimpleAccounting.Model;
using lg2de.SimpleAccounting.Presentation;
using Xunit;

public sealed class AccountComboBoxFilterTests : IDisposable
{
    private readonly List<AccountDefinition> accounts =
    [
        new() { ID = 100, Name = "Kasse" },
        new() { ID = 120, Name = "Bank Giro" },
        new() { ID = 130, Name = "Bank Depot" },
        new() { ID = 400, Name = "Gehalt" }
    ];

    private readonly List<Window> windows = [];

    public void Dispose()
    {
        this.windows.ForEach(x => x.Close());
    }

    [WpfFact]
    public void TextInput_DropDownOpen_OnlyMatchingAccountsVisible()
    {
        var comboBox = this.CreateOpenComboBox();
        var sut = AccountComboBoxFilter.GetInstance(comboBox);

        var handled = EnterText(comboBox, "b") && EnterText(comboBox, "ank");

        using var _ = new AssertionScope();
        handled.Should().BeTrue();
        sut.FilterText.Should().Be("bank");
        sut.IsFilterVisible.Should().BeTrue();
        sut.IsNoMatchVisible.Should().BeFalse();
        GetVisibleAccounts(comboBox).Should().Equal(120, 130);
    }

    [WpfFact]
    public void TextInput_DropDownOpen_FirstMatchHighlightedButSelectionUnchanged()
    {
        var comboBox = this.CreateOpenComboBox();

        EnterText(comboBox, "bank");

        using var _ = new AssertionScope();
        GetHighlightedAccounts(comboBox).Should().Equal(120);
        comboBox.SelectedIndex.Should().Be(3);
        comboBox.SelectedValue.Should().Be(400ul);
    }

    [WpfFact]
    public void TextInput_SharedAccounts_OtherControlNotFiltered()
    {
        var other = this.CreateOpenComboBox();
        var comboBox = this.CreateOpenComboBox();
        other.IsDropDownOpen = true;
        comboBox.IsDropDownOpen = true;

        EnterText(comboBox, "bank");

        using var _ = new AssertionScope();
        other.Items.Count.Should().Be(4);
        other.SelectedIndex.Should().Be(3);
        AccountComboBoxFilter.GetInstance(other).FilterText.Should().BeEmpty();
        GetVisibleAccounts(other).Should().Equal(100, 120, 130, 400);
    }

    [WpfFact]
    public void TextInput_DropDownClosed_NotFiltered()
    {
        var comboBox = this.CreateOpenComboBox();
        CloseDropDown(comboBox);

        EnterText(comboBox, "b");

        var sut = AccountComboBoxFilter.GetInstance(comboBox);
        using var _ = new AssertionScope();
        sut.FilterText.Should().BeEmpty();
        sut.IsFilterVisible.Should().BeFalse();
    }

    [WpfTheory]
    [InlineData("")]
    [InlineData("\b")]
    [InlineData("\u001b")]
    public void TextInput_NoPrintableText_Ignored(string text)
    {
        var comboBox = this.CreateOpenComboBox();

        EnterText(comboBox, text);

        AccountComboBoxFilter.GetInstance(comboBox).FilterText.Should().BeEmpty();
    }

    [WpfFact]
    public void TextInput_SpaceOnly_HighlightedAccountUnchanged()
    {
        var comboBox = this.CreateOpenComboBox();
        var highlighted = GetHighlightedAccounts(comboBox);

        EnterText(comboBox, " ");

        using var _ = new AssertionScope();
        GetVisibleAccounts(comboBox).Should().Equal(100, 120, 130, 400);
        GetHighlightedAccounts(comboBox).Should().Equal(highlighted);
    }

    [WpfFact]
    public void Enter_FilteredAccounts_FirstMatchSelectedAndFilterReset()
    {
        var comboBox = this.CreateOpenComboBox();
        EnterText(comboBox, "bank");

        PressKey(comboBox, Key.Enter);

        using var _ = new AssertionScope();
        comboBox.IsDropDownOpen.Should().BeFalse();
        comboBox.SelectedValue.Should().Be(120ul);
    }

    [WpfFact]
    public void Enter_NavigatedInFilteredAccounts_HiddenAccountsSkipped()
    {
        var comboBox = this.CreateOpenComboBox();
        EnterText(comboBox, "a");
        EnterText(comboBox, "n");

        PressKey(comboBox, Key.Down);
        PressKey(comboBox, Key.Down);
        PressKey(comboBox, Key.Enter);

        comboBox.SelectedValue.Should().Be(130ul);
    }

    [WpfTheory]
    [InlineData(Key.Enter)]
    [InlineData(Key.F4)]
    public void ClosingKey_NoMatch_HiddenAccountNotSelected(Key key)
    {
        var comboBox = this.CreateOpenComboBox();
        var sut = AccountComboBoxFilter.GetInstance(comboBox);
        EnterText(comboBox, "bank");
        EnterText(comboBox, "x");

        PressKey(comboBox, key);

        using var _ = new AssertionScope();
        sut.IsNoMatchVisible.Should().BeTrue();
        GetVisibleAccounts(comboBox).Should().BeEmpty();
        comboBox.IsDropDownOpen.Should().BeTrue();
        comboBox.SelectedValue.Should().Be(400ul);
    }

    [WpfFact]
    public void Backspace_FilteredAccounts_LastCharacterRemoved()
    {
        var comboBox = this.CreateOpenComboBox();
        var sut = AccountComboBoxFilter.GetInstance(comboBox);
        EnterText(comboBox, "13");

        PressKey(comboBox, Key.Back);

        using (new AssertionScope())
        {
            sut.FilterText.Should().Be("1");
            GetVisibleAccounts(comboBox).Should().Equal(100, 120, 130);
        }

        PressKey(comboBox, Key.Back);

        using (new AssertionScope())
        {
            sut.FilterText.Should().BeEmpty();
            sut.IsFilterVisible.Should().BeFalse();
            GetVisibleAccounts(comboBox).Should().Equal(100, 120, 130, 400);
        }
    }

    [WpfFact]
    public void Escape_FilteredAccounts_FilterResetBeforeClosing()
    {
        var comboBox = this.CreateOpenComboBox();
        var sut = AccountComboBoxFilter.GetInstance(comboBox);
        EnterText(comboBox, "bank");

        PressKey(comboBox, Key.Escape);

        using (new AssertionScope())
        {
            sut.FilterText.Should().BeEmpty();
            comboBox.IsDropDownOpen.Should().BeTrue();
            GetVisibleAccounts(comboBox).Should().Equal(100, 120, 130, 400);
        }

        PressKey(comboBox, Key.Escape);

        using (new AssertionScope())
        {
            comboBox.IsDropDownOpen.Should().BeFalse();
            comboBox.SelectedValue.Should().Be(400ul);
        }
    }

    [WpfFact]
    public void DropDownClosed_FilteredAccounts_FilterReset()
    {
        var comboBox = this.CreateOpenComboBox();
        var sut = AccountComboBoxFilter.GetInstance(comboBox);
        EnterText(comboBox, "bank");
        CloseDropDown(comboBox);

        using var _ = new AssertionScope();
        sut.FilterText.Should().BeEmpty();
        sut.IsFilterVisible.Should().BeFalse();
        GetVisibleAccounts(comboBox).Should().Equal(100, 120, 130, 400);
        comboBox.SelectedValue.Should().Be(400ul);
    }

    [WpfFact]
    public void IsEnabled_Disabled_FilterResetAndDetached()
    {
        var comboBox = this.CreateOpenComboBox();
        EnterText(comboBox, "bank");

        AccountComboBoxFilter.SetIsEnabled(comboBox, false);
        EnterText(comboBox, "bank");

        using var _ = new AssertionScope();
        AccountComboBoxFilter.GetIsEnabled(comboBox).Should().BeFalse();
        AccountComboBoxFilter.GetInstance(comboBox).Should().BeNull();
        GetVisibleAccounts(comboBox).Should().Equal(100, 120, 130, 400);
    }

    [WpfFact]
    public void IsEnabled_OtherControl_Ignored()
    {
        var textBox = new TextBox();

        AccountComboBoxFilter.SetIsEnabled(textBox, true);

        AccountComboBoxFilter.GetInstance(textBox).Should().BeNull();
    }

    private static bool EnterText(ComboBox comboBox, string text)
    {
        var composition = new TextComposition(InputManager.Current, comboBox, text);
        var eventArgs = new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
        {
            RoutedEvent = TextCompositionManager.PreviewTextInputEvent
        };
        comboBox.RaiseEvent(eventArgs);
        comboBox.UpdateLayout();
        return eventArgs.Handled;
    }

    private static void PressKey(ComboBox comboBox, Key key)
    {
        if (!Raise(Keyboard.PreviewKeyDownEvent))
        {
            Raise(Keyboard.KeyDownEvent);
        }

        comboBox.UpdateLayout();

        bool Raise(RoutedEvent routedEvent)
        {
            var source = PresentationSource.FromVisual(comboBox);
            var eventArgs = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = routedEvent };
            comboBox.RaiseEvent(eventArgs);
            return eventArgs.Handled;
        }
    }

    private static void CloseDropDown(ComboBox comboBox)
    {
        var closed = false;
        comboBox.DropDownClosed += (_, _) => closed = true;
        comboBox.IsDropDownOpen = false;

        // The event may be raised delayed because of the animation.
        var timeout = DateTime.UtcNow.AddSeconds(10);
        while (!closed && DateTime.UtcNow < timeout)
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    private static ulong[] GetVisibleAccounts(ComboBox comboBox)
    {
        return GetAccounts(comboBox, x => x.Visibility == Visibility.Visible);
    }

    private static ulong[] GetHighlightedAccounts(ComboBox comboBox)
    {
        return GetAccounts(comboBox, x => x.IsHighlighted);
    }

    private static ulong[] GetAccounts(ComboBox comboBox, Func<ComboBoxItem, bool> predicate)
    {
        return comboBox.Items.Cast<AccountDefinition>()
            .Where(x => predicate((ComboBoxItem)comboBox.ItemContainerGenerator.ContainerFromItem(x)))
            .Select(x => x.ID)
            .ToArray();
    }

    private ComboBox CreateOpenComboBox()
    {
        var comboBox = new ComboBox
        {
            ItemsSource = this.accounts,
            DisplayMemberPath = nameof(AccountDefinition.Name),
            SelectedValuePath = nameof(AccountDefinition.ID),
            SelectedIndex = 3
        };
        AccountComboBoxFilter.SetIsEnabled(comboBox, true);

        // The controls must be part of a window to open the drop-down.
        // The window is not activated to be independent of (and not to disturb) other applications.
        var window = new Window
        {
            Content = comboBox, Width = 300, Height = 100, ShowActivated = false, ShowInTaskbar = false
        };
        this.windows.Add(window);
        window.Show();
        comboBox.IsDropDownOpen = true;
        comboBox.UpdateLayout();
        return comboBox;
    }
}
