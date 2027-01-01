using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 关卡ai敌人总管理器
/// </summary>
public partial class AIController : PlayerController
{
    [Header("敌人解锁顺序")]
    /// <summary>
    /// 战争迷雾管理
    /// </summary>
    public FogController fogController;

    // 增援波次管理
    public WaveController waveController;

    // 地图寻路管理器
    public MapController mapController;


    private float _timer;
    private float _actionInterval = 2.0f; // 每个动作之间的间隔时间

    [SerializeField] private bool realTimeMode;
    private int _lastActedIndex = -1;
    private float _realTimeInterval = 0.8f;
    [SerializeField]
    private RealtimeActionManager RAM;

    public void OnScanFog(GameObject fog)
    {
        if (fogController == null)
        {
            return;
        }

        if (fogController.enemyPiecesDict.ContainsKey(fog))
        {
            foreach (var piece in fogController.enemyPiecesDict[fog])
            {
                piece.isActived = true;
                piece.gameObject.SetActive(true);
                piece.StartNormalAttack(true);
            }
        }
    }

    private int lastWaveRound = -1;

    /// <summary>恢复世界轮记录并清理已放弃回合的决策缓存，由调度器重新开启行动。</summary>
    internal Action CaptureTurnState()
    {
        int round = lastWaveRound;
        return () =>
        {
            lastWaveRound = round; _timer = 0; isInTurn = false;
            pendingAttacks.Clear(); retreatAfterShot.Clear(); previousPositions.Clear(); woundedAttackDone.Clear(); healedThisTurn.Clear();
        };
    }

    public override void TurnStart()
    {
        if (BattleScene.Ins.BM.ActivePiece is EnemyController enemy) BeginEnemyPieceTurn(enemy);
    }

    /// <summary>开启当前敌人的个人回合，清空上次决策缓存并初始化本角色的攻击选择。</summary>
    public void BeginEnemyPieceTurn(EnemyController enemy)
    {
        pendingAttacks.Clear();
        retreatAfterShot.Clear();
        previousPositions.Clear();
        woundedAttackDone.Clear();
        healedThisTurn.Clear();
        _timer = 0f;
        isInTurn = true;
        OnTurnStart?.Invoke();
        enemy.StartNormalAttack(true);
    }

    /// <summary>由速度调度器刷新敌人唤醒及增援；同一标准时间轮只刷新一次增援。</summary>
    public void RefreshSpeedTurnWorld()
    {
        if (fogController != null)
            foreach (var pair in fogController.enemyPiecesDict)
                if (!pair.Key.gameObject.activeInHierarchy)
                    foreach (var piece in pair.Value)
                        if (piece != null && !piece.isDead && !piece.isActived)
                        {
                            piece.isActived = true;
                            piece.gameObject.SetActive(true);
                        }
        int round = BattleScene.Ins.BM.TunrNumber;
        if (waveController != null && lastWaveRound != round)
        {
            lastWaveRound = round;
            waveController.RefreshEnemies(round);
        }
    }

    public void Update()
    {
        if (BattleScene.Ins != null && BattleScene.Ins.TM != null && BattleScene.Ins.TM.IsPaused) return;
        var battle = BattleScene.Ins.BM;
        if (UpdateBehaviorControl(battle)) return;
        if (battle.Training?.BlocksTurnAdvance == true || battle.AppleTraining?.AlarmPending == true || battle.BurstInputPending || !isInTurn || !battle.SpeedTurnsActive || battle.HasCombatPresentation || battle.moveManager.IsMoving) return;
        if (!(battle.ActivePiece is EnemyController enemy)) return;
        _timer += Time.deltaTime;
        if (_timer < _actionInterval) return;
        _timer = 0f;
        if (!BattleManager.IsSpeedParticipant(enemy) || enemy.unitAttrCenter.CurMovePoint <= 0 ||
            !EnemyActionSelect(enemy, CheckEnemyTarget(enemy))) battle.ChangeTurn();
    }

