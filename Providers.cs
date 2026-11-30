using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Web.Script.Serialization;

public sealed class Quote
{
    public decimal Rate { get; set; }
    public string Published { get; set; }
    public List<DailyPoint> History { get; set; }
    // 네이버 일별 표의 당일 값. 0이면 제공되지 않은 값입니다.
    public decimal Send { get; set; }
    public decimal Receive { get; set; }
    public decimal CashBuy { get; set; }
    public decimal CashSell { get; set; }

    public bool HasDetails { get { return Send > 0 || Receive > 0 || CashBuy > 0 || CashSell > 0; } }
}

public sealed class DailyPoint
{
    public string Day { get; set; }
    public decimal Rate { get; set; }
}

/// <summary>한국 표준시 계산. Windows 이름이 없는 환경(테스트용 Mono 등)에서는 IANA 이름을 씁니다.</summary>
internal static class Kst
{
    public static readonly TimeZoneInfo Zone = Find();

    private static TimeZoneInfo Find()
    {
        foreach (var id in new[] { "Korea Standard Time", "Asia/Seoul" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("KST", TimeSpan.FromHours(9), "KST", "KST");
    }

    public static DateTime Now() { return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone); }

    public static DateTime FromUnix(long epoch)
    {
        return TimeZoneInfo.ConvertTimeFromUtc(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(epoch), Zone);
    }
}

internal sealed class RateSource
{
    public readonly string Id;
    public readonly string Name;
    public readonly string MenuName;
    public readonly string Link;
    public readonly string Currency;
    /// <summary>환율이 몇 단위 기준인지 (JPY는 100엔).</summary>
    public readonly int Unit;
    /// <summary>은행 비교 표에 넣을지 여부.</summary>
    public readonly bool IsBank;
    /// <summary>네이버에서 받아오는 출처 (기본 조회 간격 1분).</summary>
    public readonly bool IsNaver;
    public readonly Func<string, Quote, Quote> Fetch;

    public string UnitLabel { get { return "원 / " + Unit.ToString(CultureInfo.InvariantCulture) + " " + Currency; } }

    private const string NaverPage = "https://stock.naver.com/marketindex/exchange/";
    private const string NaverApi = "https://api.stock.naver.com/marketindex/exchange/";
    private const string KbPage = "https://obank1.kbstar.com/quics?page=C023485";
    private const string ScPage = "https://opt2.standardchartered.co.kr/np/kr/pl/et/ExchangeRateP1.jsp?link=1";
    private const string ScApi = "https://opt2.standardchartered.co.kr/np/kr/pl/et/selectExchangeRateList";
    private const string EximApi = "https://oapi.koreaexim.go.kr/site/program/financial/exchangeJSON";
    /// <summary>예전 버전의 Yahoo 시장 시세 출처. 저장된 설정을 옮길 때만 씁니다.</summary>
    public const string RemovedMarketId = "market";
    public const string NaverHanaId = "naver";
    public const string ShinhanId = "shinhan";
    public const string SeoulId = "seoul";
    public const string KeyPage = "https://www.data.go.kr/data/3068846/openapi.do";
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;

    private RateSource(string id, string name, string menuName, string link, string currency, int unit,
        bool isBank, bool isNaver, Func<string, Quote, Quote> fetch)
    {
        Id = id; Name = name; MenuName = menuName; Link = link; Currency = currency; Unit = unit;
        IsBank = isBank; IsNaver = isNaver; Fetch = fetch;
    }

    public static readonly RateSource[] All = {
        NaverSource(NaverHanaId, "네이버 · 하나은행", "네이버 · 하나은행 (USD)", "FX_USDKRW", "HANA", "USD", 1, false),
        Bank("kb", "KB국민은행", KbPage),
        new RateSource("hana", "하나은행", "하나은행 (USD)", HanaRate.Page, "USD", 1, true, false,
            (key, previous) => WithNaverDailyHistory(HanaRate.Get(QuoteDate(previous)), "FX_USDKRW", previous)),
        NaverSource(ShinhanId, "신한은행", "네이버 · 신한은행 (USD)", "FX_USDKRW_SHB", "SHINHAN", "USD", 1, true),
        Bank("woori", "우리은행", "https://spot.wooribank.com/pot/Dream?withyou=FXXRT0023", "매매기준율", @"사실\s*때$", "우리"),
        Bank("ibk", "IBK기업은행", "https://www.ibk.co.kr/fxtr/excRateList.ibk?pageId=SM03020100"),
        new RateSource("sc", "SC제일은행", "SC제일은행 (USD)", ScPage, "USD", 1, true, false,
            (key, previous) => ScRate(previous)),
        Bank("citi", "한국씨티은행", "https://www.citibank.co.kr/m/jsp/fsr/FxdExrtFxrt0100.act", "고시기준율", @"^미국\s*달러$", "씨티"),
        new RateSource(SeoulId, "서울외국환중개", "서울외국환중개 · 일별 기준율 (USD)", KeyPage, "USD", 1, false, false, SeoulRate),
        NaverSource("naver-eur", "네이버 · 하나은행", "네이버 · 하나은행 (EUR 유로)", "FX_EURKRW", "HANA", "EUR", 1, false),
        NaverSource("naver-jpy", "네이버 · 하나은행", "네이버 · 하나은행 (JPY 100엔)", "FX_JPYKRW", "HANA", "JPY", 100, false),
        NaverSource("naver-cny", "네이버 · 하나은행", "네이버 · 하나은행 (CNY 위안)", "FX_CNYKRW", "HANA", "CNY", 1, false)
    };

