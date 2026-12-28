using System.Globalization;
using System.Text;

namespace OfacMatch.Matching;

/// <summary>Turns a raw name into comparable tokens.</summary>
public static class NameNormalizer
{
    private static readonly HashSet<string> Honorifics = new(StringComparer.Ordinal)
    {
        "DR", "MR", "MRS", "MS", "MISS",
    };

    private static readonly HashSet<string> LegalSuffixes = new(StringComparer.Ordinal)
    {
        "CO", "COMPANY", "CORP", "CORPORATION", "INC", "INCORPORATED", "LLC", "LLP", "LP", "LTD", "LIMITED",
        "PLC", "SA", "SAS", "SARL", "SPA", "SRL", "GMBH", "AG", "BV", "NV", "JSC", "PJSC", "OJSC", "CJSC",
        "OOO", "ZAO", "OAO", "FZE", "FZCO", "DMCC", "PTE", "PVT", "BHD", "SDN",
    };

    /// <summary>The honorifics always removed from names, in ordinal order (recorded in screening records).</summary>
    internal static IReadOnlyList<string> HonorificWords { get; } = Honorifics.OrderBy(w => w, StringComparer.Ordinal).ToList();

    // Legal forms written in full, longest first, each with the short form that is compared instead. A null short form
    // is one that is always removed (LLC, JSC, PLC); the word COMPANY after it is removed as a short form. "S.A. DE C.V." and the like keep DE and CV, as the short form does.
    private static readonly (string[] Full, string? Short)[] FullLegalForms = new (string Full, string? Short)[]
    {
        ("SOCIEDAD ANONIMA PROMOTORA DE INVERSION DE CAPITAL VARIABLE", "SAPI DE CV"),
        ("SOCIEDAD DE RESPONSABILIDAD LIMITADA DE CAPITAL VARIABLE", "S DE RL DE CV"),
        ("EMPRESA INDIVIDUAL DE RESPONSABILIDAD LIMITADA", "EIRL"),
        ("SOCIEDAD ANONIMA DE CAPITAL VARIABLE", "SA DE CV"),
        ("SOCIEDAD DE RESPONSABILIDAD LIMITADA", "SRL"),
        ("SOCIEDAD POR ACCIONES SIMPLIFICADA", "SAS"),
        ("COMPANIA ANONIMA", "CA"),
        ("SOCIEDAD ANONIMA", "SA"),
        ("OBSHCHESTVO S OGRANICHENNOI OTVETSTVENNOSTYU", null),
        ("NEPUBLICHNOE AKTSIONERNOE OBSHCHESTVO", null),
        ("PUBLICHNOE AKTSIONERNOE OBSHCHESTVO", null),
        ("OTKRYTOE AKTSIONERNOE OBSHCHESTVO", null),
        ("ZAKRYTOE AKTSIONERNOE OBSHCHESTVO", null),
        ("AKTSIONERNOE OBSHCHESTVO", null),
        ("PRIVATE JOINT STOCK", null),
        ("PUBLIC JOINT STOCK", null),
        ("CLOSED JOINT STOCK", null),
        ("OPEN JOINT STOCK", null),
        ("JOINT STOCK", null),
        ("LIMITED LIABILITY PARTNERSHIP", null),
        ("PRIVATE LIMITED LIABILITY", null),
        ("PUBLIC LIMITED LIABILITY", null),
        ("LIMITED LIABILITY", null),
        ("PUBLIC LIMITED", null),
        ("PRIVATE LIMITED", null),
    }.Select(f => (f.Full.Split(' '), f.Short)).ToArray();

    /// <summary>The legal-form words removed from company names, in ordinal order (recorded in screening records).</summary>
    internal static IReadOnlyList<string> LegalFormWords { get; } = LegalSuffixes.OrderBy(w => w, StringComparer.Ordinal).ToList();

