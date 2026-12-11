using System.ComponentModel;
using System.Text.Json.Serialization;

namespace DDayWidget;

public class DateItem
{
    public string Name { get; set; } = "";
    public DateTime Date { get; set; }

    // 상세 화면에 보여 줄 날짜 글자. 예: "2026.12.15"
    [JsonIgnore]
    public string DateText
    {
        get { return Date.ToString("yyyy.MM.dd"); }
    }

    // 날짜 하나의 D-day
    [JsonIgnore]
    public string DDayText
    {
        get
        {
            int days = (Date - DateTime.Today).Days;
            if (days == 0) return "D-Day";
            if (days > 0) return "D-" + days;
            return "D+" + (-days);
        }
    }
}

// 준비물 목록의 한 줄: 내용과, 끝냈는지 여부
public class TodoItem
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

// 일정마다 하나씩 어항에서 헤엄치는 물고기의 생김새. AI가 일정 제목을 보고 종류와 색을 고르고, 일정과 함께 저장된다.
public class FishInfo
{
    public string Name { get; set; } = "";         // AI가 지은 이름. 예: "초겨울 붉은 베타"
    public string Note { get; set; } = "";         // 한 줄 설명

    // 물고기 종류. SpeciesKeys 중 하나. 비어 있으면 AI가 아직 고르지 않은 것이라, 어항이 제목으로 임시 종류를 정한다.
    public string Species { get; set; } = "";
    // 몸의 무늬. PatternKeys 중 하나.
    public string Pattern { get; set; } = "none";

    public string Body { get; set; } = "#7E93AD";  // 몸(등) 색 (#RRGGBB)
    public string Belly { get; set; } = "#D5DCE6"; // 배 색
    public string Fin { get; set; } = "#A9B8C9";   // 지느러미·무늬 색

    // 물고기를 AI에게 부탁해 본 날. 실패한 일정을 매일 다시 조르지 않으려고 적어 둔다.
    public DateTime AiTriedOn { get; set; } = DateTime.MinValue;

    // tetra 네온테트라 / betta 베타 / goldfish 금붕어 / angel 엔젤피시 / guppy 구피 / clown 클라운피시
    public static readonly string[] SpeciesKeys = { "tetra", "betta", "goldfish", "angel", "guppy", "clown" };
    // none 무늬 없음 / stripe 세로 줄무늬 / spots 점 / line 옆줄(네온) / band 넓은 띠
    public static readonly string[] PatternKeys = { "none", "stripe", "spots", "line", "band" };

    private static readonly Random random = new Random();

    // 색 글자가 "#RRGGBB" 모양인지 확인한다. AI가 이상한 값을 주어도 걸러 내기 위함.
    public static bool IsHex(string text)
    {
        if (text.Length != 7 || text[0] != '#') return false;
        for (int i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(text[i])) return false;
        }
        return true;
    }

    // AI를 쓸 수 없을 때 대신 쓰는 무작위 물고기. 채도를 낮춘 차분한 색만 쓴다.
    public static FishInfo CreateRandom()
    {
        string[][] palettes =
        {
            new[] { "#5E7FA6", "#D4DEEA", "#9DB6D3" },   // 은은한 청색
            new[] { "#B6704F", "#EBD5C2", "#D49A76" },   // 테라코타
            new[] { "#7C8F62", "#DDE3CB", "#A9B98C" },   // 올리브
            new[] { "#B67A8C", "#F0D9E0", "#D9A2B3" },   // 더스티 로즈
            new[] { "#4F8F94", "#CFE5E6", "#86BDC1" },   // 청록
            new[] { "#C09A55", "#F1E4C6", "#DDBB78" },   // 호박색
        };
        string[] palette = palettes[random.Next(palettes.Length)];
        return new FishInfo
        {
            Species = SpeciesKeys[random.Next(SpeciesKeys.Length)],
            Pattern = PatternKeys[random.Next(PatternKeys.Length)],
            Body = palette[0],
            Belly = palette[1],
            Fin = palette[2],
        };
    }
}