    private sealed class AttackPlan
    {
        public PieceController Target;
        public SkillPack Skill;
        public ActionType Action;
        public EnemyStrategy Strategy;
        public IEnemyExplosiveTarget Explosive;
        public bool Support; // 回复计划使用友军合法性和范围规则。
    }

    private struct MoveCandidate
    {
        public Vector3 Position;
        public float PathLength;
        public float Score;
    }

    private readonly Dictionary<EnemyController, AttackPlan> pendingAttacks = new();
    private readonly HashSet<EnemyController> retreatAfterShot = new();
    private readonly Dictionary<EnemyController, Vector3> previousPositions = new();
    private bool actionAttempted;
    private const int PositionSamples = 24;
    private const float MinimumMove = 0.4f;

    /// <summary>每次只执行一个动作；移动中的棋子完成导航后再继续攻击计划。</summary>
    private bool EnemyActionSelect(EnemyController aiPiece, PieceController target)
    {
        actionAttempted = false;
        if (aiPiece == null || aiPiece.isDead || !aiPiece.isActived ||
            aiPiece.unitAttrCenter.GetBuffStacks(BuffType.Stun) != 0) return false;

        var strategy = aiPiece.ResolveStrategy();
        if (pendingAttacks.TryGetValue(aiPiece, out var oldPlan) && !oldPlan.Strategy.Matches(strategy))
        {
            pendingAttacks.Remove(aiPiece);
            retreatAfterShot.Remove(aiPiece);
        }
        if (!EnemyBehaviorRules.IsShooter(strategy.Action)) retreatAfterShot.Remove(aiPiece);

        SelectEnemySkills(aiPiece);

        // 关卡专用撤退不受通用治疗和残血撤离接管。
        if (strategy.Action == EnemyAIType.Special)
        {
            var retreat = aiPiece.GetComponent<RetreatWin>();
            if (retreat == null || retreat.targetPoint == null) return false;
            if (TryApproach(aiPiece, retreat.targetPoint.position, 0.5f))
            {
                DOVirtual.DelayedCall(1f, () => { if (retreat != null) retreat.CheckTargetReached(); });
                return true;
            }
            retreat.CheckTargetReached();
            return actionAttempted;
        }
        if (TryBehaviorRecovery(aiPiece) || TryHealingPriority(aiPiece, strategy)) return true;
        if (TryRangeBarrier(aiPiece)) return true;
        if (EnemyBehaviorRules.ShouldFlee(aiPiece))
        {
            if (CanSkirmishWhenWounded(aiPiece, strategy))
                return TryWoundedSkirmish(aiPiece, target, strategy);
            pendingAttacks.Remove(aiPiece);
            if (!woundedAttackDone.Contains(aiPiece) && TryWoundedAttack(aiPiece, target, strategy)) return true;
            // 黑衣人即使被切到纯近战策略，也不再把场地边缘当目的地。
            return aiPiece.pieceData?.pieceId != BlackSuitId && TryFleeToEdge(aiPiece);
        }
        if (!IsValidTarget(aiPiece, target)) return false;

        // 未触发紧急回复或撤离时，继续已经承诺的移动后攻击。
        if (pendingAttacks.TryGetValue(aiPiece, out var pending))
        {
            pendingAttacks.Remove(aiPiece);
            if ((pending.Support ? IsSupportTarget(aiPiece, pending.Target, pending.Skill) : IsValidTarget(aiPiece, pending.Target)) &&
                (TryAttackPlan(aiPiece, pending) || actionAttempted)) return true;
        }

        if (EnemyBehaviorRules.IsDesignMode(strategy.Action))
            return TryDesignAttack(aiPiece, target, strategy, true);

        if (TryCreateExplosivePlan(aiPiece, out var explosivePlan) &&
            (TryAttackPlan(aiPiece, explosivePlan) || actionAttempted)) return true;
        if ((aiPiece.navigate || aiPiece.CanFlyBetweenFloors) && Mathf.Abs(target.transform.position.y - aiPiece.transform.position.y) > 1f &&
            !CanUseCurrentLayerAttack(aiPiece, target))
            return TryPursueAcrossFloors(aiPiece, target.transform.position);

        // 3. 射击型先开火，再寻找安全的侧向/斜向撤离点。
        if (strategy.Action == EnemyAIType.Shoot)
        {
            if (retreatAfterShot.Remove(aiPiece) &&
                (TryRetreat(aiPiece, target.transform.position, aiPiece.GetRange(false)) || actionAttempted))
                return true;
            if (TryAttackPlan(aiPiece, NormalPlan(aiPiece, target, true)) || actionAttempted) return true;
            return TryApproachForAttack(aiPiece, target, aiPiece.pieceData.RangedAttack);
        }

        // 4. 技能型未触发或无法施放时按混合型处理。
        if (strategy.Action == EnemyAIType.SkillUser &&
            (TryModeSkill(aiPiece, target, null, false, true) || actionAttempted)) return true;

        // 5. 混合型优先本回合能完成的近战，再考虑射击，最后接近目标。
        if (TryAttackPlan(aiPiece, NormalPlan(aiPiece, target, false)) || actionAttempted) return true;
        if (TryAttackPlan(aiPiece, NormalPlan(aiPiece, target, true)) || actionAttempted) return true;
        return TryApproachForAttack(aiPiece, target, aiPiece.pieceData.MeleeAttack ?? aiPiece.pieceData.RangedAttack);
    }

