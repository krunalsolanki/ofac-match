using OfacMatch.Data;

namespace OfacMatch.Screening;

/// <summary>How a searched date of birth compares with an entry's listed dates of birth.</summary>
internal enum DateOfBirthResult
{
    /// <summary>Nothing to compare: no date searched, or none listed.</summary>
    NotCompared,
    /// <summary>A listed date agrees at the precision OFAC gives it, or a range contains the date.</summary>
    Agrees,
    /// <summary>No listed date agrees, but a listed year (or approximate year) is within the tolerance.</summary>
    WithinTolerance,
    /// <summary>A listed full date agrees when its day and month are swapped (5 April for 4 May).</summary>
    DayAndMonthSwapped,
    /// <summary>Every listed date differs: a date of birth conflict.</summary>
    Differs,
}

/// <summary>
/// Compares a searched year or full date of birth with the dates of birth listed for an entry. A year alone is compared
/// with each listed year, or range of years, allowing the tolerance. A full date is compared with each listed date at
/// the precision OFAC gives it: the same day for a full date, the same month for a month and year, the same year (or
/// within the tolerance) for a year or an approximate year, and inside the range for a range.
/// </summary>
internal static class DateOfBirthComparison
{
    public static DateOfBirthResult Compare(SanctionsEntry entry, ScreeningRequest request, int tolerance)
    {
        if (request.YearOfBirth is not int year || entry.ListedDatesOfBirth.Count == 0)
        {
            return DateOfBirthResult.NotCompared;
        }

        var best = DateOfBirthResult.Differs;
        foreach (var listed in entry.ListedDatesOfBirth)
        {
            var result = request.DateOfBirth is DateTime date ? CompareDate(listed, date, tolerance) : CompareYear(listed, year, tolerance);
            if (result == DateOfBirthResult.Agrees)
            {
                return result;
            }

            // Within the tolerance ranks above a swapped day and month, which ranks above a difference.
            if (result == DateOfBirthResult.WithinTolerance
                || (result == DateOfBirthResult.DayAndMonthSwapped && best == DateOfBirthResult.Differs))
            {
                best = result;
            }
        }

        return best;
    }

    private static DateOfBirthResult CompareYear(ListedDateOfBirth listed, int year, int tolerance)
    {
        var (first, last) = Years(listed);
        return year >= first && year <= last ? DateOfBirthResult.Agrees
            : year >= first - tolerance && year <= last + tolerance ? DateOfBirthResult.WithinTolerance
            : DateOfBirthResult.Differs;
    }

    private static DateOfBirthResult CompareDate(ListedDateOfBirth listed, DateTime date, int tolerance)
    {
        // An approximate date, or one known only to the year, gives no more than its year, so it is compared as a year.
        if (listed.IsCirca || (listed.From.Month is null && (listed.To is null || listed.To.Month is null)))
        {
            return CompareYear(listed, date.Year, tolerance);
        }

        var start = First(listed.From);
        var end = Last(listed.To ?? listed.From);
        if (end < start)
        {
            (start, end) = (First(listed.To!), Last(listed.From));
        }

        if (date >= start && date <= end)
        {
            return DateOfBirthResult.Agrees;
        }

        // Day and month are easily swapped between date formats: 05/04/1975 is 5 April or 4 May.
        var from = listed.From;
        return listed.To is null && from.Day is int d && from.Month is int m && from.Year == date.Year
            && d <= 12 && d != m && date.Month == d && date.Day == m
            ? DateOfBirthResult.DayAndMonthSwapped
            : DateOfBirthResult.Differs;
    }

    private static (int First, int Last) Years(ListedDateOfBirth listed)
    {
        var a = listed.From.Year;
        var b = listed.To?.Year ?? a;
        return a <= b ? (a, b) : (b, a);
    }

    private static DateTime First(PartialDate d) => new(d.Year, d.Month ?? 1, d.Day ?? 1);

    private static DateTime Last(PartialDate d)
    {
        var month = d.Month ?? 12;
        return new DateTime(d.Year, month, d.Day ?? DateTime.DaysInMonth(d.Year, month));
    }
}
