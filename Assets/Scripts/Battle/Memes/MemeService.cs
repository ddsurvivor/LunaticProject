using System;
using System.Collections.Generic;
using UnityEngine;

public readonly struct MemeEffectContext
{
    public PieceController Actor { get; }
    public PieceController Target { get; }
    public MemeDefinition Meme { get; }
    public MemeSourceKind Sources { get; }
    /// <summary>真实效果的显式行动来源；预览为空，处理器不必依赖调用时的全局作用域。</summary>
    public BattleActionContext Action { get; }
    public bool IsRelay { get; } // 节点传播只投递效果，不再次触发范围传播。
    public MemeEffectContext(PieceController actor, PieceController target, MemeDefinition meme, MemeSourceKind sources,
        BattleActionContext action = null, bool isRelay = false)
    { Actor = actor; Target = target; Meme = meme; Sources = sources; Action = action; IsRelay = isRelay; }
}

/// <summary>自定义模因效果入口；CanApply 必须只读，Apply 不得重新判定词条概率。</summary>
public interface IMemeEffectHandler
{
    bool CanApply(MemeEffectContext context, MemeEffectDefinition effect);
    void Apply(MemeEffectContext context, MemeEffectDefinition effect);
}

/// <summary>由 BattleManager 持有，连接存档装配、纯规则判定和实际 Buff 效果。</summary>
public sealed class MemeService
{
    private readonly BattleManager battle;
    private readonly MemeResolver resolver;
    private readonly Dictionary<string, IMemeEffectHandler> handlers = new(StringComparer.Ordinal);
    /// <summary>本关教学可临时访问目标词条，永久解锁档案不因此改变。</summary>
    public MemeProgress EquipmentProgress => battle.Training != null
        ? battle.Training.EquipmentProgress(GM.Ins?.PLAYERPROFILE?.memeProgress) : GM.Ins?.PLAYERPROFILE?.memeProgress;
    public MemeCatalogSO Catalog => battle.memeCatalog != null ? battle.memeCatalog : GM.Ins?.DM?.MemeCatalog;

    /// <summary>完成单个词条判定和效果提交后通知；预览不发送该事件。</summary>
    public event Action<MemeEffectContext, MemeAttempt> AttemptResolved;

    public MemeService(BattleManager battle, Func<int, bool> rollPercent = null)
    {
        this.battle = battle ?? throw new ArgumentNullException(nameof(battle));
        resolver = new MemeResolver(rollPercent ?? (chance => BattleRandom.Range(0, 100) < chance));
        handlers.Add(TimedMemeStatusService.CellHandler, battle.timedMemeStatuses.CreateHandler(TimedMemeStatusService.CellHandler));
        handlers.Add(TimedMemeStatusService.HeatHandler, battle.timedMemeStatuses.CreateHandler(TimedMemeStatusService.HeatHandler));
        foreach (var id in new[] { TimedMemeStatusService.ParalysisHandler, TimedMemeStatusService.ViolenceHandler,
            TimedMemeStatusService.InversionHandler, TimedMemeStatusService.DragonHandler })
            handlers.Add(id, battle.timedMemeStatuses.CreateHandler(id));
    }

    /// <summary>注册复杂行为处理器；重复编号会拒绝，防止悄悄替换本场规则。</summary>
    public bool RegisterEffectHandler(string id, IMemeEffectHandler handler)
    {
        if (string.IsNullOrWhiteSpace(id) || handler == null || handlers.ContainsKey(id)) return false;
        handlers.Add(id, handler);
        return true;
    }

    /// <summary>读取当前装配与固有来源，合并重复词条；不解锁、不占用额外自由槽位。</summary>
    public MemeActionContext BeginAction(PieceController actor, SkillPack skill, bool isReaction = false, bool isPreview = false)
    {
        var sources = new List<MemeSource>();
        if (actor == null || skill == null) return new MemeActionContext(sources, isReaction, isPreview ? null : new BattleActionContext(actor, skill, isReaction));
        var progress = EquipmentProgress;
        var slots = actor.playerData?.memeSlots;
        if (slots != null)
            for (int i = 0; i < Math.Min(slots.Length, MemeEquipment.SlotCount); i++)
                if (progress != null && progress.IsUnlocked(slots[i])) sources.Add(new MemeSource(slots[i], MemeSourceKind.Equipped));
        AddSources(sources, actor.pieceData?.innateMemeIds, MemeSourceKind.Innate);
        AddSources(sources, skill.memeIds, MemeSourceKind.Skill);
        if (actor.playerData != null)
            foreach (var component in ComponentEquipment.Equipped(actor.playerData))
                AddSources(sources, component.memeIds, MemeSourceKind.Component);
        return new MemeActionContext(sources, isReaction, isPreview ? null : new BattleActionContext(actor, skill, isReaction));
    }