    private bool TryRangeBarrier(EnemyController piece)
    {
        var skill = decisionSkills.FirstOrDefault(s => s?.skillEffects?.Contains(SkillEffect.RangeBarrier) == true);
        if (skill == null || !piece.SkillAvailable(skill) || piece.unitAttrCenter.CurMovePoint < piece.unitAttrCenter.GetSkillAPCost(skill) || piece.IsPerformingAction) return false;
        actionAttempted = true;
        if (piece.unitAttrCenter.TryCostSkill(skill))
        {
            piece.StartSkillAttack(skill);
            piece.CastSupportSkill(piece, skill);
        }
        return true;
    }

    private static AttackPlan NormalPlan(EnemyController piece, PieceController target, bool ranged)
    {
        return new AttackPlan
        {
            Target = target,
            Skill = ranged ? piece.pieceData.RangedAttack : piece.pieceData.MeleeAttack,
            Action = ranged ? ActionType.RangedAttack : ActionType.MeleeAttack,
            Strategy = piece.ResolveStrategy()
        };
    }

    private const int EnemySkillChance = 35; // 每次新行动决策的总技能概率（百分比）。
    private readonly List<SkillPack> decisionSkills = new(); // 仅供当前敌人的同步决策使用。

    private void SelectEnemySkills(EnemyController piece)
    {
        decisionSkills.Clear();
        // 零能量仍可使用只消耗行动点的护盾，实际费用由 SkillAvailable 判定。
        if (piece.availableSkills == null) return;
        if (pendingAttacks.TryGetValue(piece, out var committed) && committed.Action == ActionType.Skill) return;
        foreach (var skill in piece.availableSkills)
            if (skill != null && piece.unitAttrCenter.CurMovePoint >= piece.unitAttrCenter.GetSkillAPCost(skill) &&
                piece.SkillAvailable(skill)) decisionSkills.Add(skill);

        // 所有目标和策略分支共享一次判定。已承诺的移动后施放由 pendingAttacks 单独续接。
        if (decisionSkills.Count == 0) return;
        if (BattleRandom.Range(0, 100) >= EnemySkillChance) decisionSkills.Clear();
        else Shuffle(decisionSkills);
    }

