namespace Election.Api;

public sealed record Region(string Code, string Name, string Area, string Office);

public static class Regions
{
    public const string SourceUrl = "https://info.cec.gov.tw/vote2026/";
    public static readonly Region[] All =
    [
        new("63000", "臺北市", "北部", "直轄市長"),
        new("65000", "新北市", "北部", "直轄市長"),
        new("68000", "桃園市", "北部", "直轄市長"),
        new("10017", "基隆市", "北部", "市長"),
        new("10018", "新竹市", "北部", "市長"),
        new("10004", "新竹縣", "北部", "縣長"),
        new("10002", "宜蘭縣", "北部", "縣長"),
        new("66000", "臺中市", "中部", "直轄市長"),
        new("10005", "苗栗縣", "中部", "縣長"),
        new("10007", "彰化縣", "中部", "縣長"),
        new("10008", "南投縣", "中部", "縣長"),
        new("10009", "雲林縣", "中部", "縣長"),
        new("67000", "臺南市", "南部", "直轄市長"),
        new("64000", "高雄市", "南部", "直轄市長"),
        new("10020", "嘉義市", "南部", "市長"),
        new("10010", "嘉義縣", "南部", "縣長"),
        new("10013", "屏東縣", "南部", "縣長"),
        new("10015", "花蓮縣", "東部", "縣長"),
        new("10014", "臺東縣", "東部", "縣長"),
        new("10016", "澎湖縣", "離島", "縣長"),
        new("09020", "金門縣", "離島", "縣長"),
        new("09007", "連江縣", "離島", "縣長")
    ];

    public static Region? Find(string code) => All.FirstOrDefault(x => x.Code == code);
}
