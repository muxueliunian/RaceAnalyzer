using System.Globalization;
using System.Text.Json.Nodes;
using MessagePack;

namespace MuxueRaceRecorder;

internal sealed class RaceExtractor
{
    // 缓存只含已投影的参赛数据，不持有宿主缓冲区或原始响应。
    private sealed record Entry(DateTimeOffset At, JsonObject Course, JsonArray Horses);
    private readonly Dictionary<(string Mode, ulong Viewer), Entry> entries = [];
    // 房间号对应的赛道编号，以及最近一次开赛请求。房间号只留在内存里，不写入记录。
    private readonly Dictionary<int, int> roomCourses = [];
    private (Guid Request, int Room) roomRace;
    private static readonly TimeSpan EntryLifetime = TimeSpan.FromMinutes(10);

    internal IReadOnlyList<JsonObject> Extract(
        string endpoint, ReadOnlyMemory<byte> payload, string? viewerId, Guid requestId, DateTimeOffset now)
    {
        int slash = endpoint.IndexOf('/');
        if (slash <= 0)
            return [];
        string mode = endpoint[..slash];
        string action = endpoint[(slash + 1)..];
        ulong? viewer = ulong.TryParse(viewerId, NumberStyles.None, CultureInfo.InvariantCulture,
            out ulong id) && id > 0 ? id : null;
        try
        {
            if (mode is "daily_race" or "daily_legend_race" or "legend_race")
            {
                if (action is not ("race_entry" or "reflect_item_effect" or "race_start"))
                    return [];
                lock (entries)
                    return Daily(mode, action, payload, viewer, now);
            }

            bool career = (action == "race_start" &&
                (mode == "single_mode" || mode.StartsWith("single_mode_", StringComparison.Ordinal)))
                || endpoint is "single_mode_arc/arc_race_start" or "single_mode_legend/legend_race_start"
                    or "single_mode_venus/venus_race_start" or "single_mode_team/team_race_start";
            if (!career && endpoint is not
                ("team_stadium/start" or "practice_race/race_start" or "practice_race/race_replay"
                 or "heroes/stage1_start_set" or "heroes/final_get_race_replay" or "heroes/get_past_race_replay" or "room_match/race_start"
                 or "room_match/get_saved_race_result" or "room_match/enter_waiting_room"
                 or "room_match/watch_room" or "room_match/polling"
                 or "champions/race_start" or "champions/final_race_start"))
                return [];

            var data = RaceFields.ReadData(payload, ref viewer);
            if (data == null)
                return [];
            if (endpoint == "single_mode_team/team_race_start")
                return TeamCareer(data.Map("team_data_set"), viewer);
            if (career)
            {
                var race = endpoint == "single_mode_venus/venus_race_start" ? data.Map("venus_data_set") : data;
                var start = race?.Map("race_start_info");
                return Single(race, start, start, viewer, career: true);
            }
            if (mode == "team_stadium")
                return Stadium(data, viewer);
            if (mode == "practice_race")
            {
                var result = data.Map("race_result_info");
                return Single(result, result, result, viewer);
            }
            if (action == "stage1_start_set")
                return HeroesStage1(data.Map("start_set_info"), viewer);
            if (mode == "heroes")
                return HeroesFinal(data.Map("race_result_info"), viewer);
            if (mode == "champions")
            {
                var room = data.Map("room_info");
                return Single(room, room, data, viewer);
            }
            if (action == "get_saved_race_result")
                return Single(data, data, data, viewer, info: data.Map("race_result"));
            if (action != "race_start")
            {
                RememberRoom(data.Map("room_info"));
                return [];
            }
            return Single(data, data, data, viewer, instanceId: RoomCourse(requestId));
        }
        catch (Exception e) when (e is MessagePackSerializationException or EndOfStreamException
            or OverflowException or ArgumentException or InvalidOperationException)
        {
            // 不向日志抛出带原报文、字段值或账号信息的解析器异常。
            throw new InvalidDataException("比赛响应的 MessagePack 结构无效。");
        }
    }

