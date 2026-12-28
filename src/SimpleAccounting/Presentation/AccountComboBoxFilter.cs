// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Presentation;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using lg2de.SimpleAccounting.Model;

/// <summary>
///     Implements filtering the accounts of a <see cref="ComboBox"/> by typing while the drop-down is open.
/// </summary>
/// <remarks>
///     The accounts not matching are hidden only, they are not removed from the items of the control.
///     The collection may be shared by multiple controls and the filter must change neither
///     the selected item nor the selected index.
/// </remarks>
internal sealed class AccountComboBoxFilter
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(AccountComboBoxFilter),
            new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty InstanceProperty =
        DependencyProperty.RegisterAttached(
            "Instance",
            typeof(AccountComboBoxFilter),
            typeof(AccountComboBoxFilter));

    private readonly ComboBox comboBox;
    private readonly AccountFilterControl filterControl = new();
    private readonly Popup popup;

    private AccountComboBoxFilter(ComboBox comboBox)
    {
        this.comboBox = comboBox;
        this.popup = this.CreatePopup();
    }

    /// <summary>
    ///     Gets the text currently used to filter the accounts.
    /// </summary>
    internal string FilterText { get; private set; } = string.Empty;

    /// <summary>
    ///     Gets a value indicating whether the filter control is presented to the user.
    /// </summary>
    internal bool IsFilterVisible => this.popup.IsOpen;

    /// <summary>
    ///     Gets a value indicating whether the user is informed about missing matches.
    /// </summary>
    internal bool IsNoMatchVisible => this.filterControl.IsNoMatchVisible;

    /// <summary>
    ///     Gets a value indicating whether the user is informed about the possibility to filter.
    /// </summary>
    internal bool IsPlaceholderVisible => this.filterControl.IsPlaceholderVisible;

    private IEnumerable<ComboBoxItem> Containers =>
        Enumerable.Range(0, this.comboBox.Items.Count)
            .Select(this.comboBox.ItemContainerGenerator.ContainerFromIndex)
            .OfType<ComboBoxItem>();

    public static bool GetIsEnabled(DependencyObject element)
    {
        return (bool)element.GetValue(IsEnabledProperty);
    }

    public static void SetIsEnabled(DependencyObject element, bool value)
    {
        element.SetValue(IsEnabledProperty, value);
    }

    internal static AccountComboBoxFilter? GetInstance(DependencyObject element)
    {
        return (AccountComboBoxFilter?)element.GetValue(InstanceProperty);
    }

    private static void OnIsEnabledChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not ComboBox comboBox)
        {
            return;
        }

        GetInstance(comboBox)?.Detach();
        comboBox.ClearValue(InstanceProperty);

        if (e.NewValue is true)
        {
            var filter = new AccountComboBoxFilter(comboBox);
            filter.Attach();
            comboBox.SetValue(InstanceProperty, filter);
        }
    }

    private static bool IsClosingWithSelection(KeyEventArgs e)
    {
        // Alt+Up is reported as system key
        return e.Key is Key.Enter or Key.F4 || e.SystemKey == Key.Up;
    }

    private void Attach()
    {
        this.comboBox.PreviewTextInput += this.OnPreviewTextInput;
        this.comboBox.PreviewKeyDown += this.OnPreviewKeyDown;
        this.comboBox.DropDownOpened += this.OnDropDownOpened;
        this.comboBox.DropDownClosed += this.OnDropDownClosed;
    }

    private void Detach()
    {
        this.comboBox.PreviewTextInput -= this.OnPreviewTextInput;
        this.comboBox.PreviewKeyDown -= this.OnPreviewKeyDown;
        this.comboBox.DropDownOpened -= this.OnDropDownOpened;
        this.comboBox.DropDownClosed -= this.OnDropDownClosed;
        this.popup.IsOpen = false;
        this.SetFilter(string.Empty);
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!this.comboBox.IsDropDownOpen || e.Text.Length == 0 || e.Text.Any(char.IsControl))
        {
            return;
        }

        // This also avoids the text search of the control.
        e.Handled = true;
        this.SetFilter(this.FilterText + e.Text);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!this.comboBox.IsDropDownOpen || this.FilterText.Length == 0)
        {
            return;
        }

        if (e.Key == Key.Back)
        {
            e.Handled = true;
            this.SetFilter(this.FilterText[..^1]);
            return;
        }

        if (e.Key == Key.Escape)
        {
            // The next escape will close the drop-down.
            e.Handled = true;
            this.SetFilter(string.Empty);
            return;
        }

        if (IsClosingWithSelection(e))
        {
            // The control would select the highlighted account even if it is hidden.
            e.Handled = !this.Containers.Any(x => x.IsHighlighted && x.Visibility == Visibility.Visible);
        }
    }

    private void OnDropDownOpened(object? sender, EventArgs e)
    {
        this.popup.IsOpen = true;
    }

    private void OnDropDownClosed(object? sender, EventArgs e)
    {
        this.popup.IsOpen = false;
        this.SetFilter(string.Empty);
    }

    private void SetFilter(string filterText)
    {
        if (this.FilterText == filterText)
        {
            return;
        }

        this.FilterText = filterText;

        var hasMatch = this.ShowAccounts(
            x => x.DataContext is AccountDefinition account && AccountFilter.IsMatch(account, filterText));
        this.filterControl.Update(filterText, hasMatch);

        if (!hasMatch || !this.comboBox.IsDropDownOpen)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(filterText))
        {
            this.HighlightSelectedAccount();
        }
        else
        {
            this.HighlightFirstVisibleAccount();
        }
    }

    /// <summary>
    ///     Shows the accounts fulfilling the predicate and hides all others.
    /// </summary>
    /// <returns>Value indicating whether at least one account is visible.</returns>
    private bool ShowAccounts(Predicate<ComboBoxItem> predicate)
    {
        var anyVisible = false;
        foreach (var container in this.Containers)
        {
            var isVisible = predicate(container);
            container.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
            anyVisible |= isVisible;
        }

        // The visibility must be applied before navigation and scrolling.
        this.comboBox.UpdateLayout();
        return anyVisible;
    }

    /// <summary>
    ///     Highlights the selected account and scrolls it into view, as if the drop-down has just been opened.
    /// </summary>
    private void HighlightSelectedAccount()
    {
        var selected = this.Containers.FirstOrDefault(x => x.IsSelected);
        if (selected == null)
        {
            return;
        }

        // Only the first visible account can be highlighted, so the others are hidden temporarily.
        this.ShowAccounts(x => ReferenceEquals(x, selected));
        this.HighlightFirstVisibleAccount();
        this.ShowAccounts(_ => true);
        selected.BringIntoView();
    }

    /// <summary>
    ///     Highlights the first visible account.
    /// </summary>
    /// <remarks>
    ///     The highlighted item cannot be set from outside the control.
    ///     So, the navigation to the first item is triggered like the user would do.
    /// </remarks>
    private void HighlightFirstVisibleAccount()
    {
        // The control ignores the navigation in combination with Alt (as part of AltGr).
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            var source = PresentationSource.FromVisual(this.comboBox);
            this.comboBox.RaiseEvent(
                new KeyEventArgs(Keyboard.PrimaryDevice, source, timestamp: 0, Key.Home)
                {
                    RoutedEvent = Keyboard.KeyDownEvent
                });
        }
    }

    /// <summary>
    ///     Creates the popup presenting the filter control on top of the selected account.
    /// </summary>
    private Popup CreatePopup()
    {
        this.filterControl.SetBinding(
            FrameworkElement.WidthProperty, this.CreateBinding(nameof(ComboBox.ActualWidth)));
        this.filterControl.SetBinding(
            FrameworkElement.HeightProperty, this.CreateBinding(nameof(ComboBox.ActualHeight)));

        return new Popup
        {
            PlacementTarget = this.comboBox,
            Placement = PlacementMode.Relative,
            AllowsTransparency = true,
            Focusable = false,
            Child = this.filterControl
        };
    }

    private System.Windows.Data.Binding CreateBinding(string path)
    {
        return new System.Windows.Data.Binding(path) { Source = this.comboBox };
    }
}
