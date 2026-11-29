using System;
using System.Threading;

/// <summary>一次结算的身份与根行动；共享反应预算，不改变费用与公式，不作为存档中的永久ID。</summary>
public sealed class BattleActionContext
{
    private static long nextId; // 当前进程单调递增，预览不分配行动ID。
    /// <summary>仅同步主线程结算有效；延迟回调必须显式捕获，不能跨yield保持作用域。</summary>
    public static BattleActionContext Current { get; private set; }
    public long ActionId { get; }
    /// <summary>本行动及其派生反应共用的根ID；队列据此共用去重记录和连锁预算。</summary>
    public long RootActionId { get; }
    public PieceController Actor { get; }
    public SkillPack Skill { get; }
    public bool IsReaction { get; }
    private readonly bool burstOrigin; // 记录行动发生时的聚能身份，退出聚能不撤销该事实。
    private readonly int actorLife; // 旧行动不能把聚能身份传给复用后的同一对象。
    /// <summary>本行动来源于当前生命的聚能参与者；不随释放队列中的全局状态变化。</summary>
    public bool IsBurst => burstOrigin && Actor != null && Actor.BattleLifeVersion == actorLife;
    /// <summary>相对根行动的反应层数；普通派生伤害不增加深度。</summary>
    public int ReactionDepth { get; }
    internal BattleReactionChain ReactionChain { get; }

    public BattleActionContext(PieceController actor = null, SkillPack skill = null, bool isReaction = false,
        BattleActionContext parent = null)
    {
        ActionId = Interlocked.Increment(ref nextId);
        var source = parent ?? Current;
        RootActionId = source?.RootActionId ?? ActionId;
        ReactionDepth = (source?.ReactionDepth ?? 0) + (isReaction ? 1 : 0);
        ReactionChain = source?.ReactionChain ?? new BattleReactionChain();
        Actor = actor;
        Skill = skill;
        IsReaction = isReaction;
        actorLife = actor != null ? actor.BattleLifeVersion : 0;
        burstOrigin = BattleScene.Ins?.BM?.IsBurstActor(actor) == true ||
            source != null && source.Actor == actor && source.IsBurst;
    }

    /// <summary>在同步结算范围内传播根行动；不能跨yield持有，退出时恢复父上下文。</summary>
    public IDisposable Enter() => new Scope(this);

    private sealed class Scope : IDisposable
    {
        private readonly BattleActionContext previous;
        private bool disposed;
        public Scope(BattleActionContext action) { previous = Current; Current = action; }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Current = previous;
        }
    }
}

internal sealed class BattleReactionChain
{
    internal readonly System.Collections.Generic.HashSet<string> Keys = new(); // 随根行动释放，异步回调共用去重记录。
    internal int Count; // 本根已接纳事件总数，出队后不返还预算。
}

public enum BattleDamageKind { Unknown, Skill, Periodic, ActionEffect, Collision, SelfDamage, Component }

/// <summary>一段伤害的来源；延迟伤害持有此快照，避免使用回调执行时其他行动的身份。</summary>
public sealed class BattleDamageSource
{
    public BattleDamageKind Kind { get; }
    public BattleActionContext Action { get; }
    /// <summary>仅技能伤害继承行动的聚能归属，敌方爆炸或碰撞不会因共用释放队列而变为聚能攻击。</summary>
    public bool IsBurstHit => Kind == BattleDamageKind.Skill && Action.IsBurst;
    public BattleDamageSource(BattleDamageKind kind, PieceController actor = null, SkillPack skill = null,
        BattleActionContext action = null)
    {
        Kind = kind;
        Action = action ?? BattleActionContext.Current ?? new BattleActionContext(actor, skill);
    }
}

/// <summary>一次实际提交的生命变化；零伤害仍可命中，HpLoss不包含过量伤害或屏障吸收。</summary>
public sealed class BattleDamageResult
{
    public PieceController Target { get; }
    public BattleDamageSource Source { get; }
    public int Requested { get; }
    public int HealthBefore { get; }
    public int HealthAfter { get; }
    public int HpLoss => Math.Max(0, HealthBefore - HealthAfter);
    public bool Killed => !Ignored && HealthBefore > 0 && HealthAfter == 0;
    public bool Ignored { get; }
    public BattleDamageResult(PieceController target, BattleDamageSource source, int requested,
        int healthBefore, int healthAfter, bool ignored = false)
    {
        Target = target; Source = source; Requested = requested;
        HealthBefore = healthBefore; HealthAfter = healthAfter; Ignored = ignored;
    }
}