    private static RateSource NaverSource(string id, string name, string menuName, string symbol, string bank,
        string currency, int unit, bool isBank)
    {
        return new RateSource(id, name, menuName, NaverPage + symbol + "/price", currency, unit, isBank, true,
            (key, previous) => Naver(symbol, bank, previous));
    }

    private static RateSource Bank(string id, string name, string url, string header = "매매기준율",
        string rowLabel = @"\bUSD\b", string timestampMode = null, int labelColumn = 0)
    {
        return new RateSource(id, name, name + " (USD)", url, "USD", 1, true, false, (key, previous) =>
            HanaRate.Parse(Download(url, "text/html"), Kst.Now().Date, header, rowLabel, timestampMode, labelColumn));
    }

    public static RateSource Find(string id)
    {
        return Array.Find(All, source => source.Id == id) ?? All[0];
    }

    public static bool Exists(string id)
    {
        return Array.Exists(All, source => source.Id == id);
    }

    private static string QuoteDate(Quote quote)
    {
        return quote != null && !string.IsNullOrEmpty(quote.Published) && quote.Published.Length >= 10
            ? quote.Published.Substring(0, 10) : "";
    }

    internal static string Download(string url, string accept)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.Accept = accept;
        request.Timeout = 8000;
        request.ReadWriteTimeout = 8000;
        request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        using (var response = (HttpWebResponse)request.GetResponse())
        using (var input = response.GetResponseStream())
        using (var buffer = new MemoryStream())
        {
            input.CopyTo(buffer);
            var bytes = buffer.ToArray();
            var text = Encoding.UTF8.GetString(bytes).TrimStart('﻿');
            return text.IndexOf('�') >= 0 ? Encoding.GetEncoding(949).GetString(bytes) : text;
        }
    }