    private bool TryAttackPlan(EnemyController piece, AttackPlan plan, bool allowMove = true)
    {
        if (plan.Skill == null) return false;
        if (plan.Explosive != null && !EnemyExplosiveTargets.CanAttack(piece, plan.Explosive, plan.Skill)) return false;
        if (plan.Action == ActionType.Skill && !piece.SkillAvailable(plan.Skill)) return false;
        bool needsReload = plan.Action == ActionType.RangedAttack && piece.unitAttrCenter.AmmoCount <= 0;
        if (needsReload && piece.unitAttrCenter.MaxAmmoCount <= 0) return false;
        if (!allowMove && needsReload && EnemyBehaviorRules.ShouldFlee(piece)) return false;

        // 先尝试原地施放；紧急撤离和攻击优先检查禁止为攻击额外移动。
        if (plan.Explosive != null || (plan.Support ? CanExecuteSupport(piece, plan.Target, plan.Skill) : CanExecutePlan(piece, plan)))
        {
            if (needsReload)
                return SpendAction(piece, ActionType.Reload, () => piece.ReloadAmmo());
            return SpendAction(piece, plan.Action, () =>
            {
                if (plan.Action == ActionType.Skill)
                {
                    // 行动扣点可能改变能量，启动技能时仍需保留本次费用。
                    int cost = piece.unitAttrCenter.GetSkillManaCost(plan.Skill);
                    if (!piece.unitAttrCenter.HasMana(cost)) return;
                    piece.StartSkillAttack(plan.Skill);
                    if (!piece.unitAttrCenter.CostMana(cost)) return;
                    if (plan.Support) piece.CastSupportSkill(plan.Target, plan.Skill);
                    else if (plan.Explosive != null) piece.CastOnExplosive(plan.Explosive, plan.Skill, plan.Action);
                    else piece.CastSkillOnTarget(plan.Target, plan.Skill);
                }
                else
                {
                    piece.StartNormalAttack(plan.Action == ActionType.RangedAttack);
                    if (plan.Explosive != null) piece.CastOnExplosive(plan.Explosive, plan.Skill, plan.Action);
                    else piece.CastAttackOnTarget(plan.Target);
                }
                if (piece.IsPerformingAction && plan.Support) healedThisTurn.Add(piece);
                if (piece.IsPerformingAction && !plan.Support)
                {
                    woundedAttackDone.Add(piece);
                    if (EnemyBehaviorRules.IsShooter(piece.ResolveStrategy().Action)) retreatAfterShot.Add(piece);
                }
            });
        }

        // 已能覆盖目标却找不到安全落点时换招，避免为同一次危险攻击反复移动。
        if (!plan.Support && plan.Skill.target == SkillTarget.All &&
            SkillTargeting.Query(piece, plan.Skill, plan.Target.transform.position).Contains(plan.Target)) return false;

        // 预留施放和必要装填费用，避免移动后没有资源完成计划。
        if (!allowMove || !CanAfford(piece, plan.Action) || !CanMove(piece)) return false;
        int reserved = ActionCost(plan.Action) + (needsReload ? ActionCost(ActionType.Reload) : 0);
        int moves = (piece.unitAttrCenter.CurMovePoint - reserved) / Mathf.Max(1, ActionCost(ActionType.Move));
        if (moves <= 0) return false;
        var center = AttackSearchCenter(piece, plan.Target, plan.Skill);
        bool avoidCover = !plan.Support && NeedsClearShot(piece);
        var candidates = FindPositions(piece, center, BattleRangeRules.CastRange(piece, plan.Skill, plan.Target.transform.position),
            moves * piece.unitAttrCenter.MoveRange, p => CanAttackFrom(piece, p, plan.Target, plan.Skill, avoidCover));
        if (candidates.Count == 0) return false;

        // 同等移动次数中随机选合法落点，并记录移动后的施放计划。
        float moveRange = piece.unitAttrCenter.MoveRange;
        int fewestMoves = candidates.Min(c => Mathf.CeilToInt(c.PathLength / moveRange));
        candidates.RemoveAll(c => Mathf.CeilToInt(c.PathLength / moveRange) != fewestMoves);
        Shuffle(candidates);
        foreach (var candidate in candidates)
        {
            if (!TryMoveTo(piece, candidate.Position)) continue;
            if (!piece.isDead) pendingAttacks[piece] = plan;
            return true;
        }
        return false;
    }

