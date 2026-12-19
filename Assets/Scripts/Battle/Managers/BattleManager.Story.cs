using System;
using System.Collections.Generic;

public partial class BattleManager
{
    private readonly HashSet<(EnemyController Enemy, int Life, string Id)> questKills = new();

    /// <summary>只在当前关卡的敌人名单中按唯一剧情标识定位，未填标识时使用对象名。</summary>
    internal string ApplyStoryCommand(StoryQuestCommand command, PLAYERPROFILE profile, string source)
    {
        if (!IsBattleRunning || AIController == null || buffManager == null) return "当前没有可用的战斗";
        EnemyController target = null;
        foreach (var piece in AIController.pieces)
        {
            if (piece == null || piece is not EnemyController enemy || enemy.isPlayerPiece) continue;
            string id = string.IsNullOrWhiteSpace(enemy.storyId) ? enemy.name : enemy.storyId.Trim();
            if (id != command.Enemy) continue;
            if (target != null && target != enemy) return "敌人标识重复，请设置唯一剧情标识";
            target = enemy;
        }
        if (target == null || target.unitAttrCenter == null || target.isDead ||
            target.GetComponent<SelfRevive>()?.IsCompletingTrueDeath == true)
            return "敌人不存在、已死亡或未初始化";
        if (command.Name == StoryQuestCommand.OnKill)
        {
            if (profile.QuestStage(command.Id) == 1 &&
                questKills.Add((target, target.BattleLifeVersion, command.Id))) ClearMoveUndo();
            return null;
        }
        buffManager.AddBuff(target.unitAttrCenter, command.Buff, command.Stacks,
            command.Buff == BuffType.SlowingField ? command.Parameter : 0,
            command.Buff == BuffType.OffensiveCognitiveProtection ? command.Parameter : 0, source: source);
        return null;
    }

    /// <summary>只在敌人正式死亡时结算本场绑定，同对象复用为另一生命时不触发。</summary>
    internal void ResolveStoryKill(EnemyController enemy)
    {
        if (!inBattle || questKills.Count == 0 || GM.Ins?.PLAYERPROFILE == null) return;
        foreach (var rule in questKills)
            if (rule.Enemy == enemy && rule.Life == enemy.BattleLifeVersion)
                GM.Ins.PLAYERPROFILE.AdvanceQuest(rule.Id, true);
        questKills.RemoveWhere(rule => rule.Enemy == enemy);
    }

    /// <summary>假死复活会重新初始化棋子，只为原目标转交任务，普通对象池复用不继承。</summary>
    internal void ContinueStoryKills(EnemyController enemy, int previousLife)
    {
        if (questKills.Count == 0) return;
        var tasks = new List<string>();
        foreach (var rule in questKills)
            if (rule.Enemy == enemy && rule.Life == previousLife) tasks.Add(rule.Id);
        foreach (string id in tasks)
        {
            questKills.Remove((enemy, previousLife, id));
            questKills.Add((enemy, enemy.BattleLifeVersion, id));
        }
    }

    private Action CaptureStoryKills()
    {
        var saved = new List<(EnemyController Enemy, int Life, string Id)>(questKills);
        return () =>
        {
            questKills.Clear();
            questKills.UnionWith(saved);
        };
    }
}
