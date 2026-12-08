namespace OfacMatch.Matching;

/// <summary>Which of the two comparison techniques produced a score.</summary>
public enum MatchTechnique
{
    /// <summary>The whole name compared as one string.</summary>
    FullName,
    /// <summary>Name parts compared one by one with Jaro-Winkler and Soundex.</summary>
    NameParts,
}

/// <summary>How one part of the searched name matched a part of the listed name.</summary>
public sealed class PartMatch
{
    internal PartMatch(string queryPart, string? listedPart, double similarity, bool soundsAlike, double score, bool sameName = false)
    {
        QueryPart = queryPart;
        ListedPart = listedPart;
        Similarity = similarity;
        SoundsAlike = soundsAlike;
        Score = score;
        SameNameInAnotherSpelling = sameName;
    }

    /// <summary>The part of the searched name.</summary>
    public string QueryPart { get; }

    /// <summary>The listed name part it was paired with, or null when nothing paired.</summary>
    public string? ListedPart { get; }

    /// <summary>Jaro-Winkler similarity of the two parts (0-1).</summary>
    public double Similarity { get; }

    /// <summary>Whether the parts share a Soundex code.</summary>
    public bool SoundsAlike { get; }

    /// <summary>The part's score (0-1) after combining similarity and sound.</summary>
    public double Score { get; }

    /// <summary>
    /// Whether the two parts are the same given name in different transliterations (for example
    /// SERHII and SERGEY). Such a pair scores 0.99, just below an exact match. See
    /// <see cref="ScoringOptions.UseNameEquivalents"/>.
    /// </summary>
    public bool SameNameInAnotherSpelling { get; }
}

/// <summary>The result of comparing two names, with the evidence behind the score.</summary>
public sealed class NameScore
{
    internal NameScore(double fullNameScore, double namePartsScore, bool fullNameCounts, IReadOnlyList<PartMatch> parts, bool scoredFromListedName = false,
        bool extraWordsPenalized = false, bool givenNameDiscounted = false)
    {
        ExtraWordsPenalized = extraWordsPenalized;
        GivenNameDiscounted = givenNameDiscounted;
        FullNameScore = fullNameScore;
        NamePartsScore = namePartsScore;
        FullNameCounts = fullNameCounts;
        Parts = parts;
        ScoredFromListedName = scoredFromListedName;
    }

    /// <summary>
    /// True when the searched name has parts that are not on the listed name (an extra middle name,
    /// for example) and the name-parts score was therefore taken from the listed name's side,
    /// reduced for the extra parts (see <see cref="ScoringOptions.AllowExtraSearchedParts"/>).
    /// </summary>
    public bool ScoredFromListedName { get; }

    /// <summary>
    /// True when the name-parts score was taken from the listed name's side and the searched name has
    /// words with no partner that are not a single extra middle name, so they cost
    /// <see cref="ScoringOptions.OtherExtraWordPenalty"/> (see <see cref="ScoringOptions.MiddleExtraWordOnly"/>).
    /// </summary>
    public bool ExtraWordsPenalized { get; }

    /// <summary>
    /// True when two or more parts of the listed surname matched exactly, so a searched part that matched
    /// a listed given name only weakly counted for less (see <see cref="ScoringOptions.RelaxGivenNameWhenSurnamesExact"/>).
    /// </summary>
    public bool GivenNameDiscounted { get; }

    /// <summary>Whole-name Jaro-Winkler similarity on a 0-100 scale.</summary>
    public double FullNameScore { get; }

    /// <summary>Composite name-parts score on a 0-100 scale.</summary>
    public double NamePartsScore { get; }

    /// <summary>
    /// Whether <see cref="FullNameScore"/> was allowed to set the score. It is not when a part of
    /// the searched name has no plausible partner (see <see cref="ScoringOptions.RequireAllPartsForFullName"/>).
    /// </summary>
    public bool FullNameCounts { get; }

    /// <summary>The final score on a 0-100 scale (100 = exact).</summary>
    public double Score => FullNameCounts ? Math.Max(FullNameScore, NamePartsScore) : NamePartsScore;

    /// <summary>The technique that produced <see cref="Score"/>.</summary>
    public MatchTechnique Technique =>
        FullNameCounts && FullNameScore >= NamePartsScore ? MatchTechnique.FullName : MatchTechnique.NameParts;

    /// <summary>How each part of the searched name was paired.</summary>
    public IReadOnlyList<PartMatch> Parts { get; }
}

