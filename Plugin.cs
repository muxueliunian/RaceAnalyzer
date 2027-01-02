using Terminal.Gui.App;
using UmamusumeResponseAnalyzer.Plugin;

namespace MuxueRaceRecorder;

public sealed class Plugin : IPlugin
{
    private const string Prefix = "/umamusume/";
    private readonly RaceRecorder recorder = new();

    public void Initialize(IPluginContext context)
    {
        recorder.Settings = RecordSettings.Load();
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
                EndpointPattern.Regex(Prefix + "practice_race/(race_start|race_replay)"),
                EndpointPattern.Regex(Prefix + "heroes/(stage1_start_set|final_get_race_replay|get_past_race_replay)"),
                EndpointPattern.Exact(Prefix + "room_match/race_start"),
                EndpointPattern.Exact(Prefix + "room_match/get_saved_race_result"),
                EndpointPattern.Regex(Prefix + "room_match/(enter_waiting_room|watch_room|polling)"),
                EndpointPattern.Exact(Prefix + "champions/race_start"),
                EndpointPattern.Exact(Prefix + "champions/final_race_start")
            ],
            invocation => recorder.OnResponseAsync(
                invocation.Endpoint.Path[Prefix.Length..],
                invocation.Payload,
                invocation.Headers.ViewerId,
                invocation.Headers.RequestId));
        // 房间赛的开赛响应不含房间号，只有请求里有。
        context.Analyzers.Register<ReadOnlyMemory<byte>>(
            AnalyzerKind.Request,
            [EndpointPattern.Exact(Prefix + "room_match/race_start")],
            invocation => recorder.OnRoomRaceRequest(invocation.Payload, invocation.Headers.RequestId));
    }

    public async Task ConfigPromptAsync(IApplication application, CancellationToken cancellationToken = default)
    {
        RecordSettings? chosen;
        if (Environment.CurrentManagedThreadId == application.MainThreadId)
            chosen = recorder.Settings.Prompt(application, cancellationToken);
        else
        {
            var done = new TaskCompletionSource<RecordSettings?>(TaskCreationOptions.RunContinuationsAsynchronously);
            application.Invoke(() =>
            {
                try
                {
                    done.SetResult(recorder.Settings.Prompt(application, cancellationToken));
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            });
            chosen = await done.Task.ConfigureAwait(false);
        }
        if (chosen == null)
            return;
        chosen.Save();
        recorder.Settings = chosen;
    }
}
