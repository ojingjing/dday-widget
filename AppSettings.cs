using System.IO;
using System.Text.Json;

namespace DDayWidget;

// 설정 탭에서 바꾸는 값들. %APPDATA%\DDayWidget\settings.json에 저장된다.
public class AppSettings
{
    // 어항(물고기)을 보여 줄지 여부. 끄면 물고기를 그리지 않아 CPU도 아끼고, AI에게 물고기를 부탁하지도 않는다.
    public bool ShowFish { get; set; } = true;

    private static string filePath = AppPaths.File("settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(filePath))
            {
                AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(filePath));
                if (loaded != null) return loaded;
            }
        }
        catch (Exception)
        {
            // 파일이 깨졌으면 기본값으로 시작한다.
        }
        return new AppSettings();
    }

    public void Save()
    {
        File.WriteAllText(filePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
