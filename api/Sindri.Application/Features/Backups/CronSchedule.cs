namespace Sindri.Application.Features.Backups;

/// <summary>
/// Minimal five-field standard cron parser (minute hour day-of-month month day-of-week)
/// supporting <c>*</c>, <c>*/step</c>, ranges (<c>a-b</c>), and comma lists. Day-of-month
/// and day-of-week use the standard "match if either restricted field matches" semantics.
/// </summary>
public sealed class CronSchedule
{
    private readonly HashSet<int> _minute;
    private readonly HashSet<int> _hour;
    private readonly HashSet<int> _dayOfMonth;
    private readonly HashSet<int> _month;
    private readonly HashSet<int> _dayOfWeek;
    private readonly bool _domRestricted;
    private readonly bool _dowRestricted;

    private CronSchedule(
        HashSet<int> minute, HashSet<int> hour, HashSet<int> dom, HashSet<int> month, HashSet<int> dow,
        bool domRestricted, bool dowRestricted)
    {
        _minute = minute;
        _hour = hour;
        _dayOfMonth = dom;
        _month = month;
        _dayOfWeek = dow;
        _domRestricted = domRestricted;
        _dowRestricted = dowRestricted;
    }

    public static bool TryParse(string? expression, out CronSchedule? schedule, out string? error)
    {
        schedule = null;
        error = null;
        var fields = (expression ?? string.Empty).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5)
        {
            error = "Cron expression must have five fields (minute hour day-of-month month day-of-week).";
            return false;
        }

        if (!TryParseField(fields[0], 0, 59, false, out var minute, out error)) return false;
        if (!TryParseField(fields[1], 0, 23, false, out var hour, out error)) return false;
        if (!TryParseField(fields[2], 1, 31, false, out var dom, out error)) return false;
        if (!TryParseField(fields[3], 1, 12, false, out var month, out error)) return false;
        if (!TryParseField(fields[4], 0, 7, true, out var dow, out error)) return false;

        schedule = new CronSchedule(minute, hour, dom, month, dow, fields[2] != "*", fields[4] != "*");
        return true;
    }

    public bool MatchesMinute(DateTime utc)
    {
        if (!_minute.Contains(utc.Minute)) return false;
        if (!_hour.Contains(utc.Hour)) return false;
        if (!_month.Contains(utc.Month)) return false;

        var dow = (int)utc.DayOfWeek; // Sunday=0 .. Saturday=6
        var domMatches = _dayOfMonth.Contains(utc.Day);
        var dowMatches = _dayOfWeek.Contains(dow);

        if (_domRestricted && _dowRestricted) return domMatches || dowMatches;
        if (_domRestricted) return domMatches;
        if (_dowRestricted) return dowMatches;
        return true;
    }

    private static bool TryParseField(string field, int min, int max, bool dowMode, out HashSet<int> result, out string? error)
    {
        result = new HashSet<int>();
        error = null;

        foreach (var part in field.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part == "*")
            {
                for (var i = min; i <= max; i++)
                {
                    result.Add(Normalize(i, dowMode));
                }

                continue;
            }

            var stepIdx = part.IndexOf('/');
            var step = 1;
            var range = part;
            if (stepIdx >= 0)
            {
                range = part[..stepIdx];
                if (!int.TryParse(part[(stepIdx + 1)..], out step) || step < 1)
                {
                    error = $"Invalid cron step in '{part}'.";
                    return false;
                }
            }

            int start;
            int end;
            var dashIdx = range.IndexOf('-');
            if (dashIdx >= 0)
            {
                if (!int.TryParse(range[..dashIdx], out start) || !int.TryParse(range[(dashIdx + 1)..], out end))
                {
                    error = $"Invalid cron range in '{part}'.";
                    return false;
                }
            }
            else
            {
                if (!int.TryParse(range, out start))
                {
                    error = $"Invalid cron value '{part}'.";
                    return false;
                }

                end = start;
            }

            if (start < min || end > max || start > end)
            {
                error = $"Cron value '{part}' is out of range ({min}-{max}).";
                return false;
            }

            for (var i = start; i <= end; i += step)
            {
                result.Add(Normalize(i, dowMode));
            }
        }

        return true;
    }

    private static int Normalize(int value, bool dowMode) =>
        dowMode && value == 7 ? 0 : value;
}