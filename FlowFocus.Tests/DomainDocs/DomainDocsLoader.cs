using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FlowFocus.Tests.DomainDocs;

public sealed record AxisSpec(string Id, string Title, IReadOnlyList<string> Code, int Line);
public sealed record EngineSpec(string Id, string Title, string Doc, IReadOnlyList<string> Code, int Line);
public sealed record PairSpec(string A, string B, string Status, IReadOnlyList<string> Rules, string Note, int Line);
public sealed record EngineAxisSpec(string Engine, string Axis, string Mode, IReadOnlyList<string> Rules, string Note, int Line);
public sealed record RuleDef(string Id, string FilePath, int Line);

public sealed record DomainDocsSnapshot(
    string RepoRoot,
    string DocsDir,
    IReadOnlyList<AxisSpec> Axes,
    IReadOnlyList<EngineSpec> Engines,
    IReadOnlyList<PairSpec> Pairs,
    IReadOnlyList<EngineAxisSpec> EngineAxes,
    IReadOnlyList<RuleDef> Rules);

/// <summary>
/// Загрузчик доменной документации из чистого Markdown и детерминированный рендерер OVERVIEW.md.
/// </summary>
public static partial class DomainDocsLoader
{
    private static readonly char[] Superscripts = ['⁰', '¹', '²', '³', '⁴', '⁵', '⁶', '⁷', '⁸', '⁹'];

    [GeneratedRegex(@"^#{2,4}\s+(RULE-[A-Z0-9-]+)\b")]
    private static partial Regex RuleHeadingRegex();

    [GeneratedRegex(@"^\|(\s*:?-+:?\s*\|)+\s*$")]
    private static partial Regex TableSeparatorRegex();

    public static DomainDocsSnapshot Load()
    {
        var repoRoot = FindRepoRoot();
        var docsDir = Path.Combine(repoRoot, "docs", "domain");

        var axes = ParseTable(Path.Combine(docsDir, "axes.md"), 0, ["Axis", "Описание", "Код"])
            .Select(r => new AxisSpec(Tick(r.Cells[0]), r.Cells[1], SplitCsv(r.Cells[2]), r.Line))
            .ToList();

        var pairs = ParseTable(Path.Combine(docsDir, "pairs.md"), 0, ["A", "B", "Status", "Rules", "Note"])
            .Select(r => new PairSpec(Tick(r.Cells[0]), Tick(r.Cells[1]), Tick(r.Cells[2]), SplitCsv(r.Cells[3]), r.Cells[4], r.Line))
            .ToList();

        var engines = new List<EngineSpec>();
        var engineAxes = new List<EngineAxisSpec>();
        foreach (var file in Directory.GetFiles(Path.Combine(docsDir, "engines"), "*.md").OrderBy(Path.GetFileNameWithoutExtension, StringComparer.Ordinal))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            var lines = File.ReadAllLines(file);
            var titleLine = Array.FindIndex(lines, l => l.TrimStart().StartsWith("# ", StringComparison.Ordinal));
            var title = titleLine >= 0 ? lines[titleLine].Trim()[2..].Trim() : string.Empty;

            var codeStart = FindHeading(lines, "## Точки в коде");
            if (codeStart < 0) throw new FormatException($"В '{file}' отсутствует секция '## Точки в коде'.");
            var code = lines.Skip(codeStart).TakeWhile(l => !l.TrimStart().StartsWith("## ", StringComparison.Ordinal))
                .Select(l => l.Trim()).Where(l => l.StartsWith("- ", StringComparison.Ordinal))
                .Select(l => Tick(l[2..])).Where(s => s.Length > 0).ToList();

            engines.Add(new EngineSpec(id, title, $"engines/{Path.GetFileName(file)}", code, titleLine + 1));

            var tableStart = FindHeading(lines, "## Матрица осей");
            if (tableStart < 0) throw new FormatException($"В '{file}' отсутствует секция '## Матрица осей'.");
            foreach (var r in ParseTable(file, tableStart, ["Axis", "Mode", "Rules", "Note"], lines))
            {
                engineAxes.Add(new EngineAxisSpec(id, Tick(r.Cells[0]), Tick(r.Cells[1]), SplitCsv(r.Cells[2]), r.Cells[3], r.Line));
            }
        }

