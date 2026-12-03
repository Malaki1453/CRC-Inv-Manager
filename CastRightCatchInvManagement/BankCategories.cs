using System.Text.Json;

namespace CastRightCatchInvManagement
{
    /// <summary>
    /// Category names for Banking lines. Not categorized is built in;
    /// administrators add the rest under Admin management.
    /// </summary>
    internal static class BankCategories
    {
        public const string SettingKey = "bank_categories";
        public const string Uncategorized = "Not categorized";
        public static readonly string[] BuiltIn = { Uncategorized };

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private static List<string>? _cache;

        /// <summary>True for Not categorized, which cannot be removed from the catalog.</summary>
        public static bool IsBuiltIn(string? name) =>
            BuiltIn.Any(item => item.Equals((name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>Blank or Not categorized: these lines pin to the top of Banking.</summary>
        public static bool IsUncategorized(string? name)
        {
            string text = (name ?? "").Trim();
            return text.Length == 0 ||
                   text.Equals(Uncategorized, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Stored/display value: blank becomes Not categorized.</summary>
        public static string Display(string? name) =>
            IsUncategorized(name) ? Uncategorized : (name ?? "").Trim();

        /// <summary>Category names for the Banking dropdown, Not categorized first.</summary>
        public static List<string> Load() => Names().ToList();

        /// <summary>Drop the in-memory list so the next Load reads settings again.</summary>
        public static void Reload() => _cache = null;

        /// <summary>Replace the catalog after Admin add/rename/delete.</summary>
        public static void Save(IEnumerable<string> names)
        {
            var list = Normalize(names);
            SqliteInventory.WriteSettings(new Dictionary<string, string>
            {
                [SettingKey] = JsonSerializer.Serialize(list, JsonOptions)
            });
            _cache = list;
        }

        /// <summary>Fill a combo with the catalog, keeping a stored name that was later deleted.</summary>
        public static void FillCombo(ComboBox box, string? current)
        {
            Reload();
            box.Items.Clear();
            string display = Display(current);
            bool listed = false;
            foreach (string name in Load())
            {
                box.Items.Add(name);
                if (name.Equals(display, StringComparison.OrdinalIgnoreCase))
                    listed = true;
            }

            // Deleted catalog name: still show it so the line does not snap to Not categorized.
            if (!listed)
                box.Items.Insert(Math.Min(1, box.Items.Count), display);

            for (int i = 0; i < box.Items.Count; i++)
            {
                if (box.Items[i] is string item &&
                    item.Equals(display, StringComparison.OrdinalIgnoreCase))
                {
                    box.SelectedIndex = i;
                    return;
                }
            }

            if (box.Items.Count > 0)
                box.SelectedIndex = 0;
        }

        /// <summary>Shared list from settings, cached until the next write or Reload.</summary>
        private static List<string> Names()
        {
            if (_cache != null)
                return _cache;
            _cache = Read();
            return _cache;
        }

        /// <summary>Load JSON names, or the built-in Not categorized set.</summary>
        private static List<string> Read()
        {
            var map = SqliteInventory.ReadPublicSettings();
            if (!map.TryGetValue(SettingKey, out var json) || string.IsNullOrWhiteSpace(json))
                return Normalize(BuiltIn);

            try
            {
                var loaded = JsonSerializer.Deserialize<List<string>>(json.Trim(), JsonOptions);
                return loaded == null ? Normalize(BuiltIn) : Normalize(loaded);
            }
            // Corrupt settings must not block Banking.
            catch
            {
                return Normalize(BuiltIn);
            }
        }

        /// <summary>Keep Not categorized first, then extra names, unique and trimmed.</summary>
        private static List<string> Normalize(IEnumerable<string>? values)
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string built in BuiltIn)
            {
                names.Add(built);
                seen.Add(built);
            }

            foreach (var raw in values ?? Array.Empty<string>())
            {
                string name = (raw ?? "").Trim();
                if (name.Length == 0 || !seen.Add(name))
                    continue;
                names.Add(name);
            }

            return names;
        }
    }
}
