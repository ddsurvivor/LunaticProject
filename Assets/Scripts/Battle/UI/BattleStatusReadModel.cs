using System.Collections.Generic;
using UnityEngine;

/// <summary>头顶与详情共用的只读状态条目；不把旧Buff层数当作精确模因回合。</summary>
public sealed class BattleStatusEntry
{
    public string Name { get; }
    public string Value { get; }
    public string Detail { get; }
    public Sprite Icon { get; }
    public string StackLabel { get; } // 头顶只显示真实层数；回合、百分比和来源数保留在详情。
    public BattleStatusEntry(string name, string value, string detail, Sprite icon = null, string stackLabel = "")
    { Name = name; Value = value; Detail = detail; Icon = icon; StackLabel = stackLabel; }
}

public static class BattleStatusReadModel
{
    /// <summary>读取旧Buff、模因、光环、网络与永久/临时抗性；不触发随机、治疗或计时。</summary>
    public static List<BattleStatusEntry> Read(PieceController piece, BattleManager battle)
    {
        var result = new List<BattleStatusEntry>();
        if (piece == null || piece.unitAttrCenter == null || battle == null) return result;
        var buffs = piece.unitAttrCenter.buffStates.FindAll(buff => buff != null);
        buffs.Sort((a, b) => ((int)a.buffType).CompareTo((int)b.buffType));
        foreach (var buff in buffs)
        {
            bool shutdown = buff.buffType == BuffType.Stun && piece.GetComponent<BarrierEmitter>()?.ShutdownTurns > 0;
            var name = buff.buffType.ToChinese();
            if (shutdown) name = "破盾停机";
            string value = buff.buffType == BuffType.SlowingField ? $"{buff.barrierHealth}盾"
                : shutdown ? $"{buff.stacks}回" : buff.stacks < 0 ? "永久" : $"{buff.stacks}层";
            Sprite icon = null;
            battle.spriteManager?.buffIconDic?.TryGetValue(buff.buffType, out icon);
            string detail = shutdown ? "自身普通回合计时；不能行动，治疗光环暂停。" :
                buff.stacks < 0 ? "永久状态不会随普通回合自然减少。" : "层数按此状态的规则结算。";
            if (buff.sources.Count > 0)
            {
                detail += $" 环境来源 {buff.sources.Count} 个。";
                if (buff.stacks == 0) value = "环境";
            }
            if (buff.intensity > 1) value += $" ×{buff.intensity}";
            if (!string.IsNullOrEmpty(buff.sourceName)) detail += $" 最近施加：{buff.sourceName}。";
            if (!string.IsNullOrEmpty(buff.skillName)) detail += $" 来源：{buff.skillName}。";
            result.Add(new BattleStatusEntry(name, value, detail, icon,
                buff.stacks <= 0 ? "∞" : buff.stacks.ToString()));
        }
        var data = piece.pieceData;
        if (data?.debuffResistance > 0)
            result.Add(new BattleStatusEntry("负面状态抗性", $"{data.debuffResistance}%", "通过施加概率后，再判定是否抵抗普通负面状态。"));
        if (data?.buffImmunities != null)
            foreach (var immunity in data.buffImmunities)
                result.Add(new BattleStatusEntry(immunity.ToChinese(), "免疫", "阻止新增该普通状态，不影响强制停机。"));
        foreach (var status in battle.timedMemeStatuses.GetStatuses(piece))
        {
            var definition = battle.memeService.Catalog?.GetDefinition(status.MemeId);
            string name = definition?.displayName ?? HandlerName(status.HandlerId);
            string actor = status.Actor != null ? status.Actor.pieceData?.pieceName ?? status.Actor.name : "来源已离场";
            result.Add(new BattleStatusEntry(name, $"{status.RemainingTurns}回", $"目标普通回合；聚能不减时。施加者：{actor}。"));
        }
        if (piece.MemeState.NetworkLinked)
            result.Add(new BattleStatusEntry("网络暴露", $"{piece.MemeState.NetworkSourceCount}源", "仅放宽允许跨类型的词条，不修改身体、剧情标签或抗性。"));
        var catalog = battle.memeService.Catalog;
        if (catalog != null)
            foreach (var definition in catalog.memes)
            {
                if (definition == null) continue;
                bool permanent = piece.pieceData?.permanentMemeImmunities?.Contains(definition.id) == true;
                int resistance = permanent ? 100 : piece.MemeState.GetResistance(definition.id);
                if (resistance > 0)
                    result.Add(new BattleStatusEntry(definition.displayName + "抗性", $"{resistance}%", permanent ? "棋子固有永久免疫，复用和重开保留。" : resistance >= 100 ? "本场同词条免疫。" : "本场同词条抗性，不叠加强度。"));
            }
        var aura = ObeliskAura.HealingSource(piece, battle);
        if (aura != null)
            result.Add(new BattleStatusEntry("方尖碑治疗光环", $"{Mathf.Clamp01(aura.healFraction) * 100:0}%", "目标普通回合开始治疗；多个来源不叠加，离开范围或来源死亡即失效。"));
        return result;
    }

    private static string HandlerName(string id) => id == TimedMemeStatusService.CellHandler ? "细胞自毁"
        : id == TimedMemeStatusService.HeatHandler ? "散热故障" : id == TimedMemeStatusService.ParalysisHandler ? "麻痹"
        : id == TimedMemeStatusService.ViolenceHandler ? "暴力" : id == TimedMemeStatusService.InversionHandler ? "逆转敌我"
        : id == TimedMemeStatusService.DragonHandler ? "屠龙术" : "模因状态";
}
