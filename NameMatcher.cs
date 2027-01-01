using System.Text.RegularExpressions;

namespace OvertimeCompiler;

/// <summary>
/// Matches a crew name read from an overtime sheet against the payroll Emp_List.
/// Order of attempts:
///   0. Name_Aliases worksheet (user-confirmed overrides)
///   1. Exact normalized match
///   2. Token-set match ignoring word order
///   3. Containment (all tokens of one side found in the other)
///   4. Fuzzy match: per-token Jaro-Winkler with greedy alignment, score = avgSimilarity x coverage
/// </summary>
public sealed class NameMatcher
{
    private readonly List<Employee> _employees;
    private readonly Dictionary<string, Employee> _aliasMap;   // normalized sheet name -> employee

    public NameMatcher(List<Employee> employees, Dictionary<string, string> aliases)
    {
        _employees = employees;
        _aliasMap = new Dictionary<string, Employee>();
        foreach (var (sheetName, payrollName) in aliases)
        {
            var target = _employees.FirstOrDefault(e => Normalize(e.Name) == Normalize(payrollName));
            if (target != null)
                _aliasMap[Normalize(sheetName)] = target;
        }
    }

    public static string Normalize(string name) =>
        Regex.Replace(Regex.Replace(name.ToUpperInvariant(), @"[^A-Z0-9 ]", " "), @"\s+", " ").Trim();

    public static List<string> Tokens(string name) => Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

    public MatchResult Match(string? sheetName)
    {
        var result = new MatchResult();
        if (string.IsNullOrWhiteSpace(sheetName)) return result;

        // Stage 0: user-curated alias
        if (_aliasMap.TryGetValue(Normalize(sheetName), out var aliased))
        {
            result.Employee = aliased; result.Score = 1.0; result.Method = "alias"; result.IsAlias = true;
            return result;
        }

        string n = Normalize(sheetName);
        var st = Tokens(sheetName);

        // Stage 1: exact
        var exact = _employees.FirstOrDefault(e => Normalize(e.Name) == n);
        if (exact != null) { result.Employee = exact; result.Score = 1.0; result.Method = "exact"; return result; }

        // Stage 2: token set equality (any order)
        var sorted = string.Join(" ", st.OrderBy(t => t));
        var setMatch = _employees.FirstOrDefault(e => string.Join(" ", Tokens(e.Name).OrderBy(t => t)) == sorted);
        if (setMatch != null) { result.Employee = setMatch; result.Score = 0.98; result.Method = "token-set"; return result; }

        // Stage 3: containment one way or the other
        var stSet = st.ToHashSet();
        Employee? bestContain = null; double bestContainScore = 0;
        foreach (var e in _employees)
        {
            var et = Tokens(e.Name).ToHashSet();
            if (stSet.Count == 0 || et.Count == 0) continue;
            if (stSet.IsSubsetOf(et) || et.IsSubsetOf(stSet))
            {
                double score = (double)stSet.Intersect(et).Count() / Math.Max(stSet.Count, et.Count);
                if (score > bestContainScore) { bestContainScore = score; bestContain = e; }
            }
        }
        if (bestContain != null && bestContainScore >= 0.5)
        { result.Employee = bestContain; result.Score = bestContainScore; result.Method = "containment"; return result; }

        // Stage 4: fuzzy per-token alignment
        Employee? bestFuzzy = null; double bestScore = 0;
        foreach (var e in _employees)
        {
            var et = Tokens(e.Name);
            double score = FuzzyTokenScore(st, et);
            if (score > bestScore) { bestScore = score; bestFuzzy = e; }
        }
        result.Employee = bestFuzzy; result.Score = bestScore; result.Method = "fuzzy";
        return result;
    }

    /// <summary>Greedy best-alignment of sheet tokens to employee tokens; avg similarity x coverage.</summary>
    private static double FuzzyTokenScore(List<string> st, List<string> et)
    {
        if (st.Count == 0 || et.Count == 0) return 0;
        var remaining = et.ToList();
        double simSum = 0; int paired = 0;
        foreach (var s in st)
        {
            double best = 0; int bestIdx = -1;
            for (int i = 0; i < remaining.Count; i++)
            {
                double sim = JaroWinkler.Similarity(s, remaining[i]);
                if (sim > best) { best = sim; bestIdx = i; }
            }
            if (bestIdx >= 0 && best >= 0.60)   // token must be reasonably close to pair at all
            {
                simSum += best; paired++;
                remaining.RemoveAt(bestIdx);
            }
        }
        if (paired == 0) return 0;
        double avgSim = simSum / paired;
        double coverage = paired / (double)Math.Max(st.Count, et.Count);
        return avgSim * coverage;
    }
}
