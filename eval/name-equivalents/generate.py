"""Generates the given-name equivalence table used by ScoringOptions.UseNameEquivalents.

Each group is one given name in its Russian, Ukrainian and Belarusian Cyrillic forms. Every
form is romanized with the published systems below, and all results form the group:

  Russian:    BGN/PCGN (1947), ICAO Doc 9303 (2013 passport table), French usage
              (as in older passports and French-language sources), and common English usage
              (y for й, ia/iya, x for ks).
  Ukrainian:  Ukrainian national system (Cabinet of Ministers Resolution 55, 2010), BGN/PCGN (1965).
  Belarusian: Belarusian national system (2007) / ICAO, passport practice, BGN/PCGN (1979).

Only common given names are listed. The list was written from general knowledge of the names,
not from any test set. A spelling produced by two different groups is dropped from both, and
reported, so the table never links two different names.

Run:  python -I eval/name-equivalents/generate.py
Writes src/OfacMatch/Matching/NameEquivalentsData.cs.
"""
import pathlib
import sys

# (Russian, Ukrainian, Belarusian, extra Latin forms). Empty string = no form in that language.
NAMES = [
    # Male
    ("Александр", "Олександр", "Аляксандр", ["ALEXANDER"]),
    ("Алексей", "Олексій", "Аляксей", []),
    ("Анатолий", "Анатолій", "Анатоль", []),
    ("Андрей", "Андрій", "Андрэй", []),
    ("Антон", "Антон", "Антон", []),
    ("Аркадий", "Аркадій", "Аркадзь", []),
    ("Артём", "Артем", "Арцём", []),
    ("Богдан", "Богдан", "Багдан", []),
    ("Борис", "Борис", "Барыс", []),
    ("Вадим", "Вадим", "Вадзім", []),
    ("Валентин", "Валентин", "Валянцін", []),
    ("Валерий", "Валерій", "Валерый", []),
    ("Василий", "Василь", "Васіль", []),
    ("Виктор", "Віктор", "Віктар", []),
    ("Виталий", "Віталій", "Віталь", []),
    ("Владимир", "Володимир", "Уладзімір", []),
    ("Владислав", "Владислав", "Уладзіслаў", []),
    ("Вячеслав", "В'ячеслав", "Вячаслаў", []),
    ("Геннадий", "Геннадій", "Генадзь", []),
    ("Георгий", "Георгій", "Георгій", []),
    ("Глеб", "Гліб", "Глеб", []),
    ("Григорий", "Григорій", "Рыгор", []),
    ("Даниил", "Данило", "Данііл", []),
    ("Денис", "Денис", "Дзяніс", []),
    ("Дмитрий", "Дмитро", "Дзмітрый", []),
    ("Евгений", "Євген", "Яўген", []),
    ("Егор", "Єгор", "Ягор", []),
    ("Иван", "Іван", "Іван", []),
    ("Игорь", "Ігор", "Ігар", []),
    ("Илья", "Ілля", "Ілья", []),
    ("Кирилл", "Кирило", "Кірыл", []),
    ("Константин", "Костянтин", "Канстанцін", []),
    ("Леонид", "Леонід", "Леанід", []),
    ("Максим", "Максим", "Максім", []),
    ("Матвей", "Матвій", "Мацвей", []),
    ("Михаил", "Михайло", "Міхаіл", []),
    ("Никита", "Микита", "Мікіта", []),
    ("Николай", "Микола", "Мікалай", []),
    ("Олег", "Олег", "Алег", []),
    ("Павел", "Павло", "Павел", []),
    ("Пётр", "Петро", "Пятро", []),
    ("Роман", "Роман", "Раман", []),
    ("Ростислав", "Ростислав", "Расціслаў", []),
    ("Руслан", "Руслан", "Руслан", []),
    ("Святослав", "Святослав", "Святаслаў", []),
    ("Семён", "Семен", "Сямён", []),
    ("Сергей", "Сергій", "Сяргей", []),
    ("Станислав", "Станіслав", "Станіслаў", []),
    ("Степан", "Степан", "Сцяпан", []),
    ("Тарас", "Тарас", "Тарас", []),
    ("Тимофей", "Тимофій", "Цімафей", []),
    ("Тимур", "Тимур", "Цімур", []),
    ("Фёдор", "Федір", "Фёдар", []),
    ("Эдуард", "Едуард", "Эдуард", []),
    ("Юрий", "Юрій", "Юрый", []),
    ("Яков", "Яків", "Якаў", []),
    ("Ярослав", "Ярослав", "Яраслаў", []),
    # Female
    ("Александра", "Олександра", "Аляксандра", ["ALEXANDRA"]),
    ("Анастасия", "Анастасія", "Анастасія", []),
    ("Анна", "Ганна", "Ганна", []),
    ("Валентина", "Валентина", "Валянціна", []),
    ("Вера", "Віра", "Вера", []),
    ("Виктория", "Вікторія", "Вікторыя", []),
    ("Галина", "Галина", "Галіна", []),
    ("Дарья", "Дарія", "Дар'я", []),
    ("Евгения", "Євгенія", "Яўгенія", []),
    ("Екатерина", "Катерина", "Кацярына", []),
    ("Елена", "Олена", "Алена", []),
    ("Елизавета", "Єлизавета", "Лізавета", []),
    ("Ирина", "Ірина", "Ірына", []),
    ("Ксения", "Ксенія", "Ксенія", []),
    ("Лариса", "Лариса", "Ларыса", []),
    ("Любовь", "Любов", "Любоў", []),
    ("Людмила", "Людмила", "Людміла", []),
    ("Марина", "Марина", "Марына", []),
    ("Мария", "Марія", "Марыя", []),
    ("Надежда", "Надія", "Надзея", []),
    ("Наталья", "Наталія", "Наталля", []),
    ("Оксана", "Оксана", "Аксана", []),
    ("Ольга", "Ольга", "Вольга", []),
    ("Полина", "Поліна", "Паліна", []),
    ("Светлана", "Світлана", "Святлана", []),
    ("Татьяна", "Тетяна", "Таццяна", []),
    ("Юлия", "Юлія", "Юлія", []),
]