    internal void RoomRaceRequested(ReadOnlyMemory<byte> payload, Guid requestId)
    {
        int? room = RaceFields.ReadRequest(payload).Number("room_id");
        lock (roomCourses)
            roomRace = (requestId, room.GetValueOrDefault());
    }

    private void RememberRoom(RaceFields? room)
    {
        if (room?.Number("room_id") is not int id || room.Number("race_instance_id") is not (int course and > 0))
            return;
        lock (roomCourses)
        {
            if (roomCourses.Count >= 256)
                roomCourses.Clear();
            roomCourses[id] = course;
        }
    }

    private int? RoomCourse(Guid requestId)
    {
        lock (roomCourses)
            return roomRace.Request == requestId && roomCourses.TryGetValue(roomRace.Room, out int course)
                ? course : null;
    }

    // 房间赛的赛道编号不在开赛数据里，由 info（已保存赛果的房间信息）或 instanceId 补上。
    private static IReadOnlyList<JsonObject> Single(RaceFields? replay, RaceFields? course,
        RaceFields? roster, ulong? viewer, bool career = false, RaceFields? info = null, int? instanceId = null)
    {
        string? scenario = replay?.Scenario;
        if (string.IsNullOrWhiteSpace(scenario))
            return [];
        string key = career ? "race_horse_data" : "race_horse_data_array";
        var conditions = Seeded(course?.Course(), replay, course, roster, info);
        if ((instanceId ?? info?.Number("race_instance_id")) is int instance)
            conditions["race_instance_id"] ??= instance;
        return [Record(scenario, conditions, roster?.Horses(key, viewer), career)];
    }

    // LoH 第一阶段一次请求返回整组比赛，场况由各场共用。
    private static IReadOnlyList<JsonObject> HeroesStage1(RaceFields? set, ulong? viewer)
    {
        if (set == null)
            return [];
        var info = set.Map("set_info");
        var records = new List<JsonObject>();
        foreach (var result in set.Maps("round_result_array", 32))
        {
            string? scenario = result.Scenario;
            if (string.IsNullOrWhiteSpace(scenario))
                continue;
            var round = result.Map("round_info");
            var record = Record(scenario, Seeded(info?.Course(), result), round?.Horses("race_horse_data_array", viewer));
            if (round?.Number("round") is int number and > 0)
                record["round"] = number;
            records.Add(record);
        }
        return records;
    }

    // LoH 决赛的场况在 set_info，马表每项多包一层，场次是 race_num。
    private static IReadOnlyList<JsonObject> HeroesFinal(RaceFields? result, ulong? viewer)
    {
        string? scenario = result?.Scenario;
        if (string.IsNullOrWhiteSpace(scenario))
            return [];
        var race = result!.Map("race_info");
        var horses = race?.Maps("race_horse_info_array", 255)
            .Select(horse => horse.Map("race_horse_data") ?? throw new InvalidDataException("LoH 参赛马缺少数据。"))
            .ToArray() ?? [];
        var record = Record(scenario, Seeded(race?.Map("set_info")?.Course(), result), RaceFields.Horses(horses, viewer));
        if (race?.Number("race_num") is int round and > 0)
            record["round"] = round;
        return [record];
    }

    private static IReadOnlyList<JsonObject> TeamCareer(RaceFields? team, ulong? viewer)
    {
        if (team == null)
            return [];
        // 每项自带参赛马表。保留服务端的数组顺序与原始轮次，不拿轮次作关联键。
        var records = new List<JsonObject>();
        foreach (var result in team.Maps("race_result_array", 32))
        {
            string? scenario = result.Scenario;
            if (string.IsNullOrWhiteSpace(scenario))
                continue;
            var record = Record(scenario, Seeded(result.Course(), result, team), result.Horses("race_horse_data_array", viewer));
            if (result.Number("round") is int round)
                record["round"] = round;
            records.Add(record);
        }
        return records;
    }