    /// <summary>
    /// The legal forms written in full that are compared as their short form, in ordinal order (recorded in screening
    /// records), for example "SOCIEDAD ANONIMA = SA"; "= (removed)" when the short form is always removed.
    /// </summary>
    internal static IReadOnlyList<string> FullLegalFormWords { get; } = FullLegalForms
        .Select(f => $"{string.Join(" ", f.Full)} = {f.Short ?? "(removed)"}").OrderBy(w => w, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Normalizes a name into upper-case ASCII tokens: accents removed, apostrophes dropped,
    /// other punctuation treated as spaces, and honorifics such as "Dr." removed.
    /// Screening also compares a second reading of some names (see <see cref="NameScorer.Score(string, string, bool)"/>).
    /// </summary>
    /// <param name="name">The raw name.</param>
    /// <param name="removeLegalSuffixes">Also drop company suffixes such as LLC, LTD or S.A.</param>
    public static IReadOnlyList<string> Tokenize(string name, bool removeLegalSuffixes = false) =>
        Tokenize(name, removeLegalSuffixes, literal: true);

    /// <summary>
    /// The second reading: accented letters that a file conversion damaged ("GARC?A" for "GARCÍA") do not split a name, and,
    /// for companies, legal forms written in full are treated like their short forms. Names are compared in both readings
    /// and the higher score counts, so neither can hide a match: a question mark may stand for a lost letter or for a lost
    /// space, and a legal form may be written in a way not known here.
    /// </summary>
    internal static IReadOnlyList<string> TokenizeRepaired(string name, bool removeLegalSuffixes = false) =>
        Tokenize(name, removeLegalSuffixes, literal: false);

    private static IReadOnlyList<string> Tokenize(string name, bool removeLegalSuffixes, bool literal)
    {
        Guard.NotNull(name, nameof(name));
        var text = FoldToAscii(literal ? name : RepairEncoding(name));
        var tokens = new List<string>();
        var current = new StringBuilder();

        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                current.Append(char.ToUpperInvariant(ch));
            }
            else if (ch == '\'' || ch == '`' || ch == '’' || ch == '‘')
            {
                // 'ABBAS and ABBAS are the same name; O'NEIL and ONEIL too.
            }
            else if (!literal && (ch == '?' || ch == '\uFFFD'))
            {
                // A letter lost in a file conversion ("GARC?A") does not split the word.
            }
            else
            {
                Flush(current, tokens);
            }
        }

        Flush(current, tokens);

        var filtered = tokens.Where(t => !Honorifics.Contains(t)).ToList();
        if (removeLegalSuffixes)
        {
            // Join "S A" style abbreviations before matching suffixes.
            filtered = JoinSingleLetters(literal ? filtered : ShortenLegalForms(filtered)).Where(t => !IsLegalForm(t)).ToList();
        }