    /// <summary>已命中或已完成支援的目标结算。多目标攻击可推迟节点传播，最后统一调用 FlushRelays。</summary>
    public IReadOnlyList<MemeAttempt> ResolveTarget(PieceController actor, PieceController target, SkillPack skill,
        CheckResult check, MemeActionContext action, bool deferRelay = false)
    {
        var attempts = ProcessTarget(actor, target, skill, check, action, false);
        if (!deferRelay) FlushRelays(action);
        return attempts;
    }

    /// <summary>同一技能的直接伤害全部完成后再传播，避免后结算的伤害立刻解除刚传递的暴力或逆转。</summary>
    public void FlushRelays(MemeActionContext action)
    {
        var pending = action?.PendingRelays;
        if (pending == null) return;
        action.PendingRelays = null;
        foreach (var entry in pending)
        {
            var context = entry.Effect;
            var target = context.Target;
            // 范围以命中时为准，死亡、换阵营或重建的对象不接收旧生命的效果。
            if (!BattleManager.IsSpeedParticipant(target) || target.isPlayerPiece ||
                target.BattleLifeVersion != entry.Life) continue;
            ApplyEffects(context);
            AttemptResolved?.Invoke(context, new MemeAttempt(context.Meme.id, context.Sources, MemeOutcome.Applied, 100f));
        }
    }

    /// <summary>只读列出目标门槛、免疫和触发概率；概率以技能成功命中或支援完成为前提。</summary>
    public IReadOnlyList<MemeAttempt> PreviewTarget(PieceController actor, PieceController target, SkillPack skill,
        CheckResult check = CheckResult.None, bool isReaction = false)
    {
        return ProcessTarget(actor, target, skill, check, BeginAction(actor, skill, isReaction, isPreview: true), true);
    }

    /// <summary>当前可控角色确认换装时调用；外部接管期间仅持有者可提交，失败不替换槽位。</summary>
    public bool TryEquipInBattle(PieceController actor, IReadOnlyList<int> slots, out string error, UnityEngine.Object owner = null)
    {
        error = null;
        if (actor == null || actor.playerData == null || !actor.isPlayerPiece || !battle.CanControlPiece(actor) ||
            battle.PlayerController == null || !battle.PlayerController.pieces.Contains(actor) || actor.IsUsingSkill ||
            battle.HasExternalPlayerControl && !battle.IsPlayerControlOwner(owner))
        { error = "当前角色不能配置模因"; return false; }
        if (battle.Training?.AllowsEquipment(actor, slots) == false) { error = "请按教学装备屠龙术，保留其他槽位。"; return false; }
        var progress = EquipmentProgress;
        if (!MemeEquipment.Validate(Catalog, progress, slots, out error)) return false;
        if (MemeEquipment.SameSlots(actor.playerData.memeSlots, slots)) { error = "模因配置没有变化"; return false; }
        // 先快照整套配置，再调用已有费用入口；行动中断保留其正常扣费语义。
        var replacement = MemeEquipment.CopySlots(slots);
        if (!actor.unitAttrCenter.CostMP(MemeEquipment.BattleEquipCost, true))
        { error = "行动点不足或配置行动被状态中断"; return false; }
        actor.playerData.memeSlots = replacement;
        battle.Training?.OnMemeEquipped(actor);
        return true;
    }

    /// <summary>接管期间可点选己方装置传递攻击词条。只开放单体主动攻击，范围误伤和普通友军不参与。</summary>
    internal static bool IsTakeoverRelay(PieceController actor, PieceController target, SkillPack skill) =>
        target is SceneBattleDevice device && device != null && device.TakeoverTurnsRemaining > 0 && device.isPlayerPiece &&
        device.isActiveAndEnabled && !device.isDead && actor != null && actor.isPlayerPiece && actor != device &&
        skill?.target == SkillTarget.Enemy && skill.attackPacks?.Count > 0 && !skill.hackDevice;

    /// <summary>瞄准时只检查可能生效的来源，不掷骰或施加状态。</summary>
    internal bool CanTargetRelay(PieceController actor, PieceController target, SkillPack skill)
    {
        if (!IsTakeoverRelay(actor, target, skill) || actor.isDead || !BattleRelations.CanInitiateAttack(actor) ||
            !BuffManager.CanTarget(actor, target)) return false;
        var predicted = skill.isRecognitionCheck ? CheckResult.DamageIncreased : CheckResult.None;
        foreach (var attempt in PreviewTarget(actor, target, skill, predicted))
            if (attempt.Outcome == MemeOutcome.Eligible) return true;
        return false;
    }