        var rules = Directory.GetFiles(docsDir, "*.md", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .SelectMany(f => File.ReadAllLines(f).Select((l, idx) => (Match: RuleHeadingRegex().Match(l.Trim()), File: f, Line: idx + 1)))
            .Where(x => x.Match.Success)
            .Select(x => new RuleDef(x.Match.Groups[1].Value, x.File, x.Line))
            .ToList();

        return new DomainDocsSnapshot(repoRoot, docsDir, axes, engines, pairs, engineAxes, rules);
    }

    public static string RenderOverview(DomainDocsSnapshot snap)
    {
        var sb = new StringBuilder();
        var ruleLinks = snap.Rules.ToDictionary(
            r => r.Id,
            r => $"{Path.GetRelativePath(snap.DocsDir, r.FilePath).Replace('\\', '/')}#{r.Id.ToLowerInvariant()}",
            StringComparer.Ordinal);

        var tbdPairs = snap.Pairs.Count(p => p.Status == "tbd");
        var tbdCells = snap.EngineAxes.Count(ea => ea.Mode == "tbd");

        sb.Append("# Обзор матрицы домена (OVERVIEW)\n\n");
        sb.Append("> Автогенерируемая 2D-сводка. Не редактируйте вручную — источник правды находится в `pairs.md` и таблицах `## Матрица осей` в `engines/*.md`.\n");
        sb.Append("> Для обновления запустите:\n");
        sb.Append("> `$env:UPDATE_DOMAIN_OVERVIEW=\"1\"; dotnet test FlowFocus.Tests/FlowFocus.Tests.csproj --filter \"FullyQualifiedName~Overview_ShouldBeUpToDateWithTables\" --no-restore; Remove-Item Env:UPDATE_DOMAIN_OVERVIEW`\n\n");

        sb.Append("## Покрытие\n\n");
        sb.Append(CultureInfo.InvariantCulture, $"- Осей: **{snap.Axes.Count}**, движков: **{snap.Engines.Count}**, правил (`RULE-*`): **{snap.Rules.Count}**\n");
        sb.Append(CultureInfo.InvariantCulture, $"- Пары (`Ось × Ось`): **{snap.Pairs.Count - tbdPairs}/{snap.Pairs.Count}** разобрано (`{tbdPairs}` tbd)\n");
        sb.Append(CultureInfo.InvariantCulture, $"- Движки (`Движок × Ось`): **{snap.EngineAxes.Count - tbdCells}/{snap.EngineAxes.Count}** разобрано (`{tbdCells}` tbd)\n\n");

        var pairMap = snap.Pairs.ToDictionary(p => NormPair(p.A, p.B));
        sb.Append(CultureInfo.InvariantCulture, $"## Оси × Оси ({snap.Axes.Count}×{snap.Axes.Count})\n\n");
        sb.Append("Легенда: `·` `independent` · `✗` `forbidden` · `⚡` `interacts` · `?` `tbd` · `—` диагональ · надстрочная цифра (`¹`, `²`, …) — число привязанных `RULE-*` (кликабельно)\n\n");
        AppendTableHeader(sb, "Ось", snap.Axes);
        foreach (var row in snap.Axes)
        {
            sb.Append(CultureInfo.InvariantCulture, $"| **{row.Id}** |");
            foreach (var col in snap.Axes)
            {
                if (row.Id == col.Id) { sb.Append(" — |"); continue; }
                var cell = pairMap.TryGetValue(NormPair(row.Id, col.Id), out var p)
                    ? FormatCell(PairSymbol(p.Status), p.Rules, "pairs.md", ruleLinks)
                    : "!";
                sb.Append(CultureInfo.InvariantCulture, $" {cell} |");
            }
            sb.Append('\n');
        }

        var eaMap = snap.EngineAxes.ToDictionary(ea => (ea.Engine, ea.Axis));
        sb.Append(CultureInfo.InvariantCulture, $"\n## Движки × Оси ({snap.Engines.Count}×{snap.Axes.Count})\n\n");
        sb.Append("Порядок выполнения движков описан в [README.md](README.md#порядок-выполнения-execution-pipeline).\n\n");
        sb.Append("Легенда: `R` `reads` · `M` `mutates` · `·` `ignores` · `?` `tbd` · надстрочная цифра (`¹`, `²`, …) — число привязанных `RULE-*` (кликабельно)\n\n");
        AppendTableHeader(sb, "Движок", snap.Axes);
        foreach (var eng in snap.Engines)
        {
            sb.Append(CultureInfo.InvariantCulture, $"| **{eng.Id}** |");
            foreach (var axis in snap.Axes)
            {
                var cell = eaMap.TryGetValue((eng.Id, axis.Id), out var ea)
                    ? FormatCell(ModeSymbol(ea.Mode), ea.Rules, $"{eng.Doc}#матрица-осей", ruleLinks)
                    : "!";
                sb.Append(CultureInfo.InvariantCulture, $" {cell} |");
            }
            sb.Append('\n');
        }

        return sb.ToString();
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "FlowFocus.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException($"Не найден корень репозитория (FlowFocus.sln) от '{AppContext.BaseDirectory}'.");
    }

