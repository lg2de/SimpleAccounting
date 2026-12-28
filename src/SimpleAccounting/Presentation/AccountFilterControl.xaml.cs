// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Presentation;

using System.Windows;

/// <summary>
///     Implements the control presenting the filter text used by <see cref="AccountComboBoxFilter"/>.
/// </summary>
public partial class AccountFilterControl
{
    public AccountFilterControl()
    {
        this.InitializeComponent();
    }

    internal bool IsPlaceholderVisible => this.PlaceholderTextBlock.Visibility == Visibility.Visible;

    internal bool IsNoMatchVisible => this.NoMatchTextBlock.Visibility == Visibility.Visible;

    /// <summary>
    ///     Updates the presented filter state.
    /// </summary>
    /// <param name="filterText">The filter text, the placeholder is shown if empty.</param>
    /// <param name="hasMatch">Value indicating whether at least one account matches the filter text.</param>
    internal void Update(string filterText, bool hasMatch)
    {
        this.FilterTextBlock.Text = filterText;
        this.PlaceholderTextBlock.Visibility = filterText.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        this.NoMatchTextBlock.Visibility = hasMatch ? Visibility.Collapsed : Visibility.Visible;
    }
}
