using System.Text.Json;

namespace CastRightCatchInvManagement
{
    /// <summary>Remembers which grid columns are shown, hidden, and in what order.</summary>
    internal static class GridLayout
    {
        private static int _applying;

        /// <summary>Pause persistence while columns are being applied so display-index events do not rewrite prefs.</summary>
        public static void BeginUpdate() => _applying++;

        /// <summary>Resume saving column layout after a bulk apply.</summary>
        public static void EndUpdate()
        {
            if (_applying > 0)
                _applying--;
        }

        /// <summary>True while FillGrid or ApplyNames is rearranging columns.</summary>
        private static bool Applying => _applying > 0;

        /// <summary>Restore this user's last visible columns and order for the table, if any.</summary>
        public static void Apply(DataGridView grid, string baseName)
        {
            // No table, folder, or live server session means there is nothing to restore.
            if (string.IsNullOrWhiteSpace(baseName) || !AppLock.HasFolder())
                return;

            var names = Load(baseName);
            // First visit uses the page's built-in summary columns.
            if (names.Count == 0)
                return;

            ApplyNames(grid, names);
        }

        /// <summary>Restore the saved default layout for this table and persist it as the current layout.</summary>
        public static bool ApplyDefault(DataGridView grid)
        {
            // The grid's ColumnSearch tag holds the table name used as the prefs key.
            if (grid.Tag is not ColumnSearch search ||
                string.IsNullOrWhiteSpace(search.FileBaseName))
                return false;

            var names = LoadDefault(PrefsName(search));
            // No saved default: callers fall back to the page's summary columns.
            if (names.Count == 0)
                return false;

            ApplyNames(grid, names);
            Save(grid);
            return true;
        }

        /// <summary>Store the current visible columns as this user's default layout for the table.</summary>
        public static bool SaveDefault(DataGridView grid)
        {
            // Ignore events fired while ApplyNames is rearranging columns.
            if (Applying)
                return false;
            // Need a ColumnSearch tag, table name, and a local folder or live server session to write the default layout.
            if (grid.Tag is not ColumnSearch search ||
                string.IsNullOrWhiteSpace(search.FileBaseName) ||
                !AppLock.HasFolder())
                return false;
            // Layout defaults belong to a signed-in user, not a locked kiosk.
            if (!AppState.SignedIn)
                return false;

            var names = VisibleNames(grid);
            // Do not overwrite a saved default with an empty column set.
            if (names.Count == 0)
                return false;

            try
            {
                SqliteInventory.WritePrefs(new Dictionary<string, string>
                {
                    [DefaultKey(PrefsName(search))] = JsonSerializer.Serialize(names)
                });
                return true;
            }
            // Prefs write can fail on a locked or remote-down database; keep the grid usable.
            catch
            {
                return false;
            }
        }

        /// <summary>Persist the current visible columns and order for this user and table.</summary>
        public static void Save(DataGridView grid)
        {
            // Ignore events fired while ApplyNames is rearranging columns.
            if (Applying)
                return;
            // Need a ColumnSearch tag, table name, and a local folder or live server session to persist the current layout.
            if (grid.Tag is not ColumnSearch search ||
                string.IsNullOrWhiteSpace(search.FileBaseName) ||
                !AppLock.HasFolder())
                return;

            var names = VisibleNames(grid);
            // Clearing the grid for a refresh must not wipe the saved layout.
            if (names.Count == 0)
                return;
            try
            {
                SqliteInventory.WritePrefs(new Dictionary<string, string>
                {
                    [CurrentKey(PrefsName(search))] = JsonSerializer.Serialize(names)
                });
            }
            // Prefs write can fail on a locked or remote-down database; keep using the table.
            catch
            {
            }
        }

        /// <summary>Show only the named columns, in that order, leaving the add-column button last.</summary>
        public static void ApplyNames(DataGridView grid, List<string> names)
        {
            BeginUpdate();
            bool allowOrder = grid.AllowUserToOrderColumns;
            grid.SuspendLayout();
            try
            {
                grid.AllowUserToOrderColumns = false;
                var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
                var ordered = new List<DataGridViewColumn>();
                var used = new HashSet<DataGridViewColumn>();

                foreach (var name in names)
                {
                    var col = Find(grid, name);
                    // Saved names may refer to columns that this table no longer has.
                    if (col == null || !used.Add(col))
                        continue;
                    col.Visible = true;
                    ordered.Add(col);
                }

                DataGridViewColumn? add = null;
                DataGridViewColumn? action = null;
                foreach (DataGridViewColumn col in grid.Columns)
                {
                    if (Theme.IsAddColumn(col))
                    {
                        add = col;
                        continue;
                    }

                    if (Theme.IsActionColumn(col))
                    {
                        action = col;
                        continue;
                    }

                    if (used.Contains(col))
                        continue;
                    col.Visible = wanted.Contains(Key(col)) || wanted.Contains(col.HeaderText);
                    ordered.Add(col);
                }

                if (action != null)
                {
                    action.Visible = true;
                    ordered.Add(action);
                }

                if (add != null)
                {
                    add.Visible = true;
                    ordered.Add(add);
                }

                // DisplayIndex is a permutation of every column, including hidden ones.
                for (int i = 0; i < ordered.Count; i++)
                    ordered[i].DisplayIndex = i;
            }
            finally
            {
                grid.AllowUserToOrderColumns = allowOrder;
                grid.ResumeLayout(true);
                EndUpdate();
            }
        }