/// <summary>
/// Scores how similar two names are, following the approach OFAC describes for its
/// Sanctions List Search tool (FAQ 249): compare the full names, compare the name parts
/// with Jaro-Winkler and Soundex, and report the higher score.
/// </summary>
public sealed class NameScorer
{
    private readonly ScoringOptions _options;

    /// <summary>Creates a scorer.</summary>
    public NameScorer(ScoringOptions? options = null)
    {
        _options = options ?? new ScoringOptions();
    }

    /// <summary>Compares two already-tokenized names.</summary>
    public NameScore Score(IReadOnlyList<string> query, IReadOnlyList<string> listed)
    {
        Guard.NotNull(query, nameof(query));
        Guard.NotNull(listed, nameof(listed));
        if (query.Any(string.IsNullOrEmpty) || listed.Any(string.IsNullOrEmpty))
        {
            throw new ArgumentException("Name parts must not be null or empty. Use NameNormalizer.Tokenize to split a name.");
        }

        return Score(new NameTokens(query), new NameTokens(listed));
    }

    /// <summary>Compares two raw names.</summary>
    public NameScore Score(string query, string listed) =>
        Score(NameNormalizer.Tokenize(Guard.NotNull(query, nameof(query))), NameNormalizer.Tokenize(Guard.NotNull(listed, nameof(listed))));

    internal NameScore Score(NameTokens query, NameTokens listed) => Score(query, listed, double.NegativeInfinity, null)!;

    /// <summary>
    /// Scores two names, or returns null as soon as the final score is known to be below
    /// <paramref name="minScore"/>. The scores returned are exactly those of a full comparison:
    /// work is only skipped when it cannot change the result. The whole-name comparison, the
    /// slowest step, is skipped when the guard means it would not count.
    /// </summary>
    internal NameScore? Score(NameTokens query, NameTokens listed, double minScore, TokenSimilarityCache? cache)
    {
        if (query.Count == 0 || listed.Count == 0)
        {
            return 0 < minScore ? null : new NameScore(0, 0, false, Array.Empty<PartMatch>());
        }

        if (minScore > 0 && CannotReach(query, listed, minScore, cache))
        {
            return null;
        }

        var pairs = ScorePairs(query, listed, cache);
        var (partsScore, assigned, fromListed, extraPenalized, givenDiscounted) = ScoreParts(query, listed, pairs);

        // A shared first name gives two different people a high whole-name score
        // ("JOHN SMITH" vs "JOHN NUMBI"), so by default the whole-name score only
        // counts when every searched part has a plausible partner.
        var fullNameCounts = true;
        if (_options.RequireAllPartsForFullName)
        {
            for (var q = 0; q < query.Count; q++)
            {
                var partScore = assigned[q] >= 0 ? pairs[assigned[q]].Score : 0;
                if (!(partScore >= _options.MinPartScoreForFullName))
                {
                    fullNameCounts = false;
                    break;
                }
            }
        }

        var roundedParts = Round(partsScore);
        if (roundedParts < minScore && !fullNameCounts)
        {
            return null;
        }

        var full = Round(JaroWinkler.SimilarityUnchecked(query.Joined, listed.Joined, _options.PrefixBoostThreshold));
        if ((fullNameCounts ? Math.Max(full, roundedParts) : roundedParts) < minScore)
        {
            return null;
        }

        var parts = new PartMatch[query.Count];
        for (var q = 0; q < query.Count; q++)
        {
            if (assigned[q] >= 0)
            {
                var pair = pairs[assigned[q]];
                parts[q] = new PartMatch(query.Tokens[q], listed.Tokens[pair.L], pair.Similarity, pair.SoundsAlike, pair.Score, SameName(query, q, listed, pair.L));
            }
            else
            {
                parts[q] = new PartMatch(query.Tokens[q], null, 0, false, 0);
            }
        }

        return new NameScore(full, roundedParts, fullNameCounts, parts, fromListed, fromListed && extraPenalized, !fromListed && givenDiscounted);
    }

