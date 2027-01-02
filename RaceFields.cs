using System.Text.Json.Nodes;
using MessagePack;

namespace MuxueRaceRecorder;

/// <summary>保留单次回调内的 MessagePack 切片，只将白名单里的数字和比赛回放转成托管值。</summary>
internal sealed class RaceFields
{
    private static readonly string[] CourseKeys =
    [
        "program_id", "race_instance_id", "season", "weather", "sub_weather",
        "ground_condition", "start_time_type", "distance_type"
    ];

    private static readonly string[] HorseKeys =
    [
        "frame_order", "chara_id", "card_id", "mob_id", "rarity", "talent_level",
        "speed", "stamina", "pow", "guts", "wiz", "motivation", "running_style",
        "popularity", "npc_type", "race_dress_id", "chara_color_type",
        "team_id", "team_member_id", "team_rank", "single_mode_win_count", "fan_count",
        "proper_distance_short", "proper_distance_mile", "proper_distance_middle", "proper_distance_long",
        "proper_running_style_nige", "proper_running_style_senko", "proper_running_style_sashi",
        "proper_running_style_oikomi", "proper_ground_turf", "proper_ground_dirt"
    ];

    private readonly Dictionary<string, ReadOnlyMemory<byte>> fields = new(StringComparer.Ordinal);

    private RaceFields(ref MessagePackReader reader)
    {
        int count = reader.ReadMapHeader();
        if (count > 1024)
            throw new InvalidDataException("比赛数据字段过多。");
        for (int i = 0; i < count; i++)
        {
            // 台服会在部分对象最前面多发一个 nil 键，值为 1。非字符串键不是字段，连同值跳过。
            if (reader.NextMessagePackType != MessagePackType.String)
            {
                reader.Skip();
                reader.Skip();
                continue;
            }
            string? key = reader.ReadString();
            // 输入总是连续的 ReadOnlyMemory，ReadRaw 取得的也是单段切片。
            if (key is null || key.Length > 256 || !fields.TryAdd(key, reader.ReadRaw().First))
                throw new InvalidDataException("比赛数据包含无效或重复字段。");
        }
    }

    internal static RaceFields? ReadData(ReadOnlyMemory<byte> payload, ref ulong? viewer)
    {
        if (payload.Length > 32 * 1024 * 1024)
            throw new InvalidDataException("比赛响应超出大小限制。");
        var reader = new MessagePackReader(payload);
        var response = new RaceFields(ref reader);
        // 部分台服通知会把整个缓冲区发来。只容许第一个完整对象后方的零填充。
        if (payload.Span[(int)reader.Consumed..].IndexOfAnyExcept((byte)0) >= 0)
            throw new InvalidDataException("比赛响应包含异常尾随数据。");
        // 原始报文的 response_code 在顶层，部分 SDK 生成的 DTO 仅保留 data_headers。
        if (response.fields.ContainsKey("response_code") && response.Number("response_code") != 1)
            return null;
        var headers = response.Map("data_headers");
        // 部分转发器不带查看者编号。只在本次回调和待开赛缓存里使用响应中的编号。
        viewer ??= headers?.ViewerId();
        if (response.fields.ContainsKey("data_headers") && headers?.Number("result_code") != 1)
            return null;
        return response.Map("data");
    }

    internal static RaceFields ReadRequest(ReadOnlyMemory<byte> payload)
    {
        var reader = new MessagePackReader(payload);
        return new RaceFields(ref reader);
    }

    private bool Present(string key, out ReadOnlyMemory<byte> raw) =>
        fields.TryGetValue(key, out raw) && raw.Span[0] != MessagePackCode.Nil;

    private ulong? ViewerId()
    {
        if (!Present("viewer_id", out var raw))
            return null;
        var reader = new MessagePackReader(raw);
        if (reader.NextMessagePackType != MessagePackType.Integer)
            return null;
        long id = reader.ReadInt64();
        return id > 0 ? (ulong)id : null;
    }

    internal RaceFields? Map(string key)
    {
        if (!Present(key, out var raw))
            return null;
        var reader = new MessagePackReader(raw);
        return new RaceFields(ref reader);
    }

