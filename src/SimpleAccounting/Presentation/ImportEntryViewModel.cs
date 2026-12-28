// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Presentation;

using System.Collections.Generic;
using System.Globalization;
using System.Windows.Input;
using lg2de.SimpleAccounting.Extensions;
using lg2de.SimpleAccounting.Infrastructure;
using lg2de.SimpleAccounting.Model;

/// <summary>
///     Implements the view model for a single item in the import dialog.
/// </summary>
public class ImportEntryViewModel : JournalItemBaseViewModel
{
    private OpenItem? openItem;
    private AccountDefinition? remoteAccount;
    private bool isSkip;

    public ImportEntryViewModel(IEnumerable<AccountDefinition> accounts)
    {
        this.Accounts = accounts;
    }

    public IEnumerable<AccountDefinition> Accounts { get; }

    public string Name { get; set; } = string.Empty;

    public double Value { get; set; }

    public bool IsSkip
    {
        get => this.isSkip;
        set
        {
            if (value == this.isSkip)
            {
                return;
            }

            this.isSkip = value;
            this.NotifyOfPropertyChange();
        }
    }

    public AccountDefinition? RemoteAccount
    {
        get => this.remoteAccount;
        set
        {
            this.remoteAccount = value;
            this.NotifyOfPropertyChange();

            if (this.OpenItem?.Account != value?.ID)
            {
                this.OpenItem = null;
            }
        }
    }

    /// <summary>
    ///     Gets the description of the open item which is expected to be settled by this entry.
    /// </summary>
    public string OpenItemText => this.OpenItem == null
        ? string.Empty
        : $"{this.OpenItem.Date.ToDateTime().ToString("d", CultureInfo.CurrentUICulture)} - {this.OpenItem.Text}";

    /// <summary>
    ///     Gets or sets a value indicating whether the import candidate was already booked.
    /// </summary>
    public bool IsExisting { get; set; }

    public bool IsCandidate => !this.IsExisting;

    public ICommand ResetRemoteAccountCommand => new AsyncCommand(
        () => this.RemoteAccount = null,
        () => this.RemoteAccount != null);

    /// <summary>
    ///     Gets or sets the open item which is expected to be settled by this entry.
    /// </summary>
    internal OpenItem? OpenItem
    {
        get => this.openItem;
        set
        {
            this.openItem = value;
            this.NotifyOfPropertyChange(nameof(this.OpenItemText));
        }
    }

    internal string BuildText()
    {
        // build booking text from name and/or text
        if (string.IsNullOrWhiteSpace(this.Text))
        {
            return this.Name;
        }

        if (string.IsNullOrWhiteSpace(this.Name))
        {
            return this.Text;
        }

        return $"{this.Name} - {this.Text}";
    }
}
