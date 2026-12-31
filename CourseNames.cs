using System.Text.Json.Nodes;

namespace MuxueRaceRecorder;

/// <summary>文件名里的比赛场地。courses.tsv 每行依次是场地、race_instance_id 列表和 program_id 列表，新增赛事后需重新导出。</summary>
internal static class CourseNames
{
    private static readonly Dictionary<(string Key, int Id), string> names = Load();

    internal static string? Find(JsonObject? course)
    {
        foreach (string key in new[] { "race_instance_id", "program_id" })
            if (course?[key]?.GetValue<int>() is int id && names.TryGetValue((key, id), out var name))
                return name;
        return null;
    }

    private static Dictionary<(string Key, int Id), string> Load()
    {
        var result = new Dictionary<(string Key, int Id), string>();
        using var reader = new StreamReader(typeof(CourseNames).Assembly.GetManifestResourceStream("courses.tsv")!);
        while (reader.ReadLine() is { } line)
        {
            string[] row = line.Split('\t');
            foreach (string id in row[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                result[("race_instance_id", int.Parse(id))] = row[0];
            foreach (string id in row[2].Split(',', StringSplitOptions.RemoveEmptyEntries))
                result[("program_id", int.Parse(id))] = row[0];
        }
        return result;
    }
}
