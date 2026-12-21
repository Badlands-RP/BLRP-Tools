using System.Text;
using System.Text.RegularExpressions;

namespace BLRP.ClothingLocator;

internal sealed record ClothingAccessRule(string? Group, bool? Flag = null)
{
    public string Display => Group ?? (Flag == true ? "Nobody (blocked)" : "Everyone (public)");
}

internal sealed record ClothingAccessSnapshot(Gender Gender, ComponentDefinition Component, int GlobalIndex,
    string Path, string OriginalText, ClothingAccessRule? WholeRule, IReadOnlyDictionary<int, ClothingAccessRule> TextureRules);

internal static class ClothingBlacklist
{
    public static IReadOnlyDictionary<string, string> ReadPreviewRestrictions(string directory)
    {
        var restrictions = new Dictionary<string, string>();
        const string literal = @"'(?<text>(?:\\.|[^'])*)'|""(?<double>(?:\\.|[^""])*)""|(?<boolean>true|false)";
        foreach (Gender gender in Enum.GetValues<Gender>())
        {
            string model = gender == Gender.Male ? "mp_m_freemode_01" : "mp_f_freemode_01";
            string path = Path.Combine(directory, model + ".lua");
            string text = File.ReadAllText(path);
            text = Regex.Replace(text, @"--\[(=*)\[.*?\]\1\]", string.Empty, RegexOptions.Singleline);
            string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            int start = FindTableStart(lines), end = FindBlockEnd(lines, start);
            if (lines.Skip(end + 1).Any(line => !string.IsNullOrWhiteSpace(line.Split("--", 2)[0])))
                throw new InvalidDataException("Blacklist code after the literal table is not supported: " + path);
            string? category = null;
            int? drawable = null;
            for (int index = start + 1; index < end; index++)
            {
                string line = lines[index];
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("--", StringComparison.Ordinal)) continue;
                if (Regex.IsMatch(line, @"^\s*sex\s*=\s*'(male|female)'\s*,?\s*(--.*)?$")) continue;
                Match categoryMatch = Regex.Match(line, @"^\s{2}\['(?<key>\d+|p\d+)'\]\s*=\s*\{\s*(--.*)?$");
                if (categoryMatch.Success)
                {
                    category = categoryMatch.Groups["key"].Value;
                    continue;
                }
                if (Regex.IsMatch(line, @"^\s{2}\},?\s*(--.*)?$")) { category = null; continue; }
                if (Regex.IsMatch(line, @"^\s{4}\},?\s*(--.*)?$")) { drawable = null; continue; }
                Match table = Regex.Match(line, @"^\s{4}\[(?<id>\d+)\]\s*=\s*\{\s*(--.*)?$");
                if (category != null && table.Success)
                {
                    drawable = int.Parse(table.Groups["id"].Value);
                    continue;
                }
                Match rule = Regex.Match(line, @"^(?<space>\s{4}|\s{6})\[(?<id>\d+)\]\s*=\s*(?:" + literal + @")\s*,?\s*(--.*)?$");
                if (category == null || !rule.Success)
                    throw new InvalidDataException($"Unsupported blacklist entry at {Path.GetFileName(path)}:{index + 1}; export stopped.");
                bool textureRule = rule.Groups["space"].Value.Length == 6;
                if (textureRule != drawable.HasValue) throw new InvalidDataException("Unexpected blacklist nesting: " + path);
                if (rule.Groups["boolean"].Value == "false") continue;
                int id = int.Parse(rule.Groups["id"].Value);
                string key = $"{gender.ToString().ToLowerInvariant()}/{category}/{(textureRule ? drawable : id)}/{(textureRule ? id.ToString() : "*")}";
                string value = rule.Groups["text"].Success ? rule.Groups["text"].Value : rule.Groups["double"].Value;
                restrictions.Add(key, rule.Groups["boolean"].Value == "true" ? "!blocked" : UnescapeLua(value).Replace("\\\"", "\"", StringComparison.Ordinal));
            }
        }
        return restrictions;
    }

    public static IReadOnlyList<string> GetRestrictionNames(string rootPath)
    {
        if (!Directory.Exists(rootPath))
        {
            return [];
        }

        string directory = Path.Combine(Path.GetFullPath(rootPath), "blrp_clothingstore", "blacklists");
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var pattern = new Regex(
            @"^\s*\[\d+\]\s*=\s*'(?<value>(?:\\.|[^'])*)'",
            RegexOptions.CultureInvariant);
        return Directory.EnumerateFiles(directory, "*.lua", SearchOption.TopDirectoryOnly)
            .SelectMany(File.ReadLines)
            .Select(line => pattern.Match(line))
            .Where(match => match.Success)
            .Select(match => match.Groups["value"].Value
                .Replace("\\'", "'", StringComparison.Ordinal)
                .Replace("\\\\", "\\", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string? GetDrawableRestriction(
        string rootPath,
        Gender gender,
        ComponentDefinition component,
        int globalIndex)
    {
        string path = GetPath(rootPath, gender);
        var lines = File.ReadAllText(path)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n');
        string categoryKey = component.IsProp ? $"p{component.Slot}" : component.Slot.ToString();
        int tableStart = FindTableStart(lines);
        int tableEnd = FindBlockEnd(lines, tableStart);
        int categoryStart = FindLine(
            lines,
            $@"^\s{{2}}\['{Regex.Escape(categoryKey)}'\]\s*=\s*\{{\s*$",
            tableStart + 1,
            tableEnd);
        if (categoryStart < 0)
        {
            throw new InvalidDataException($"Blacklist category {categoryKey} was not found in {Path.GetFileName(path)}.");
        }

        int categoryEnd = FindBlockEnd(lines, categoryStart);
        int entryStart = FindLine(lines, $@"^\s{{4}}\[{globalIndex}\]\s*=", categoryStart + 1, categoryEnd);
        if (entryStart < 0)
        {
            return null;
        }

        string rule = lines[entryStart].Split('=', 2)[1].TrimStart();
        if (Regex.IsMatch(rule, @"^\{\s*(?:--.*)?$")) return null;
        Match match = Regex.Match(rule,
            """^(?:'(?<single>(?:\\.|[^'])*)'|"(?<double>(?:\\.|[^"])*)"|(?<boolean>true|false))\s*,?\s*(?:--.*)?$""",
            RegexOptions.CultureInvariant);
        if (!match.Success)
            throw new InvalidDataException($"Could not verify the existing whole-model access rule for clothing #{globalIndex}. No textures were imported.");
        if (match.Groups["boolean"].Success)
            return match.Groups["boolean"].Value == "true" ? "No one (whole model blocked)" : "Public (explicit whole-model rule)";
        return match.Groups["single"].Success
            ? UnescapeLua(match.Groups["single"].Value)
            : UnescapeLua(match.Groups["double"].Value).Replace("\\\"", "\"", StringComparison.Ordinal);
    }

    private static readonly Regex AccessRulePattern = new(
        """^(?<prefix>\s*\[(?<index>\d+)\]\s*=\s*)(?:'(?<single>(?:\\.|[^'])*)'|"(?<double>(?:\\.|[^"])*)"|(?<boolean>true|false))(?<tail>\s*,?\s*(?:--.*)?)$""",
        RegexOptions.CultureInvariant);

    private sealed record AccessEntry(int CategoryStart, int Start, int End, ClothingAccessRule? WholeRule,
        Dictionary<int, (ClothingAccessRule Rule, int Line)> TextureRules);

    public static ClothingAccessSnapshot ReadItemAccess(string rootPath, Gender gender, ComponentDefinition component, int globalIndex)
    {
        string path = GetPath(rootPath, gender);
        string text = File.ReadAllText(path);
        AccessEntry entry = ReadAccessEntry(SplitLines(text), component, globalIndex);
        return new ClothingAccessSnapshot(gender, component, globalIndex, path, text, entry.WholeRule,
            entry.TextureRules.ToDictionary(pair => pair.Key, pair => pair.Value.Rule));
    }

    private static AccessEntry ReadAccessEntry(IReadOnlyList<string> lines, ComponentDefinition component, int globalIndex)
    {
        string key = component.IsProp ? $"p{component.Slot}" : component.Slot.ToString();
        int tableStart = FindTableStart(lines);
        int categoryStart = FindLine(lines, $@"^\s{{2}}\['{Regex.Escape(key)}'\]\s*=\s*\{{\s*(?:--.*)?$",
            tableStart + 1, FindBlockEnd(lines, tableStart));
        if (categoryStart < 0) throw new InvalidDataException($"Blacklist category {key} was not found.");
        int categoryEnd = FindBlockEnd(lines, categoryStart);
        string entryPattern = $@"^\s{{4}}\[{globalIndex}\]\s*=";
        int start = FindLine(lines, entryPattern, categoryStart + 1, categoryEnd);
        var rules = new Dictionary<int, (ClothingAccessRule Rule, int Line)>();
        if (start < 0) return new(categoryStart, -1, -1, null, rules);
        bool isTable = Regex.IsMatch(lines[start], @"=\s*\{\s*(?:--.*)?$");
        int end = isTable ? FindBlockEnd(lines, start) : start;
        if (FindLine(lines, entryPattern, end + 1, categoryEnd) >= 0)
            throw new InvalidDataException($"Clothing #{globalIndex} has duplicate blacklist entries.");
        if (!isTable) return new(categoryStart, start, end, ParseAccessRule(lines[start]), rules);
        for (int line = start + 1; line < end; line++)
        {
            if (string.IsNullOrWhiteSpace(lines[line]) || lines[line].TrimStart().StartsWith("--", StringComparison.Ordinal)) continue;
            Match match = AccessRulePattern.Match(lines[line]);
            if (!match.Success || !rules.TryAdd(int.Parse(match.Groups["index"].Value), (ParseAccessRule(lines[line]), line)))
                throw new InvalidDataException($"Unsupported or duplicate texture rule for clothing #{globalIndex} at line {line + 1}.");
        }
        return new(categoryStart, start, end, null, rules);
    }

    private static ClothingAccessRule ParseAccessRule(string line)
    {
        Match match = AccessRulePattern.Match(line);
        if (!match.Success) throw new InvalidDataException($"Unsupported clothing access rule: {line.Trim()}");
        if (match.Groups["boolean"].Success) return new(null, match.Groups["boolean"].Value == "true");
        string value = match.Groups["single"].Success ? match.Groups["single"].Value : match.Groups["double"].Value;
        return new(UnescapeLua(value).Replace("\\\"", "\"", StringComparison.Ordinal));
    }

    private static string ToLua(ClothingAccessRule rule) => rule.Group is { Length: > 0 } group
        ? $"'{EscapeLua(group)}'" : rule.Flag == true ? "true" : "false";

    private static string ReplaceAccessValue(string line, ClothingAccessRule rule)
    {
        Match match = AccessRulePattern.Match(line);
        return match.Groups["prefix"].Value + ToLua(rule) + match.Groups["tail"].Value;
    }

    private static string[] SplitLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    public static bool SaveItemAccess(string rootPath, ClothingAccessSnapshot snapshot, ClothingAccessRule? wholeRule,
        IReadOnlyDictionary<int, ClothingAccessRule> textureRules)
    {
        if (wholeRule != null && textureRules.Count > 0) throw new InvalidOperationException("Choose whole-item access or per-texture access.");
        if (textureRules.Keys.Any(index => index < 0)) throw new ArgumentException("Texture indexes must be non-negative.");
        string path = GetPath(rootPath, snapshot.Gender);
        if (!path.Equals(snapshot.Path, StringComparison.OrdinalIgnoreCase) || File.ReadAllText(path) != snapshot.OriginalText)
            throw new IOException("The blacklist changed during review. Reopen Set item access and review the latest rules.");
        if (wholeRule == snapshot.WholeRule && textureRules.Count == snapshot.TextureRules.Count &&
            textureRules.All(pair => snapshot.TextureRules.TryGetValue(pair.Key, out ClothingAccessRule? rule) && rule == pair.Value)) return false;

        string newline = snapshot.OriginalText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = SplitLines(snapshot.OriginalText).ToList();
        AccessEntry entry = ReadAccessEntry(lines, snapshot.Component, snapshot.GlobalIndex);
        int number = snapshot.GlobalIndex;
        if (entry.Start >= 0 && entry.WholeRule == null && wholeRule == null && textureRules.Count > 0)
        {
            // Change only the requested texture lines; preserve the comments and other rules.
            foreach (var existing in entry.TextureRules.OrderByDescending(pair => pair.Value.Line))
            {
                if (!textureRules.TryGetValue(existing.Key, out ClothingAccessRule? desired)) lines.RemoveAt(existing.Value.Line);
                else if (existing.Value.Rule != desired) lines[existing.Value.Line] = ReplaceAccessValue(lines[existing.Value.Line], desired);
            }
            foreach (var added in textureRules.Where(pair => !entry.TextureRules.ContainsKey(pair.Key)).OrderBy(pair => pair.Key))
            {
                int end = FindBlockEnd(lines, entry.Start);
                int insert = end;
                Match? previous = null;
                int previousLine = -1;
                for (int line = entry.Start + 1; line < end; line++)
                {
                    Match match = AccessRulePattern.Match(lines[line]);
                    if (!match.Success) continue;
                    if (int.Parse(match.Groups["index"].Value) > added.Key) { insert = line; break; }
                    previous = match;
                    previousLine = line;
                }
                // A formerly last Lua table member may omit its comma.
                if (previous != null && !previous.Groups["tail"].Value.TrimStart().StartsWith(",", StringComparison.Ordinal))
                    lines[previousLine] = lines[previousLine].Insert(previous.Groups["tail"].Index, ",");
                lines.Insert(insert, $"      [{added.Key}] = {ToLua(added.Value)},");
            }
        }
        else if (entry.WholeRule != null && wholeRule != null)
        {
            lines[entry.Start] = ReplaceAccessValue(lines[entry.Start], wholeRule);
        }
        else
        {
            int insert = entry.Start >= 0 ? entry.Start : entry.CategoryStart + 1;
            if (entry.Start >= 0) lines.RemoveRange(entry.Start, entry.End - entry.Start + 1);
            if (wholeRule != null) lines.Insert(insert, $"    [{number}] = {ToLua(wholeRule)},");
            else if (textureRules.Count > 0)
            {
                lines.InsertRange(insert, [$"    [{number}] = {{", .. textureRules.OrderBy(pair => pair.Key)
                    .Select(pair => $"      [{pair.Key}] = {ToLua(pair.Value)},"), "    },"]);
            }
        }

        using var backup = new ClothingBackup(rootPath);
        backup.Save(path);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".blrp-blacklisting";
        try
        {
            File.WriteAllText(temporary, string.Join(newline, lines), new UTF8Encoding(false));
            if (File.ReadAllText(path) != snapshot.OriginalText)
                throw new IOException("The blacklist changed during review. Reopen Set item access and review the latest rules.");
            File.Move(temporary, path, true);
            return true;
        }
        finally { File.Delete(temporary); }
    }

    public static void AddDrawable(
        string rootPath,
        Gender gender,
        ComponentDefinition component,
        int globalIndex,
        string business) =>
        Update(rootPath, gender, component, globalIndex, null, business);

    public static void AddTexture(
        string rootPath,
        Gender gender,
        ComponentDefinition component,
        int globalIndex,
        int textureIndex,
        string business) =>
        Update(rootPath, gender, component, globalIndex, textureIndex, business);

    private static void Update(
        string rootPath,
        Gender gender,
        ComponentDefinition component,
        int globalIndex,
        int? textureIndex,
        string business)
    {
        business = business.Trim();
        if (business.Length == 0)
        {
            throw new ArgumentException("Choose a business before blacklisting clothing.", nameof(business));
        }

        string fullRoot = Path.GetFullPath(rootPath);
        string path = GetPath(rootPath, gender);
        string fileName = Path.GetFileName(path);

        string text = File.ReadAllText(path);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        string categoryKey = component.IsProp ? $"p{component.Slot}" : component.Slot.ToString();
        int tableStart = FindTableStart(lines);
        int tableEnd = FindBlockEnd(lines, tableStart);
        int categoryStart = FindLine(
            lines,
            $@"^\s{{2}}\['{Regex.Escape(categoryKey)}'\]\s*=\s*\{{\s*$",
            tableStart + 1,
            tableEnd);
        if (categoryStart < 0)
        {
            throw new InvalidDataException($"Blacklist category {categoryKey} was not found in {fileName}.");
        }

        int categoryEnd = FindBlockEnd(lines, categoryStart);
        int entryStart = FindLine(
            lines,
            $@"^\s{{4}}\[{globalIndex}\]\s*=",
            categoryStart + 1,
            categoryEnd);
        string escapedBusiness = EscapeLua(business);

        if (textureIndex == null)
        {
            if (entryStart >= 0)
            {
                if (HasBusiness(lines[entryStart], escapedBusiness))
                {
                    return;
                }
                throw new InvalidOperationException(
                    $"Clothing #{globalIndex} already has a blacklist entry. It was not overwritten.");
            }

            lines.Insert(categoryEnd, $"    [{globalIndex}] = '{escapedBusiness}',");
        }
        else if (entryStart < 0)
        {
            lines.InsertRange(categoryEnd,
            [
                $"    [{globalIndex}] = {{",
                $"      [{textureIndex.Value}] = '{escapedBusiness}',",
                "    },"
            ]);
        }
        else if (Regex.IsMatch(lines[entryStart], @"=\s*\{\s*$"))
        {
            int entryEnd = FindBlockEnd(lines, entryStart);
            int textureLine = FindLine(
                lines,
                $@"^\s{{6}}\[{textureIndex.Value}\]\s*=",
                entryStart + 1,
                entryEnd);
            if (textureLine >= 0)
            {
                if (HasBusiness(lines[textureLine], escapedBusiness))
                {
                    return;
                }
                throw new InvalidOperationException(
                    $"Clothing #{globalIndex} texture #{textureIndex.Value} is already blacklisted. It was not overwritten.");
            }

            lines.Insert(entryEnd, $"      [{textureIndex.Value}] = '{escapedBusiness}',");
        }
        else
        {
            if (HasBusiness(lines[entryStart], escapedBusiness))
            {
                return;
            }
            throw new InvalidOperationException(
                $"Clothing #{globalIndex} is already blacklisted as a whole drawable. It was not overwritten.");
        }

        using var backup = new ClothingBackup(fullRoot);
        backup.Save(path);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".blrp-blacklisting";
        try
        {
            File.WriteAllText(temporary, string.Join(newline, lines), new UTF8Encoding(false));
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static int FindLine(
        IReadOnlyList<string> lines,
        string pattern,
        int start = 0,
        int? end = null)
    {
        var regex = new Regex(pattern, RegexOptions.CultureInvariant);
        int limit = Math.Min(end ?? lines.Count, lines.Count);
        for (int index = start; index < limit; index++)
        {
            if (regex.IsMatch(lines[index]))
            {
                return index;
            }
        }
        return -1;
    }

    internal static int FindTableStart(IReadOnlyList<string> lines)
    {
        for (int index = lines.Count - 1; index >= 0; index--)
        {
            if (Regex.IsMatch(lines[index], @"^blacklists\[.+\]\s*=\s*\{\s*$", RegexOptions.CultureInvariant))
            {
                return index;
            }
        }
        throw new InvalidDataException("The live blacklist table was not found.");
    }

    internal static int FindBlockEnd(IReadOnlyList<string> lines, int start)
    {
        int depth = 0;
        for (int index = start; index < lines.Count; index++)
        {
            string code = lines[index].Split("--", 2, StringSplitOptions.None)[0];
            depth += code.Count(character => character == '{');
            depth -= code.Count(character => character == '}');
            if (index > start && depth == 0)
            {
                return index;
            }
        }
        throw new InvalidDataException("The blacklist contains an unterminated Lua table.");
    }

    private static string EscapeLua(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("'", "\\'", StringComparison.Ordinal);

    internal static string UnescapeLua(string value) => value
        .Replace("\\'", "'", StringComparison.Ordinal)
        .Replace("\\\\", "\\", StringComparison.Ordinal);

    private static bool HasBusiness(string line, string escapedBusiness) => Regex.IsMatch(
        line,
        $@"=\s*'{Regex.Escape(escapedBusiness)}'\s*,?\s*(?:--.*)?$",
        RegexOptions.CultureInvariant);

    internal static string GetPath(string rootPath, Gender gender)
    {
        string fileName = gender == Gender.Male ? "mp_m_freemode_01.lua" : "mp_f_freemode_01.lua";
        string path = Path.Combine(
            Path.GetFullPath(rootPath),
            "blrp_clothingstore",
            "blacklists",
            fileName);
        return File.Exists(path)
            ? path
            : throw new FileNotFoundException("Could not find the clothing blacklist.", path);
    }

    internal static bool AccessReviewSelfTest()
    {
        DirectoryInfo fixture = Directory.CreateTempSubdirectory("blrp-review-access-");
        string root = fixture.FullName;
        try
        {
            string directory = Path.Combine(root, "blrp_clothingstore", "blacklists");
            Directory.CreateDirectory(directory);
            string male = Path.Combine(directory, "mp_m_freemode_01.lua");
            string female = Path.Combine(directory, "mp_f_freemode_01.lua");
            const string original = """
                blacklists[`mp_m_freemode_01`] = {
                  sex = 'male',
                  ['9'] = {
                    [127] = {
                      [0] = 'Lost MC', -- retain comment
                      [2] = true,
                      [4] = "LSFD", -- existing assignment
                      [7] = false -- last row has no comma
                    },
                    [128] = 'LEO', -- unrelated model
                  },
                  ['p0'] = {
                    [215] = 'Bean Machine',
                  },
                }
                """;
            File.WriteAllText(male, original);
            File.WriteAllText(female, "blacklists[`mp_f_freemode_01`] = {\n  sex = 'female',\n}\n");
            var component = ClothingComponents.ByCode["task"];
            ClothingAccessSnapshot before = ReadItemAccess(root, Gender.Male, component, 127);
            if (before.WholeRule != null || before.TextureRules.Count != 4 || before.TextureRules[2].Flag != true ||
                before.TextureRules[7].Flag != false || before.TextureRules[4].Group != "LSFD" || before.TextureRules.ContainsKey(1)) return false;
            var edited = new Dictionary<int, ClothingAccessRule>(before.TextureRules)
            {
                [1] = new("Lost MC"), [4] = new("Bob's Burgers|LEO"), [8] = new("Lost MC")
            };
            edited.Remove(2);
            if (!SaveItemAccess(root, before, null, edited)) return false;
            ClothingAccessSnapshot after = ReadItemAccess(root, Gender.Male, component, 127);
            string result = File.ReadAllText(male);
            if (after.TextureRules.Count != edited.Count || edited.Any(pair => after.TextureRules[pair.Key] != pair.Value) ||
                !result.Contains("[0] = 'Lost MC', -- retain comment", StringComparison.Ordinal) ||
                !result.Contains("[128] = 'LEO', -- unrelated model", StringComparison.Ordinal) ||
                !result.Contains("[7] = false, -- last row has no comma", StringComparison.Ordinal) ||
                !result.Contains("-- existing assignment", StringComparison.Ordinal) ||
                SaveItemAccess(root, after, null, edited)) return false;
            var restrictions = ReadPreviewRestrictions(directory);
            if (restrictions["male/9/127/1"] != "Lost MC" || restrictions["male/9/127/4"] != "Bob's Burgers|LEO" ||
                restrictions.ContainsKey("male/9/127/2") || restrictions.ContainsKey("male/9/127/7")) return false;
            try { SaveItemAccess(root, before, null, edited); return false; }
            catch (IOException) { }
            ClothingAccessSnapshot whole = ReadItemAccess(root, Gender.Male, component, 128);
            if (whole.WholeRule?.Group != "LEO" || !SaveItemAccess(root, whole, null,
                    new Dictionary<int, ClothingAccessRule> { [0] = whole.WholeRule, [1] = new("Lost MC") })) return false;
            var split = ReadItemAccess(root, Gender.Male, component, 128);
            if (split.WholeRule != null || split.TextureRules[0].Group != "LEO" || split.TextureRules[1].Group != "Lost MC") return false;
            if (!SaveItemAccess(root, split, null, new Dictionary<int, ClothingAccessRule>()) ||
                ReadItemAccess(root, Gender.Male, component, 128).TextureRules.Count != 0) return false;
            return ReadItemAccess(root, Gender.Male, ClothingComponents.ByCode["p_head"], 215).WholeRule?.Group == "Bean Machine" &&
                ReadItemAccess(root, Gender.Male, component, 127).TextureRules[8].Group == "Lost MC";
        }
        finally { fixture.Delete(recursive: true); }
    }

    internal static bool SelfTest()
    {
        string root = Path.Combine(Path.GetTempPath(), "BLRP-Clothing-Blacklist-Test-" + Guid.NewGuid());
        string directory = Path.Combine(root, "blrp_clothingstore", "blacklists");
        Directory.CreateDirectory(directory);
        const string fixture = "--[[\r\nblacklists[`mp_m_freemode_01`] = {\r\n  ['4'] = {\r\n  },\r\n}\r\n]]\r\nblacklists[`mp_m_freemode_01`] = {\r\n  sex = 'male',\r\n  ['4'] = {\r\n  },\r\n}\r\n";
        File.WriteAllText(Path.Combine(directory, "mp_m_freemode_01.lua"), fixture);
        File.WriteAllText(
            Path.Combine(directory, "existing.lua"),
            "sex = 'female'\r\n  [1] = 'LEO',\r\n  [2] = 'Bob\\'s Burgers',\r\n");

        AddDrawable(root, Gender.Male, ClothingComponents.ByCode["lowr"], 400, "Bob's Burgers");
        AddTexture(root, Gender.Male, ClothingComponents.ByCode["lowr"], 401, 2, "Aces and Eights");
        AddDrawable(root, Gender.Male, ClothingComponents.ByCode["lowr"], 400, "Bob's Burgers");
        AddTexture(root, Gender.Male, ClothingComponents.ByCode["lowr"], 401, 2, "Aces and Eights");
        string result = File.ReadAllText(Path.Combine(directory, "mp_m_freemode_01.lua"));
        IReadOnlyList<string> names = GetRestrictionNames(root);
        return names.Contains("LEO") &&
               names.Contains("Bob's Burgers") &&
               !names.Contains("female") &&
               GetDrawableRestriction(root, Gender.Male, ClothingComponents.ByCode["lowr"], 400) == "Bob's Burgers" &&
               GetDrawableRestriction(root, Gender.Male, ClothingComponents.ByCode["lowr"], 401) == null &&
               result.Contains("[400] = 'Bob\\'s Burgers',", StringComparison.Ordinal) &&
               result.Contains("[401] = {", StringComparison.Ordinal) &&
               result.Contains("[2] = 'Aces and Eights',", StringComparison.Ordinal) &&
               (ImportDirectories.KeepLocalBackups
                   ? Directory.EnumerateFiles(Path.Combine(root, ".clothing-locator-backups"), "*.lua", SearchOption.AllDirectories).Count() == 2
                   : !Directory.Exists(Path.Combine(root, ".clothing-locator-backups")));
    }
}