    /// <summary>
    /// A quick upper bound, before pairing: each searched part is given its best listed part,
    /// even if another part already took it. When some searched part has no partner good enough
    /// for the guard, the whole-name score cannot count, so the bound alone decides.
    /// </summary>
    private bool CannotReach(NameTokens query, NameTokens listed, double minScore, TokenSimilarityCache? cache)
    {
        if (!_options.RequireAllPartsForFullName || ExactSurnamesPossible(query, listed))
        {
            return false;
        }

        // Written with plain arrays and locals: this runs for nearly every listed name, and in a
        // browser (WebAssembly interpreter) each property call or interface call costs time.
        double weighted = 0, totalWeight = 0;
        var guardCanPass = true;
        var queryTokens = query.Tokens;
        var listedCount = listed.Tokens.Length;
        var rows = cache is null ? null : query.CacheRows;
        var ids = listed.Ids;
        for (var q = 0; q < queryTokens.Length; q++)
        {
            double best = 0;
            var row = rows is null ? -1 : rows[q];
            if (row >= 0 && ids is not null)
            {
                var stamps = cache!.StampRow(row);
                var scores = cache.ScoreRow(row);
                var generation = cache.Generation;
                for (var l = 0; l < listedCount; l++)
                {
                    var id = ids[l];
                    var score = stamps[id] == generation ? scores[id] : PairScore(query, q, listed, l, cache);
                    if (score > best)
                    {
                        best = score;
                    }
                }
            }
            else
            {
                for (var l = 0; l < listedCount; l++)
                {
                    var score = PairScore(query, q, listed, l, cache);
                    if (score > best)
                    {
                        best = score;
                    }
                }
            }

            if (!(best >= _options.MinPartScoreForFullName))
            {
                guardCanPass = false;
            }

            double weight = queryTokens[q].Length;
            weighted += best * weight;
            totalWeight += weight;
        }

        if (guardCanPass)
        {
            return false;
        }

        var bound = weighted / totalWeight;
        if (_options.AllowExtraSearchedParts && listed.Count >= 2 && query.Count > listed.Count)
        {
            double listedWeighted = 0;
            for (var l = 0; l < listed.Count; l++)
            {
                double best = 0;
                for (var q = 0; q < query.Count; q++)
                {
                    var score = PairScore(query, q, listed, l, cache);
                    if (score > best)
                    {
                        best = score;
                    }
                }

                listedWeighted += best * listed.Tokens[l].Length;
            }

            bound = Math.Max(bound, listedWeighted / listed.TotalLength);
        }

        // The small margin covers floating-point rounding, so a name is never wrongly dropped.
        return Round(bound + 1e-9) < minScore;
    }

    private double PairScore(NameTokens query, int q, NameTokens listed, int l, TokenSimilarityCache? cache)
    {
        var row = cache is not null && query.CacheRows is { } rows ? rows[q] : -1;
        var id = row >= 0 && listed.Ids is { } ids ? ids[l] : -1;
        if (id >= 0 && cache!.TryGet(row, id, out _, out var cached))
        {
            return cached;
        }

        var similarity = PartSimilarity(query, q, listed, l);
        var score = SoundsAlike(query, q, listed, l) ? Math.Max(similarity, (similarity + 1) / 2) : similarity;
        if (id >= 0)
        {
            cache!.Set(row, id, similarity, score);
        }

        return score;
    }

    private double Similarity(NameTokens query, int q, NameTokens listed, int l, TokenSimilarityCache? cache)
    {
        var row = cache is not null && query.CacheRows is { } rows ? rows[q] : -1;
        var id = row >= 0 && listed.Ids is { } ids ? ids[l] : -1;
        if (id >= 0 && cache!.TryGet(row, id, out var cached, out _))
        {
            return cached;
        }

        var similarity = PartSimilarity(query, q, listed, l);
        if (id >= 0)
        {
            cache!.Set(row, id, similarity, SoundsAlike(query, q, listed, l) ? Math.Max(similarity, (similarity + 1) / 2) : similarity);
        }

        return similarity;
    }

    // Just below an exact match, so the same spelling still ranks first when both are listed.
    private const double SameNameSimilarity = 0.99;

    private double PartSimilarity(NameTokens query, int q, NameTokens listed, int l) =>
        PatronymicMismatch(query, q, listed, l) ? 0
        : SameName(query, q, listed, l) ? SameNameSimilarity
        : JaroWinkler.SimilarityUnchecked(query.Tokens[q], listed.Tokens[l], _options.PrefixBoostThreshold);

    // A patronymic (VALENTINOVICH, "son of Valentin") is not a given name: VALENTIN must not pair
    // with it, although the two share their first eight letters and their Soundex code. Only when
    // the lengths differ by a patronymic ending or more, so a misspelt patronymic or surname
    // (IVANOVCH for IVANOVICH, ABRAMOVIC for ABRAMOVICH) still pairs as before.
    private bool PatronymicMismatch(NameTokens query, int q, NameTokens listed, int l) =>
        _options.PatronymicAware
        && query.Patronymics[q] != listed.Patronymics[l]
        && Math.Abs(query.Tokens[q].Length - listed.Tokens[l].Length) >= 3;

