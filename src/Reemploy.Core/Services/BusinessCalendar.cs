namespace Reemploy.Core.Services;

/// <summary>
/// 営業日の計算。国民の祝日（祝日法の規則で算出）＋会社休日（年末年始など、DB の CompanyHoliday）＋土日を休みとする。
/// 春分・秋分は 1980〜2099 年の近似式を使う（国立天文台の暦要項で毎年 2 月に確定するため、ずれた場合は会社休日で補正する）。
/// </summary>
public sealed class BusinessCalendar
{
    private readonly HashSet<DateOnly> _companyHolidays;
    private readonly Dictionary<int, Dictionary<DateOnly, string>> _cache = [];

    public BusinessCalendar(IEnumerable<DateOnly>? companyHolidays = null)
        => _companyHolidays = [.. companyHolidays ?? []];

    public bool IsBusinessDay(DateOnly d)
        => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
           && !IsNationalHoliday(d) && !_companyHolidays.Contains(d);

    public bool IsNationalHoliday(DateOnly d) => HolidaysOf(d.Year).ContainsKey(d);

    public string? HolidayName(DateOnly d)
        => HolidaysOf(d.Year).TryGetValue(d, out var n) ? n : _companyHolidays.Contains(d) ? "会社休日" : null;

    /// <summary>d から営業日で n 日後（n が負なら前）。d 自体は数えない。</summary>
    public DateOnly AddBusinessDays(DateOnly d, int n)
    {
        var step = n >= 0 ? 1 : -1;
        var left = Math.Abs(n);
        while (left > 0)
        {
            d = d.AddDays(step);
            if (IsBusinessDay(d)) left--;
        }
        return d;
    }

    /// <summary>from の翌日から to まで（両端含む to）の営業日数。</summary>
    public int BusinessDaysBetween(DateOnly from, DateOnly to)
    {
        var n = 0;
        for (var d = from.AddDays(1); d <= to; d = d.AddDays(1)) if (IsBusinessDay(d)) n++;
        return n;
    }

    /// <summary>休日なら直前の営業日に寄せる（期限が休日に当たる場合に使う）。</summary>
    public DateOnly PreviousBusinessDayIfHoliday(DateOnly d)
    {
        while (!IsBusinessDay(d)) d = d.AddDays(-1);
        return d;
    }

    public IReadOnlyDictionary<DateOnly, string> HolidaysOf(int year)
    {
        if (_cache.TryGetValue(year, out var c)) return c;
        var h = new Dictionary<DateOnly, string>
        {
            [new(year, 1, 1)] = "元日",
            [NthMonday(year, 1, 2)] = "成人の日",
            [new(year, 2, 11)] = "建国記念の日",
            [new(year, 2, 23)] = "天皇誕生日",
            [new(year, 3, VernalEquinoxDay(year))] = "春分の日",
            [new(year, 4, 29)] = "昭和の日",
            [new(year, 5, 3)] = "憲法記念日",
            [new(year, 5, 4)] = "みどりの日",
            [new(year, 5, 5)] = "こどもの日",
            [NthMonday(year, 7, 3)] = "海の日",
            [new(year, 8, 11)] = "山の日",
            [NthMonday(year, 9, 3)] = "敬老の日",
            [new(year, 9, AutumnalEquinoxDay(year))] = "秋分の日",
            [NthMonday(year, 10, 2)] = "スポーツの日",
            [new(year, 11, 3)] = "文化の日",
            [new(year, 11, 23)] = "勤労感謝の日",
        };
        // 国民の休日（前日と翌日が祝日の平日）
        foreach (var d in h.Keys.ToList())
        {
            var mid = d.AddDays(1);
            if (!h.ContainsKey(mid) && h.ContainsKey(mid.AddDays(1)) && mid.DayOfWeek != DayOfWeek.Sunday)
                h[mid] = "国民の休日";
        }
        // 振替休日（日曜の祝日の後の最初の平日）
        foreach (var d in h.Keys.Where(x => x.DayOfWeek == DayOfWeek.Sunday).ToList())
        {
            var s = d.AddDays(1);
            while (h.ContainsKey(s)) s = s.AddDays(1);
            h[s] = "振替休日";
        }
        _cache[year] = h;
        return h;
    }

    private static DateOnly NthMonday(int y, int m, int n)
    {
        var d = new DateOnly(y, m, 1);
        while (d.DayOfWeek != DayOfWeek.Monday) d = d.AddDays(1);
        return d.AddDays(7 * (n - 1));
    }

    private static int VernalEquinoxDay(int y) => (int)Math.Floor(20.8431 + 0.242194 * (y - 1980) - Math.Floor((y - 1980) / 4.0));
    private static int AutumnalEquinoxDay(int y) => (int)Math.Floor(23.2488 + 0.242194 * (y - 1980) - Math.Floor((y - 1980) / 4.0));
}