    private static int FindHeading(string[] lines, string heading) =>
        Array.FindIndex(lines, l => l.Trim().Equals(heading, StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i + 1 : -1;

    private static List<(int Line, string[] Cells)> ParseTable(string path, int start, string[] headers, string[]? preloaded = null)
    {
        var lines = preloaded ?? File.ReadAllLines(path);
        var hdr = -1;
        for (var i = start; i < lines.Length; i++)
        {
            var t = lines[i].Trim();
            if (i > start && t.StartsWith("## ", StringComparison.Ordinal)) break;
            if (t.StartsWith('|')) { hdr = i; break; }
        }

        if (hdr < 0) throw new FormatException($"В '{path}' не найдена таблица ({string.Join(" | ", headers)}).");
        var hdrCells = SplitRow(lines[hdr], hdr + 1, path);
        if (!hdrCells.Select(Tick).SequenceEqual(headers, StringComparer.OrdinalIgnoreCase))
            throw new FormatException($"В '{path}:{hdr + 1}' ожидался заголовок '| {string.Join(" | ", headers)} |'.");
        if (hdr + 1 >= lines.Length || !TableSeparatorRegex().IsMatch(lines[hdr + 1].Trim()))
            throw new FormatException($"В '{path}:{hdr + 2}' ожидался разделитель таблицы.");

        var rows = new List<(int, string[])>();
        for (var i = hdr + 2; i < lines.Length && lines[i].TrimStart().StartsWith('|'); i++)
        {
            var cells = SplitRow(lines[i], i + 1, path);
            if (cells.Length != headers.Length) throw new FormatException($"В '{path}:{i + 1}' ожидалось {headers.Length} ячеек.");
            rows.Add((i + 1, cells));
        }
        return rows;
    }

    private static string[] SplitRow(string line, int lineNo, string path)
    {
        var t = line.Trim();
        if (!t.StartsWith('|') || !t.EndsWith('|')) throw new FormatException($"В '{path}:{lineNo}' строка таблицы должна быть в границах '|...|'.");
        return [.. t[1..^1].Split('|').Select(c => c.Trim())];
    }

    private static List<string> SplitCsv(string cell) =>
        [.. cell.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Tick).Where(s => s.Length > 0)];

    private static string Tick(string s) => s.Trim() is { Length: >= 2 } t && t[0] == '`' && t[^1] == '`' ? t[1..^1].Trim() : s.Trim();

    private static void AppendTableHeader(StringBuilder sb, string firstCol, IReadOnlyList<AxisSpec> axes)
    {
        sb.Append(CultureInfo.InvariantCulture, $"| {firstCol} | ").AppendJoin(" | ", axes.Select(a => a.Id)).Append(" |\n|---|");
        foreach (var _ in axes) sb.Append(":---:|");
        sb.Append('\n');
    }

    private static string FormatCell(string sym, IReadOnlyList<string> rules, string fallbackLink, Dictionary<string, string> ruleLinks)
    {
        if (rules.Count == 0) return sym;
        if (rules.Count == 1 && ruleLinks.TryGetValue(rules[0], out var link)) return $"[{sym}¹]({link})";
        var sup = string.Concat(rules.Count.ToString(CultureInfo.InvariantCulture).Select(c => Superscripts[c - '0']));
        return $"[{sym}{sup}]({fallbackLink})";
    }

    private static (string, string) NormPair(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);
    private static string PairSymbol(string s) => s switch { "independent" => "·", "forbidden" => "✗", "interacts" => "⚡", "tbd" => "?", _ => s };
    private static string ModeSymbol(string m) => m switch { "reads" => "R", "mutates" => "M", "ignores" => "·", "tbd" => "?", _ => m };
}
