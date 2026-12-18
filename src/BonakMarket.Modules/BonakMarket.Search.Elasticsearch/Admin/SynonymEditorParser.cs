using System;
using System.Collections.Generic;
using System.Linq;
using BonakMarket.Search.Elasticsearch.Models;
using BonakMarket.Search.Elasticsearch.Search.Synonyms;

namespace BonakMarket.Search.Elasticsearch.Admin;

internal static class SynonymEditorParser
{
    internal static string Format(SynonymRule[] rules) =>
        string.Join(Environment.NewLine, rules.Select(x => x.Source + " => " + string.Join(" | ", x.Targets)));

    internal static bool TryParse(SynonymEditorModel model, out SynonymRule[] rules)
    {
        rules = null;
        if (model == null || model.Revision < 0 || model.Revision == long.MaxValue ||
            (model.RulesText?.Length ?? 0) > SynonymPolicy.MaxJsonLength)
            return false;

        var items = new List<SynonymRule>();
        foreach (var line in (model.RulesText ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split("=>", StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || items.Count >= SynonymPolicy.MaxRules)
                return false;
            items.Add(new SynonymRule(parts[0], parts[1].Split('|', StringSplitOptions.TrimEntries)));
        }
        var proposed = new SynonymPolicy.Document(model.StoreId, model.LanguageId, model.Revision + 1,
            model.Enabled, items.ToArray());
        if (!SynonymPolicy.TryValidate(proposed, model.StoreId, model.LanguageId, out _) ||
            !SynonymPolicy.TryRead(SynonymPolicy.Serialize(proposed), model.StoreId, model.LanguageId, out _))
            return false;

        rules = proposed.Rules;
        return true;
    }
}
