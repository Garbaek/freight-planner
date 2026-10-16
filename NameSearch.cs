namespace FreightCopilot;

// A drop-down list that narrows to the names containing what is typed, anywhere in the name:
// "spirit" finds the C1 Spirit, "nomad" finds the Consolidated Outland Nomad. A name can come with other names
// it is found by as well (a ship's paint editions), so "pirate" finds the Drake Caterpillar.
public static class NameSearch
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoOtherNames = new Dictionary<string, IReadOnlyList<string>>();

    // Every typed word appears somewhere in the name, in any order and any case. % and * are read as spaces,
    // so a search typed the SQL or wildcard way ("%nomad%") works as well.
    public static bool Matches(string name, string query)
    {
        var words = query.Split([' ', '%', '*'], StringSplitOptions.RemoveEmptyEntries);
        return words.All(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    // The names that match, themselves or by one of their other names; all of them when nothing is typed.
    public static IReadOnlyList<string> Filter(IEnumerable<string> names, string query, IReadOnlyDictionary<string, IReadOnlyList<string>>? otherNames = null) =>
        names.Where(x => Matches(x, query) || Others(otherNames, x).Any(other => Matches(other, query))).ToArray();

    // The one name the text stands for: the name or one of its other names typed out in full, otherwise the only
    // name that matches; null when there is none or several.
    public static string? Resolve(IReadOnlyList<string> names, string query, IReadOnlyDictionary<string, IReadOnlyList<string>>? otherNames = null)
    {
        var text = query.Trim();
        var exact = names.FirstOrDefault(x => string.Equals(x, text, StringComparison.OrdinalIgnoreCase)) ??
                    names.FirstOrDefault(x => Others(otherNames, x).Contains(text, StringComparer.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        var matches = Filter(names, query, otherNames);
        return text.Length > 0 && matches.Count == 1 ? matches[0] : null;
    }

    // Replaces the combo box's start-of-name autocomplete with the search above. The list narrows as the user types
    // and opens to show the matches; leaving the box picks the name the text stands for, if it stands for one.
    public static void Attach(ComboBox combo, IReadOnlyList<string> names, IReadOnlyDictionary<string, IReadOnlyList<string>>? otherNames = null)
    {
        combo.AutoCompleteMode = AutoCompleteMode.None;
        combo.AutoCompleteSource = AutoCompleteSource.None;
        Fill(combo, names);

        combo.TextUpdate += (_, _) =>
        {
            var text = combo.Text;
            var caret = combo.SelectionStart;
            var matches = Filter(names, text, otherNames);
            Fill(combo, matches.Count > 0 ? matches : names);
            // Opening the list makes Windows replace the text with the first item that starts with it; put the typing back.
            combo.DroppedDown = text.Length > 0 && matches.Count > 0;
            combo.Text = text;
            combo.SelectionStart = Math.Min(caret, text.Length);
            combo.SelectionLength = 0;
            Cursor.Current = Cursors.Default;
        };
        combo.DropDownClosed += (_, _) => combo.BeginInvoke(() => Restore(combo, names, otherNames));
        combo.Leave += (_, _) => Restore(combo, names, otherNames);
    }

    private static IReadOnlyList<string> Others(IReadOnlyDictionary<string, IReadOnlyList<string>>? otherNames, string name) =>
        (otherNames ?? NoOtherNames).TryGetValue(name, out var others) ? others : [];

    // Puts the whole list back once a search is over, keeping the name the text stands for selected.
    private static void Restore(ComboBox combo, IReadOnlyList<string> names, IReadOnlyDictionary<string, IReadOnlyList<string>>? otherNames)
    {
        if (combo.DroppedDown) return;
        var text = combo.Text;
        var picked = Resolve(names, text, otherNames);
        if (combo.Items.Count != names.Count) Fill(combo, names);
        if (picked is not null)
        {
            if (!Equals(combo.SelectedItem, picked)) combo.SelectedItem = picked;
        }
        else if (combo.Text != text)
        {
            combo.Text = text;
        }
    }

    private static void Fill(ComboBox combo, IReadOnlyList<string> names)
    {
        combo.BeginUpdate();
        combo.Items.Clear();
        combo.Items.AddRange(names.ToArray<object>());
        combo.EndUpdate();
    }
}
