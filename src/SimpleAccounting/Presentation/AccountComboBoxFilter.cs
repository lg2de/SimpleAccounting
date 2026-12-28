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
using lg2de.SimpleAccounting.Properties;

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
    private readonly TextBlock filterTextBlock = new() { VerticalAlignment = VerticalAlignment.Center };

    private readonly TextBlock noMatchTextBlock = new()
    {
        Margin = new Thickness(10, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Text = Resources.AccountFilter_NoMatch
    };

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
    ///     Gets a value indicating whether the filter text is presented to the user.
    /// </summary>
    internal bool IsFilterVisible => this.popup.IsOpen;

    /// <summary>
    ///     Gets a value indicating whether the user is informed about missing matches.
    /// </summary>
    internal bool IsNoMatchVisible => this.noMatchTextBlock.Visibility == Visibility.Visible;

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
        this.comboBox.DropDownClosed += this.OnDropDownClosed;
    }

    private void Detach()
    {
        this.comboBox.PreviewTextInput -= this.OnPreviewTextInput;
        this.comboBox.PreviewKeyDown -= this.OnPreviewKeyDown;
        this.comboBox.DropDownClosed -= this.OnDropDownClosed;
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
        }
        else if (e.Key == Key.Escape)
        {
            // The next escape will close the drop-down.
            e.Handled = true;
            this.SetFilter(string.Empty);
        }
        else if (IsClosingWithSelection(e))
        {
            // The control would select the highlighted account even if it is hidden.
            e.Handled = !this.Containers.Any(x => x.IsHighlighted && x.Visibility == Visibility.Visible);
        }
    }

    private void OnDropDownClosed(object? sender, EventArgs e)
    {
        this.SetFilter(string.Empty);
    }

    private void SetFilter(string filterText)
    {
        if (this.FilterText == filterText)
        {
            return;
        }

        this.FilterText = filterText;

        var hasMatch = false;
        foreach (var container in this.Containers)
        {
            var isMatch = container.DataContext is AccountDefinition account
                          && AccountFilter.IsMatch(account, filterText);
            container.Visibility = isMatch ? Visibility.Visible : Visibility.Collapsed;
            hasMatch |= isMatch;
        }

        this.filterTextBlock.Text = filterText;
        this.noMatchTextBlock.Visibility = hasMatch ? Visibility.Collapsed : Visibility.Visible;
        this.popup.IsOpen = filterText.Length > 0;

        if (hasMatch && !string.IsNullOrWhiteSpace(filterText) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            // The control ignores the navigation in combination with Alt (as part of AltGr).
            this.HighlightFirstMatch();
        }
    }

    /// <summary>
    ///     Highlights the first visible account.
    /// </summary>
    /// <remarks>
    ///     The highlighted item cannot be set from outside the control.
    ///     So, the navigation to the first item is triggered like the user would do.
    /// </remarks>
    private void HighlightFirstMatch()
    {
        // The visibility must be applied before navigation.
        this.comboBox.UpdateLayout();
        var source = PresentationSource.FromVisual(this.comboBox);
        this.comboBox.RaiseEvent(
            new KeyEventArgs(Keyboard.PrimaryDevice, source, timestamp: 0, Key.Home)
            {
                RoutedEvent = Keyboard.KeyDownEvent
            });
    }

    /// <summary>
    ///     Creates the popup presenting the filter text on top of the selected account.
    /// </summary>
    private Popup CreatePopup()
    {
        var icon = new TextBlock
        {
            Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Text = "\uE721"
        };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "SymbolThemeFontFamily");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        this.filterTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        this.noMatchTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(icon);
        panel.Children.Add(this.filterTextBlock);
        panel.Children.Add(this.noMatchTextBlock);

        var border = new Border
        {
            Padding = new Thickness(10, 0, 10, 0), BorderThickness = new Thickness(1), Child = panel
        };
        border.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
        border.SetBinding(FrameworkElement.WidthProperty, this.CreateBinding(nameof(ComboBox.ActualWidth)));
        border.SetBinding(FrameworkElement.HeightProperty, this.CreateBinding(nameof(ComboBox.ActualHeight)));

        return new Popup
        {
            PlacementTarget = this.comboBox, Placement = PlacementMode.Relative, Focusable = false, Child = border
        };
    }

    private System.Windows.Data.Binding CreateBinding(string path)
    {
        return new System.Windows.Data.Binding(path) { Source = this.comboBox };
    }
}
