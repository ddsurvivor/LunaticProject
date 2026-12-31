using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.AI;

public enum PlayerBattleCommandKind
{
    [LabelText("移动")] Move,
    [LabelText("近战攻击")] Melee,
    [LabelText("远程攻击")] Ranged,
    [LabelText("施放技能")] Skill,
    [LabelText("装填")] Reload,
    [LabelText("攀爬")] Climb,
    [LabelText("结束行动")] EndTurn,
    [LabelText("场景交互")] Interact
}
public enum BattleCommandResult { Rejected, Executed, Interrupted }

public struct PlayerBattleCommand
{
    public PlayerBattleCommandKind kind;
    public Vector3 position;
    public SkillPack skill;
    public LadderArea ladder;
    public InteractArea interaction;
    public bool showRecognition;
}

public partial class PieceController
{
    /// <summary>供战斗管理器转发已授权命令；实际费用和动画共用玩家操作的正式流程。</summary>
    internal BattleCommandResult ExecutePlayerCommand(PlayerBattleCommand command)
    {
        var battle = BattleScene.Ins.BM;
        ActionType requested = command.kind == PlayerBattleCommandKind.Move ? ActionType.Move : command.kind == PlayerBattleCommandKind.Melee ? ActionType.MeleeAttack :
            command.kind == PlayerBattleCommandKind.Ranged ? ActionType.RangedAttack : command.kind == PlayerBattleCommandKind.Skill ? ActionType.Skill :
            command.kind == PlayerBattleCommandKind.Reload ? ActionType.Reload : command.kind == PlayerBattleCommandKind.Climb ? ActionType.Climb :
            command.kind == PlayerBattleCommandKind.Interact ? ActionType.Interact : ActionType.Wait;
        if (battle.Training?.AllowsAction(this, requested) == false) return BattleCommandResult.Rejected;
        if (command.kind == PlayerBattleCommandKind.Climb || command.kind == PlayerBattleCommandKind.Interact)
            return ExecuteInteraction(command.kind == PlayerBattleCommandKind.Climb ? command.ladder : command.interaction);
        bool unlocked = availableActions != null && (availableActions.Contains(requested) ||
            command.kind == PlayerBattleCommandKind.Reload && availableActions.Contains(ActionType.RangedAttack) ||
            command.kind == PlayerBattleCommandKind.Climb && availableActions.Contains(ActionType.Move));
        if (command.kind != PlayerBattleCommandKind.EndTurn && !unlocked) return BattleCommandResult.Rejected;
        if (float.IsNaN(command.position.x) || float.IsInfinity(command.position.x) || float.IsNaN(command.position.y) || float.IsInfinity(command.position.y) ||
            float.IsNaN(command.position.z) || float.IsInfinity(command.position.z)) return BattleCommandResult.Rejected;
        int beforeAP = unitAttrCenter.CurMovePoint;
        BattleCommandResult PaidFailure() => unitAttrCenter.CurMovePoint != beforeAP || isDead
            ? BattleCommandResult.Interrupted : BattleCommandResult.Rejected;
        if (command.kind == PlayerBattleCommandKind.EndTurn)
        {
            battle.ClearMoveUndo();
            unitAttrCenter.SetMovePoint(0);
            isIdle = true;
            if (!battle.IsBurstActor(this)) battle.ChangeTurn();
            return BattleCommandResult.Executed;
        }
        if (command.kind == PlayerBattleCommandKind.Reload)
        {
            if (unitAttrCenter.MaxAmmoCount <= 0 || unitAttrCenter.AmmoCount >= unitAttrCenter.MaxAmmoCount) return BattleCommandResult.Rejected;
            if (!unitAttrCenter.CostMP(ActionType.Reload)) return PaidFailure();
            ReloadAmmo();
            return BattleCommandResult.Executed;
        }
        if (command.kind == PlayerBattleCommandKind.Move)
        {
            if (!battle.moveManager.TryGetAIMoveDestination(gameObject, command.position, unitAttrCenter.MoveRange,
                out var destination, out _, true) || Vector3.Distance(transform.position, destination) < 0.2f) return BattleCommandResult.Rejected;
            var ownAgent = GetComponent<NavMeshAgent>();
            float radius = ownAgent != null ? ownAgent.radius : 0.5f;
            foreach (var other in battle.SpeedParticipants())
            {
                if (other == this || Mathf.Abs(other.transform.position.y - destination.y) > 1f) continue;
                var otherAgent = other.GetComponent<NavMeshAgent>();
                float clearance = radius + (otherAgent != null ? otherAgent.radius : 0.5f);
                if (Vector3.Distance(other.transform.position, destination) < clearance) return BattleCommandResult.Rejected;
            }
            if (battle.Training?.AllowsMoveDestination(this, destination) == false) return BattleCommandResult.Rejected;
            if (!unitAttrCenter.CostMP(ActionType.Move)) return PaidFailure();
            StartDrag();
            CheckFace(destination - transform.position);
            StartMove();
            if (battle.moveManager.ExecuteMove(gameObject, StopMove, destination) <= 0f) { StopMove(); return BattleCommandResult.Interrupted; }
            return BattleCommandResult.Executed;
        }
        bool special = command.kind == PlayerBattleCommandKind.Skill;
        bool ranged = command.kind == PlayerBattleCommandKind.Ranged;
        if (!special && !ranged && command.kind != PlayerBattleCommandKind.Melee) return BattleCommandResult.Rejected;
        var skill = special ? command.skill : ranged ? pieceData?.RangedAttack : pieceData?.MeleeAttack;
        if (special && skill?.IsOrbitalStrike == true) return TryRequestOrbitalStrike(skill, command.position);
        if (skill == null || BattleRelations.IsOffensive(skill) && !BattleRelations.CanInitiateAttack(this) || special && !availableSkills.Contains(skill) || ranged && unitAttrCenter.AmmoCount <= 0) return BattleCommandResult.Rejected;
        Vector3 position = BattleRangeRules.ClampPosition(this, skill, command.position);
        if ((skill.isDelaySkill || skill.target == SkillTarget.Area) &&
            !BattleRangeRules.HasClearShot(this, skill, transform.position, position)) return BattleCommandResult.Rejected;
        var targets = SkillTargeting.Query(this, skill, position);
        if (targets.Count == 0 && skill.target != SkillTarget.Area && skill.target != SkillTarget.Self) return BattleCommandResult.Rejected;
        var action = special ? ActionType.Skill : ranged ? ActionType.RangedAttack : ActionType.MeleeAttack;
        if (battle.Training?.AllowsAttack(this, action, targets) == false) return BattleCommandResult.Rejected;
        if (!(special ? unitAttrCenter.TryCostSkill(skill) : unitAttrCenter.CostMP(action))) return PaidFailure();
        // 付费自伤可能解除行为状态，提交后再次校验当前关系，避免按旧敌我关系出手。
        // 地面技能的预览名单只用于提示，实际受益者在落点重新查询。
        if (skill.target != SkillTarget.Area && targets.Count > 0 &&
            !targets.Exists(t => SkillTargeting.IsValid(this, t, skill))) return BattleCommandResult.Interrupted;
        if (ranged) unitAttrCenter.CostAmmo();
        _isAttacking = _isUsingSkill = isUsingOrder = false;
        rangeUI?.CloseRange();
        if (special && skill.isDelaySkill)
        {
            battle.RestoreDelaySkill(this, skill, position);
            NotifySkillUsed(skill);
            return BattleCommandResult.Executed;
        }
        bool recognition = special && skill.isRecognitionCheck && targets.Count > 0;
        CheckResult check = recognition ? battle.diceCheckManager.ModeRecognitionCheck(this, targets[0], command.showRecognition) : CheckResult.None;
        BeginCombatAction(skill, targets, position, action, special ? PieceDisplayState.Skill : ranged ? PieceDisplayState.Shoot : PieceDisplayState.Attack,
            check: check, waitForRecognition: recognition && command.showRecognition);
        if (special) NotifySkillUsed(skill);
        return BattleCommandResult.Executed;
    }

