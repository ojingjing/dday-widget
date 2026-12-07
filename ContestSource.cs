using System.ComponentModel;
using System.Net;
using System.Text.RegularExpressions;

namespace DDayWidget;

// 추천 화면의 카드 한 장: 공모전 하나
public class RecItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title { get; set; } = "";
    public string Field { get; set; } = "";      // 분야
    public string Organizer { get; set; } = "";  // 주최
    public string DayText { get; set; } = "";    // 예: D-25
    public string Status { get; set; } = "";     // 예: 접수중
    public string Url { get; set; } = "";
    public string Reason { get; set; } = "";     // AI가 고른 이유

    // 배너 그림 주소. 목록을 먼저 보여 주고 나중에 채우므로, 바뀌면 화면에 알린다.
    private string? imageUrl;
    public string? ImageUrl
    {
        get { return imageUrl; }
        set
        {
            imageUrl = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ImageUrl)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasImage)));
        }
    }

    public bool HasImage { get { return !string.IsNullOrEmpty(imageUrl); } }
    public bool HasReason { get { return Reason != ""; } }

    // 카드의 둘째 줄. 예: "D-26 접수중"
    public string DayLine
    {
        get { return (DayText + " " + Status).Trim(); }
    }

    // 카드에 마우스를 올리면 보이는 자세한 설명
    public string TipText
    {
        get
        {
            string tip = Title + "\n주최: " + Organizer + "\n분야: " + Field;
            if (Reason != "") tip += "\n\n" + Reason;
            return tip;
        }
    }
}

// 관심 분야 고르기 화면의 단추 하나
public class CategoryItem
{
    public string Name { get; set; } = "";
    public bool IsSelected { get; set; }
}

// 고른 관심 분야를 interests.json에 저장하고 읽는다.
public static class InterestStore
{
    private static string filePath = AppPaths.File("interests.json");

    // 파일이 있으면, 관심 분야를 한 번은 골랐다는 뜻이다.
    public static bool HasFile()
    {
        return System.IO.File.Exists(filePath);
    }

    public static List<string> Load()
    {
        if (!HasFile()) return new List<string>();
        try
        {
            List<string>? loaded = System.Text.Json.JsonSerializer.Deserialize<List<string>>(System.IO.File.ReadAllText(filePath));
            return loaded ?? new List<string>();
        }
        catch (System.Text.Json.JsonException)
        {
            return new List<string>();
        }
    }

    public static void Save(List<string> selected)
    {
        var options = new System.Text.Json.JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        System.IO.File.WriteAllText(filePath, System.Text.Json.JsonSerializer.Serialize(selected, options));
    }
}

// 공모전 목록을 가져오는 곳. 지금은 위비티(wevity.com)의 공모전 목록 한 곳만 읽는다.
// 다른 사이트로 바꾸려면 이 파일만 고치면 된다.
public static class ContestSource
{
    private const string Site = "https://www.wevity.com/";
    private const string ListUrl = Site + "?c=find&s=1&gub=1";
    private const int Pages = 3;

    // 위비티가 쓰는 분야 이름들. 목록의 "분야" 글자와 똑같아서, 고른 분야로 바로 거를 수 있다.
    public static string[] Categories =
    {
        "기획/아이디어", "광고/마케팅", "논문/리포트", "영상/UCC/사진", "디자인/캐릭터/웹툰",
        "웹/모바일/IT", "게임/소프트웨어", "과학/공학", "문학/글/시나리오", "건축/건설/인테리어",
        "네이밍/슬로건", "예체능/미술/음악", "대외활동/서포터즈", "봉사활동", "취업/창업", "해외", "기타",
    };

