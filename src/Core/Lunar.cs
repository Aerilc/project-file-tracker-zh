using System.Globalization;

namespace ProjectFileTracker.Core;

/// <summary>农历与节气（.NET ChineseLunisolarCalendar + 节气近似日期表）。</summary>
public static class Lunar
{
    private static readonly ChineseLunisolarCalendar Cal = new();
    private static readonly string[] Months = { "正月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "冬月", "腊月" };
    private static readonly string[] Days =
    {
        "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
        "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
        "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"
    };

    /// <summary>如「腊月初八」；闰月带「闰」字。超出日历范围返回空。</summary>
    public static string Text(DateOnly date)
    {
        var dt = date.ToDateTime(TimeOnly.MinValue);
        if (dt < Cal.MinSupportedDateTime || dt > Cal.MaxSupportedDateTime) return "";
        var year = Cal.GetYear(dt);
        var month = Cal.GetMonth(dt);
        var leap = Cal.GetLeapMonth(year);
        var name = Months[(leap > 0 && month >= leap ? month - 1 : month) - 1];
        if (leap > 0 && month == leap) name = "闰" + name;
        return name + Days[Cal.GetDayOfMonth(dt) - 1];
    }

    /// <summary>农历节日名（春节/元宵/端午/七夕/中秋/重阳/腊八/除夕），没有返回空。</summary>
    public static string Festival(DateOnly date)
    {
        var t = Text(date);
        return t switch
        {
            "正月初一" => "春节", "正月十五" => "元宵节", "五月初五" => "端午节",
            "七月初七" => "七夕", "八月十五" => "中秋节", "九月初九" => "重阳节",
            "腊月初八" => "腊八节",
            _ => Text(date.AddDays(1)) == "正月初一" ? "除夕" : ""
        };
    }

    // 24 节气的近似公历日期（月, 日上下限常见值），只作日历标注。
    private static readonly (int Month, int Day, string Name)[] Terms =
    {
        (1, 5, "小寒"), (1, 20, "大寒"), (2, 4, "立春"), (2, 19, "雨水"), (3, 5, "惊蛰"), (3, 20, "春分"),
        (4, 4, "清明"), (4, 20, "谷雨"), (5, 5, "立夏"), (5, 21, "小满"), (6, 5, "芒种"), (6, 21, "夏至"),
        (7, 7, "小暑"), (7, 22, "大暑"), (8, 7, "立秋"), (8, 23, "处暑"), (9, 7, "白露"), (9, 23, "秋分"),
        (10, 8, "寒露"), (10, 23, "霜降"), (11, 7, "立冬"), (11, 22, "小雪"), (12, 7, "大雪"), (12, 21, "冬至")
    };

    public static string SolarTerm(DateOnly date) =>
        Terms.FirstOrDefault(t => t.Month == date.Month && t.Day == date.Day).Name ?? "";

    /// <summary>下一个法定假期（固定日期口径：元旦/劳动节/国庆，春节中秋按农历），返回名称与天数。</summary>
    public static (string Name, int Days) NextHoliday(DateOnly today)
    {
        for (var i = 0; i < 400; i++)
        {
            var d = today.AddDays(i);
            var name = (d.Month, d.Day) switch
            {
                (1, 1) => "元旦", (5, 1) => "劳动节", (10, 1) => "国庆节", _ => Festival(d)
            };
            if (name is "元旦" or "劳动节" or "国庆节" or "春节" or "中秋节" or "端午节")
                return (name, i);
        }
        return ("", 0);
    }
}