    private BattleCommandResult TryRequestOrbitalStrike(SkillPack skill, Vector3 point)
    {
        // 菜单与外部命令从同一处提交。锁定地面坐标，落弹前允许敌人离开或进入范围。
        var support = BattleScene.Ins.BM.OrbitalSupport;
        if (support == null || !SkillAvailable(skill) ||
            !BattleRangeRules.CanReach(this, skill, transform.position, point)) return BattleCommandResult.Rejected;
        int ap = unitAttrCenter.CurMovePoint;
        if (!unitAttrCenter.TryCostSkill(skill))
            return ap == unitAttrCenter.CurMovePoint ? BattleCommandResult.Rejected : BattleCommandResult.Interrupted;
        _isAttacking = _isUsingSkill = isUsingOrder = false;
        rangeUI?.CloseRange();
        support.Schedule(this, point);
        NotifySkillUsed(skill);
        return BattleCommandResult.Executed;
    }

    /// <summary>玩家UI和外部控制共用的场景交互；校验当前行动、费用及楼梯落点后才提交。</summary>
    public BattleCommandResult TryInteract(InteractArea area, UnityEngine.Object owner = null)
    {
        var battle = BattleScene.Ins?.BM;
        if (battle == null || !isPlayerPiece || !battle.PlayerController.pieces.Contains(this) ||
            battle.HasExternalPlayerControl && !battle.IsPlayerControlOwner(owner)) return BattleCommandResult.Rejected;
        return ExecuteInteraction(area);
    }