    // 목록 페이지에서 공모전들을 뽑는다. 이미 마감된 것은 뺀다.
    public static async Task<List<RecItem>> LoadList()
    {
        List<RecItem> items = new List<RecItem>();

        // 한 쪽에 15개씩 있어서, 앞의 3쪽(45개)만 읽는다. 쪽들을 동시에 받아 와서 기다리는 시간을 줄인다.
        List<Task<string>> downloads = new List<Task<string>>();
        for (int page = 1; page <= Pages; page++)
        {
            downloads.Add(GeminiService.DownloadHtml(ListUrl + "&gp=" + page));
        }
        string[] pages = await Task.WhenAll(downloads);
        foreach (string html in pages)
        {
            AddOpenItems(items, html);
        }

        if (items.Count == 0)
        {
            throw new InvalidOperationException("공모전 목록을 읽지 못했습니다. 사이트 모양이 바뀌었을 수 있습니다.");
        }
        return items;
    }

    // 키워드로 검색한다. 공모전 이름과 주최사 이름 양쪽에서 찾고, 접수가 끝나지 않은 것만 돌려준다.
    public static async Task<List<RecItem>> Search(string keyword)
    {
        List<RecItem> items = new List<RecItem>();
        string word = Uri.EscapeDataString(keyword.Trim());

        foreach (string where in new[] { "name", "agent" })
        {
            string html = await GeminiService.DownloadHtml(ListUrl + "&sp=" + where + "&sw=" + word);
            AddOpenItems(items, html);
        }
        return items;
    }

    // 목록 HTML에서 공모전들을 뽑아 items에 더한다. 마감된 것과 이미 들어 있는 것은 뺀다.
    private static void AddOpenItems(List<RecItem> items, string html)
    {
        // 목록의 한 줄(<li>)에서 번호, 제목, 분야, 주최, D-day, 상태를 차례로 찾는 패턴
        MatchCollection matches = Regex.Matches(html,
            @"<a href=""\?c=find[^""]*?ix=(\d+)"">((?:(?!</a>).)*)</a>\s*" +
            @"<div class=""sub-tit"">(.*?)</div>\s*</div>\s*" +
            @"<div class=""organ"">(.*?)</div>\s*" +
            @"<div class=""day"">(.*?)<span class=""dday[^""]*"">(.*?)</span>",
            RegexOptions.Singleline);

        foreach (Match m in matches)
        {
            RecItem item = new RecItem
            {
                // 쪽 번호는 날마다 바뀌므로, 공모전 번호(ix)만으로 주소를 만든다.
                Url = ListUrl + "&gbn=view&ix=" + m.Groups[1].Value,
                Title = Clean(Regex.Replace(m.Groups[2].Value, @"<span.*?</span>", " ", RegexOptions.Singleline)),
                Field = Clean(m.Groups[3].Value).Replace("분야 :", "").Trim(),
                Organizer = Clean(m.Groups[4].Value),
                DayText = Clean(m.Groups[5].Value),
                Status = Clean(m.Groups[6].Value),
            };

            if (item.Title == "" || item.Status == "마감") continue;
            if (items.Any(other => other.Url == item.Url)) continue;
            items.Add(item);
        }
    }

    // 공모전 상세 페이지에서 대표 그림(포스터) 주소를 찾는다. 없으면 null.
    public static async Task<string?> FindImage(string url)
    {
        try
        {
            string html = await GeminiService.DownloadHtml(url);
            Match m = Regex.Match(html, @"<meta[^>]+property=""og:image""[^>]+content=""([^""]+)""", RegexOptions.IgnoreCase);
            if (!m.Success) return null;

            string image = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            return image.StartsWith("https://") ? image : null;
        }
        catch (Exception)
        {
            // 그림을 못 가져와도 카드는 글자만으로 보여 주면 된다.
            return null;
        }
    }

    // 태그를 지우고, 특수 문자 표기를 풀고, 공백을 한 칸으로 줄인다.
    private static string Clean(string html)
    {
        string text = Regex.Replace(html, @"<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        return Regex.Replace(text, @"\s+", " ").Trim();
    }
}