        /// <summary>Save layout whenever the user drags a data column to a new position.</summary>
        public static void Attach(DataGridView grid)
        {
            grid.ColumnDisplayIndexChanged += (_, e) =>
            {
                // "+" and Receive Payment are not user layout columns.
                if (e.Column == null || Theme.IsControlColumn(e.Column))
                    return;
                Save(grid);
            };
        }

        /// <summary>Visible data-column keys in display order, excluding the add-column button.</summary>
        private static List<string> VisibleNames(DataGridView grid)
        {
            return grid.Columns.Cast<DataGridViewColumn>()
                .Where(col => col.Visible && !Theme.IsControlColumn(col))
                .OrderBy(col => col.DisplayIndex)
                .Select(Key)
                .Where(name => name.Length > 0)
                .ToList();
        }

        /// <summary>Load this user's current layout, then the shared public layout if none is stored.</summary>
        private static List<string> Load(string baseName)
        {
            try
            {
                var settings = SqliteInventory.ReadPrefs();
                // Fall back to a folder-wide layout when this user has never arranged the grid.
                if (!settings.TryGetValue(CurrentKey(baseName), out var json) ||
                    string.IsNullOrWhiteSpace(json))
                {
                    var shared = SqliteInventory.ReadPublicSettings();
                    // Shared folder layout is also missing: first visit uses the page's summary columns.
                    if (!shared.TryGetValue(CurrentKey(baseName), out json) ||
                        string.IsNullOrWhiteSpace(json))
                        return new List<string>();
                }

                return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
            }
            // Corrupt or unreadable prefs should not block opening the table.
            catch
            {
                return new List<string>();
            }
        }

        /// <summary>Load this user's saved default column set, or empty if none exists.</summary>
        private static List<string> LoadDefault(string baseName)
        {
            try
            {
                var settings = SqliteInventory.ReadPrefs();
                // No saved default JSON for this user/table: callers fall back to summary columns.
                if (!settings.TryGetValue(DefaultKey(baseName), out var json) ||
                    string.IsNullOrWhiteSpace(json))
                    return new List<string>();

                return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
            }
            // Corrupt default JSON is treated as "no default saved".
            catch
            {
                return new List<string>();
            }
        }

        /// <summary>Prefs key for this user's last visible columns on the table.</summary>
        private static string CurrentKey(string baseName) => "grid_columns_" + baseName;

        /// <summary>Prefs key for this user's saved default column set on the table.</summary>
        private static string DefaultKey(string baseName) => "grid_columns_default_" + baseName;

        /// <summary>LayoutKey when this grid has its own column prefs; otherwise the table name.</summary>
        private static string PrefsName(ColumnSearch search) =>
            string.IsNullOrWhiteSpace(search.LayoutKey)
                ? search.FileBaseName ?? ""
                : search.LayoutKey ?? "";

        /// <summary>Find a data column by stored key or header text, skipping the add-column button.</summary>
        private static DataGridViewColumn? Find(DataGridView grid, string name)
        {
            foreach (DataGridViewColumn col in grid.Columns)
            {
                // "+" and Receive Payment are never layout targets.
                if (Theme.IsControlColumn(col))
                    continue;
                // Match the stored key (file header / Name) or the visible HeaderText.
                if (Key(col).Equals(name, StringComparison.OrdinalIgnoreCase) ||
                    col.HeaderText.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return col;
            }

            return null;
        }

        /// <summary>Stable column id: tag (file header), else Name, else HeaderText.</summary>
        private static string Key(DataGridViewColumn col)
        {
            string tag = col.Tag as string ?? "";
            // Tag holds the file header; skip "+" and Receive Payment sentinels.
            if (tag.Length > 0 && tag != Theme.AddColumnTag && tag != Theme.ActionColumnTag)
                return tag;
            return col.Name.Length > 0 ? col.Name : col.HeaderText;
        }
    }
}