    private static IReadOnlyList<JsonObject> Stadium(RaceFields data, ulong? viewer)
    {
        var starts = new Dictionary<int, RaceFields>();
        foreach (var start in data.Maps("race_start_params_array", 32))
        {
            int round = Round(start);
            if (!starts.TryAdd(round, start))
                throw new InvalidDataException("竞技场参赛轮次重复。");
        }
        var records = new List<JsonObject>();
        var seen = new HashSet<int>();
        foreach (var result in data.Maps("race_result_array", 32))
        {
            string? scenario = result.Scenario;
            if (string.IsNullOrWhiteSpace(scenario))
                continue;
            int round = Round(result);
            if (!seen.Add(round))
                throw new InvalidDataException("竞技场赛果轮次重复。");
            starts.TryGetValue(round, out var start);
            var record = Record(scenario, Seeded(start?.Course(), result, start, data), start?.Horses("race_horse_data_array", viewer));
            record["round"] = round;
            records.Add(record);
        }
        return records;
    }

    // 场况对象必定返回非空；只有找到 random_seed 时才写入该键。
    private static JsonObject Seeded(JsonObject? course, params RaceFields?[] layers)
    {
        course ??= new JsonObject();
        if (RaceFields.Seed(layers) is { } seed)
            course["random_seed"] = seed;
        return course;
    }

    private static int Round(RaceFields fields) =>
        fields.Number("round") is int round && round > 0
            ? round : throw new InvalidDataException("竞技场轮次无效。");

    private IReadOnlyList<JsonObject> Daily(string mode, string action, ReadOnlyMemory<byte> payload,
        ulong? viewer, DateTimeOffset now)
    {
        RaceFields? data;
        Entry? pending;
        (string Mode, ulong Viewer) slot;
        try
        {
            data = RaceFields.ReadData(payload, ref viewer);
        }
        finally
        {
            // 即使开赛包解析失败也消费上一份马表。两处都没有身份时不推测所属场次。
            foreach (var (key, entry) in entries)
                if (now < entry.At || now - entry.At > EntryLifetime || (viewer == null && key.Mode == mode))
                    entries.Remove(key);
            slot = (mode, viewer.GetValueOrDefault());
            entries.Remove(slot, out pending);
        }
        if (data == null)
            return [];
        if (action == "race_entry")
        {
            if (viewer != null)
            {
                var fresh = new Entry(now, Seeded(data.Course(), data), data.Horses("race_horse_data_array", viewer));
                if (entries.Count >= 32)
                    entries.Remove(entries.MinBy(pair => pair.Value.At).Key);
                entries[slot] = fresh;
            }
            return [];
        }
        if (action == "reflect_item_effect")
        {
            if (pending != null)
            {
                // 无道具时，实包会用 nil 或 0 和空数组表示没有变更。
                foreach (string field in new[] { "weather", "ground_condition" })
                    if (data.Number(field) is int value && value > 0)
                        pending.Course[field] = value;
                var updated = data.Horses("race_horse_data_array", viewer);
                entries[slot] = updated.Count > 0 ? pending with { Horses = updated } : pending;
            }
            return [];
        }

        string? scenario = data.Scenario;
        if (string.IsNullOrWhiteSpace(scenario))
            return [];
        if (pending != null && data.Number("running_style") is int style && style > 0)
            foreach (var horse in pending.Horses.OfType<JsonObject>())
                if (horse["is_player"]?.GetValue<bool>() == true)
                    horse["running_style"] = style;
        return [Record(scenario, Seeded(pending?.Course, data), pending?.Horses)];
    }

    private static JsonObject Record(string scenario, JsonObject? course, JsonArray? horses, bool career = false)
    {
        course ??= new JsonObject();
        horses ??= new JsonArray();
        var record = new JsonObject
        {
            ["race_scenario"] = scenario,
            ["horses"] = horses,
            ["course"] = course
        };
        var missing = new JsonArray();
        if (horses.Count == 0)
            missing.Add("horses");
        string courseId = career ? "program_id" : "race_instance_id";
        if (course[courseId]?.GetValue<int>() is not > 0)
            missing.Add("course." + courseId);
        if (missing.Count > 0)
        {
            record["metadata_incomplete"] = true;
            record["missing_fields"] = missing;
        }
        return record;
    }
}
