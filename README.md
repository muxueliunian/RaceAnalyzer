# Muxue 比赛记录

适用于 URA 1.15。每场比赛自动保存为一个 `.json` 文件，支持育成、竞技场、每日赛、传奇赛、练习赛、房间赛、冠军赛和 LoH 第一阶段，以及 LoH 决赛的录像。

[下载 MuxueRaceRecorder.zip](https://github.com/muxueliunian/RaceAnalyzer/releases/latest/download/MuxueRaceRecorder.zip)

## 使用方法

1. 退出 URA，打开工作目录。
   - 默认版用 `%LOCALAPPDATA%\UmamusumeResponseAnalyzer`
   - 便携版用 URA 程序旁的 `.portable`
2. 把下载的 ZIP 原样放进 `Plugins` 文件夹，重启 URA 并开启监听。
3. 比赛后，在 `races\MuxueRaceRecorder` 下当天日期的文件夹里找到对应的 `.json` 文件，文件名是比赛时间、类型和场地，例如 `2027-01-01\2027-01-01 01-51-39 room_match 东京芝2400.json`。
   - 房间赛要点进去看比赛才会保存，也可以之后从已保存的赛果里打开回放。练习赛和 LoH 决赛的录像同样在重播时保存。

网站的比赛分析功能上线后，直接把 `.json` 文件拖进分析窗口，就能查看比赛过程和技能发动记录。

## 选择保存哪些比赛

在 URA 的设置里打开「插件」→「Muxue 比赛记录」，勾选要保存的比赛，保存后立即生效。育成默认不保存，其余默认保存。

基于 [离披的 RaceAnalyzer](https://github.com/URA-Plugins/RaceAnalyzer) 开发 · [GPL-3.0](LICENSE.txt)