    private bool SameName(NameTokens query, int q, NameTokens listed, int l)
    {
        if (!_options.UseNameEquivalents)
        {
            return false;
        }

        var group = query.Groups[q];
        return group >= 0 && group == listed.Groups[l] && query.Tokens[q] != listed.Tokens[l];
    }

    // A part with no A-Z letters (digits, non-Latin script) has no Soundex code; two such parts
    // do not sound alike just because both codes are empty.
    private bool SoundsAlike(NameTokens query, int q, NameTokens listed, int l) =>
        query.Tokens[q].Length > 1 && listed.Tokens[l].Length > 1
        && query.Codes[q].Length > 0 && query.Codes[q] == listed.Codes[l]
        && !PatronymicMismatch(query, q, listed, l);

    private Pair[] ScorePairs(NameTokens query, NameTokens listed, TokenSimilarityCache? cache)
    {
        // Score every pair, then sort from the best pair down for greedy pairing.
        var pairs = new Pair[query.Count * listed.Count];
        var n = 0;
        for (var q = 0; q < query.Count; q++)
        {
            for (var l = 0; l < listed.Count; l++)
            {
                var similarity = Similarity(query, q, listed, l, cache);
                var soundsAlike = SoundsAlike(query, q, listed, l);
                var pairScore = soundsAlike ? Math.Max(similarity, (similarity + 1) / 2) : similarity;
                pairs[n++] = new Pair(q, l, similarity, soundsAlike, pairScore);
            }
        }

        Array.Sort(pairs, ByScoreDescending);
        return pairs;
    }

    private static readonly Comparison<Pair> ByScoreDescending = (x, y) => y.Score.CompareTo(x.Score);

    private (double Score, int[] Assigned, bool FromListed, bool ExtraPenalized, bool GivenDiscounted) ScoreParts(NameTokens query, NameTokens listed, Pair[] pairs)
    {
        // Pair parts greedily from the best pair down, so each listed part is used at most once.
        // assigned[q] is the index in pairs of the pair chosen for searched part q, or -1.
        var assigned = new int[query.Count];
        for (var q = 0; q < assigned.Length; q++)
        {
            assigned[q] = -1;
        }

        var usedListed = new bool[listed.Count];
        double listedWeighted = 0;
        for (var i = 0; i < pairs.Length; i++)
        {
            var pair = pairs[i];
            if (assigned[pair.Q] >= 0 || usedListed[pair.L])
            {
                continue;
            }

            assigned[pair.Q] = i;
            usedListed[pair.L] = true;
            listedWeighted += pair.Score * listed.Tokens[pair.L].Length;
        }

        // Common-name rule: when every part that matched strongly is a common name part on the
        // list (KHAN, GARCIA, TRADING), the match is weak evidence on its own. Then a weakly
        // matching part counts as no partner, and more of the listed name must be covered.
        // (Summed again only then, in the same order, so other scores stay bit-for-bit the same.)
        var common = CommonOnly(listed, assigned, pairs);
        if (common)
        {
            listedWeighted = 0;
            for (var i = 0; i < pairs.Length; i++)
            {
                if (assigned[pairs[i].Q] == i)
                {
                    listedWeighted += Counted(pairs[i].Score, true) * listed.Tokens[pairs[i].L].Length;
                }
            }
        }

        double weighted = 0, totalWeight = 0;
        var relaxGivenName = !common && ExactSurnames(query, listed, assigned, pairs);
        var givenDiscounted = false;
        for (var q = 0; q < query.Count; q++)
        {
            var partScore = assigned[q] >= 0 ? Counted(pairs[assigned[q]].Score, common) : 0;
            double weight = query.Tokens[q].Length;
            if (relaxGivenName && WeakGivenName(listed, assigned[q], pairs))
            {
                weight *= _options.RelaxedGivenNameWeight;
                givenDiscounted = true;
            }

            weighted += partScore * weight;
            totalWeight += weight;
        }

        // totalWeight above may be reduced by the exact-surname rule; the extra-part rule below
        // measures unpaired letters against all searched letters.
        double searchedLetters = relaxGivenName ? query.TotalLength : totalWeight;
        var composite = weighted / totalWeight;

        // Small nudge toward listed names that are fully covered, so "John Michael Doe"
        // outranks "John Doe" when both are on the list. Never more than CoverageWeight.
        double coveredChars = 0;
        for (var l = 0; l < listed.Count; l++)
        {
            if (usedListed[l])
            {
                coveredChars += listed.Tokens[l].Length;
            }
        }

        var coverage = coveredChars / listed.TotalLength;
        var coverageWeight = common ? Math.Max(_options.CoverageWeight, _options.CommonPartCoverageWeight) : _options.CoverageWeight;
        var score = composite * ((1 - coverageWeight) + (coverageWeight * coverage));

        // A customer often gives a fuller name than the list has ("Ayman James al-Zawahiri").
        // Weighting by the searched parts counts the extra part as a miss, so also score from the
        // listed name's side, reduced by the share of searched letters that found no partner.
        // Only when the search has more parts than a listed name of two or more parts, so a
        // two-part search is never matched on one shared part.
        if (_options.AllowExtraSearchedParts && listed.Count >= 2 && query.Count > listed.Count)
        {
            double unpaired = 0;
            var unpairedParts = 0;
            var lastUnpaired = -1;
            for (var q = 0; q < query.Count; q++)
            {
                if (assigned[q] < 0)
                {
                    unpaired += query.Tokens[q].Length;
                    unpairedParts++;
                    lastUnpaired = q;
                }
            }

            double fromListed;
            var extraPenalized = _options.MiddleExtraWordOnly && !(unpairedParts == 1 && MiddleExtraWord(query, lastUnpaired, assigned, pairs));
            if (extraPenalized)
            {
                // Extra-word rule: only one extra word between a well-matched first part and a
                // well-matched last part is cheap (an extra middle name). Any other searched word
                // with no partner, or more than one, costs OtherExtraWordPenalty per letter.
                fromListed = (listedWeighted / listed.TotalLength) * (1 - (_options.OtherExtraWordPenalty * unpaired / searchedLetters));
            }
            else
            {
                fromListed = (listedWeighted / listed.TotalLength) * (1 - (_options.ExtraPartPenalty * unpaired / searchedLetters));
            }
            if (fromListed > score)
            {
                return (fromListed, assigned, true, extraPenalized, false);
            }
        }

        return (score, assigned, false, false, givenDiscounted);
    }

