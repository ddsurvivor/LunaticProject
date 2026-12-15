using UnityEngine;

public class HealArea : MonoBehaviour
{
    public BuffPack buffPack;
    public float range;
    public int turnsDuration;
    private PieceController caster; // 每次从对象池取出时重设施法者。
    private bool layerOnly;
    private SkillPack sourceSkill;

    /// <summary>创建治疗区并立即治疗一次，后续刷新只施加自动治疗。</summary>
    public void SetData(PieceController caster, BuffPack buffPack, int turnsDuration, float range, bool layerOnly, SkillPack skill = null)
    {
        sourceSkill = skill;
        this.caster = caster;
        this.layerOnly = layerOnly;
        this.buffPack = buffPack;
        this.turnsDuration = turnsDuration;
        BattleScene.Ins.BM.areaList.Add(this);
        this.range = range;
        transform.localScale = Vector3.one * range;
        Heal();
    }

    /// <summary>回合刷新时只为范围内的有效友方追加状态。</summary>
    public void AddBuff() => ApplyArea(false);

    /// <summary>移动进入治疗区时沿用施法者的支援关系。</summary>
    public void AddBuffToUnit(PieceController pc)
    {
        if (SkillTargeting.IsAreaAlly(caster, pc, layerOnly)) ApplyBuff(pc);
    }

    private void ApplyBuff(PieceController pc)
    {
        var manager = BattleScene.Ins.BM.buffManager;
        if (sourceSkill == null) manager.ResolvePack(pc.unitAttrCenter, buffPack, caster, null);
        else
            foreach (var pack in sourceSkill.buffPacks)
                if (pack?.target == SkillTarget.Ally) manager.ResolvePack(pc.unitAttrCenter, pack, caster, sourceSkill);
    }

    /// <summary>为范围内每名友方恢复10点生命并施加配置的状态。</summary>
    public void Heal() => ApplyArea(true);

    private void ApplyArea(bool heal)
    {
        foreach (var pc in SkillTargeting.QueryAreaAllies(caster, transform.position, range, layerOnly))
        {
            if (heal) pc.unitAttrCenter.Heal(10);
            ApplyBuff(pc);
        }
    }

    private void OnDrawGizmosSelected()
    {
        // 显示治疗范围
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(transform.position, range);
    }
}