        return filtered.Count > 0 ? filtered : tokens;
    }

    /// <summary>
    /// Converts OFAC's "LAST, First Middle" order for individuals into "First Middle LAST".
    /// Names without a comma are returned unchanged.
    /// </summary>
    public static string ToNaturalOrder(string name)
    {
        Guard.NotNull(name, nameof(name));
        var comma = name.IndexOf(',');
        if (comma <= 0 || comma == name.Length - 1)
        {
            return name;
        }

        var last = name.Substring(0, comma).Trim();
        var first = name.Substring(comma + 1).Trim();
        return first.Length == 0 ? last : $"{first} {last}";
    }

    // Long legal-form words are also recognized when misspelled ("COMPALY" for COMPANY),
    // so a typo in a company's legal form doesn't count against the match. Same first
    // letter and length within one keep real words such as UNLIMITED or CORPORATE.
    private static readonly string[] LongLegalForms =
        LegalSuffixes.Where(s => s.Length >= 6).ToArray();

    private static bool IsLegalForm(string token) =>
        LegalSuffixes.Contains(token) || (token.Length >= 6 && LongLegalForms.Any(form => IsMisspelling(token, form)));

    private static bool IsMisspelling(string token, string form) =>
        form[0] == token[0]
        && Math.Abs(form.Length - token.Length) <= 1
        && JaroWinkler.Similarity(token, form) >= 0.92;

    // "LIMITED LIABILITY COMPANY" is compared as LLC is, and "SOCIEDAD ANONIMA DE CAPITAL VARIABLE" as "S.A. DE C.V.",
    // wherever the words stand: Russian forms come first, and a searched name may have been turned around at its comma.
    // A form may be misspelled a little, which also covers other transliterations (OBSCHESTVO, OTVETSTVENNOSTIU).
    private static List<string> ShortenLegalForms(List<string> tokens)
    {
        List<string>? result = null;
        for (var i = 0; i < tokens.Count; i++)
        {
            var found = false;
            foreach (var (full, brief) in FullLegalForms)
            {
                if (StartsWithForm(tokens, i, full))
                {
                    result ??= tokens.Take(i).ToList();
                    if (brief is not null)
                    {
                        result.AddRange(brief.Split(' '));
                    }

                    i += full.Length - 1;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                result?.Add(tokens[i]);
            }
        }

        return result ?? tokens;
    }

    private static bool StartsWithForm(List<string> tokens, int start, string[] form)
    {
        if (tokens.Count - start < form.Length)
        {
            return false;
        }

        // PRIVATE LIMITED and PUBLIC LIMITED can be ordinary words ("PUBLIC LIMITED EDITION"), so they count only before
        // COMPANY or CO, or at the end of the name.
        var end = start + form.Length;
        if (form.Length == 2 && form[1] == "LIMITED" && end < tokens.Count && tokens[end] is not ("COMPANY" or "CO"))
        {
            return false;
        }

        // One wrong letter in ten over the whole form, and at most two in one word. A short form such as JOINT STOCK
        // must be exact, because one letter makes it other ordinary words (JOINT STOCKS).
        var letters = form.Sum(w => w.Length);
        var allowed = letters < 16 ? 0 : letters / 10;
        for (var i = 0; i < form.Length; i++)
        {
            allowed -= Edits(tokens[start + i], form[i], Math.Min(allowed, 2));
            if (allowed < 0)
            {
                return false;
            }
        }

        return true;
    }

    // The number of wrong, missing, extra or swapped letters, or a large number when there are more than the limit.
    // Words of under four letters must be the same, and a word whose first and last letters both differ is not compared.
    private static int Edits(string token, string word, int limit)
    {
        const int TooMany = 1000;
        if (string.Equals(token, word, StringComparison.Ordinal))
        {
            return 0;
        }

        if (limit == 0 || word.Length < 4 || Math.Abs(token.Length - word.Length) > limit
            || (token[0] != word[0] && token[token.Length - 1] != word[word.Length - 1]))
        {
            return TooMany;
        }

        var before = new int[word.Length + 1];
        var previous = Enumerable.Range(0, word.Length + 1).ToArray();
        for (var i = 1; i <= token.Length; i++)
        {
            var current = new int[word.Length + 1];
            current[0] = i;
            for (var j = 1; j <= word.Length; j++)
            {
                var cost = token[i - 1] == word[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1], previous[j]) + 1, previous[j - 1] + cost);
                if (i > 1 && j > 1 && token[i - 1] == word[j - 2] && token[i - 2] == word[j - 1])
                {
                    current[j] = Math.Min(current[j], before[j - 2] + 1);
                }
            }

            before = previous;
            previous = current;
        }

        return previous[word.Length] <= limit ? previous[word.Length] : TooMany;
    }

    // What Windows-1252 shows for the bytes 0x80 to 0x9F (0 = nothing defined).
    private const string Windows1252 = "\u20AC\0\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\0\u017D\0"
        + "\0\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\0\u017E\u0178";

    // UTF-8 text read as Latin-1 or Windows-1252: a letter such as I with an accent arrives as A with a tilde and a
    // second character. Put it back together. Punctuation that can also follow a real A with a tilde (a quotation mark, a dash)
    // is taken as damage only when a letter comes right after it. A no-break space never is, and neither is what would
    // become a multiplication or division sign.
    private static string RepairEncoding(string value)
    {
        if (value.IndexOf('\u00C3') < 0)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var second = value[i] == '\u00C3' && i + 1 < value.Length ? SecondByte(value[i + 1]) : 0;
            if (second > 0 && (second & 0x3F) is not (0x17 or 0x37) && (!IsPunctuation(value[i + 1]) || (i + 2 < value.Length && char.IsLetter(value[i + 2]))))
            {
                builder.Append((char)(0xC0 | (second & 0x3F)));
                i++;
            }
            else
            {
                builder.Append(value[i]);
            }
        }

        return builder.ToString();
    }

    private static int SecondByte(char ch)
    {
        if (ch >= '\u0080' && ch <= '\u00BF')
        {
            return ch == '\u00A0' ? 0 : ch;
        }

        var index = ch == '\0' ? -1 : Windows1252.IndexOf(ch);
        return index < 0 ? 0 : 0x80 + index;
    }

    private static bool IsPunctuation(char ch) =>
        ch is '\u2018' or '\u2019' or '\u201C' or '\u201D' or '\u201A' or '\u201E' or '\u2039' or '\u203A' or '\u00AB' or '\u00BB'
            or '\u2013' or '\u2014' or '\u2026' or '\u2022' or '\u00B7';

    private static string FoldToAscii(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormKD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static void Flush(StringBuilder current, List<string> tokens)
    {
        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
            current.Clear();
        }
    }

    private static List<string> JoinSingleLetters(List<string> tokens)
    {
        var result = new List<string>();
        var run = new StringBuilder();
        foreach (var token in tokens)
        {
            if (token.Length == 1)
            {
                run.Append(token);
                continue;
            }

            if (run.Length > 0)
            {
                result.Add(run.ToString());
                run.Clear();
            }

            result.Add(token);
        }

        if (run.Length > 0)
        {
            result.Add(run.ToString());
        }

        return result;
    }
}