public class Schedule : INotifyPropertyChanged
{
    // 값이 바뀌었다고 화면에 알려 주는 통로
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title { get; set; } = "";
    public List<DateItem> Dates { get; set; } = new List<DateItem>();

    // 상세 정보. 상세 화면에서 적고, dday.json에 같이 저장된다.
    public string Prize { get; set; } = "";
    public string Place { get; set; } = "";
    public string Url { get; set; } = "";
    public string Memo { get; set; } = "";
    public List<TodoItem> Todos { get; set; } = new List<TodoItem>();

    // 완료 표시. 체크하면 목록에서 제목에 취소선이 그어지고, 파일에 저장된다.
    private bool isDone;
    public bool IsDone
    {
        get { return isDone; }
        set
        {
            isDone = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDone)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DoneMenuText)));
        }
    }

    // 우클릭 메뉴에 보일 글자
    [JsonIgnore]
    public string DoneMenuText
    {
        get { return isDone ? "완료 취소" : "완료 표시"; }
    }

    // 어항의 물고기. 예전에 저장한 일정에는 없으므로(null) 처음 어항을 그릴 때 채워 넣는다.
    public FishInfo? Fish { get; set; }

    public FishInfo EnsureFish()
    {
        if (Fish == null) Fish = FishInfo.CreateRandom();
        return Fish;
    }

    // AI가 뽑은 분야·주제 낱말. 나중에 "내가 좋아할 만한 일정" 추천에 쓴다.
    public List<string> Keywords { get; set; } = new List<string>();

    // 카드가 펼쳐졌는지 여부. 바뀌면 화면에 알린다.
    private bool isExpanded;

    [JsonIgnore]
    public bool IsExpanded
    {
        get { return isExpanded; }
        set
        {
            isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    // 뒤에 겹쳐 보일 카드가 있는지 (날짜 2개 이상 / 3개 이상)
    [JsonIgnore]
    public bool HasStack
    {
        get { return Dates.Count >= 2; }
    }

    [JsonIgnore]
    public bool HasDeepStack
    {
        get { return Dates.Count >= 3; }
    }

    [JsonIgnore]
    public DateItem? Current
    {
        get
        {
            DateItem? result = null;
            foreach (DateItem d in Dates)
            {
                if (d.Date >= DateTime.Today && (result == null || d.Date < result.Date))
                {
                    result = d;
                }
            }
            if (result == null)
            {
                foreach (DateItem d in Dates)
                {
                    if (result == null || d.Date > result.Date)
                    {
                        result = d;
                    }
                }
            }
            return result;
        }
    }

    [JsonIgnore]
    public string CurrentName
    {
        get
        {
            if (Dates.Count < 2) return "";
            return Current == null ? "" : Current.Name;
        }
    }

    [JsonIgnore]
    public string DDayText
    {
        get
        {
            if (Current == null) return "";
            int days = (Current.Date - DateTime.Today).Days;
            if (days == 0) return "D-Day";
            if (days > 0) return "D-" + days;
            return "D+" + (-days);
        }
    }

    // 날짜가 모두 지났는지 여부. 지난 일정은 목록에서 빠지고 보관함에 보인다.
    [JsonIgnore]
    public bool IsPast
    {
        get { return Current != null && Current.Date < DateTime.Today; }
    }

    // 보관함에 보여 줄 마지막 날짜 글자. 예: "시상식 · 2026.11.28"
    [JsonIgnore]
    public string CurrentDateText
    {
        get
        {
            if (Current == null) return "";
            string date = Current.Date.ToString("yyyy.MM.dd");
            if (Current.Name == "" || Current.Name == Title) return date;
            return Current.Name + " · " + date;
        }
    }

    // 정렬 기준 날짜. 날짜가 없거나 모두 지난 일정은 맨 뒤로 보낸다.
    [JsonIgnore]
    public DateTime SortDate
    {
        get
        {
            if (Current == null || Current.Date < DateTime.Today) return DateTime.MaxValue;
            return Current.Date;
        }
    }
}