VOWELS = set("аеёиоуыэюяіїєaeiouy")


def translit(word, table, iotated, initial=None):
    """table: letter -> latin. iotated: letter -> (initial/after-vowel form, after-consonant form)."""
    w = word.lower().replace("'", "").replace("’", "")
    out = []
    for i, ch in enumerate(w):
        prev = w[i - 1] if i > 0 else ""
        start = i == 0 or prev in VOWELS or prev in "ъь"
        if initial and ch in initial and i == 0:
            out.append(initial[ch])
        elif ch in iotated:
            out.append(iotated[ch][0] if start else iotated[ch][1])
        elif ch in table:
            out.append(table[ch])
        else:
            out.append("")
    return "".join(out).upper()


BASE = {"а": "a", "б": "b", "в": "v", "г": "g", "д": "d", "ж": "zh", "з": "z", "и": "i", "к": "k", "л": "l",
        "м": "m", "н": "n", "о": "o", "п": "p", "р": "r", "с": "s", "т": "t", "у": "u", "ф": "f", "х": "kh",
        "ц": "ts", "ч": "ch", "ш": "sh", "щ": "shch", "ъ": "", "ы": "y", "ь": "", "э": "e", "й": "y"}


def russian(word):
    v = set()
    # BGN/PCGN
    v.add(translit(word, BASE, {"е": ("ye", "e"), "ё": ("yo", "yo"), "ю": ("yu", "yu"), "я": ("ya", "ya")}))
    v.add(translit(word, BASE, {"е": ("e", "e"), "ё": ("e", "e"), "ю": ("yu", "yu"), "я": ("ya", "ya")}))
    # ICAO 9303 (2013)
    icao = dict(BASE, **{"й": "i", "ъ": "ie"})
    v.add(translit(word, icao, {"е": ("e", "e"), "ё": ("e", "e"), "ю": ("iu", "iu"), "я": ("ia", "ia")}))
    # Common English usage
    v.add(translit(word, BASE, {"е": ("ye", "e"), "ё": ("yo", "e"), "ю": ("yu", "iu"), "я": ("ya", "ia")}))
    # French usage
    fr = dict(BASE, **{"ж": "j", "у": "ou", "ч": "tch", "ш": "ch", "щ": "chtch", "й": "i", "х": "kh"})
    w = word.lower()
    s = translit(w, fr, {"е": ("ie", "e"), "ё": ("io", "io"), "ю": ("iou", "iou"), "я": ("ia", "ia")})
    s = s.replace("GE", "GUE").replace("GI", "GUI")
    v.add(s)
    return v