    // Part score at or above which a part counts as a strong match for the common-name rule.
    private const double StrongPartScore = 0.92;

    private bool CommonOnly(NameTokens listed, int[] assigned, Pair[] pairs)
    {
        if (_options.CommonPartEntries <= 0 || listed.Common is not { } isCommon)
        {
            return false;
        }

        var strong = 0;
        foreach (var index in assigned)
        {
            if (index < 0)
            {
                continue;
            }

            var pair = pairs[index];

            // A rare listed surname that paired at all ("HORYTSKYI" for GORITSKY, in another
            // transliteration) is real evidence, even when only the common given name matched strongly.
            if (listed.Surname is { } surname && surname[pair.L] && !isCommon[pair.L] && pair.Score >= _options.MinPartScoreForFullName)
            {
                return false;
            }

            if (pair.Score >= StrongPartScore)
            {
                if (!isCommon[pair.L])
                {
                    return false;
                }

                strong++;
            }
        }

        return strong > 0;
    }

    private double Counted(double pairScore, bool common) =>
        common && pairScore < _options.CommonPartWeakFloor ? 0 : pairScore;

    // Extra-word rule: the one unpaired searched part q sits between the first and the last searched
    // parts, and both of those paired strongly (a given name and a surname that match well).
    private static bool MiddleExtraWord(NameTokens query, int q, int[] assigned, Pair[] pairs)
    {
        var last = query.Count - 1;
        return q > 0 && q < last
            && assigned[0] >= 0 && pairs[assigned[0]].Score >= StrongPartScore
            && assigned[last] >= 0 && pairs[assigned[last]].Score >= StrongPartScore;
    }

    // Exact-surname rule: two or more parts of the listed surname (the part before the comma on the
    // list) paired with a searched part spelt exactly the same.
    private bool ExactSurnames(NameTokens query, NameTokens listed, int[] assigned, Pair[] pairs)
    {
        if (!_options.RelaxGivenNameWhenSurnamesExact || listed.Surname is not { } surname)
        {
            return false;
        }

        var exact = 0;
        for (var q = 0; q < assigned.Length; q++)
        {
            if (assigned[q] >= 0 && surname[pairs[assigned[q]].L]
                && string.Equals(query.Tokens[q], listed.Tokens[pairs[assigned[q]].L], StringComparison.Ordinal))
            {
                exact++;
            }
        }

        return exact >= 2;
    }

    // A searched part paired weakly (below MinPartScoreForFullName) with a listed part that is not
    // part of the surname: a given name given differently, such as a nickname.
    private bool WeakGivenName(NameTokens listed, int index, Pair[] pairs) =>
        index >= 0 && !listed.Surname![pairs[index].L] && pairs[index].Score < _options.MinPartScoreForFullName;

