using System.Text;
using FluentAssertions;
using Xunit.Abstractions;

namespace FlowFocus.Tests.DomainDocs;

/// <summary>
/// Автоматический линтер полноты и непротиворечивости доменной документации в docs/domain/.
/// </summary>
public sealed class DomainDocsLinterTests(ITestOutputHelper output)
{
    private static readonly bool StrictNoTbd = true;
    private static readonly bool RequireRules = false;

    private static readonly HashSet<string> ValidPairStatuses = ["independent", "forbidden", "interacts", "tbd"];
    private static readonly HashSet<string> ValidEngineAxisModes = ["reads", "mutates", "ignores", "tbd"];

    private static string NormPair(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? $"{a} <-> {b}" : $"{b} <-> {a}";
    private static string NormLf(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');

    [Fact]
    public void Matrix_ShouldHaveValidSchema_UniqueIds_AndExistingPaths()
    {
        var snap = DomainDocsLoader.Load();
        snap.Axes.Should().NotBeEmpty("в axes.md должен быть задан словарь осей");
        snap.Engines.Should().NotBeEmpty("в docs/domain/engines/ должен быть хотя бы один файл движка");

        var axisIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var axis in snap.Axes)
        {
            axis.Id.Should().NotBeNullOrWhiteSpace($"ось на строке {axis.Line} в axes.md должна иметь id");
            axis.Title.Should().NotBeNullOrWhiteSpace($"ось '{axis.Id}' в axes.md должна иметь описание");
            axisIds.Add(axis.Id).Should().BeTrue($"дублирующийся id оси '{axis.Id}' в axes.md (строка {axis.Line})");
            axis.Code.Should().NotBeEmpty($"ось '{axis.Id}' в axes.md должна ссылаться хотя бы на один файл кода");
            foreach (var rel in axis.Code)
                File.Exists(Path.Combine(snap.RepoRoot, rel.Replace('/', Path.DirectorySeparatorChar)))
                    .Should().BeTrue($"файл '{rel}' для оси '{axis.Id}' должен существовать");
        }

        var engineIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var eng in snap.Engines)
        {
            eng.Id.Should().NotBeNullOrWhiteSpace($"движок на строке {eng.Line} должен иметь id");
            eng.Title.Should().NotBeNullOrWhiteSpace($"движок '{eng.Id}' должен иметь заголовок");
            engineIds.Add(eng.Id).Should().BeTrue($"дублирующийся id движка '{eng.Id}'");
            eng.Code.Should().NotBeEmpty($"движок '{eng.Id}' должен перечислять файлы в '## Точки в коде'");
            foreach (var rel in eng.Code)
                File.Exists(Path.Combine(snap.RepoRoot, rel.Replace('/', Path.DirectorySeparatorChar)))
                    .Should().BeTrue($"файл '{rel}' для движка '{eng.Id}' должен существовать");
        }

        var seenPairs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in snap.Pairs)
        {
            axisIds.Should().Contain(p.A, $"неизвестная ось '{p.A}' в pairs.md:{p.Line}");
            axisIds.Should().Contain(p.B, $"неизвестная ось '{p.B}' в pairs.md:{p.Line}");
            p.A.Should().NotBe(p.B, $"самоссылка '{p.A}' в pairs.md:{p.Line}");
            ValidPairStatuses.Should().Contain(p.Status, $"некорректный статус '{p.Status}' в pairs.md:{p.Line}");
            seenPairs.Add(NormPair(p.A, p.B)).Should().BeTrue($"дубль пары '{NormPair(p.A, p.B)}' в pairs.md:{p.Line}");
        }

