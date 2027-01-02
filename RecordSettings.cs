using System.Text.Encodings.Web;
using System.Text.Json;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MuxueRaceRecorder;

/// <summary>每种比赛是否保存。配置文件里缺少的项用这里的默认值。</summary>
internal sealed record RecordSettings
{
    public bool Career { get; init; }
    public bool TeamStadium { get; init; } = true;
    public bool DailyRace { get; init; } = true;
    public bool LegendRace { get; init; } = true;
    public bool PracticeRace { get; init; } = true;
    public bool RoomMatch { get; init; } = true;
    public bool Champions { get; init; } = true;
    public bool Heroes { get; init; } = true;

    private static readonly string FilePath =
        Path.GetFullPath(Path.Combine("PluginData", "MuxueRaceRecorder", "settings.json"));

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    internal bool Saves(string endpoint) => endpoint[..endpoint.IndexOf('/')] switch
    {
        "team_stadium" => TeamStadium,
        "daily_race" => DailyRace,
        "legend_race" or "daily_legend_race" => LegendRace,
        "practice_race" => PracticeRace,
        "room_match" => RoomMatch,
        "champions" => Champions,
        "heroes" => Heroes,
        _ => Career
    };

    internal static RecordSettings Load()
    {
        if (!File.Exists(FilePath))
            return new();
        try
        {
            return JsonSerializer.Deserialize<RecordSettings>(File.ReadAllText(FilePath), Json) ?? new();
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"比赛记录的设置文件无效，改正或删除后重启：{FilePath}", e);
        }
    }

    internal void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }

    /// <summary>在界面线程上打开勾选窗口。取消时返回 null。</summary>
    internal RecordSettings? Prompt(IApplication application, CancellationToken cancellationToken)
    {
        (string Text, bool Value)[] rows =
        [
            ("育成", Career), ("竞技场", TeamStadium), ("每日赛", DailyRace), ("传奇赛", LegendRace),
            ("练习赛", PracticeRace), ("房间赛", RoomMatch), ("冠军赛", Champions), ("LoH", Heroes)
        ];
        using var dialog = new Dialog { Title = "保存哪些比赛", Width = 40, Height = rows.Length + 7 };
        var boxes = rows.Select((row, index) => new CheckBox
        {
            X = 2,
            Y = index + 1,
            Text = row.Text,
            Value = row.Value ? CheckState.Checked : CheckState.UnChecked
        }).ToArray();
        dialog.Add(boxes);

        bool accepted = false;
        var cancel = new Button { Text = "取消" };
        cancel.Accepting += (_, e) =>
        {
            application.RequestStop(dialog);
            e.Handled = true;
        };
        var save = new Button { Text = "保存", IsDefault = true };
        save.Accepting += (_, e) =>
        {
            accepted = true;
            application.RequestStop(dialog);
            e.Handled = true;
        };
        dialog.AddButton(cancel);
        dialog.AddButton(save);
        boxes[0].SetFocus();

        using (cancellationToken.Register(() => application.Invoke(() => application.RequestStop(dialog))))
            application.Run(dialog);
        cancellationToken.ThrowIfCancellationRequested();
        if (!accepted)
            return null;
        bool On(int index) => boxes[index].Value == CheckState.Checked;
        return new()
        {
            Career = On(0), TeamStadium = On(1), DailyRace = On(2), LegendRace = On(3),
            PracticeRace = On(4), RoomMatch = On(5), Champions = On(6), Heroes = On(7)
        };
    }
}
