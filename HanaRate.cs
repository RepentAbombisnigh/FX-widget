using System; using System.Globalization; using System.IO; using System.Net; using System.Text; using System.Text.RegularExpressions;
internal static class HanaRate
{
    public const string Page = "https://www.kebhana.com/cont/mall/mall15/mall1501/index.jsp";
    private const string Endpoint = "https://www.kebhana.com/cms/rate/wpfxd651_01i_01.do";
    internal static readonly CultureInfo Format = CultureInfo.InvariantCulture;

    public static Quote Get(string previousDate)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var today = Kst.Now().Date;
        for (var daysBack = 0; daysBack <= 7; daysBack++)
        {
            var date = today.AddDays(-daysBack);
            if (daysBack > 0 && date.ToString("yyyy-MM-dd", Format) == previousDate)
                return null;

            var quote = Parse(Download(date), date);
            if (quote != null)
                return quote;
        }
        throw new InvalidDataException("최근 7일 동안의 고시 환율을 찾지 못했습니다.");
    }

    private static string Download(DateTime date)
    {
        var body = Encoding.ASCII.GetBytes(
            "ajax=true&curCd=&tmpInqStrDt=" + date.ToString("yyyy-MM-dd", Format) +
            "&pbldDvCd=3&pbldSqn=&inqStrDt=" + date.ToString("yyyyMMdd", Format) +
            "&inqKindCd=1&hid_key_data=&hid_enc_data=&requestTarget=searchContentDiv");
        var request = (HttpWebRequest)WebRequest.Create(Endpoint);
        request.Method = "POST";
        request.ContentType = "application/x-www-form-urlencoded; charset=UTF-8";
        request.ContentLength = body.Length;
        request.Timeout = 8000;
        request.ReadWriteTimeout = 8000;
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        request.Referer = Page;
        request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        request.Accept = "text/html, */*";
        request.Headers["Origin"] = "https://www.kebhana.com";
        request.Headers["X-Requested-With"] = "XMLHttpRequest";
        using (var output = request.GetRequestStream())
            output.Write(body, 0, body.Length);
        using (var response = (HttpWebResponse)request.GetResponse())
        using (var input = response.GetResponseStream())
        using (var buffer = new MemoryStream())
        {
            input.CopyTo(buffer);
            var html = Encoding.UTF8.GetString(buffer.ToArray());
            if (html.IndexOf('\uFFFD') >= 0)
                html = Encoding.GetEncoding(949).GetString(buffer.ToArray());
            return html;
        }
    }

    private static string Plain(string html)
    {
        return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", " ")), @"\s+", " ").Trim();
    }

    internal static Quote Parse(string html, DateTime requestedDate, string columnName = "매매기준율", string rowPattern = @"\bUSD\b", string timestampMode = null, int labelColumn = 0)
    {
        html = Regex.Replace(html, @"(?is)<script\b[^>]*>.*?</script>|<!--.*?-->", " ");
        if (timestampMode == "우리" && !Regex.IsMatch(Plain(html), @"1\s*USD\b"))
            throw new InvalidDataException("우리은행 환율표에서 USD 표시를 찾지 못했습니다.");
        foreach (Match table in Regex.Matches(html, @"(?is)<table\b[^>]*>.*?</table>"))
        {
            int column = 0;
            int baseColumn = -1;
            foreach (Match header in Regex.Matches(table.Value, @"(?is)<th\b([^>]*)>(.*?)</th>"))
            {
                if (Plain(header.Groups[2].Value).Replace(" ", "") == columnName)
                {
                    baseColumn = column;
                    break;
                }
                var span = Regex.Match(header.Groups[1].Value, @"(?i)\bcolspan\s*=\s*[""']?(\d+)");
                column += span.Success ? int.Parse(span.Groups[1].Value, Format) : 1;
            }
            if (baseColumn < 1)
                continue;

            foreach (Match row in Regex.Matches(table.Value, @"(?is)<tr\b[^>]*>(.*?)</tr>"))
            {
                var cells = Regex.Matches(row.Groups[1].Value, @"(?is)<t[dh]\b[^>]*>(.*?)</t[dh]>");
                if (cells.Count <= Math.Max(baseColumn, labelColumn) || !Regex.IsMatch(Plain(cells[labelColumn].Groups[1].Value), rowPattern))
                    continue;

                decimal rate;
                var value = Plain(cells[baseColumn].Groups[1].Value);
                if (!Regex.IsMatch(value, @"^\d[\d,]*(\.\d{1,4})?$") ||
                    !decimal.TryParse(value, NumberStyles.Number, Format, out rate) || rate <= 0)
                    throw new InvalidDataException("USD 매매기준율 숫자를 읽을 수 없습니다.");

                var heading = Plain(html.Substring(0, table.Index));
                return new Quote { Rate = rate, Published = Publication(heading, requestedDate, timestampMode) };
            }
        }
        if (Regex.IsMatch(Plain(html), @"(?:조회\s*(?:된|하신|결과)?\s*(?:자료|내역|데이터|결과|정보|건)(?:이|가)?|고시\s*(?:환율|내역)(?:이|가)?)\s*(?:없|존재하지)"))
            return null;
        throw new InvalidDataException("응답에 USD 매매기준율 표가 없습니다.");
    }

    private static string Publication(string heading, DateTime date, string timestampMode)
    {
        const string koreanDate = @"(?<year>20\d{2})\s*년\s*(?<month>\d{1,2})\s*월\s*(?<day>\d{1,2})\s*일";
        var notice = Regex.Match(heading, @"고시\s*일시\s*[:：]?\s*" + koreanDate +
            @"\s*(?<hour>\d{1,2})\s*시\s*(?<minute>\d{1,2})\s*분");
        if (notice.Success)
            return string.Format(Format, "{0:0000}-{1:00}-{2:00} {3:00}:{4:00}",
                Number(notice, "year"), Number(notice, "month"), Number(notice, "day"),
                Number(notice, "hour"), Number(notice, "minute"));

        const string datePart = @"(?<year>20\d{2})\s*[./-]\s*(?<month>\d{1,2})\s*[./-]\s*(?<day>\d{1,2})";
        var kbNotice = Regex.Match(heading, @"조회기준고시회차\s*:\s*" + datePart +
            @"\s*\d+회차\s*적용시각\s*:\s*(?<hour>\d{1,2}):(?<minute>\d{2})");
        if (kbNotice.Success)
            return string.Format(Format, "{0:0000}-{1:00}-{2:00} {3:00}:{4:00}",
                Number(kbNotice, "year"), Number(kbNotice, "month"), Number(kbNotice, "day"),
                Number(kbNotice, "hour"), Number(kbNotice, "minute"));
        var timestamp = Regex.Match(heading, (timestampMode == "씨티" ? @"조회시간\s*:\s*" : "") + datePart + @"\s*\.?\s*(?<hour>\d{1,2}):(?<minute>\d{2})");
        if (timestamp.Success)
            return string.Format(Format, (timestampMode == "씨티" || timestampMode == "우리" ? "조회 " : "") + "{0:0000}-{1:00}-{2:00} {3:00}:{4:00}",
                Number(timestamp, "year"), Number(timestamp, "month"), Number(timestamp, "day"),
                Number(timestamp, "hour"), Number(timestamp, "minute"));

        var publishedDate = Regex.Match(heading, @"고시\s*(?:기준\s*일|일자|일)\s*[:：]?\s*" + datePart);
        if (publishedDate.Success)
            return string.Format(Format, "{0:0000}-{1:00}-{2:00}",
                Number(publishedDate, "year"), Number(publishedDate, "month"), Number(publishedDate, "day"));
        return "조회 " + date.ToString("yyyy-MM-dd", Format);
    }

    private static int Number(Match match, string name)
    {
        return int.Parse(match.Groups[name].Value, Format);
    }
}

