using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>指挥节点、移动中心和杜伯安共用的范围增益与次轮集火，不改写棋子基础属性。</summary>
[DisallowMultipleComponent]
public sealed class CommandAura : MonoBehaviour
{
    [Tooltip("杜伯安等棋子携带的指挥节点半径。场景装置使用 SceneBattleDevice 的参数。")]
    [Min(0)] public float nodeRadius = 30f;
    private static readonly HashSet<CommandAura> Sources = new();
    private SceneBattleDevice device;
    private PieceController focusTarget;
    private int focusLife, focusStart, focusEnd, focusSequence, sourceLife;
    private static int sequence; // 同一轮被攻击时优先响应最后一次有效集火请求。

    public PieceController Owner { get; private set; }
    public float Radius => device != null ? device.radius : nodeRadius;
    public bool IsAvailable => isActiveAndEnabled && Owner != null && Owner.isActiveAndEnabled &&
        Owner.BattleLifeVersion > 0 && !Owner.isDead && (device != null ? device.IsInitialized :
            Owner is EnemyController enemy && enemy.isActived);
    public bool IsOperational => IsAvailable && (device != null ? device.IsOperational :
        Owner.unitAttrCenter.GetBuffStacks(BuffType.ElectronicInterference) == 0 &&
        Owner.unitAttrCenter.GetBuffStacks(BuffType.Stun) == 0 && !Owner.MemeState.Paralyzed);

    /// <summary>杜伯安被成功施加的模因可随节点传播，包括本次使节点瘫痪的词条。</summary>
    public bool RelaysMemes => IsAvailable && device == null;
    public bool UseMemeAura => IsAvailable && (device != null && device.SwitchedFaction ||
        Owner.unitAttrCenter.GetBuffStacks(BuffType.ElectronicInterference) != 0 ||
        BattleScene.Ins?.BM?.timedMemeStatuses.HasActiveStatus(Owner) == true);

    private void Awake()
    {
        Owner = GetComponent<PieceController>();
        device = Owner as SceneBattleDevice;
    }

    private void OnEnable() => Sources.Add(this);
    private void OnDisable()
    {
        Sources.Remove(this);
        ClearFocus();
    }

    /// <summary>范围提示、属性查询和模因转发共用同一个世界半径。</summary>
    public bool Contains(Vector3 point) => Radius > 0 && !float.IsInfinity(Radius) &&
        (point - transform.position).sqrMagnitude <= Radius * Radius;

    private bool Supports(PieceController target) => target != null && target != Owner && !target.isDead && IsOperational &&
        gameObject.scene == target.gameObject.scene && BattleRelations.CanSupport(Owner, target) &&
        Contains(target.transform.position);

    // 同类光环逐项取最强值，离开、换阵营或摧毁后无需回滚数值。
    internal static float SpeedBonus(PieceController target)
    {
        float value = 0f;
        foreach (var source in Sources)
            if (source.Supports(target)) value = Mathf.Max(value, source.device != null ? source.device.speedBonus : 1f);
        return value;
    }

    internal static float HitMultiplier(PieceController target)
    {
        float value = 1f;
        foreach (var source in Sources)
            if (source.Supports(target)) value = Mathf.Max(value, source.device != null ? source.device.hitMultiplier : 1.2f);
        return value;
    }

    internal static int CriticalBonus(PieceController target)
    {
        int value = 0;
        foreach (var source in Sources)
            if (source.device != null && source.Supports(target)) value = Mathf.Max(value, source.device.criticalBonus);
        return value;
    }

    internal void ClearFocus() => focusTarget = null;

    internal void NotifyHit(PieceController attacker, BattleManager battle)
    {
        if (!IsOperational || !BattleRelations.CanAttack(attacker, Owner)) return;
        focusTarget = attacker;
        focusLife = attacker.BattleLifeVersion;
        sourceLife = Owner.BattleLifeVersion;
        focusStart = battle.TunrNumber + 1;
        focusEnd = focusStart + (device != null ? Mathf.Max(1, device.focusRounds) : 1);
        focusSequence = ++sequence;
    }

    internal static PieceController FocusTarget(EnemyController enemy)
    {
        var battle = BattleScene.Ins?.BM;
        if (enemy == null || battle == null) return null;
        CommandAura latest = null;
        foreach (var source in Sources)
        {
            var target = source.focusTarget;
            if (target == null || target.isDead || !target.gameObject.activeInHierarchy ||
                source.focusLife != target.BattleLifeVersion || !source.Supports(enemy) ||
                source.sourceLife != source.Owner.BattleLifeVersion || battle.TunrNumber < source.focusStart ||
                battle.TunrNumber >= source.focusEnd || !BattleRelations.CanAttack(enemy, target)) continue;
            if (latest == null || source.focusSequence > latest.focusSequence) latest = source;
        }
        return latest != null ? latest.focusTarget : null;
    }

    internal Action CaptureFocus()
    {
        var target = focusTarget;
        int life = focusLife, start = focusStart, end = focusEnd, order = focusSequence, ownerLife = sourceLife;
        return () =>
        {
            focusTarget = target; focusLife = life; sourceLife = ownerLife;
            focusStart = start; focusEnd = end; focusSequence = order;
        };
    }
}
