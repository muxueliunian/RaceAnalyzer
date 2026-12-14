# Muxue 比赛记录

[下载最新版 MuxueRaceRecorder.zip](https://github.com/muxueliunian/RaceAnalyzer/releases/latest/download/MuxueRaceRecorder.zip) · [版本说明](https://github.com/muxueliunian/RaceAnalyzer/releases/latest)

这是 [RaceAnalyzer](https://github.com/URA-Plugins/RaceAnalyzer) 的独立分支。插件随 URA 1.15 启动，在本机为每场有回放的比赛写一份 UTF-8 JSON 文件。插件不上传数据，不连接游戏服务器。网站可以直接读取文件，解析回放并绘图。

## 安装

1. 退出 URA，找到下表中的工作目录。
2. 把 `MuxueRaceRecorder.zip` 原样放入工作目录下的 `Plugins` 文件夹。保留文件名，不要解压。若已安装旧版 RaceAnalyzer，可先将旧插件移出该目录，避免同时生成旧 TXT。
3. 重新打开 URA，确认加载了「Muxue 比赛记录」，再启动监听。完成一场有回放的比赛后，查看工作目录下的 `races\MuxueRaceRecorder\`。

| URA 模式 | 工作目录 |
| --- | --- |
| 默认 | `%LOCALAPPDATA%\UmamusumeResponseAnalyzer` |
| 便携 | 与 URA 程序同级的 `.portable` 文件夹 |

需要支持 ZIP 插件和按端点注册原始响应的 URA 1.15 宿主。已用 1.15.0.0 的加载器验证。旧版 1.14 的插件接口不兼容。游戏转发器也要符合宿主的[通知契约](https://github.com/UmamusumeResponseAnalyzer/UmamusumeResponseAnalyzer/blob/master/docs/packet-forwarding.md)，缺少游戏 URL 或有效请求 ID 时，宿主不会向插件派发响应。

不需要打开 URA 调试存包。开启后宿主会独立保存原始数据包，这些文件可能包含隐私信息。向网站导入时只选择本插件生成的 JSON。

## 覆盖与限制

| 模式 | 保存方式 | 验证依据 |
| --- | --- | --- |
| 普通育成和剧本育成 | 开赛响应中的回放和参赛表 | 育成实包，另按客户端结构验证 Arc、Legend、Venus、Team 专用开赛响应 |
| 团队竞技场 | 按 `round` 对齐参赛表和结果，每场单独保存 | 日服、台服实包 |
| 每日赛、每日传奇赛、传奇赛 | 依次接收报名、道具变更和开赛响应 | 每日赛和每日传奇赛实包，传奇赛按相同结构验证 |
| 练习赛、房间赛、冠军赛及决赛 | 从各自的开赛响应中提取回放 | 台服类型定义、URA 数据结构和模拟响应，待实际比赛验证 |

每日赛等分包模式按比赛类型和当前账号临时关联，最多保留 10 分钟，开赛后消费一次。若缺报名包或无法确认账号，仍保存回放并标明缺失字段。房间赛开赛包可能没有赛道编号。跳过比赛时若服务器没有返回回放，插件不会生成空文件。

## 网站导入格式

按 `schema_version` 选择文件格式，按 `scenario_version` 选择回放解析器。两者独立。不要按文件名推断赛制或场地。

| 字段 | 含义 |
| --- | --- |
| `schema_version` | 当前文件格式版本为 `1` |
| `source`、`captured_at` | 比赛端点路径和 UTC 接收时间。时间不代表游戏内开赛时间 |
| `race_scenario` | 原始回放字符串。先解 Base64，再解 gzip，得到二进制比赛回放 |
| `scenario_version`、`horse_count` | 回放头中的版本和参赛数量。不能仅据此判定区服 |
| `course` | 有值时保留 `program_id` 或 `race_instance_id`，以及季节、天气、场况等。网站可结合对应版本的游戏数据库补全赛道信息 |
| `horses` | 以 `frame_order` 从 1 开始排序。用 `frame_order - 1` 索引回放。保留角色和服装编号、五维、干劲、跑法、适性、技能编号和等级等。能识别本人时写入 `is_player: true` |
| `round` | 有轮次时保留。团队育成同轮可有多场 |
| `metadata_incomplete`、`missing_fields` | 缺少参赛表或赛道编号时写入。缺失项不能按零值解释 |

只保存白名单字段和回放，不保存原始响应、请求头、会话、账号编号、训练员名字或个体育成编号。回放、技能组合和时间仍可能使某场比赛被识别，分享前请核对内容。

## 构建

在 Windows 使用 .NET 10 SDK，从仓库根目录运行以下命令。编译期依赖固定为 URA SDK `2026.11.6`，来源见 `NuGet.Config`。

```powershell
dotnet build .\RaceAnalyzer.csproj -c Release -m:1 -p:RuntimeIdentifier=win-x64 -p:SelfContained=false -p:PlatformTarget=AnyCPU
```

产物为 `bin\Release\MuxueRaceRecorder.zip`。构建默认不会写入本机 URA 的插件目录。

原作由离披开发，本分支保留 [GPL-3.0 许可证](LICENSE.txt)。