    // Cheap check, before pairing, whether the exact-surname rule could apply; if so the quick
    // upper bound is not used, because the rule can raise the score above it.
    private bool ExactSurnamesPossible(NameTokens query, NameTokens listed)
    {
        if (!_options.RelaxGivenNameWhenSurnamesExact || listed.Surname is not { } surname)
        {
            return false;
        }

        var exact = 0;
        for (var l = 0; l < listed.Count; l++)
        {
            if (surname[l] && Array.IndexOf(query.Tokens, listed.Tokens[l]) >= 0)
            {
                exact++;
            }
        }

        return exact >= 2;
    }


    private readonly struct Pair
    {
        public Pair(int q, int l, double similarity, bool soundsAlike, double score)
        {
            Q = q;
            L = l;
            Similarity = similarity;
            SoundsAlike = soundsAlike;
            Score = score;
        }

        public int Q { get; }

        public int L { get; }

        public double Similarity { get; }

        public bool SoundsAlike { get; }

        public double Score { get; }
    }

    private static double Round(double unitScore) => Math.Round(unitScore * 100, 1, MidpointRounding.AwayFromZero);
}

/// <summary>Tuning for <see cref="NameScorer"/>.</summary>
public sealed class ScoringOptions
{
    private double _prefixBoostThreshold = 0.7;
    private double _coverageWeight = 0.05;
    private double _minPartScoreForFullName = 0.7;
    private int _commonPartEntries = 35;
    private double _commonPartWeakFloor = 0.85;
    private double _commonPartCoverageWeight = 0.7;
    private double _extraPartPenalty = 0.1;
    private double _otherExtraWordPenalty = 0.5;
    private double _relaxedGivenNameWeight = 0.4;

    /// <summary>
    /// Jaro score (0-1) above which the Jaro-Winkler prefix bonus applies. Winkler's original
    /// definition uses 0.7 (the default). Others have reported that OFAC's scores are
    /// reproduced more closely when the bonus is always applied; set 0 to try that.
    /// </summary>
    public double PrefixBoostThreshold
    {
        get => _prefixBoostThreshold;
        set => _prefixBoostThreshold = Guard.InRange(value, 0, 1, nameof(value));
    }

    /// <summary>
    /// Share of the name-parts score (0-1) that depends on how much of the listed name the
    /// search covered. Default 0.05: a partial search such as "Ayman Zawahiri" still scores high.
    /// </summary>
    public double CoverageWeight
    {
        get => _coverageWeight;
        set => _coverageWeight = Guard.InRange(value, 0, 1, nameof(value));
    }

    /// <summary>
    /// When true (default), the whole-name score can raise the result only if every part of the
    /// searched name pairs with a listed part scoring at least <see cref="MinPartScoreForFullName"/>.
    /// Set false to always report the higher of the two techniques, as OFAC's FAQ 249 describes.
    /// </summary>
    public bool RequireAllPartsForFullName { get; set; } = true;

    /// <summary>
    /// When true (default), a searched name with more parts than a listed name of two or more parts
    /// (an extra middle name, for example) is also scored from the listed name's side: how well each
    /// listed part was matched, weighted by its length, reduced by <see cref="ExtraPartPenalty"/> times the share of searched letters
    /// in parts with no partner. Set false for the behaviour of version 0.1.2 and earlier.
    /// </summary>
    public bool AllowExtraSearchedParts { get; set; } = true;

    /// <summary>
    /// Used by <see cref="AllowExtraSearchedParts"/>: how much each letter of a searched part with no
    /// listed partner reduces the score taken from the listed name's side, relative to a letter that
    /// failed to match (0-1). 0 ignores extra parts entirely; 1 counts them as fully missed. Default 0.1,
    /// chosen on the development set by the rule in docs/evaluation-protocol.md.
    /// </summary>
    public double ExtraPartPenalty
    {
        get => _extraPartPenalty;
        set => _extraPartPenalty = Guard.InRange(value, 0, 1, nameof(value));
    }

    /// <summary>
    /// Extra-word rule. When true, the light <see cref="ExtraPartPenalty"/> applies only to a single extra
    /// searched word in the middle, between a first and a last searched part that both match a listed
    /// part well (an extra middle name, such as "MILAN JENNIFER LUKIC" for "LUKIC, Milan"). Any other
    /// searched word with no partner, and every one when there are two or more, costs
    /// <see cref="OtherExtraWordPenalty"/> instead. Default true; false gives the scores of version 2.3.0.
    /// "Well" means a part score of at least 0.92.
    /// </summary>
    public bool MiddleExtraWordOnly { get; set; } = true;

