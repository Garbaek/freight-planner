namespace FreightCopilot;

// A drop-down list that narrows to the names containing what is typed, anywhere in the name:
// "spirit" finds the A1, C1 and E1 Spirit, "nomad" finds the Consolidated Outland Nomad.
public static class NameSearch
{
    // Every typed word appears somewhere in the name, in any order and any case. % and * are read as spaces,
    // so a search typed the SQL or wildcard way ("%nomad%") works as well.
    public static bool Matches(string name, string query)
    {
        var words = query.Split([' ', '%', '*'], StringSplitOptions.RemoveEmptyEntries);
        return words.All(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    // The names that match, or all of them when nothing is typed.
    public static IReadOnlyList<string> Filter(IEnumerable<string> names, string query) =>
        names.Where(x => Matches(x, query)).ToArray();

    // The one name the text stands for: an exact match, otherwise the only name that matches; null when there is none or several.
    public static string? Resolve(IReadOnlyList<string> names, string query)
    {
        var exact = names.FirstOrDefault(x => string.Equals(x, query.Trim(), StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        var matches = Filter(names, query);
        return query.Trim().Length > 0 && matches.Count == 1 ? matches[0] : null;
    }

    // Replaces the combo box's start-of-name autocomplete with the search above. The list narrows as the user types
    // and opens to show the matches; leaving the box picks the ship the text stands for, if it stands for one.
    public static void Attach(ComboBox combo, IReadOnlyList<string> names)
    {
        combo.AutoCompleteMode = AutoCompleteMode.None;
        combo.AutoCompleteSource = AutoCompleteSource.None;
        Fill(combo, names);

        combo.TextUpdate += (_, _) =>
        {
            var text = combo.Text;
            var caret = combo.SelectionStart;
            var matches = Filter(names, text);
            Fill(combo, matches.Count > 0 ? matches : names);
            // Opening the list makes Windows replace the text with the first item that starts with it; put the typing back.
            combo.DroppedDown = text.Length > 0 && matches.Count > 0;
            combo.Text = text;
            combo.SelectionStart = Math.Min(caret, text.Length);
            combo.SelectionLength = 0;
            Cursor.Current = Cursors.Default;
        };
        combo.DropDownClosed += (_, _) => combo.BeginInvoke(() => Restore(combo, names));
        combo.Leave += (_, _) => Restore(combo, names);
    }

    // Puts the whole list back once a search is over, keeping the ship the text stands for selected.
    private static void Restore(ComboBox combo, IReadOnlyList<string> names)
    {
        if (combo.DroppedDown) return;
        var text = combo.Text;
        var picked = Resolve(names, text);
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