    private static bool IsOffensiveSkill(SkillPack skill)
    {
        return EnemyBehaviorRules.IsOffensive(skill);
    }

    private static Vector3 AttackSearchCenter(EnemyController piece, PieceController target, SkillPack skill)
    {
        var origin = piece.transform.position;
        var center = target.transform.position;
        // 不走楼梯的射手遇到跨层遮挡时，在自己所在层找站位。射程和遮挡仍按目标真实高度计算。
        if (!piece.navigate && !skill.layerSkill && Mathf.Abs(origin.y - center.y) > 1f &&
            BattleRangeRules.IsRanged(piece, skill) && !BattleRangeRules.HasClearShot(piece, skill, origin, center))
            center.y = origin.y;
        return center;
    }

    private static bool CanAttackFrom(PieceController caster, Vector3 position, PieceController target, SkillPack skill, bool avoidCover) =>
        target != null && BattleRangeRules.CanReach(caster, skill, position, target) &&
        (!avoidCover || !CoverObstructsFrom(position, target));

    private static bool CanExecuteAttack(EnemyController piece, PieceController target, SkillPack skill)
    {
        if (EnemyAttackPosition.NeedsAim(piece, skill))
            return EnemyAttackPosition.TryFind(piece, target, skill, out _);
        return target != null && SkillTargeting.Query(piece, skill, target.transform.position).Contains(target);
    }

    private static bool IsValidTarget(EnemyController piece, PieceController target)
    {
        return SkillTargeting.IsValid(piece, target, SkillTarget.Enemy);
    }

    private static int ActionCost(ActionType action) => GM.Ins.DM.gameConstSO.GetActionPointCost(action);
    private static bool CanAfford(EnemyController piece, ActionType action) =>
        piece.unitAttrCenter.CurMovePoint >= ActionCost(action);

    private static bool CanMove(EnemyController piece)
    {
        return CanAfford(piece, ActionType.Move) && piece.unitAttrCenter.MoveRange > MinimumMove &&
            piece.unitAttrCenter.GetBuffStacks(BuffType.Bind) == 0;
    }

    private bool SpendAction(EnemyController piece, ActionType action, Action execute)
    {
        if (!CanAfford(piece, action)) return false;
        actionAttempted = true;
        // 行动触发的异常状态可能中止动作；本次仍已尝试行动，不继续执行第二个动作。
        if (piece.unitAttrCenter.CostMP(action)) execute();
        return true;
    }

    private List<MoveCandidate> FindPositions(EnemyController piece, Vector3 target, float range,
        float pathBudget, Func<Vector3, bool> accepts, bool tryInnerRing = false)
    {
        var result = new List<MoveCandidate>();
        var agent = piece.GetComponent<NavMeshAgent>();
        if (agent == null) return result;
        float margin = Mathf.Max(0.4f, agent.stoppingDistance + 0.1f);
        float radius = Mathf.Max(0f, range - margin);
        Vector3 facing = piece.transform.position - target;
        facing.y = 0;
        if (facing.sqrMagnitude < 0.01f) facing = Vector3.forward;
        facing.Normalize();

        // 环绕目标采样，验证真实路径、落点占用和攻击条件；不修改全局移动预览。
        for (int ring = 0; ring < 3; ring++)
        {
            // 狭窄房间放不下射程环时，仅在追击选点失败后补查一圈近处站位。
            if (ring == 2 && (!tryInnerRing || result.Count > 0 || radius <= 0f)) break;
            float sampleRadius = radius * (1f - 0.35f * ring);
            for (int i = 0; i < PositionSamples; i++)
            {
                Vector3 point = target + Quaternion.Euler(0, i * 360f / PositionSamples, 0) * facing * sampleRadius;
                if (!BattleScene.Ins.BM.moveManager.TryGetAIMoveDestination(piece.gameObject, point,
                    pathBudget, out var destination, out float length, false)) continue;
                if (!accepts(destination) || IsOccupied(piece, destination)) continue;
                if (result.Any(c => Vector3.SqrMagnitude(c.Position - destination) < 0.04f)) continue;
                result.Add(new MoveCandidate { Position = destination, PathLength = length });
            }
        }
        return result;
    }

