// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Infrastructure;

using System.Collections.Generic;
using System.Linq;
using lg2de.SimpleAccounting.Extensions;
using lg2de.SimpleAccounting.Model;
using lg2de.SimpleAccounting.Presentation;

/// <summary>
///     Implements the assignment of remote accounts to entries to be imported.
/// </summary>
/// <remarks>
///     The entries are assigned by the values of the open items first and by the name of the account afterward.
///     The remote account remains empty if there is no unambiguous result.
/// </remarks>
internal sealed class RemoteAccountMatcher
{
    private const double MinimalSimilarity = 0.5;
    private const double MinimalDifference = 0.01;
    private const double DirectionBonus = 0.02;

    private readonly List<AccountDefinition> accounts;
    private readonly List<OpenItem> openItems;

    public RemoteAccountMatcher(IEnumerable<AccountDefinition> accounts, IEnumerable<OpenItem> openItems)
    {
        this.accounts = accounts.ToList();
        this.openItems = openItems.Where(x => this.accounts.Exists(a => a.ID == x.Account)).ToList();
    }

    /// <summary>
    ///     Assigns the open items and the missing remote accounts.
    /// </summary>
    public void Assign(IEnumerable<ImportEntryViewModel> entries)
    {
        var sorted = entries.OrderBy(x => x.Date).ToList();
        sorted.ForEach(x => x.OpenItem = null);

        // the accounts already selected have priority
        foreach (var entry in sorted.Where(x => x.RemoteAccount != null))
        {
            var item = SelectItem(entry, this.GetCandidates(entry), entry.RemoteAccount!.ID);
            if (item != null)
            {
                this.AssignItem(entry, item);
            }
        }

        foreach (var group in sorted.Where(x => x.RemoteAccount == null).GroupBy(x => x.Value.ToModelValue()))
        {
            this.AssignBySimilarity(group);
            this.AssignByValue(group.Where(x => x.RemoteAccount == null));
        }

        foreach (var entry in sorted.Where(x => x.RemoteAccount == null))
        {
            entry.RemoteAccount = this.FindAccountByName(entry);
        }
    }

    private static (ulong Account, double Score)? SelectUnambiguous(IEnumerable<(ulong Account, double Score)> ranking)
    {
        var best = ranking.OrderByDescending(x => x.Score).Take(2).ToList();
        if (best.Count == 0 || best[0].Score < MinimalSimilarity)
        {
            return null;
        }

        return best.Count > 1 && best[0].Score - best[1].Score < MinimalDifference ? null : best[0];
    }

    private static double GetDirectionBonus(ImportEntryViewModel entry, AccountDefinition account)
    {
        // the same business partner may be available as creditor and debitor
        return (entry.Value, account.Type) switch
        {
            (< 0, AccountDefinitionType.Credit) => DirectionBonus,
            (> 0, AccountDefinitionType.Debit) => DirectionBonus,
            _ => 0
        };
    }

    private static OpenItem? SelectItem(
        JournalItemBaseViewModel entry, IEnumerable<OpenItem> candidates, ulong account)
    {
        return candidates
            .Where(x => x.Account == account)
            .OrderByDescending(x => NameSimilarity.HasCommonReference(x.Text, entry.Text))
            .ThenByDescending(x => x.Date <= entry.Date.ToAccountingDate())
            .ThenBy(x => x.Date)
            .FirstOrDefault();
    }

    private void AssignBySimilarity(IEnumerable<ImportEntryViewModel> entries)
    {
        var pending = entries.ToList();
        while (true)
        {
            var best = pending
                .Select(entry => (Entry: entry, Match: this.FindSimilarAccount(entry)))
                .Where(x => x.Match != null)
                .OrderByDescending(x => x.Match!.Value.Score)
                .FirstOrDefault();
            if (best.Match == null)
            {
                return;
            }

            var item = SelectItem(best.Entry, this.GetCandidates(best.Entry), best.Match.Value.Account)!;
            this.AssignItem(best.Entry, item);
            pending.Remove(best.Entry);
        }
    }

    private void AssignByValue(IEnumerable<ImportEntryViewModel> entries)
    {
        var pending = entries.ToList();
        bool assigned;
        do
        {
            assigned = false;
            foreach (var entry in pending.ToList())
            {
                var candidates = this.GetCandidates(entry);
                if (candidates.Count < pending.Count)
                {
                    // it is unclear which of the entries belongs to the open items
                    return;
                }

                // prefer items created before payment
                var earlier = candidates.Where(x => x.Date <= entry.Date.ToAccountingDate()).ToList();
                var relevant = earlier.Count > 0 ? earlier : candidates;
                if (relevant.Select(x => x.Account).Distinct().Count() != 1)
                {
                    continue;
                }

                this.AssignItem(entry, SelectItem(entry, relevant, relevant[0].Account)!);
                pending.Remove(entry);
                assigned = true;
            }
        } while (assigned);
    }

    private (ulong Account, double Score)? FindSimilarAccount(ImportEntryViewModel entry)
    {
        var ranking = this.GetCandidates(entry)
            .GroupBy(x => x.Account)
            .Select(x => (Account: x.Key, Score: x.Max(item => this.GetScore(entry, item))));
        return SelectUnambiguous(ranking);
    }

    private AccountDefinition? FindAccountByName(ImportEntryViewModel entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Name))
        {
            return null;
        }

        var ranking = this.accounts.Select(x =>
            (x.ID, NameSimilarity.Compare(x.Name, entry.Name) + GetDirectionBonus(entry, x)));
        var match = SelectUnambiguous(ranking);
        return match == null ? null : this.accounts.Find(x => x.ID == match.Value.Account);
    }

    private double GetScore(ImportEntryViewModel entry, OpenItem item)
    {
        var account = this.accounts.Find(x => x.ID == item.Account)!;
        var similarity = new[]
        {
            NameSimilarity.Compare(account.Name, entry.Name), NameSimilarity.GetContained(account.Name, entry.Text),
            NameSimilarity.GetContained(entry.Name, item.Text)
        }.Max();
        return similarity + (NameSimilarity.HasCommonReference(item.Text, entry.Text) ? 1 : 0);
    }

    private List<OpenItem> GetCandidates(ImportEntryViewModel entry)
    {
        var value = entry.Value.ToModelValue();
        return this.openItems.Where(x => x.Value == value).ToList();
    }

    private void AssignItem(ImportEntryViewModel entry, OpenItem item)
    {
        entry.RemoteAccount = this.accounts.Find(x => x.ID == item.Account);
        entry.OpenItem = item;

        // records are compared by value, but exactly this instance needs to be removed
        this.openItems.RemoveAt(this.openItems.FindIndex(x => ReferenceEquals(x, item)));
    }
}