def ukrainian(word):
    v = set()
    t = dict(BASE, **{"г": "h", "ґ": "g", "е": "e", "и": "y", "і": "i", "й": "i"})
    # National 2010: initial forms ye, yi, y, yu, ya; otherwise ie, i, i, iu, ia
    v.add(translit(word, t, {"є": ("ye", "ie"), "ї": ("yi", "i"), "ю": ("yu", "iu"), "я": ("ya", "ia")},
                   initial={"й": "y"}))
    # BGN/PCGN (1965)
    b = dict(t, **{"й": "y"})
    v.add(translit(word, b, {"є": ("ye", "ye"), "ї": ("yi", "yi"), "ю": ("yu", "yu"), "я": ("ya", "ya")}))
    return v


def belarusian(word):
    v = set()
    t = dict(BASE, **{"г": "h", "і": "i", "ў": "u", "й": "i"})
    # National 2007 / ICAO
    v.add(translit(word, t, {"е": ("ye", "ie"), "ё": ("yo", "io"), "ю": ("yu", "iu"), "я": ("ya", "ia")},
                   initial={"й": "y"}))
    # Passport practice (e after a consonant, as in SIARHEI, ALIAKSEI)
    v.add(translit(word, t, {"е": ("ye", "e"), "ё": ("yo", "io"), "ю": ("yu", "iu"), "я": ("ya", "ia")},
                   initial={"й": "y"}))
    # BGN/PCGN (1979)
    b = dict(t, **{"ў": "w", "й": "y"})
    v.add(translit(word, b, {"е": ("ye", "ye"), "ё": ("yo", "yo"), "ю": ("yu", "yu"), "я": ("ya", "ya")}))
    return v


def endings(spellings, cyrillic_forms):
    """Names ending in -ий/-ій/-ый are written -Y, -I, -II, -IY or -YI; add all of them."""
    out = set(spellings)
    if any(f.lower().endswith(("ий", "ій", "ый")) for f in cyrillic_forms if f):
        for s in spellings:
            for end in ("IY", "YY", "YI", "II", "Y", "I"):
                if s.endswith(end) and len(s) > len(end) + 2:
                    stem = s[: -len(end)]
                    out.update(stem + e for e in ("Y", "I", "II", "IY"))
                    break
    for s in list(out):
        if "KS" in s:
            out.add(s.replace("KS", "X"))
    return out


groups = []
for ru, uk, be, extra in NAMES:
    spellings = set()
    for form, fn in ((ru, russian), (uk, ukrainian), (be, belarusian)):
        if form:
            spellings |= endings(fn(form), [form])
    spellings |= set(extra)
    spellings = {s for s in spellings if len(s) >= 3 and s.isalpha() and s.isascii()}
    groups.append(sorted(spellings))

seen = {}
for i, g in enumerate(groups):
    for s in g:
        seen.setdefault(s, set()).add(i)
clash = {s for s, gs in seen.items() if len(gs) > 1}
for s in sorted(clash):
    print("dropped (in two groups):", s, [NAMES[i][0] for i in seen[s]], file=sys.stderr)
groups = [[s for s in g if s not in clash] for g in groups]

root = pathlib.Path(__file__).resolve().parents[2]
lines = [
    "// <auto-generated>",
    "// Generated by eval/name-equivalents/generate.py from published transliteration systems.",
    "// Do not edit by hand: change the script and run it again.",
    "// </auto-generated>",
    "namespace OfacMatch.Matching;",
    "",
    "internal static partial class NameEquivalents",
    "{",
    "    private static readonly string[][] GroupData =",
    "    {",
]
for (ru, _, _, _), g in zip(NAMES, groups):
    lines.append("        new[] { " + ", ".join(f'"{s}"' for s in g) + " },")
lines += ["    };", "}", ""]
(root / "src" / "OfacMatch" / "Matching" / "NameEquivalentsData.cs").write_text("\n".join(lines), encoding="utf-8")
print(len(groups), "groups,", sum(map(len, groups)), "spellings,", len(clash), "dropped")