    private bool TryApproachForAttack(EnemyController piece, PieceController target, SkillPack skill)
    {
        if (skill == null) return TryApproach(piece, target.transform.position, 0f);
        var center = AttackSearchCenter(piece, target, skill);
        float range = BattleRangeRules.CastRange(piece, skill, target.transform.position);
        bool avoidCover = NeedsClearShot(piece);
        // 射程环可能横跨墙体。先找能出手的终点，再沿完整路径截取本次移动，允许为绕墙暂时远离目标。
        return TryApproach(piece, center, range, p => CanAttackFrom(piece, p, target, skill, avoidCover));
    }

    private bool TryApproach(EnemyController piece, Vector3 target, float range, Func<Vector3, bool> accepts = null)
    {
        if (!CanMove(piece)) return false;
        var candidates = FindPositions(piece, target, range, float.PositiveInfinity, accepts ?? (_ => true), accepts != null);
        if (candidates.Count == 0) return false;
        float shortest = candidates.Min(c => c.PathLength);
        candidates.RemoveAll(c => c.PathLength > shortest + piece.unitAttrCenter.MoveRange * 0.2f);
        Shuffle(candidates);
        foreach (var candidate in candidates)
            if (TryMoveTo(piece, candidate.Position)) return true;
        return false;
    }

    private bool TryRetreat(EnemyController piece, Vector3 threat, float range)
    {
        if (!CanMove(piece)) return false;
        var candidates = new List<MoveCandidate>();
        var edgeEscapes = new List<MoveCandidate>();
        var agent = piece.GetComponent<NavMeshAgent>();
        if (agent == null) return false;
        Vector3 origin = piece.transform.position;
        float moveRange = piece.unitAttrCenter.MoveRange;
        float initialSafety = ChaseSafety(origin);
        float initialEdge = NavMesh.FindClosestEdge(origin, out var originEdge, agent.areaMask) ? originEdge.distance : 0f;
        float phase = BattleRandom.Range(0f, 360f / PositionSamples);
        for (int ring = 1; ring <= 3; ring++)
        {
            for (int i = 0; i < PositionSamples; i++)
            {
                Vector3 point = origin + Quaternion.Euler(0, phase + i * 360f / PositionSamples, 0) *
                    Vector3.forward * moveRange * ring / 3f;
                if (!BattleScene.Ins.BM.moveManager.TryGetAIMoveDestination(piece.gameObject, point,
                    moveRange, out var destination, out float length, false) || IsOccupied(piece, destination)) continue;
                float safety = ChaseSafety(destination);
                // 不往更危险的位置撤退；允许沿侧方移动或从贴边位置向开阔处转移。
                bool safer = safety >= Mathf.Min(initialSafety, 0f) - 0.25f;
                float edgeSpace = NavMesh.FindClosestEdge(destination, out var edge, agent.areaMask) ? edge.distance : 0f;
                float distance = Vector3.Distance(destination, threat);
                float score = Mathf.Clamp(safety, -moveRange, moveRange * 0.5f)
                    + Mathf.Min(edgeSpace, 3f) * 1.5f
                    - Mathf.Max(0f, distance - range * 0.9f);
                if (previousPositions.TryGetValue(piece, out var previous) &&
                    Vector3.Distance(previous, destination) < 1f) score -= 2f;
                var candidate = new MoveCandidate { Position = destination, PathLength = length, Score = score };
                if (safer) candidates.Add(candidate);
                else if (edgeSpace > initialEdge + 0.5f && safety >= initialSafety - moveRange * 0.6f)
                    edgeEscapes.Add(candidate);
            }
        }
        // 被逼到角落时允许适度缩短距离以离开边缘，避免只能原地站住。
        if (candidates.Count == 0) candidates = edgeEscapes;
        if (candidates.Count == 0) return false;
        // 安全性相近的候选点随机选，不固定向玩家反方向走。
        float bestScore = candidates.Max(c => c.Score);
        candidates.RemoveAll(c => c.Score < bestScore - 0.75f);
        Shuffle(candidates);
        foreach (var candidate in candidates)
            if (TryMoveTo(piece, candidate.Position)) return true;
        return false;
    }

