using System;
using System.Collections.Generic;
using UnityEngine;

public partial class 剧本System
{
    private int questJumpVersion;
    private int questDepth; // 阻止没有正文停顿的循环跳转耗尽调用栈。

    private void RunQuestCommand(StoryQuestCommand command, string error, string text, int row)
    {
        string source = $"{curPartName} 第 {row} 行";
        var profile = GM.Ins?.PLAYERPROFILE;
        if (error == null && profile == null) error = "未加载玩家存档";
        if (error == null)
        {
            switch (command.Name)
            {
                case StoryQuestCommand.Accept:
                case StoryQuestCommand.Complete:
                    if (profile.AdvanceQuest(command.Id, command.Name == StoryQuestCommand.Complete))
                        BattleScene.Ins?.BM?.ClearMoveUndo();
                    break;
                case "IF":
                    if (!command.Matches(profile.QuestStage(command.Id))) return;
                    // 跳转由目标行正常处理选项、正文和控制指令，快进循环自行消费目标行。
                    已阅读 = command.Line - 2;
                    questJumpVersion++;
                    if (!isSkippingStory) ContinueQuestReading();
                    break;
                default:
                    var battle = BattleScene.Ins?.BM;
                    error = battle == null ? "指令仅可用于战斗" : battle.ApplyStoryCommand(command, profile, source);
                    break;
            }
        }
        if (error != null) Debug.LogError($"[剧本] {source} {text}：{error}");
    }

    private void ContinueQuestReading()
    {
        if (questDepth >= 64)
        {
            Debug.LogError($"[剧本] {curPartName} 第 {已阅读 + 2} 行连续跳转过多，请检查循环。");
            return;
        }
        questDepth++;
        try { Next(); }
        finally { questDepth--; }
    }

    // 选项点击时游标已越过全部选项，纯任务指令执行后从当前游标继续。
    private void RunBranchCommands(string events, int row, bool choice)
    {
        int version = questJumpVersion;
        ExecuteStoryCommands(events, row, choice);
        if (version != questJumpVersion || string.IsNullOrEmpty(events) || 已储存剧本 == null) return;
        foreach (string part in events.Split(Center.Plot指令分隔符))
        {
            var text = part.Trim();
            if (!StoryQuestCommand.Parse(GetCommand(text), text, row, 已储存剧本.Length + 1, out _, out _)) return;
        }
        if (!choice) 已阅读++;
        ContinueQuestReading();
    }

#if UNITY_EDITOR
    /// <summary>检查正式剧本表内的支线引用与敌人状态参数，不执行指令或修改玩家存档。</summary>
    [Sirenix.OdinInspector.Button("检查支线与敌人状态指令")]
    private void ValidateStoryQuests()
    {
        var accepted = new HashSet<string>();
        var references = new List<(string Id, string Location)>();
        int errors = 0;
        const string root = "Assets/Resources/Story/";
        foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:TextAsset", new[] { root.TrimEnd('/') }))
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase)) continue;
            string file = path.Substring(root.Length, path.Length - root.Length - ".bytes".Length);
            try
            {
                var rows = ReadStoryRows(file, Center.Languageint, false);
                if (rows == null) { errors++; continue; }
                for (int i = 0; i < rows.Length; i++)
                foreach (var part in (rows[i][0] ?? "").Split(Center.Plot指令分隔符))
                {
                    string text = part.Trim();
                    if (!StoryQuestCommand.Parse(GetCommand(text), text, i + 2, rows.Length + 1, out var cmd, out var error)) continue;
                    string location = $"{file} 第 {i + 2} 行 {text}";
                    if (error != null) { Debug.LogError($"{location}：{error}"); errors++; }
                    else if (cmd.Name == StoryQuestCommand.Accept) accepted.Add(cmd.Id);
                    else if (cmd.Id != null) references.Add((cmd.Id, location));
                }
            }
            catch (Exception ex) { Debug.LogError($"{file}：{ex.Message}"); errors++; }
        }
        foreach (var item in references)
            if (!accepted.Contains(item.Id)) { Debug.LogError($"{item.Location}：没有对应的 QUEST_ACCEPT 指令"); errors++; }
        Debug.Log($"剧本支线检查结束，共 {accepted.Count} 个任务，{errors} 个错误。");
    }
#endif
}