    /// <summary>
    /// Used by <see cref="MiddleExtraWordOnly"/>: how much each letter of a searched word with no partner
    /// costs, other than a single extra middle name, relative to a letter that failed to match (0-1).
    /// 1 counts such words as fully missed, as a length-weighted average over the searched words does.
    /// Default 0.5, chosen on the development set by the rule in docs/evaluation-protocol.md.
    /// </summary>
    public double OtherExtraWordPenalty
    {
        get => _otherExtraWordPenalty;
        set => _otherExtraWordPenalty = Guard.InRange(value, 0, 1, nameof(value));
    }

    /// <summary>
    /// Exact-surname rule, used when screening against a list. When true, and two or more parts of a
    /// listed individual's surname (the part before the comma on the list) are matched by searched
    /// parts spelt exactly the same, a searched part that matches a listed given name only weakly
    /// (a nickname such as "LALO" for "Eduardo") counts for <see cref="RelaxedGivenNameWeight"/> of
    /// its letters. Not applied when the common-name rule applies. Default true; false gives the scores
    /// of version 2.3.0. The rule needs the list, so it applies when screening, not in <see cref="NameScorer"/> on its own.
    /// </summary>
    public bool RelaxGivenNameWhenSurnamesExact { get; set; } = true;

    /// <summary>
    /// Used by <see cref="RelaxGivenNameWhenSurnamesExact"/>: the weight (0-1) of a weakly matched given name,
    /// relative to its letters. Default 0.4, chosen on the development set by the rule in docs/evaluation-protocol.md.
    /// </summary>
    public double RelaxedGivenNameWeight
    {
        get => _relaxedGivenNameWeight;
        set => _relaxedGivenNameWeight = Guard.InRange(value, 0, 1, nameof(value));
    }

    /// <summary>
    /// When true, two name parts that are the same given name in different transliterations
    /// (SERGEY, SERHII and SIARHEI; YURI and IOURI; DMITRY and DMYTRO) score 0.99, just below an exact match.
    /// The groups come from published transliteration systems for Russian, Ukrainian and
    /// Belarusian names. Default true since version 2.3.0; set false for the scores of 2.2.0 and earlier.
    /// </summary>
    public bool UseNameEquivalents { get; set; } = true;

    /// <summary>
    /// When true (default), a Slavic patronymic (IVANOVICH, PETROVNA, YEVHENIVNA) only pairs with
    /// another patronymic, so a searched given name such as VALENTIN cannot match a listed
    /// patronymic such as VALENTINOVICH. Set false for the scores of version 2.2.0 and earlier.
    /// </summary>
    public bool PatronymicAware { get; set; } = true;

    /// <summary>
    /// Common-name rule, used when screening against a list: a listed name part used by at least this
    /// many listed parties counts as common (KHAN, GARCIA, TRADING). When every part that matched
    /// strongly is common, a weakly matching part counts as no partner (<see cref="CommonPartWeakFloor"/>)
    /// and the share of the listed name covered counts more (<see cref="CommonPartCoverageWeight"/>).
    /// Default 35, chosen on the development set (docs/evaluation-protocol.md); 0 turns the rule off
    /// and gives the scores of version 2.2.0.
    /// </summary>
    public int CommonPartEntries
    {
        get => _commonPartEntries;
        set => _commonPartEntries = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>Common-name rule: part score (0-1) below which a part counts as no partner. Default 0.85.</summary>
    public double CommonPartWeakFloor
    {
        get => _commonPartWeakFloor;
        set => _commonPartWeakFloor = Guard.InRange(value, 0, 1, nameof(value));
    }

    /// <summary>Common-name rule: share of the name-parts score (0-1) that depends on coverage of the listed name. Default 0.7.</summary>
    public double CommonPartCoverageWeight
    {
        get => _commonPartCoverageWeight;
        set => _commonPartCoverageWeight = Guard.InRange(value, 0, 1, nameof(value));
    }

    /// <summary>Minimum part score (0-1) used by <see cref="RequireAllPartsForFullName"/>. Default 0.7.</summary>
    public double MinPartScoreForFullName
    {
        get => _minPartScoreForFullName;
        set => _minPartScoreForFullName = Guard.InRange(value, 0, 1, nameof(value));
    }
}

/// <summary>A tokenized name with its Soundex codes, computed once and reused for every comparison.</summary>
internal sealed class NameTokens
{
    public NameTokens(IReadOnlyList<string> tokens)
    {
        Tokens = tokens as string[] ?? tokens.ToArray();
        Codes = tokens.Select(Soundex.Encode).ToArray();
        Joined = string.Join(" ", tokens);
        TotalLength = tokens.Sum(t => t.Length);
    }