        var seenCells = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ea in snap.EngineAxes)
        {
            engineIds.Should().Contain(ea.Engine, $"неизвестный движок '{ea.Engine}' (строка {ea.Line})");
            axisIds.Should().Contain(ea.Axis, $"неизвестная ось '{ea.Axis}' в таблице '{ea.Engine}' (строка {ea.Line})");
            ValidEngineAxisModes.Should().Contain(ea.Mode, $"некорректный mode '{ea.Mode}' в '{ea.Engine}' (строка {ea.Line})");
            seenCells.Add($"{ea.Engine} :: {ea.Axis}").Should().BeTrue($"дубль '{ea.Engine} :: {ea.Axis}' (строка {ea.Line})");
        }
    }

    [Fact]
    public void Matrix_ShouldCoverAllUnorderedAxisPairs()
    {
        var snap = DomainDocsLoader.Load();
        var declared = snap.Pairs.Select(p => NormPair(p.A, p.B)).ToHashSet(StringComparer.Ordinal);
        var missing = (from i in Enumerable.Range(0, snap.Axes.Count)
                       from j in Enumerable.Range(i + 1, snap.Axes.Count - i - 1)
                       let key = NormPair(snap.Axes[i].Id, snap.Axes[j].Id)
                       where !declared.Contains(key)
                       select key).ToList();

        missing.Should().BeEmpty($"в pairs.md не описаны все пары осей. Недостающие ({missing.Count}): {string.Join(", ", missing)}");
    }

    [Fact]
    public void Matrix_ShouldCoverAllEngineAxisCombinations()
    {
        var snap = DomainDocsLoader.Load();
        var declared = snap.EngineAxes.Select(ea => $"{ea.Engine} :: {ea.Axis}").ToHashSet(StringComparer.Ordinal);
        var missing = (from eng in snap.Engines
                       from axis in snap.Axes
                       let key = $"{eng.Id} :: {axis.Id}"
                       where !declared.Contains(key)
                       select key).ToList();

        missing.Should().BeEmpty($"в '## Матрица осей' движков не покрыты все оси. Недостающие ({missing.Count}): {string.Join(", ", missing)}");
    }

    [Fact]
    public void Matrix_RulesAndStatuses_ShouldBeConsistent()
    {
        var snap = DomainDocsLoader.Load();
        var dupes = snap.Rules.GroupBy(r => r.Id, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key} ({string.Join(", ", g.Select(x => $"{Path.GetFileName(x.FilePath)}:{x.Line}"))})").ToList();
        dupes.Should().BeEmpty($"обнаружены дубликаты правил: {string.Join("; ", dupes)}");

        var ruleIds = snap.Rules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var p in snap.Pairs)
        {
            if (p.Status is "interacts" or "forbidden")
            {
                if (RequireRules) p.Rules.Should().NotBeEmpty($"пара ({p.A}, {p.B}) со статусом '{p.Status}' (pairs.md:{p.Line}) должна ссылаться на RULE-*");
                else p.Note.Should().NotBeNullOrWhiteSpace($"пара ({p.A}, {p.B}) со статусом '{p.Status}' (pairs.md:{p.Line}) требует Note");
            }
            foreach (var r in p.Rules) ruleIds.Should().Contain(r, $"правило '{r}' из ({p.A}, {p.B}) не найдено в docs/domain/");
        }

        foreach (var ea in snap.EngineAxes)
        {
            if (ea.Mode is "reads" or "mutates")
            {
                if (RequireRules) ea.Rules.Should().NotBeEmpty($"ячейка ({ea.Engine}, {ea.Axis}) с mode='{ea.Mode}' (строка {ea.Line}) должна ссылаться на RULE-*");
                else ea.Note.Should().NotBeNullOrWhiteSpace($"ячейка ({ea.Engine}, {ea.Axis}) с mode='{ea.Mode}' (строка {ea.Line}) требует Note");
            }
            if (ea.Mode == "ignores") ea.Note.Should().NotBeNullOrWhiteSpace($"ячейка ({ea.Engine}, {ea.Axis}) с mode='ignores' (строка {ea.Line}) требует Note");
            foreach (var r in ea.Rules) ruleIds.Should().Contain(r, $"правило '{r}' из ({ea.Engine}, {ea.Axis}) не найдено в docs/domain/");
        }

        if (StrictNoTbd)
        {
            snap.Pairs.Where(p => p.Status == "tbd").Select(p => $"{p.A} <-> {p.B}").Should().BeEmpty("StrictNoTbd=true: остались tbd пары");
            snap.EngineAxes.Where(ea => ea.Mode == "tbd").Select(ea => $"{ea.Engine} :: {ea.Axis}").Should().BeEmpty("StrictNoTbd=true: остались tbd ячейки");
        }
    }

    [Fact]
    public void Matrix_ReportCoverageSummary()
    {
        var snap = DomainDocsLoader.Load();
        var pairStats = snap.Pairs.GroupBy(p => p.Status, StringComparer.Ordinal).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}");
        var eaStats = snap.EngineAxes.GroupBy(ea => ea.Mode, StringComparer.Ordinal).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}");

        output.WriteLine($"Axes: {snap.Axes.Count}, Engines: {snap.Engines.Count}, Defined Rules: {snap.Rules.Count}");
        output.WriteLine($"Pairs: {snap.Pairs.Count(p => p.Status != "tbd")}/{snap.Pairs.Count} -> {string.Join(", ", pairStats)}");
        output.WriteLine($"Engine x Axis: {snap.EngineAxes.Count(ea => ea.Mode != "tbd")}/{snap.EngineAxes.Count} -> {string.Join(", ", eaStats)}");

        snap.Pairs.Count.Should().Be(snap.Axes.Count * (snap.Axes.Count - 1) / 2);
        snap.EngineAxes.Count.Should().Be(snap.Engines.Count * snap.Axes.Count);
    }

    [Fact]
    public void Overview_ShouldBeUpToDateWithTables()
    {
        var snap = DomainDocsLoader.Load();
        var expected = DomainDocsLoader.RenderOverview(snap);
        var overviewPath = Path.Combine(snap.DocsDir, "OVERVIEW.md");

        if (Environment.GetEnvironmentVariable("UPDATE_DOMAIN_OVERVIEW") == "1")
        {
            File.WriteAllText(overviewPath, expected, new UTF8Encoding(false));
            output.WriteLine($"Updated {overviewPath}");
            return;
        }

        File.Exists(overviewPath).Should().BeTrue("docs/domain/OVERVIEW.md отсутствует; запустите с UPDATE_DOMAIN_OVERVIEW=1");
        NormLf(File.ReadAllText(overviewPath)).Should().Be(NormLf(expected), "OVERVIEW.md устарел; перегенерируйте с UPDATE_DOMAIN_OVERVIEW=1");
    }
}