    internal static string Post(string url, string contentType, string body, string referer)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var bytes = Encoding.UTF8.GetBytes(body);
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.Method = "POST";
        request.ContentType = contentType;
        request.ContentLength = bytes.Length;
        request.Accept = "application/json, text/javascript, */*";
        request.Referer = referer;
        request.Headers["X-Requested-With"] = "XMLHttpRequest";
        request.Timeout = 8000;
        request.ReadWriteTimeout = 8000;
        request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        using (var output = request.GetRequestStream())
            output.Write(bytes, 0, bytes.Length);
        using (var response = (HttpWebResponse)request.GetResponse())
        using (var input = response.GetResponseStream())
        using (var reader = new StreamReader(input, Encoding.UTF8))
            return reader.ReadToEnd();
    }

    /// <summary>
    /// SC제일은행 환율 페이지는 표를 자바스크립트로 채우므로, 페이지가 부르는 JSON 조회를 그대로 사용합니다.
    /// </summary>
    private static Quote ScRate(Quote previous)
    {
        var today = Kst.Now().Date;
        for (var back = 0; back <= 7; back++)
        {
            var date = today.AddDays(-back);
            if (back > 0 && QuoteDate(previous) == date.ToString("yyyy-MM-dd", Format))
                return null;
            var body = "{\"serviceID\":\"HP_FP_PR_ExchangeRate.selectExchangeRateList\"," +
                "\"task\":\"com.scfirstbank.web.fp.pr.task.HP_FP_PR_ExchangeRateTask\"," +
                "\"action\":\"selectExchangeRateList\",\"TYPE_CD\":\"1\",\"CNT_TYPE_CD\":\"1\"," +
                "\"CUR_YEAR\":\"" + date.ToString("yyyy", Format) + "\",\"CUR_MONTH\":\"" + date.ToString("MM", Format) +
                "\",\"CUR_DAY\":\"" + date.ToString("dd", Format) + "\"}";
            var quote = ParseSc(Post(ScApi, "application/json;charset=UTF-8", body, ScPage));
            if (quote != null)
                return quote;
        }
        throw new InvalidDataException("최근 7일 동안의 SC제일은행 고시 환율을 찾지 못했습니다.");
    }

    public static Quote ParseSc(string json)
    {
        var data = new JavaScriptSerializer().Deserialize<ScResponse>(json);
        if (data == null || data.vector == null || data.vector.Count == 0)
            return null;
        var usd = data.vector.Find(row => row != null && row.TYPE_A_RESULT != null && row.TYPE_A_RESULT.CURRENCY == "USD");
        if (usd == null)
            throw new InvalidDataException("SC제일은행 응답에 USD 환율이 없습니다.");
        var row0 = usd.TYPE_A_RESULT;
        DateTime published;
        var quote = new Quote { Rate = ReadRate(row0.TMP_RATE) };
        quote.Published = DateTime.TryParseExact(row0.DATETIME, "yyyyMMddHHmmss", Format, DateTimeStyles.None, out published)
            ? published.ToString("yyyy-MM-dd HH:mm", Format) : null;
        decimal value;
        quote.Send = TryRate(row0.TTSALERATE, out value) ? value : 0;
        quote.Receive = TryRate(row0.TTBUYRATE, out value) ? value : 0;
        quote.CashBuy = TryRate(row0.CASHSALERATE, out value) ? value : 0;
        quote.CashSell = TryRate(row0.CASHBUYRATE, out value) ? value : 0;
        return quote;
    }

    private static Quote Naver(string symbol, string bank, Quote previous)
    {
        var quote = ParseNaver(Download(NaverApi + symbol, "application/json"), symbol, bank);
        return WithNaverDailyHistory(quote, symbol, previous);
    }

    /// <summary>
    /// 네이버 일별 표로 전일·7일·한 달 비교 자료와 당일 송금·현찰 환율을 채웁니다.
    /// 같은 날 이미 받은 기록이 있으면 오늘 행 1개만 다시 받습니다.
    /// </summary>
    private static Quote WithNaverDailyHistory(Quote quote, string symbol, Quote previous)
    {
        if (quote == null)
            return null;
        var lastHistory = previous == null ? null : previous.History;
        quote.History = lastHistory;
        var sameDay = lastHistory != null && lastHistory.Count >= 40 && RateChange.Day(previous) == RateChange.Day(quote);
        try
        {
            var rows = ParseNaverRows(Download(NaverApi + symbol + "/prices?page=1&pageSize=" + (sameDay ? "1" : "60"), "application/json"));
            ApplyDetails(quote, rows);
            if (!sameDay)
            {
                var history = ToHistory(rows);
                if (lastHistory == null || history.Count >= lastHistory.Count)
                    quote.History = history;
            }
        }
        catch (WebException) { }
        catch (InvalidDataException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        return quote;
    }

    internal static List<NaverQuote> ParseNaverRows(string json)
    {
        var rows = new JavaScriptSerializer().Deserialize<List<NaverQuote>>(json);
        if (rows == null || rows.Count == 0)
            throw new InvalidDataException("네이버 일별 환율 자료가 없습니다.");
        return rows;
    }

    internal static List<DailyPoint> ToHistory(List<NaverQuote> rows)
    {
        var history = new List<DailyPoint>();
        foreach (var row in rows)
        {
            DateTime date;
            decimal value;
            if (row == null || !DateTime.TryParseExact(row.localTradedAt, "yyyy-MM-dd", Format,
                DateTimeStyles.None, out date) || !TryRate(row.closePrice, out value))
                continue;
            history.Add(new DailyPoint { Day = row.localTradedAt, Rate = value });
        }
        if (history.Count == 0)
            throw new InvalidDataException("네이버 일별 환율 값을 읽을 수 없습니다.");
        return history;
    }

    internal static List<DailyPoint> ParseNaverHistory(string json)
    {
        return ToHistory(ParseNaverRows(json));
    }

    /// <summary>고시 날짜와 같은 날의 행에서 송금·현찰 환율을 가져옵니다.</summary>
    internal static void ApplyDetails(Quote quote, List<NaverQuote> rows)
    {
        var day = RateChange.Day(quote);
        var row = day == null ? null : rows.Find(r => r != null && r.localTradedAt == day);
        if (row == null)
            return;
        decimal value;
        quote.Send = TryRate(row.sendValue, out value) ? value : 0;
        quote.Receive = TryRate(row.receiveValue, out value) ? value : 0;
        quote.CashBuy = TryRate(row.cashBuyValue, out value) ? value : 0;
        quote.CashSell = TryRate(row.cashSellValue, out value) ? value : 0;
    }

    public static Quote ParseNaver(string json, string symbol, string bank)
    {
        var data = new JavaScriptSerializer().Deserialize<NaverResponse>(json);
        var info = data == null ? null : data.exchangeInfo;
        DateTimeOffset published;
        if (info == null || info.reutersCode != symbol || info.unit != "KRW" ||
            info.stockExchangeType == null || info.stockExchangeType.code != bank ||
            !DateTimeOffset.TryParse(info.localTradedAt, Format, DateTimeStyles.None, out published))
            throw new InvalidDataException("선택한 은행의 고시 환율을 확인할 수 없습니다.");
        return new Quote { Rate = ReadRate(info.closePrice), Published =
            TimeZoneInfo.ConvertTime(published, Kst.Zone).ToString("yyyy-MM-dd HH:mm", Format) };
    }

    private static Quote SeoulRate(string key, Quote previous)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("⋯ 메뉴에서 서울외국환 인증키를 입력해 주세요.");

        var today = Kst.Now().Date;
        for (var back = 0; back <= 7; back++)
        {
            var date = today.AddDays(-back);
            if (QuoteDate(previous) == date.ToString("yyyy-MM-dd", Format))
                return previous;
            if (date.DayOfWeek == DayOfWeek.Sunday || date.DayOfWeek == DayOfWeek.Saturday)
                continue;

            var url = EximApi + "?authkey=" + Uri.EscapeDataString(key) +
                "&searchdate=" + date.ToString("yyyyMMdd", Format) + "&data=AP01";
            string json;
            try { json = Download(url, "application/json"); }
            // 원래 예외 메시지에는 인증키가 든 주소가 섞일 수 있어 일반 문구로 바꿉니다.
            catch (WebException) { throw new WebException("한국수출입은행 환율 API에 연결하지 못했습니다."); }
            var quote = ParseSeoul(json, date);
            if (quote != null)
                return quote;
        }
        throw new InvalidDataException("최근 7일간 서울외국환중개 기준율을 찾지 못했습니다.");
    }

    public static Quote ParseSeoul(string json, DateTime date)
    {
        var rows = new JavaScriptSerializer().Deserialize<List<EximRow>>(json);
        if (rows == null || rows.Count == 0)
            return null;
        if (rows[0].result == 3)
            throw new InvalidOperationException("한국수출입은행 API 인증키를 확인해 주세요.");
        if (rows[0].result == 4)
            throw new InvalidOperationException("한국수출입은행 API 일일 조회 한도에 도달했습니다.");
        if (rows[0].result != 1)
            throw new InvalidDataException("한국수출입은행 환율 API 응답을 확인해 주세요.");
        var usd = rows.Find(row => row.cur_unit == "USD");
        if (usd == null)
            throw new InvalidDataException("서울외국환중개 USD 기준율이 없습니다.");
        return new Quote { Rate = ReadRate(usd.kftc_deal_bas_r), Published = date.ToString("yyyy-MM-dd", Format) };
    }

    private static bool TryRate(string value, out decimal price)
    {
        return decimal.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands,
            Format, out price) && price > 0;
    }

    private static decimal ReadRate(string value)
    {
        decimal price;
        if (!TryRate(value, out price))
            throw new InvalidDataException("환율 값을 읽을 수 없습니다.");
        return price;
    }

    public sealed class NaverResponse { public NaverQuote exchangeInfo { get; set; } }
    public sealed class NaverQuote
    {
        public string reutersCode { get; set; }
        public string unit { get; set; }
        public string localTradedAt { get; set; }
        public string closePrice { get; set; }
        public string sendValue { get; set; }
        public string receiveValue { get; set; }
        public string cashBuyValue { get; set; }
        public string cashSellValue { get; set; }
        public NaverBank stockExchangeType { get; set; }
    }
    public sealed class NaverBank { public string code { get; set; } }
    public sealed class ScResponse { public List<ScRow> vector { get; set; } }
    public sealed class ScRow { public ScRateRow TYPE_A_RESULT { get; set; } }
    public sealed class ScRateRow
    {
        public string CURRENCY { get; set; }
        public string DATETIME { get; set; }
        public string TMP_RATE { get; set; }
        public string TTSALERATE { get; set; }
        public string TTBUYRATE { get; set; }
        public string CASHSALERATE { get; set; }
        public string CASHBUYRATE { get; set; }
    }
    public sealed class EximRow
    {
        public int result { get; set; }
        public string cur_unit { get; set; }
        public string kftc_deal_bas_r { get; set; }
    }
}