    /// <summary>移动权限允许使用场景楼梯，同时兼容旧关卡单独授权攀爬。</summary>
    internal bool HasClimbAction => availableActions != null &&
        (availableActions.Contains(ActionType.Move) || availableActions.Contains(ActionType.Climb));

    /// <summary>只读检查交互区域和费用，楼梯还检查入口阻挡、出口导航及棋子占位。</summary>
    public bool CanInteract(InteractArea area, out string reason)
    {
        reason = null;
        var battle = BattleScene.Ins?.BM;
        if (battle == null || !battle.CanControlPiece(this)) { reason = "当前棋子不可行动"; return false; }
        if (area == null || !area.isActiveAndEnabled || !area.ableToTrigger) { reason = "交互对象已失效"; return false; }
        if (area is BombArea) { reason = "请在技能中选择轨道轰炸"; return false; }
        if (area is FogArea fog && fog.Fade != null) { reason = "门雾正在开启"; return false; }
        var action = area is LadderArea ? ActionType.Climb : ActionType.Interact;
        if (action == ActionType.Climb && !HasClimbAction)
        { reason = "尚未解锁攀爬行动"; return false; }
        if (battle.Training?.AllowsAction(this, action) == false || unitAttrCenter.GetBuffStacks(BuffType.Stun) > 0 ||
            action == ActionType.Climb && unitAttrCenter.GetBuffStacks(BuffType.Bind) > 0)
        { reason = "教学或状态禁止交互"; return false; }
        if (!ActionResourceCost.Query(this, action).CanPay(unitAttrCenter)) { reason = "交互资源不足"; return false; }
        if (area is LadderArea ladder) return TryGetPlayerLadderLanding(ladder, out _, out reason);
        if (area is FogArea door && door.HasInteractionZone)
        {
            if (door.ContainsPlayer(transform.position)) return true;
            reason = "请进入本层已开放的门前交互框";
            return false;
        }
        foreach (var collider in Physics.OverlapSphere(transform.position, 3f))
            if (collider.GetComponent<InteractArea>() == area && Mathf.Abs(collider.ClosestPoint(transform.position).y - transform.position.y) < 1f)
                return true;
        reason = "未进入本层交互区域";
        return false;
    }