    private float ChaseSafety(Vector3 point)
    {
        float safety = float.PositiveInfinity;
        foreach (var player in BattleScene.Ins.BM.PlayerController.pieces)
        {
            if (player == null || player.isDead || !player.gameObject.activeInHierarchy) continue;
            float meleeRange = player.pieceData.MeleeAttack != null ? player.pieceData.MeleeAttack.rangeValue : 0f;
            float chase = player.unitAttrCenter.GetBuffStacks(BuffType.Bind) != 0 ? 0f : player.unitAttrCenter.MoveRange;
            safety = Mathf.Min(safety, Vector3.Distance(point, player.transform.position) - chase - meleeRange);
        }
        return float.IsPositiveInfinity(safety) ? 0f : safety;
    }

    private bool IsOccupied(EnemyController movingPiece, Vector3 position)
    {
        var agent = movingPiece.GetComponent<NavMeshAgent>();
        float radius = agent != null ? agent.radius : 0.5f;
        foreach (var other in pieces.Concat(BattleScene.Ins.BM.PlayerController.pieces))
        {
            if (other == null || other == movingPiece || other.isDead || !other.gameObject.activeInHierarchy) continue;
            if (Mathf.Abs(other.transform.position.y - position.y) > 1f) continue;
            var otherAgent = other.GetComponent<NavMeshAgent>();
            float clearance = radius + (otherAgent != null ? otherAgent.radius : 0.5f);
            Vector3 diff = other.transform.position - position;
            diff.y = 0;
            if (diff.sqrMagnitude < clearance * clearance) return true;
        }
        return false;
    }

