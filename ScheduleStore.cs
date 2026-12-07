using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DDayWidget;

public static class ScheduleStore
{
    private static string filePath = AppPaths.File("dday.json");

    private static JsonSerializerOptions options = new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // 저장 파일이 이미 있는지 알려 준다.
    public static bool HasFile()
    {
        return File.Exists(filePath);
    }

    public static List<Schedule> Load()
    {
        if (!File.Exists(filePath)) return new List<Schedule>();
        string json = File.ReadAllText(filePath);
        List<Schedule>? list = JsonSerializer.Deserialize<List<Schedule>>(json, options);
        return list ?? new List<Schedule>();
    }

    public static void Save(List<Schedule> schedules)
    {
        string json = JsonSerializer.Serialize(schedules, options);
        File.WriteAllText(filePath, json);
    }
}