    public string[] Tokens { get; }

    public string[] Codes { get; }

    public string Joined { get; }

    public int TotalLength { get; }

    public int Count => Tokens.Length;

    private int[]? _groups;

    /// <summary>Each part's given-name group in <see cref="NameEquivalents"/>, or -1. Computed on first use.</summary>
    public int[] Groups => _groups ??= Tokens.Select(NameEquivalents.GroupOf).ToArray();

    /// <summary>
    /// For a listed name: whether each part is common on the list (used by many listed parties).
    /// Set by the screener when <see cref="ScoringOptions.CommonPartEntries"/> is on; null otherwise.
    /// </summary>
    public bool[]? Common { get; set; }

    /// <summary>
    /// For a listed individual's name: whether each part belongs to the surname (the part before
    /// the comma on the list). Set by the screener with <see cref="Common"/>; null otherwise.
    /// </summary>
    public bool[]? Surname { get; set; }

    private bool[]? _patronymics;

    /// <summary>Whether each part looks like a Slavic patronymic (IVANOVICH, PETROVNA). Computed on first use.</summary>
    public bool[] Patronymics => _patronymics ??= Tokens.Select(Patronymic.IsPatronymic).ToArray();

    /// <summary>For a listed name: each part's number in the screener's vocabulary, used by <see cref="TokenSimilarityCache"/>.</summary>
    public int[]? Ids { get; set; }

    /// <summary>For a searched name: each part's row in the current <see cref="TokenSimilarityCache"/>, or -1.</summary>
    public int[]? CacheRows { get; set; }
}

/// <summary>
/// Remembers the similarity of each searched name part to each distinct listed name part during
/// one screening, so a part that appears in many listed names ("MOHAMMAD", "AL") is compared once.
/// Values are exactly what <see cref="JaroWinkler"/> returns. Not thread-safe: use one per thread.
/// </summary>
internal sealed class TokenSimilarityCache
{
    private const int MaxRows = 16;
    private readonly int _vocabularySize;
    private readonly double[]?[] _similarities = new double[MaxRows][];
    private readonly double[]?[] _scores = new double[MaxRows][];
    private readonly int[]?[] _stamps = new int[MaxRows][];
    private readonly Dictionary<string, int> _rows = new(StringComparer.Ordinal);
    private int _generation;

    public TokenSimilarityCache(object owner, int vocabularySize)
    {
        Owner = owner;
        _vocabularySize = vocabularySize;
    }

    /// <summary>The screener whose vocabulary the listed ids refer to.</summary>
    public object Owner { get; }

    /// <summary>Starts a new screening; earlier values are no longer used.</summary>
    public void Begin()
    {
        _rows.Clear();
        if (++_generation == int.MaxValue)
        {
            foreach (var stamps in _stamps)
            {
                if (stamps is not null)
                {
                    Array.Clear(stamps, 0, stamps.Length);
                }
            }

            _generation = 1;
        }
    }

    /// <summary>Gives each part of a searched name a row, shared by equal parts. Parts beyond the limit get -1 (not cached).</summary>
    public int[] RowsFor(IReadOnlyList<string> tokens)
    {
        var rows = new int[tokens.Count];
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!_rows.TryGetValue(tokens[i], out var row))
            {
                row = _rows.Count < MaxRows ? _rows.Count : -1;
                if (row >= 0)
                {
                    _rows[tokens[i]] = row;
                    if (_stamps[row] is null)
                    {
                        _similarities[row] = new double[_vocabularySize];
                        _scores[row] = new double[_vocabularySize];
                        _stamps[row] = new int[_vocabularySize];
                    }
                }
            }

            rows[i] = row;
        }

        return rows;
    }

    /// <summary>The current screening's stamp: a value is valid when its stamp equals this.</summary>
    public int Generation => _generation;

    public int[] StampRow(int row) => _stamps[row]!;

    public double[] ScoreRow(int row) => _scores[row]!;

    /// <summary>The similarity and pair score (after the sounds-alike boost) stored for this pair in this screening.</summary>
    public bool TryGet(int row, int id, out double similarity, out double score)
    {
        if (_stamps[row]![id] == _generation)
        {
            similarity = _similarities[row]![id];
            score = _scores[row]![id];
            return true;
        }

        similarity = score = 0;
        return false;
    }

    public void Set(int row, int id, double similarity, double score)
    {
        _similarities[row]![id] = similarity;
        _scores[row]![id] = score;
        _stamps[row]![id] = _generation;
    }
}