    private IReadOnlyList<MemeAttempt> ProcessTarget(PieceController actor, PieceController target, SkillPack skill,
        CheckResult check, MemeActionContext action, bool preview)
    {
        var attempts = new List<MemeAttempt>();
        if (actor == null || actor.isDead || target == null || target.isDead || skill == null || action == null) return attempts;
        var catalog = Catalog;
        bool relayOnly = IsTakeoverRelay(actor, target, skill);
        foreach (var source in action.Sources)
        {
            var meme = catalog != null ? catalog.GetDefinition(source.Id) : null;
            var context = new MemeEffectContext(actor, target, meme, source.Kind,
                preview ? null : action.EnsureAction(actor, skill));
            var targetContext = BuildTarget(actor, target, skill, check, source.Id);
            MemeOutcome outcome = resolver.Preview(meme, targetContext, action);
            if (!relayOnly && outcome == MemeOutcome.Eligible && !CanApply(context)) outcome = MemeOutcome.UnsupportedEffect;
            if (!preview && outcome == MemeOutcome.Eligible)
            {
                outcome = resolver.Resolve(meme, targetContext, action);
                if (outcome == MemeOutcome.Applied)
                {
                    QueueCommandRelay(context, skill, check, action);
                    if (!relayOnly) ApplyEffects(context);
                }
            }
            int chance = meme == null ? 0 : Math.Max(0, Math.Min(100, meme.chancePercent));
            int resistance = Math.Max(0, Math.Min(100, targetContext.resistancePercent));
            var attempt = new MemeAttempt(source.Id, source.Kind, outcome, chance * (100 - resistance) / 100f);
            attempts.Add(attempt);
            if (!preview) AttemptResolved?.Invoke(context, attempt);
            if (actor.isDead || target.isDead) break;
        }
        return attempts.AsReadOnly();
    }

    private void QueueCommandRelay(MemeEffectContext source, SkillPack skill, CheckResult check, MemeActionContext action)
    {
        if (!source.Actor.isPlayerPiece) return;
        var device = source.Target as SceneBattleDevice;
        CommandAura aura = null;
        if (!IsTakeoverRelay(source.Actor, source.Target, skill))
        {
            if (source.Target.isPlayerPiece || !source.Target.TryGetComponent(out aura) || !aura.RelaysMemes) return;
        }

        // 在麻痹、阵营逆转或击退改变节点状态前快照范围。仅本次传递开放跨身体类型资格。
        var meme = source.Meme;
        foreach (var target in battle.SpeedParticipants())
        {
            if (target == source.Target || target.isPlayerPiece || target.gameObject.scene != source.Target.gameObject.scene ||
                !(device != null ? device.Contains(target.transform.position) : aura.Contains(target.transform.position))) continue;
            var candidate = BuildTarget(source.Actor, target, skill, check, meme.id);
            candidate.networkLinked = true;
            // 沿用标签和完全免疫门槛，已成功的词条不再重掷。
            if (resolver.Evaluate(meme, candidate, action.IsReaction) != MemeOutcome.Eligible) continue;
            var relay = new MemeEffectContext(source.Actor, target, meme, source.Sources, source.Action, isRelay: true);
            if (!CanApply(relay) || !action.TryClaimEffect(candidate.targetId, meme.id)) continue;
            action.PendingRelays ??= new();
            action.PendingRelays.Add((relay, target.BattleLifeVersion));
        }
    }

    private static MemeTargetContext BuildTarget(PieceController actor, PieceController target, SkillPack skill, CheckResult check, int id)
    {
        bool relayOnly = IsTakeoverRelay(actor, target, skill);
        return new MemeTargetContext
        {
            targetId = target.GetInstanceID(), bodyType = target.pieceData?.memeBodyType ?? MemeBodyType.None,
            tags = target.pieceData?.memeTargetTags, networkLinked = relayOnly || target.MemeState.NetworkLinked,
            friendly = skill.attackPacks != null && skill.attackPacks.Count > 0
                ? !relayOnly && !BattleRelations.CanAttack(actor, target) : BattleRelations.CanSupport(actor, target),
            trigger = skill.attackPacks != null && skill.attackPacks.Count > 0 ? MemeTrigger.AttackHit : MemeTrigger.SupportResolved,
            recognitionPassed = skill.isRecognitionCheck && (check == CheckResult.DamageIncreased || check == CheckResult.MustCrit),
            resistancePercent = target.pieceData?.permanentMemeImmunities?.Contains(id) == true
                ? 100 : target.MemeState.GetResistance(id)
        };
    }

    private bool CanApply(MemeEffectContext context)
    {
        foreach (var effect in context.Meme.effects)
        {
            if (effect.kind == MemeEffectKind.Buff)
            {
                if (battle.buffManager == null || context.Target.unitAttrCenter == null) return false;
            }
            else if (!handlers.TryGetValue(effect.handlerId, out var handler) || !handler.CanApply(context, effect)) return false;
        }
        return true;
    }

    private void ApplyEffects(MemeEffectContext context)
    {
        foreach (var effect in context.Meme.effects)
        {
            if (context.Target.isDead) break;
            if (effect.kind == MemeEffectKind.Buff)
                battle.buffManager.AddBuff(context.Target.unitAttrCenter, effect.buffType, effect.stacks, effect.barrierHealth, effect.retaliationTurns,
                    context.Actor, context.Action?.Skill, context.Meme.displayName);
            else handlers[effect.handlerId].Apply(context, effect);
        }
    }

    private static void AddSources(List<MemeSource> sources, IEnumerable<int> ids, MemeSourceKind kind)
    {
        if (ids == null) return;
        foreach (int id in ids) sources.Add(new MemeSource(id, kind));
    }
}
