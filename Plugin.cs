using UmamusumeResponseAnalyzer.Plugin;

namespace MuxueRaceRecorder;

public sealed class Plugin : IPlugin
{
    private const string Prefix = "/umamusume/";
    private readonly RaceRecorder recorder = new();

    public void Initialize(IPluginContext context)
    {
        // URA 将每条规则与完整端点路径匹配，通配符只覆盖单个路径段。
        context.Analyzers.Register<ReadOnlyMemory<byte>>(
            AnalyzerKind.Response,
            [
                EndpointPattern.Wildcard(Prefix + "single_mode*/race_start"),
                EndpointPattern.Exact(Prefix + "single_mode_arc/arc_race_start"),
                EndpointPattern.Exact(Prefix + "single_mode_legend/legend_race_start"),
                EndpointPattern.Exact(Prefix + "single_mode_venus/venus_race_start"),
                EndpointPattern.Exact(Prefix + "single_mode_team/team_race_start"),
                EndpointPattern.Exact(Prefix + "team_stadium/start"),
                EndpointPattern.Regex(Prefix + "(daily_race|daily_legend_race|legend_race)/(race_entry|reflect_item_effect|race_start)"),
                EndpointPattern.Exact(Prefix + "practice_race/race_start"),
                EndpointPattern.Exact(Prefix + "room_match/race_start"),
                EndpointPattern.Exact(Prefix + "champions/race_start"),
                EndpointPattern.Exact(Prefix + "champions/final_race_start")
            ],
            invocation => recorder.OnResponseAsync(
                invocation.Endpoint.Path[Prefix.Length..],
                invocation.Payload,
                invocation.Headers.ViewerId));
    }
}
