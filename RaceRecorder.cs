using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MuxueRaceRecorder;

internal sealed class RaceRecorder
{
    private readonly RaceExtractor extractor = new();
    private readonly string directory = Path.GetFullPath(Path.Combine("races", "MuxueRaceRecorder"));
    private volatile RecordSettings settings = new();

    internal RecordSettings Settings
    {
        get => settings;
        set => settings = value;
    }

    internal ValueTask OnRoomRaceRequest(ReadOnlyMemory<byte> payload, Guid requestId)
    {
        extractor.RoomRaceRequested(payload, requestId);
        return ValueTask.CompletedTask;
    }

    internal async ValueTask OnResponseAsync(string endpoint, ReadOnlyMemory<byte> payload, string? viewerId, Guid requestId)
    {
        if (!settings.Saves(endpoint))
            return;
        var now = DateTimeOffset.UtcNow;
        var records = extractor.Extract(endpoint, payload, viewerId, requestId, now);
        if (records.Count == 0)
            return;

        // 先验证整批竞技场回放，避免已知的坏轮次导致一组文件只保存一半。
        foreach (var record in records)
        {
            var (version, count) = ReadHeader(record["race_scenario"]!.GetValue<string>());
            int rosterSize = record["horses"]!.AsArray().Count;
            if (rosterSize != 0 && rosterSize != count)
                throw new InvalidDataException("参赛马表与回放中的参赛数量不一致。");
            record["schema_version"] = 1;
            record["source"] = endpoint;
            record["captured_at"] = now;
            record["scenario_version"] = version;
            record["horse_count"] = count;
        }

        // 按本机日期分文件夹。文件名只用本机时间、比赛类型和场地，不使用账号、房间号或宿主请求 ID。
        string stamp = now.ToLocalTime().ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
        string folder = Path.Combine(directory, stamp[..10]);
        Directory.CreateDirectory(folder);
        string batch = $"{stamp} {ModeName(endpoint)}";
        for (int index = 0; index < records.Count; index++)
        {
            var record = records[index];
            // 团队育成可在同一轮给出多场，数组序号与 round 分开处理。
            string suffix = endpoint == "single_mode_team/team_race_start" ? $" {index + 1:00}"
                : record["round"] is { } round ? $" R{round.GetValue<int>():00}" : "";
            if (CourseNames.Find(record["course"] as JsonObject) is { } course)
                suffix += " " + course;
            await SaveAsync(FreePath(folder, batch + suffix), record).ConfigureAwait(false);
        }
    }

    private static string ModeName(string endpoint) => endpoint switch
    {
        "room_match/get_saved_race_result" => "room_match_saved",
        "champions/final_race_start" => "champions_final",
        "practice_race/race_replay" => "practice_race_replay",
        "heroes/stage1_start_set" => "heroes_stage1",
        "heroes/final_get_race_replay" => "heroes_final_replay",
        "heroes/get_past_race_replay" => "heroes_past_replay",
        _ => endpoint[..endpoint.IndexOf('/')]
    };

    // 同一秒内的同类比赛加序号，不覆盖已有记录。
    private static string FreePath(string folder, string name)
    {
        string path = Path.Combine(folder, name + ".json");
        for (int copy = 2; File.Exists(path); copy++)
            path = Path.Combine(folder, $"{name} ({copy}).json");
        return path;
    }

    private static async ValueTask SaveAsync(string path, JsonObject record)
    {
        string temp = path + ".tmp";
        var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            16 * 1024, FileOptions.Asynchronous);
        try
        {
            await using (file)
            {
                // 独立 JSON 文件中不转义 base64 的 + 号，减少每场的写入量。
                await using var writer = new Utf8JsonWriter(file,
                    new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
                record.WriteTo(writer);
                await writer.FlushAsync().ConfigureAwait(false);
            }
            File.Move(temp, path);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    // 只检查回放封装和各版本共有的头部。帧、事件、技能和结算都留给网站解释。
    private static (int Version, int HorseCount) ReadHeader(string scenario)
    {
        const int MaxBytes = 16 * 1024 * 1024;
        try
        {
            if (scenario.Length > MaxBytes)
                throw new InvalidDataException();
            byte[] compressed = Convert.FromBase64String(scenario);
            if (compressed.Length < 18)
                throw new InvalidDataException();
            using var input = new MemoryStream(compressed, writable: false);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            Span<byte> buffer = stackalloc byte[8192];
            gzip.ReadExactly(buffer[..4]);
            int headerSize = BinaryPrimitives.ReadInt32LittleEndian(buffer);
            if (headerSize < 4 || headerSize > buffer.Length - 8)
                throw new InvalidDataException();
            gzip.ReadExactly(buffer[..(headerSize + 8)]);
            int version = BinaryPrimitives.ReadInt32LittleEndian(buffer);
            int horses = BinaryPrimitives.ReadInt32LittleEndian(buffer[(headerSize + 4)..]);
            if (version <= 0 || horses is < 1 or > 255)
                throw new InvalidDataException();

            // 读到 gzip 尾端，拒绝仅保留了头部的截断包，并限制解压体积。
            int total = headerSize + 12;
            int read;
            while ((read = gzip.Read(buffer)) > 0)
                if ((total += read) > MaxBytes)
                    throw new InvalidDataException();
            if (total <= headerSize + 12 || total != BinaryPrimitives.ReadUInt32LittleEndian(compressed.AsSpan(^4)))
                throw new InvalidDataException();
            return (version, horses);
        }
        catch (Exception e) when (e is FormatException or IOException or InvalidDataException)
        {
            throw new InvalidDataException("比赛回放损坏、截断或超出大小限制，未保存。");
        }
    }
}
