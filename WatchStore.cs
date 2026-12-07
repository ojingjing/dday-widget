using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DDayWidget;

// 지켜보기 항목 하나: 사이트 주소이거나 키워드
public class WatchItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private void Notify(string name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public string Kind { get; set; } = "url";      // "url"(사이트 주소) 또는 "keyword"(키워드)
    public string Target { get; set; } = "";       // 주소 또는 키워드
    public string Label { get; set; } = "";        // 화면에 보일 이름

    // 주소: 지난번에 본 페이지 글자의 지문. 달라지면 페이지가 바뀐 것이다.
    public string LastHash { get; set; } = "";
    // 키워드: 이미 알려 준 공고의 주소들. 같은 공고를 두 번 알리지 않기 위해 기억한다.
    public List<string> SeenUrls { get; set; } = new List<string>();

    private DateTime? lastChecked;
    public DateTime? LastChecked
    {
        get { return lastChecked; }
        set { lastChecked = value; Notify(nameof(LastChecked)); Notify(nameof(StatusText)); }
    }

    // 새 소식이 있는지, 그 내용과 열어 볼 주소
    private bool hasNews;
    public bool HasNews
    {
        get { return hasNews; }
        set { hasNews = value; Notify(nameof(HasNews)); }
    }

    private string newsText = "";
    public string NewsText
    {
        get { return newsText; }
        set { newsText = value; Notify(nameof(NewsText)); }
    }

    public string NewsUrl { get; set; } = "";

    // 마지막 확인이 실패했을 때의 이유 (저장하지 않는다)
    private string errorText = "";
    [JsonIgnore]
    public string ErrorText
    {
        get { return errorText; }
        set { errorText = value; Notify(nameof(ErrorText)); Notify(nameof(StatusText)); }
    }

    [JsonIgnore]
    public string KindText
    {
        get { return Kind == "url" ? "사이트" : "키워드"; }
    }

    // 카드의 둘째 줄. 예: "사이트 · 12.04 09:10 확인"
    [JsonIgnore]
    public string StatusText
    {
        get
        {
            if (errorText != "") return KindText + " · 확인 실패: " + errorText;
            if (lastChecked == null) return KindText + " · 아직 확인 전";
            return KindText + " · " + lastChecked.Value.ToString("MM.dd HH:mm") + " 확인";
        }
    }
}

// 지켜보기 목록을 watch.json에 저장하고 읽는다.
public static class WatchStore
{
    private static string filePath = AppPaths.File("watch.json");

    private static JsonSerializerOptions options = new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static List<WatchItem> Load()
    {
        if (!File.Exists(filePath)) return new List<WatchItem>();
        try
        {
            List<WatchItem>? loaded = JsonSerializer.Deserialize<List<WatchItem>>(File.ReadAllText(filePath), options);
            return loaded ?? new List<WatchItem>();
        }
        catch (JsonException)
        {
            return new List<WatchItem>();
        }
    }

    public static void Save(IEnumerable<WatchItem> items)
    {
        File.WriteAllText(filePath, JsonSerializer.Serialize(items.ToList(), options));
    }
}

// 지켜보기 항목을 실제로 확인하는 곳
public static class WatchService
{
    // 항목 하나를 확인한다. 새 소식이 생겼으면 true를 돌려준다.
    public static async Task<bool> Check(WatchItem item)
    {
        bool found = item.Kind == "url" ? await CheckPage(item) : await CheckKeyword(item);
        item.ErrorText = "";
        item.LastChecked = DateTime.Now;
        return found;
    }

    // 사이트 주소: 페이지 글자가 지난번과 달라졌는지 보고, 달라졌으면 AI에게 모집 공고인지 묻는다.
    private static async Task<bool> CheckPage(WatchItem item)
    {
        string text = await GeminiService.ReadPageText(item.Target);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        // 처음 확인할 때는 지금 모습을 기준으로 기억만 해 둔다.
        if (item.LastHash == "")
        {
            item.LastHash = hash;
            return false;
        }
        if (item.LastHash == hash) return false;

        item.LastHash = hash;

        string news;
        try
        {
            // 방문자 수나 날짜처럼 사소한 것만 바뀐 경우를 거르기 위해 AI에게 묻는다.
            NoticeAnswer answer = await GeminiService.JudgeNotice(text);
            if (!answer.IsOpen) return false;
            news = answer.Summary == "" ? "새 모집 공고가 올라온 것 같습니다." : answer.Summary;
        }
        catch (InvalidOperationException)
        {
            // AI를 못 쓰면(키 없음, 한도 초과) 바뀌었다는 사실만 알린다.
            news = "페이지 내용이 바뀌었습니다. 새 공고가 있는지 확인해 보세요.";
        }

        item.NewsText = news;
        item.NewsUrl = item.Target;
        item.HasNews = true;
        return true;
    }

    // 키워드: 공모전 사이트에서 검색해, 접수 중인데 아직 알려 준 적 없는 공고를 찾는다.
    private static async Task<bool> CheckKeyword(WatchItem item)
    {
        List<RecItem> hits = await ContestSource.Search(item.Target);
        List<RecItem> fresh = hits.Where(hit => !item.SeenUrls.Contains(hit.Url)).ToList();
        if (fresh.Count == 0) return false;

        foreach (RecItem hit in fresh) item.SeenUrls.Add(hit.Url);

        string news = fresh[0].Title + " (" + fresh[0].DayLine + ")";
        if (fresh.Count > 1) news += " 외 " + (fresh.Count - 1) + "건";

        item.NewsText = "새 공고: " + news;
        item.NewsUrl = fresh[0].Url;
        item.HasNews = true;
        return true;
    }
}