    private static void Shuffle<T>(List<T> candidates)
    {
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int index = BattleRandom.Range(0, i + 1);
            (candidates[i], candidates[index]) = (candidates[index], candidates[i]);
        }
    }

    private bool TryMoveTo(EnemyController piece, Vector3 goal)
    {
        if (!CanMove(piece)) return false;
        var movement = BattleScene.Ins.BM.moveManager;
        if (!movement.TryGetAIMoveDestination(piece.gameObject, goal, piece.unitAttrCenter.MoveRange,
            out var destination, out _, true) || IsOccupied(piece, destination)) return false;
        return SpendAction(piece, ActionType.Move, () =>
        {
            Vector3 origin = piece.transform.position;
            float length = movement.ExecuteMove(piece.gameObject,
                () => { if (piece != null && !piece.isDead) piece.pieceDisplay.ChangeDisplayState(PieceDisplayState.Idle); },
                destination);
            if (length <= 0f) return;
            previousPositions[piece] = origin;
            piece.pieceDisplay.ChangeDisplayState(PieceDisplayState.Move);
            piece.CheckFace(destination - origin);
        });
    }

    // 保留原调用入口，所有 AI 移动都先选合法点，再扣行动力。
    public void EnemyMove(EnemyController aiPiece, Vector3 targetPos, float range, bool leave = false)
    {
        if (leave) TryRetreat(aiPiece, targetPos, range);
        else TryApproach(aiPiece, targetPos, range);
    }

    private bool TryPursueAcrossFloors(EnemyController piece, Vector3 target)
    {
        if (!piece.ableMove || piece.unitAttrCenter.GetBuffStacks(BuffType.Bind) != 0) return false;
        if (piece.CanFlyBetweenFloors && BattleFlight.TryPlan(piece, target, out var destination, out bool fly))
        {
            if (fly)
            {
                var origin = piece.transform.position;
                actionAttempted = true;
                if (BattleScene.Ins.BM.moveManager.ExecuteFlight(piece.gameObject, destination, () =>
                    {
                        if (piece != null && !piece.isDead) piece.pieceDisplay.ChangeDisplayState(PieceDisplayState.Idle);
                    }) <= 0f) return false;
                previousPositions[piece] = origin;
                piece.pieceDisplay.ChangeDisplayState(PieceDisplayState.Move);
                piece.CheckFace(destination - origin);
                return true;
            }
            if (TryMoveTo(piece, destination) || actionAttempted) return true;
        }

        // 无可飞航线时仍尊重各关卡的楼梯开关。已到入口只需支付攀爬费用。
        if (!piece.navigate || mapController == null) return false;
        var agent = piece.GetComponent<NavMeshAgent>();
        if (!mapController.TryGetLadder(agent, target, out var ladder, out var entrance, out float distance)) return false;
        bool Occupied(Vector3 point) => IsOccupied(piece, point);
        if (distance <= MapController.LadderReach &&
            mapController.TryGetLadderLanding(agent, ladder, target, out _, Occupied))
            return SpendAction(piece, ActionType.Climb, () =>
            {
                // 费用结算可能改变占用或控制状态，落地前再次校验。
                if (mapController.TryGetLadderLanding(agent, ladder, target, out var landing, Occupied))
                    ladder.TriggerAIAction(piece, landing);
            });
        return TryMoveTo(piece, entrance);
    }

    /// <summary>
    /// 敌人行动，根据所有目标的威胁值计算
    /// </summary>
    private void EnemyAction_Calculate()
    {
        foreach (EnemyController aiPiece in pieces)
        {
            if (aiPiece == null || !aiPiece.isActived || aiPiece.isDead) continue;
            if (aiPiece.unitAttrCenter.CurMovePoint <= 0) continue;
            PieceController target = CheckEnemyTarget(aiPiece);
            if (!EnemyActionSelect(aiPiece, target))
                continue; // 如果敌人没有行动，则继续下一个敌人
            BattleScene.Ins.BM.cameraController.SetFollow(aiPiece.transform);
            return;
        }

        BattleScene.Ins.BM.ChangeTurn();
    }

    /// <summary>
    /// 即时制下，轮询所有敌人并尝试让其中一个执行行动
    /// </summary>
    /// <returns>是否有敌人成功执行了行动</returns>
    private bool TryExecuteEnemyAction()
    {
        int totalPieces = pieces.Count;
        for (int i = 1; i <= totalPieces; i++)
        {
            int currentIndex = (_lastActedIndex + i) % totalPieces;
            EnemyController aiPiece = pieces[currentIndex] as EnemyController;
            if (aiPiece == null || !aiPiece.isActived || aiPiece.isDead) continue;

            // 行动力判空（适配之前的行动力属性，若不够1点行动力直接跳过）
            if (aiPiece.unitAttrCenter.CurMovePoint <= 0) continue;

            PieceController target = CheckEnemyTarget(aiPiece);

            // 尝试执行行动
            if (EnemyActionSelect(aiPiece, target))
            {
                _lastActedIndex = currentIndex;
                // 成功行动后跟随镜头（可根据需要保留或删减）
                //BattleScene.Ins?.BM?.GetComponent<CameraController>()?.SetFollow(aiPiece.transform);

                // 返回 true 触发全局 1 秒冷却，避免其他满足条件的敌人同时行动
                return true;
            }
        }

        // 即时制下，所有敌人均未行动时直接结束检测，不再调用 ChangeTurn()
        return false;
    }


}