    internal RaceFields[] Maps(string key, int limit)
    {
        if (!Present(key, out var raw))
            return [];
        var reader = new MessagePackReader(raw);
        int count = reader.ReadArrayHeader();
        if (count > limit)
            throw new InvalidDataException("比赛数据数组超出上限。");
        var items = new RaceFields[count];
        for (int i = 0; i < count; i++)
            items[i] = new RaceFields(ref reader);
        return items;
    }

    internal int? Number(string key) =>
        Present(key, out var raw) ? new MessagePackReader(raw).ReadInt32() : null;

    internal string? Scenario =>
        Present("race_scenario", out var raw) ? new MessagePackReader(raw).ReadString() : null;

    // 按 64 位读取。超出 long 的值不写，不能让整场保存失败。
    internal long? Integer(string key)
    {
        if (!Present(key, out var raw))
            return null;
        var reader = new MessagePackReader(raw);
        if (reader.NextMessagePackType != MessagePackType.Integer)
            return null;
        try
        {
            return reader.ReadInt64();
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    // 依次在回放层、场况层、马表层取 random_seed，都没有则返回 null。
    internal static long? Seed(params RaceFields?[] layers)
    {
        foreach (var layer in layers)
            if (layer?.Integer("random_seed") is { } seed)
                return seed;
        return null;
    }

    // 只保留整数数组，原样写出。非整数元素写 null 以保持位置；超过上限与 Maps 一样拒绝。
    internal JsonArray? Integers(string key, int limit)
    {
        if (!Present(key, out var raw))
            return null;
        var reader = new MessagePackReader(raw);
        int count = reader.ReadArrayHeader();
        if (count > limit)
            throw new InvalidDataException("比赛数据数组超出上限。");
        var values = new JsonArray();
        for (int i = 0; i < count; i++)
        {
            if (reader.NextMessagePackType == MessagePackType.Integer)
                values.Add(JsonValue.Create(reader.ReadInt64()));
            else
            {
                reader.Skip();
                values.Add((JsonNode?)null);
            }
        }
        return values;
    }

    // 只保留对象中的整数字段，用于 scenario_data_array 这类纯数字的小对象。
    internal JsonObject Numbers()
    {
        var result = new JsonObject();
        foreach (var (key, raw) in fields)
        {
            var reader = new MessagePackReader(raw);
            if (reader.NextMessagePackType == MessagePackType.Integer)
                result[key] = reader.ReadInt64();
        }
        return result;
    }

    private JsonObject Project(string[] keys)
    {
        var result = new JsonObject();
        foreach (var key in keys)
            if (Number(key) is int value)
                result[key] = value;
        return result;
    }

    internal JsonObject Course() => Project(CourseKeys);

    internal JsonArray Horses(string key, ulong? viewer) => Horses(Maps(key, 255), viewer);

    internal static JsonArray Horses(RaceFields[] horses, ulong? viewer)
    {
        var sorted = new JsonObject[horses.Length];
        foreach (var horse in horses)
        {
            var item = horse.Project(HorseKeys);
            int order = item["frame_order"]?.GetValue<int>() ?? 0;
            if (order < 1 || order > horses.Length || sorted[order - 1] != null)
                throw new InvalidDataException("参赛马匹的枠番缺失、重复或越界。");
            if (viewer.HasValue && horse.ViewerId() == viewer)
                item["is_player"] = true;

            if (horse.Present("skill_array", out _))
            {
                var skills = new JsonArray();
                foreach (var skill in horse.Maps("skill_array", 2048))
                {
                    if (skill.Number("skill_id") is not int skillId)
                        throw new InvalidDataException("参赛技能缺少编号。");
                    var row = new JsonObject { ["skill_id"] = skillId };
                    if (skill.Number("level") is int level)
                        row["level"] = level;
                    skills.Add(row);
                }
                item["skill_array"] = skills;
            }
            if (horse.Integers("popularity_mark_rank_array", 16) is { } marks)
                item["popularity_mark_rank_array"] = marks;
            if (horse.Integers("item_id_array", 64) is { } items)
                item["item_id_array"] = items;
            if (horse.Present("scenario_data_array", out _))
            {
                var scenarios = new JsonArray();
                foreach (var scenario in horse.Maps("scenario_data_array", 16))
                    scenarios.Add(scenario.Numbers());
                item["scenario_data_array"] = scenarios;
            }
            sorted[order - 1] = item;
        }
        return new JsonArray(sorted);
    }
}