    /// <summary>按玩家黄框或原端点偏移计算楼梯落点，不移动 Agent。不可达或被占用时拒绝。</summary>
    public bool TryGetPlayerLadderLanding(LadderArea ladder, out Vector3 landing, out string reason)
    {
        landing = default;
        reason = "楼梯入口或出口不可达";
        var agent = GetComponent<NavMeshAgent>();
        if (ladder == null || !ladder.isActiveAndEnabled || !ladder.ableToTrigger || ladder.upPos == null || ladder.downPos == null ||
            agent == null || !gameObject.activeInHierarchy) return false;
        bool upper = Mathf.Abs(transform.position.y - ladder.upPos.position.y) < 1f;
        var entry = upper ? ladder.upPos.position : ladder.downPos.position;
        var exit = upper ? ladder.downPos.position : ladder.upPos.position;
        if (Mathf.Abs(transform.position.y - entry.y) >= 1f) return false;
        if (ladder.HasPlayerZones)
        {
            if (!ladder.TryMapPlayerZone(transform.position, out landing)) { reason = "未进入本层攀爬区域"; return false; }
        }
        else
        {
            if (!ladder.ContainsPlayer(transform.position)) return false;
            var offset = transform.position - entry;
            offset.y = 0f;
            landing = exit + offset;
        }
        var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
        // 静止玩家的Agent可被移动管理器停用，只读查询不能临时启用它。
        if (!NavMesh.SamplePosition(transform.position, out var startHit, .1f, filter) ||
            !NavMesh.SamplePosition(entry, out var entryHit, .75f, filter) || Mathf.Abs(entryHit.position.y - entry.y) > .75f ||
            NavMesh.Raycast(startHit.position, entryHit.position, out _, filter)) return false;
        if (ladder.HasPlayerZones)
        {
            if (!NavMesh.SamplePosition(exit, out var exitHit, .75f, filter)) return false;
            bool Reachable(Vector3 point, out NavMeshHit hit) =>
                NavMesh.SamplePosition(point, out hit, .15f, filter) && Mathf.Abs(hit.position.y - exit.y) <= .75f &&
                ladder.TryMapPlayerZone(hit.position, out _) && !NavMesh.Raycast(exitHit.position, hit.position, out _, filter);

            // 黄框外沿可能越出烘焙网格。只向框内短距收回，不跨墙、不绕过下方的占位检查。
            float inset = 0f;
            NavMeshHit landingHit;
            while (!Reachable(landing, out landingHit))
            {
                inset += .5f;
                if (inset > 2f || !ladder.TryMapPlayerZone(transform.position, out landing, inset)) return false;
            }
            landing = landingHit.position;
        }
        else if (!NavMesh.SamplePosition(landing, out var originalHit, .1f, filter) ||
            Vector3.Distance(originalHit.position, landing) > .1f) return false;
        foreach (var other in BattleScene.Ins.BM.SpeedParticipants())
        {
            if (other == this || Mathf.Abs(other.transform.position.y - landing.y) >= 1f) continue;
            var otherAgent = other.GetComponent<NavMeshAgent>();
            if (Vector3.Distance(other.transform.position, landing) < agent.radius + (otherAgent != null ? otherAgent.radius : .5f))
            { reason = "楼梯出口被占用"; return false; }
        }
        reason = null;
        return true;
    }

    private BattleCommandResult ExecuteInteraction(InteractArea area)
    {
        if (!CanInteract(area, out _)) return BattleCommandResult.Rejected;
        int before = unitAttrCenter.CurMovePoint;
        var action = area is LadderArea ? ActionType.Climb : ActionType.Interact;
        if (!unitAttrCenter.CostMP(action)) return unitAttrCenter.CurMovePoint != before || isDead ? BattleCommandResult.Interrupted : BattleCommandResult.Rejected;
        // 付费可能触发状态和生命变化，不能把已中断动作继续交给交互对象。
        if (isDead || area == null || !area.isActiveAndEnabled || !area.ableToTrigger) return BattleCommandResult.Interrupted;
        BattleScene.Ins.BM.ClearMoveUndo();
        if (area is LadderArea ladder)
            return ladder.TryClimb(this) ? BattleCommandResult.Executed : BattleCommandResult.Interrupted;
        area.TriggerAction(this);
        return BattleCommandResult.Executed;
    }
}
