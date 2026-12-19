using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

public partial class PLAYERPROFILE
{
    public Dictionary<string, int> sideQuestStates = new(); // 缺失键为未接受，1 进行中，2 已完成。

    /// <summary>按当前槽位读取支线阶段，旧档缺失字段时只读返回未接受。</summary>
    public int QuestStage(string id)
    {
        if (string.IsNullOrEmpty(id) || sideQuestStates == null || !sideQuestStates.TryGetValue(id, out int stage)) return 0;
        if (stage >= 0 && stage <= 2) return stage;
        Debug.LogWarning($"支线 {id} 存档阶段 {stage} 无效，按未接受读取。");
        return 0;
    }

    /// <summary>接受或完成任务，只允许推进相邻阶段。重读和未接先完成均不改档。</summary>
    public bool AdvanceQuest(string id, bool complete)
    {
        if (!StoryQuestCommand.ValidId(id) || QuestStage(id) != (complete ? 1 : 0)) return false;
        sideQuestStates ??= new Dictionary<string, int>();
        sideQuestStates[id] = complete ? 2 : 1;
        return true;
    }
}

/// <summary>配表检查和运行时共用同一套任务、敌人状态及 IF 语法。</summary>
internal sealed class StoryQuestCommand
{
    internal const string OnKill = "QUEST_ON_KILL";
    internal const string Complete = "QUEST_COMPLETE";
    internal const string Accept = "QUEST_ACCEPT";
    internal const string EnemyBuff = "ENEMY_BUFF";

    internal string Name, Id, Enemy, Predicate;
    internal int Line, Stacks, Parameter;
    internal BuffType Buff;
    internal bool Expected;

    internal static bool ValidId(string id) => !string.IsNullOrEmpty(id) && Regex.IsMatch(id, @"^[\p{L}\p{Nd}_-]+\z");

    internal bool Matches(int stage) => Expected == (Predicate switch
    {
        "ACCEPTED" => stage == 1 || stage == 2,
        "ACTIVE" => stage == 1,
        "COMPLETED" => stage == 2,
        _ => false
    });

    // 返回 false 时交回原有指令分派。已识别但格式错误的指令不能再落入 Contains 分支。
    internal static bool Parse(string name, string text, int row, int lastRow, out StoryQuestCommand result, out string error)
    {
        result = null;
        error = null;
        if (name == "IF")
        {
            if (!Regex.IsMatch(text, @"^IF\s*\(\s*QUEST\.")) return false;
        }
        else if (name is not (Accept or Complete or OnKill or EnemyBuff)) return false;

        var match = Regex.Match(text, @"^[^(\s]+\s*\(((?:[^()]|\([^()]*\))*)\)$");
        if (!match.Success) { error = "请使用半角括号和逗号"; return true; }
        var args = Array.ConvertAll(match.Groups[1].Value.Split(','), value => value.Trim());
        var cmd = new StoryQuestCommand { Name = name };
        result = cmd;
        if (name == EnemyBuff)
        {
            if (args.Length < 3 || args.Length > 4 || args[0].Length == 0 ||
                !int.TryParse(args[2], out cmd.Stacks) || cmd.Stacks == 0 || cmd.Stacks < -1)
            {
                error = "应为 ENEMY_BUFF(enemyId,buffType,stacks[,value])，层数应为正整数或 -1";
                return true;
            }
            cmd.Enemy = args[0];
            foreach (BuffType type in Enum.GetValues(typeof(BuffType)))
                if (args[1] == type.ToString()) { cmd.Buff = type; break; }
            if (cmd.Buff == 0) error = "请填写英文 BuffType 枚举名";
            else if (args.Length == 4 && (cmd.Buff is not (BuffType.SlowingField or BuffType.OffensiveCognitiveProtection) ||
                     !int.TryParse(args[3], out cmd.Parameter) || cmd.Parameter < 0))
                error = "第四项仅用于阻速场耐久或进攻性认知防护反噬回合，须为非负整数";
            return true;
        }

        if (name == "IF")
        {
            var parts = args[0].Split('.');
            if (parts.Length != 3 || parts[2] is not ("ACCEPTED" or "ACTIVE" or "COMPLETED") ||
                args.Length != 3 || args[1] is not ("0" or "1") || !int.TryParse(args[2], out cmd.Line) ||
                cmd.Line < 2 || cmd.Line > lastRow || cmd.Line == row)
            {
                error = "请检查 IF(QUEST.id.ACTIVE,1,20) 的条件、0/1 比较值和目标行（不能跳到自身或表外）";
                return true;
            }
            cmd.Id = parts[1];
            cmd.Predicate = parts[2];
            cmd.Expected = args[1] == "1";
        }
        else
        {
            cmd.Id = args[0];
            if (name == OnKill)
            {
                if (args.Length != 2 || args[1].Length == 0) error = "应为 QUEST_ON_KILL(questId,enemyId)";
                else cmd.Enemy = args[1];
            }
            else if (args.Length != 1) error = "仅需填写任务 ID";
        }
        if (!ValidId(cmd.Id)) error = "任务 ID 只能包含字母、汉字、数字、下划线或短横线";
        return true;
    }
}
