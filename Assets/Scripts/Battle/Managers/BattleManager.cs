using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BattleDialogue;
using DG.Tweening;
using JetBrains.Annotations;
using Sirenix.OdinInspector;
using SkillSystem;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;
using Random = UnityEngine.Random;

public partial class BattleManager : MonoBehaviour
{
    /// <summary>仅挂载于空间站训练副本的流程；其他战斗保持原规则。</summary>
    public SpaceStationTrainingController Training { get; private set; }
    /// <summary>仅苹果树副本持有警戒及回合恢复规则。</summary>
    public AppleTreeTrainingController AppleTraining { get; private set; }
    public AIController AIController;
    public PlayerController PlayerController;

    /// <summary>按当前档案对象匹配参战棋子，少年与成年使用同一队员槽。</summary>
    internal PieceController FindPlayerPiece(Player player)
    {
        if (!inBattle || player == null) return null;
        return PlayerController.pieces.Find(p => p != null && ReferenceEquals(p.playerData, player));
    }

    [FormerlySerializedAs("camera")] public CameraController cameraController;
    public BuffManager buffManager;
    public SkillManager skillManager;
    public SpriteManager spriteManager;
    public DiceCheckManager diceCheckManager;
    public TutorialManager tutorialManager;
    public TipTextManager tipTextManager;
    public MoveManager moveManager;
    public BattleDialogueManager battleDialogueManager;
    public CharacterSkillManager characterSkillManager;
    public OrderManager orderManager;

    // 伤害管理器随本场战斗持有，自动创建，无需给场景或预制体补挂组件。
    private DamageManager _damageManager;
    public DamageManager damageManager => _damageManager ??= new DamageManager(this);

    public MemeCatalogSO memeCatalog; // 留空时读取 DataManager 的全局模因配置。
    private MemeService _memeService;
    /// <summary>本场模因装配与触发入口，不需要额外挂载组件。</summary>
    public MemeService memeService => _memeService ??= new MemeService(this);

    private TimedMemeStatusService _timedMemeStatuses;
    /// <summary>本场精确模因状态与计时，不复用旧Buff层数。</summary>
    public TimedMemeStatusService timedMemeStatuses => _timedMemeStatuses ??= new TimedMemeStatusService();

    public PieceDataListSO pieceDataListSO;

    //public List<LadderArea> ladderAreas = new();
    public List<HealArea> areaList = new(); // 
    public FinishDrop finishDrop;
    [LabelText("战斗胜利经验值")] public int finishExp = 100;
    [LabelText("坚持回合胜利")] public int winTurnCondition = 999; // 胜利条件：在多少回合内获胜，999表示不限制

    public BattleSetController battleSetController;// 战斗预设
    public PieceActionManager pieceActionManager;
    public int TunrNumber => _turnNumber;
    private int _turnNumber = 0;

    private bool inBattle = false; // 是否在战斗中，防止重复初始化

    [SerializeField] [LabelText("镜头移动等待时间")]
    float moveWaitTime = 1.0f; // 

    [SerializeField] [LabelText("镜头注视时间")] float gazeWaitTime = 0.5f; // 


    public List<PieceController> summonPieces = new();

    public void Init()
    {
        // 同一场景的多个入口可能请求初始化；先占用，防止 OnInit 事件重入。
        if (startupInitialized || startupInitializing) return;
        startupInitializing = true;
        ResetBattleStartup();
        try
        {
            GM.Ins.BeginBattleSession(this);
            questKills.Clear();
            inBattle = true;
            LastOutcome = BattleOutcome.None;
            pendingCurrencyReward = 0;
            _turnNumber = 0;
            _timedMemeStatuses?.ClearAll();
            ClearNetworkConnections();
            characterSkillManager.ClearAllRegistry();
            Training = GetComponent<SpaceStationTrainingController>();
            AppleTraining = GetComponent<AppleTreeTrainingController>();
            turnCheckpoints.Clear();
            Training?.PrepareBattle(this);
            PlayerController.Init();
            // 旧关卡可能把移动中心也列入敌人名单。装置自行初始化，避免读棋子 0、重复登记或骇入后卡住全灭判定。
            AIController.pieces.RemoveAll(piece => piece is SceneBattleDevice && piece.TryGetComponent<MobileCommandMovement>(out _));
            AIController.Init();
            Training?.InitializeBattle();
            ApplySetting(GM.Ins.battleSetting); // 在完成所有棋子初始化以后，更新预设
            GM.Ins.ApplyStoryEntryBuffs(this);
            _delaySkillPack = null;
            delayAction = null;
            if(pieceActionManager!=null) pieceActionManager.ApplySettingsToPieces(PlayerController.pieces);
            AppleTraining?.ConfigureActions();
            //StartBattle();
            //gray = Resources.Load<Material>("Materials/Gray");
            //grayEnemy = Resources.Load<Material>("Materials/GrayEnemy");
            startupInitialized = true;
        }
        finally { startupInitializing = false; }
        if (startupRequested) StartBattle();
    }

    /// <summary>
    ///  应用战斗设置, 在棋子初始化后调用
    /// </summary>
    /// <param name="setting"></param>
    public void ApplySetting(int setting = 0)
    {
        // 执行特定战斗设置，如特殊规则、初始状态等
        if (battleSetController != null)
        {
            Debug.Log($"应用战斗设置: {setting}");
            battleSetController.ApplyAllPreset(setting);
        }
    }

    // 只在真实播放/飞行期间阻止下一动作；不以序列帧数量估算锁定秒数。
    public bool CanInspectEnemyTargets => inBattle && !BattleScene.Ins.TM.IsPaused && startupPhase == StartupPhase.Active && PlayerController.isInTurn;

    // 回合、AI、输入和聚能交接共用此等待条件，镜头恢复也属于受击表现。
    public bool HasCombatPresentation => HasPendingBurstRelease || (cameraController != null && cameraController.IsPresentingHit) || HasActionPresentation;

    /// <summary>攻击、受击、死亡和结算仍在播放；不含镜头，供镜头等待而不形成循环依赖。</summary>
    public bool HasActionPresentation => deathFades.Count > 0 || HasPendingBattleReactions || HasPendingRecognitionSettlement ||
        HasPresentation(PlayerController.pieces) || HasPresentation(AIController.pieces) || HasPresentation(summonPieces) || HasPresentation(RangeBarriers) || HasPresentation(SceneBattleDevice.Active);

    private static bool HasPresentation(IEnumerable<PieceController> pieces)
    {
        foreach (var piece in pieces)
            if (piece != null && piece.gameObject.activeInHierarchy &&
                (piece.IsPerformingAction || (piece.pieceDisplay != null && piece.pieceDisplay.isActiveAndEnabled &&
                    piece.pieceDisplay.IsPlayingOneShot))) return true;
        return false;
    }

    /// <summary>兼容旧交棒事件，标记结束当前棋子；实际切换由调度器等待动画与移动完成后执行。</summary>
    public void ChangeTurn()
    {
        if (AppleTraining?.AlarmPending == true) return;
        if (Training != null && Training.RestrictsCommands && ActivePiece != null && ActivePiece.isPlayerPiece && !Training.AllowsAction(ActivePiece, ActionType.Wait)) return;
        if (SpeedTurnsActive && ActivePiece != null) finishPieceTurn = true;
    }

    /// <summary>兼容旧玩家回合入口并启动速度调度；保留 firstTurn 参数供原调用使用。</summary>
    public void PlayerStart(bool firstTurn = true) => StartSpeedTurns();

    /// <summary>在攻击动画开始前准备本次攻击的被动倍率；所有目标与伤害段共享，命中时必须复用该值。</summary>
    public float PrepareAttackMultiplier(PieceController attacker, List<PieceController> targets, SkillPack skill, Vector3 targetPos)
    {
        var validTargets = SkillTargeting.Filter(attacker, targets, skill, targetPos);
        var hostileTarget = validTargets.FirstOrDefault(t => !t.isDead && BattleRelations.CanAttack(attacker, t));
        return skill.attackPacks.Count > 0 && hostileTarget != null
            ? characterSkillManager.EvaluateDamageMultiplier(attacker.gameObject, hostileTarget.gameObject) : 1f;
    }

    /// <summary>在正常命中时统一结算技能，复用动画前已准备的被动倍率；无动画的旧入口仍等待检定结束。</summary>
    public void PieceSkill(PieceController attacker, List<PieceController> targets
        , SkillPack skillPack, Vector3 targetPos = default, ActionType actionType = 0
        , CheckResult checkResult = CheckResult.None, bool isFlank = false, MemeActionContext memeActionContext = null,
        float? preparedPassiveMultiplier = null)
    {
        if (attacker == null || skillPack == null || BattleRelations.IsOffensive(skillPack) && !BattleRelations.CanInitiateAttack(attacker) || (attacker.isDead && !skillPack.AllowDeadCaster) || targets == null) return;
        if (PlayerController.isBursting && !IsBurstActor(attacker) && skillPack.attackPacks.Count > 0)
        {
            var capturedTargets = new List<PieceController>(targets);
            if (TryDeferBurstEffect(attacker, () => PieceSkill(attacker, capturedTargets, skillPack, targetPos,
                actionType, checkResult, isFlank, memeActionContext, preparedPassiveMultiplier))) return;
        }
        List<List<DamageInfo>> damageInfoList = new();
        var memeAction = memeActionContext ?? memeService.BeginAction(attacker, skillPack, isFlank);
        using var actionScope = memeAction.EnsureAction(attacker, skillPack).Enter();
        var validTargets = SkillTargeting.Filter(attacker, targets, skillPack, targetPos);
        // 穿墙的旧目标名单不能触发攻击被动或落点效果。合法的空地施法仍可结算。
        if (validTargets.Count == 0 && BattleRelations.IsOffensive(skillPack) &&
            (skillPack.target != SkillTarget.Area || !BattleRangeRules.HasClearShot(attacker, skillPack, attacker.transform.position, targetPos))) return;
        // 每次施法只消费一次攻击被动，全部目标与伤害段共享本次倍率。
        var hostileTarget = validTargets.FirstOrDefault(t => !t.isDead && BattleRelations.CanAttack(attacker, t));
        float passiveMultiplier = preparedPassiveMultiplier ?? PrepareAttackMultiplier(attacker, validTargets, skillPack, targetPos);
        if (skillPack.isRecognitionCheck && checkResult == CheckResult.None && hostileTarget != null)
            checkResult = diceCheckManager.ModeRecognitionCheck(attacker, hostileTarget);
        // 攻击被动也能弹出检定；先保留本次倍率和结果，展示结束后再进入扣血流程。
        if (diceCheckManager != null && diceCheckManager.IsPresenting)
        {
            StartCoroutine(WaitForRecognitionSettlement(attacker, new List<PieceController>(validTargets), skillPack,
                targetPos, actionType, checkResult, isFlank, memeAction, passiveMultiplier));
            return;
        }
        // 苹果树临时技能只换边，不能触发伤害、装备追击或模因。
        if (skillPack.skillId == SkillPack.AdultGreenHackId)
        {
            if (validTargets.Count == 1 && validTargets[0] is SceneBattleDevice tower && tower.SetFaction(true))
                BattleScene.Ins.UM.logPanel.PlayerLog($"{attacker.pieceData.pieceName}强制接管了{tower.displayName}");
            return;
        }
        // 已接管的装置作为模因传递点，不扣己方生命、不重置计时、不再触发换边检定。
        if (validTargets.Count == 1 && MemeService.IsTakeoverRelay(attacker, validTargets[0], skillPack))
        {
            var relay = validTargets[0];
            memeService.ResolveTarget(attacker, relay, skillPack, checkResult, memeAction);
            BattleScene.Ins.UM.logPanel.PlayerLog($"{attacker.pieceData.pieceName}通过{relay.pieceData.pieceName}发起模因攻击");
            return;
        }
        bool isCrit = false;
        var hitTargets = new List<PieceController>();
        List<(SceneBattleDevice device, int life)> takeoverTargets = null;
        foreach (var target in validTargets)
        {
            // 1. 伤害管理器统一处理目标校验、命中、暴击与各段扣血。
            var settlement = damageManager.ResolveSkillTarget(attacker, target, skillPack, checkResult, isFlank, passiveMultiplier, BattleActionContext.Current);
            var damageInfos = settlement.DamageInfos;
            int actualHealthLoss = (int)System.Math.Min(int.MaxValue, settlement.DamageResults.Sum(r => (long)r.HpLoss)); // 碰撞仅使用本次直接伤害实际扣除的生命，不含过量或被动伤害。
            damageInfoList.Add(damageInfos);
            isCrit |= settlement.IsCritical;
            if (settlement.HitAttack && BattleRelations.CanAttack(attacker, target)) hitTargets.Add(target);

            // 2. 无效目标、未命中或屏障阻挡时，只跳过当前目标的附加效果。
            if (!settlement.CanApplyEffects) continue;

            // 每目标只在整次伤害结算后触发一次，未命中、屏障和致死目标不会获得新状态。
            memeService.ResolveTarget(attacker, target, skillPack, checkResult, memeAction, deferRelay: true);

            // 处理buff
            foreach (var buffPack in skillPack.buffPacks)
            {
                if (buffPack == null || buffPack.target == SkillTarget.Self) continue;
                if (settlement.DeviceInterferenceResolved && buffPack.operation == BuffOperation.Apply &&
                    buffPack.buffType == BuffType.ElectronicInterference) continue;
                if (BuffManager.MatchesTarget(buffPack.target, attacker, target))
                    buffManager.ResolvePack(target.unitAttrCenter, buffPack, attacker, skillPack);
            }

            // 处理附加效果
            ApplySKillEffect(skillPack, attacker, target, targetPos);
            ApplyAddEffect(skillPack, attacker, target, targetPos, actualHealthLoss);
            if (skillPack.hackDevice && target is SceneBattleDevice hacked) hacked.SetFaction(true);
            if (settlement.HitAttack && target is SceneBattleDevice device)
            {
                // 先完整处理范围内所有目标，不让换边或光环改变后续目标的伤害。
                if (skillPack.IsWitness && attacker.isPlayerPiece && (attacker.pieceID == 2 || attacker.pieceID == 102) &&
                    !device.isPlayerPiece && !device.isDead && AppleTraining?.Owns(device) != true)
                {
                    takeoverTargets ??= new();
                    takeoverTargets.Add((device, device.BattleLifeVersion));
                }
                else device.NotifySkillHit(attacker, skillPack);
            }
            else if (settlement.HitAttack && target.TryGetComponent<CommandAura>(out var command)) command.NotifyHit(attacker, this);
            if (skillPack.memeCureTags != MemeCureTag.None) timedMemeStatuses.TryCure(target, skillPack.memeCureTags);
            if (BattleActionContext.Current.IsBurst && !skillPack.hackDevice) // 沿用本次行动聚能归属，骇入不造成伤害或位移。
            {
                SpaceBombEffect(skillPack, attacker, target, targetPos, true); // 去除假死
                // 如果没有击退效果则添加默认击退效果，如果有击退效果则不添加
                if (skillPack.additionalEffects == null ||
                    !skillPack.additionalEffects.Any(e => e is HitBackEffect))
                {
                    // 击退距离为默认值加上每10点伤害增加0.5f
                    float dis = 1f + damageInfos.Sum(d => d.damageValue) / 10f * 0.5f;
                    HitBackEffect(
                        new HitBackEffect
                        {
                            dis = dis
                        }, attacker, target, targetPos, actualHealthLoss);
                }
            }

            // 排队到击退落点与碰撞结算后再判定夹击。
            if (!skillPack.hackDevice) CheckFlankAttack(attacker, target);
        }
        // 所有直接伤害完成后再转发，避免同一范围攻击立即解除刚传播的行为词条。
        memeService.FlushRelays(memeAction);

        foreach (var buffPack in skillPack.buffPacks)
        {
            if (buffPack?.target == SkillTarget.Self)
                buffManager.ResolvePack(attacker.unitAttrCenter, buffPack, attacker, skillPack);
        }

        ComponentEquipment.OnAttackResolved(attacker, hitTargets, skillPack, actionType, targetPos);

        // 操作记录系统
        BattleScene.Ins.UM.logPanel.PlayerLogAttack(attacker.pieceData.pieceName,
            actionType == 0 ? skillPack.skillName : actionType.ToDisplayName(),
            validTargets.Select(t => t.pieceData.pieceName).ToList(),
            damageInfoList
        );
        if (validTargets.Count > 0)
        {
            var cameraTarget = validTargets[0];
            System.Action focus = () =>
            {
                if (cameraTarget == null || attacker == null) return;
                if (isCrit) cameraController.FocusShake(cameraTarget.transform, attacker.transform);
                else cameraController.FocusTarget(cameraTarget.transform, attacker.transform);
            };
            // 敌方受击首帧冻结时，命中镜头也须随表现释放，不能独占当前聚能输入。
            if (!PlayerController.isBursting || IsBurstActor(cameraTarget) || !TryDeferBurstEffect(cameraTarget, focus)) focus();
        }

        // 处理聚能充能效果，多段伤害只充能一次
        if (attacker.isPlayerPiece && hitTargets.Count > 0)
        {
            if (!PlayerController.isBursting)
            {
                // 攻击充能
                PlayerController.ChargeBurst(GameConst.attackBurstCharge);
            }
        }

        // 处理附加效果
        ApplySKillEffectOnce(skillPack, attacker, targetPos);

        if (takeoverTargets != null) ResolveWitnessTakeovers(attacker, skillPack, takeoverTargets);
    }

    // 独立装置逐个对抗。对抗失败仍触发原命中报警或集火，成功时不对新友军报警。
    private void ResolveWitnessTakeovers(PieceController attacker, SkillPack skill,
        List<(SceneBattleDevice device, int life)> targets)
    {
        const int turns = 4;
        foreach (var (device, life) in targets)
        {
            if (device == null || device.BattleLifeVersion != life || !device.CanAimAtDevice ||
                !device.isActiveAndEnabled || device.isDead || device.isPlayerPiece) continue;
            int threshold = device.unitAttrCenter.CON;
            int sum = DiceCheckManager.Roll3D6(out var dice);
            bool taken = sum >= threshold && device.TryTakeOver(turns);
            if (!taken) device.NotifySkillHit(attacker, skill);
            string result = taken ? $"接管成功，持续 {turns} 回合" : "接管失败";
            BattleScene.Ins.UM.logPanel.PlayerLog($"{skill.skillName} · {device.displayName}  对抗 {sum} / {threshold}  {result}");
            // 单目标显示骰面，多装置时逐条展示各自结果，不互相覆盖骰子面板。
            if (targets.Count == 1 && !HasExternalPlayerControl && !diceCheckManager.IsPresenting)
                diceCheckManager.checkDicePanel?.ShowResult(dice.Length, dice, taken);
        }
    }

    private static bool IsEliminated(PlayerController side) =>
        side.pieces.All(p => p == null || p.isDead) ||
        side.keyPieces.Any(p => p != null) && side.keyPieces.All(p => p == null || p.isDead);

    public void PlayerCheckWin()
    {
        if (AppleTraining?.AlarmPending == true) return;
        if (BurstEffectsDeferred)
        {
            if (IsEliminated(PlayerController) || IsEliminated(AIController)) cancelBurst = true;
            return;
        }
        // 场景名单允许空位，不能将缺失的关键棋子引用当作已击杀。
        bool allEnemyDead = IsEliminated(AIController);

        Debug.Log($"判定敌人棋子全灭：{allEnemyDead}");
        if (allEnemyDead && Training != null && Training.HoldVictory()) allEnemyDead = false;
        if (allEnemyDead && AppleTraining?.HoldVictory == true) allEnemyDead = false;
        if (allEnemyDead)
        {
            PlayerWin();
            return;
        }

        bool allPlayerDead = IsEliminated(PlayerController);
        if (allPlayerDead)
        {
            PlayerLoss();
        }
    }

    /// <summary>记录一次胜利并显示结果；掉落和经验留待玩家离场时提交。</summary>
    public void PlayerWin()
    {
        if (AppleTraining?.AlarmPending == true || AppleTraining?.HoldVictory == true) return;
        if (ObserveBattleOutcome(BattleOutcome.PlayerVictory)) return;
        PresentBattleOutcome(true);
    }

    /// <summary>记录一次失败并停止调度，提供重试和主菜单出口。</summary>
    public void PlayerLoss()
    {
        if (AppleTraining?.AlarmPending == true) return;
        if (ObserveBattleOutcome(BattleOutcome.PlayerDefeat)) return;
        PresentBattleOutcome(false);
    }

    public void ApplySKillEffect(SkillPack skillPack, PieceController caster = null
        , PieceController target = null
        , Vector3 targetPos = default)
    {
        foreach (var effect in skillPack.skillEffects)
        {
            switch (effect)
            {
                case SkillEffect.SpaceBomb:
                    SpaceBombEffect(skillPack, caster, target, targetPos);

                    break;
                default:
                    break;
            }
        }
    }

    private void SpaceBombEffect(SkillPack skillPack, PieceController caster = null
        , PieceController target = null
        , Vector3 targetPos = default, bool isBurstHit = false)
    {
        if (target.gameObject.activeInHierarchy)
        {
            // 检测目标是否有假死技能, 如果有且进入了假死状态，则彻底杀死
            SelfRevive revive = target.GetComponent<SelfRevive>();
            if (revive != null)
            {
                if (revive.isFakeDead)
                {
                    revive.TrueDeath(isBurstHit);
                }
            }
        }
    }

    /// <summary>
    /// 只处理一次的技能附加效果
    /// </summary>
    /// <param name="skillPack"></param>
    /// <param name="caster"></param>
    /// <param name="targetPos"></param>
    public void ApplySKillEffectOnce(SkillPack skillPack, PieceController caster = null
        , Vector3 targetPos = default)
    {
        // 纯区域增益在命中时重新查询，避免攻击检定、聚能击退或治疗区重复加层。
        if (SkillTargeting.IsSupportArea(skillPack) && !skillPack.skillEffects.Contains(SkillEffect.HealArea))
        {
            foreach (var ally in SkillTargeting.QueryAreaAllies(caster, targetPos, skillPack.explodeRadius, skillPack.layerSkill))
                foreach (var pack in skillPack.buffPacks)
                    if (pack != null && pack.target == SkillTarget.Ally)
                        buffManager.ResolvePack(ally.unitAttrCenter, pack, caster, skillPack);
        }
        foreach (var effect in skillPack.skillEffects)
        {
            switch (effect)
            {
                case SkillEffect.Blink:
                    // TODO: 优化为移动
                    moveManager.TeleportPawnSuccess(caster.gameObject
                        , targetPos + new Vector3(-1.5f, 0, -1.5f));
                    /*caster.transform.position =
                        targetPos + new Vector3(-1.5f, 0, -1.5f);*/
                    break;
                case SkillEffect.RangeBarrier:
                    caster?.GetComponent<BarrierEmitter>()?.Deploy();
                    break;
                case SkillEffect.HealArea:
                    Debug.Log("生成治疗区");
                    // 直接范围回血
                    HealArea healArea = ObjectPool.Ins.GenerateObject(ItemType.HEAL_AREA,
                        targetPos,
                        Quaternion.identity).GetComponent<HealArea>();
                    healArea.SetData(caster, skillPack.buffPacks.Find(p => p?.target == SkillTarget.Ally), 1, skillPack.explodeRadius, skillPack.layerSkill, skillPack);
                    break;
                case SkillEffect.Summon:
                    foreach (var effectBase in skillPack.additionalEffects)
                    {
                        if (effectBase is SummonEffect summonEffect)
                        {
                            summonEffect.ApplyEffect(targetPos, caster.player);
                        }
                    }

                    break;
                default:
                    break;
            }
        }
    }

    /// <summary>逐目标处理附加效果；击退携带本次直接伤害的实际生命损失。</summary>
    private void ApplyAddEffect(SkillPack skillPack, PieceController caster = null
        , PieceController target = null, Vector3 targetPos = default, int actualHealthLoss = 0)
    {
        if (skillPack.additionalEffects == null || skillPack.additionalEffects.Count == 0)
        {
            return;
        }

        foreach (var effectBase in skillPack.additionalEffects)
        {
            switch (effectBase)
            {
                case HitBackEffect hitBackEffect:
                    HitBackEffect(hitBackEffect, caster, target, targetPos, actualHealthLoss);
                    break;
                case ShootFxEffect shootFxEffect:
                    shootFxEffect.ApplyEffect(caster, targetPos);
                    break;
                case SelfExplosionEffect selfExplosionEffect:
                    selfExplosionEffect.ApplyEffect(caster);
                    break;
                case SummonEffect summonEffect:
                    summonEffect.ApplyEffect(targetPos, caster.player);
                    break;
                case ReviveEffect reviveEffect:
                    reviveEffect.ApplyEffect(target);
                    break;
                default:
                    break;
            }
        }
    }



    /// <summary>沿现有导航规则击退；碰撞基数捕获本次实际生命损失，聚能延期时保留该快照。</summary>
    private void HitBackEffect(HitBackEffect hitBackEffect, PieceController caster = null,
        PieceController target = null, Vector3 targetPos = default, int actualHealthLoss = 0)
    {
        if (PlayerController.isBursting && target != null &&
            TryDeferBurstEffect(target, () => HitBackEffect(hitBackEffect, caster, target, targetPos, actualHealthLoss))) return;
        if (!CanReact(target) || caster == null || target.ableMove == false) return;
        if (pieceDisplacements.TryGetValue(target, out var previousDisplacement)) previousDisplacement.Kill();

        NavMeshAgent agent = target.GetComponent<NavMeshAgent>();
        MoveResult moveResult = QueryKnockback(caster, target, hitBackEffect.dis);
        Vector3 finalPos = moveResult.FinalPosition;
        bool isCollided = moveResult.IsCollided;

        // =================【核心优化：防止 Agent 与 Tween 打架】=================
        // 在用 DOTween 强行平移前，必须关闭 Agent 避障与定位，否则会发生剧烈抖动或无法位移
        bool restoreAgent = agent != null && agent.enabled;
        if (agent != null) agent.enabled = false;

        // 锁定Y轴，防止击退造成高度偏差
        finalPos.y = target.transform.position.y;

        // 在安排位移时捕获来源，延迟碰撞沿用原根行动。
        var collision = new BattleCollisionImpact(actualHealthLoss, new BattleDamageSource(BattleDamageKind.Collision, caster));
        int version = reactionVersion;
        Tween displacement = null;
        displacement = target.transform.DOMove(finalPos, 0.2f).SetEase(Ease.OutQuad).OnComplete(() =>
        {
            // =================【核心优化：位移结束同步网格】=================
            if (version != reactionVersion || !CanReact(target)) return;
            if (restoreAgent && agent != null)
            {
                agent.enabled = true;
                // 核心关键：使用 Warp 强行将 Agent 的内部坐标刷新到当前物理坐标，彻底根治“退回原点”Bug
                agent.Warp(finalPos);
            }

            if (isCollided)
            {
                // 路径在首次碰撞处停止，只结算移动者和首个被撞棋子；撞墙时仅结算移动者。
                var obstacle = moveResult.HitPieces?.FirstOrDefault(p => p != null && p != target);
                foreach (var result in collision.Apply(target, obstacle))
                {
                    if (result.Ignored) continue;
                    BattleScene.Ins.UM.logPanel.PlayerLog(
                        $"{result.Target.pieceData.pieceName} 受到碰撞伤害 <color=red>{collision.Damage}</color>！");
                }
            }
        }).OnKill(() =>
        {
            displacements.Remove(displacement);
            if (target != null) pieceDisplacements.Remove(target);
            if (restoreAgent && CanReact(target) && agent != null && !agent.enabled)
            {
                agent.enabled = true;
                agent.Warp(target.transform.position);
            }
        });
        displacements.Add(displacement);
        pieceDisplacements[target] = displacement;
    }


    /// <summary>每次换轮扣减治疗区寿命，到期时一并关闭触发器和地面图案，不追加自动治疗。</summary>
    public void CheckAllArea()
    {
        for (var index = areaList.Count - 1; index >= 0; index--)
        {
            var area = areaList[index];
            if (area == null || !area.gameObject.activeSelf)
            {
                areaList.RemoveAt(index);
                continue;
            }

            area.turnsDuration--;
            if (area.turnsDuration > 0)
            {
                area.AddBuff();
                continue;
            }

            areaList.RemoveAt(index);
            area.gameObject.SetActive(false);
        }
    }

    // 存储延时技能
    private PieceController _delaySkillCaster;
    private SkillPack _delaySkillPack;
    private BattleActionContext delayAction; // 注册时捕获根行动，跨回合延迟不读取届时其他角色的上下文。
    private Vector3 _delaySkillTargetPos;
    private GameObject _delaySkillEffectObj;

    public void RestoreDelaySkill(PieceController caster, SkillPack skillPack
        , Vector3 targetPos = default)
    {
        // 存储技能数据，等待回合结束时触发攻击
        Debug.Log($"存储延时技能效果{skillPack.skillName}, 位置{targetPos}，将在回合结束时触发");
        delayAction = new BattleActionContext(caster, skillPack);
        _delaySkillCaster = caster;
        _delaySkillPack = skillPack;
        _delaySkillTargetPos = targetPos;

        if (skillPack.rangeType == RangeType.Grenade) // 爆炸范围锁定
        {
            // 生成一个标记物显示爆炸位置
            _delaySkillEffectObj =
                ObjectPool.Ins.GenerateObject(ItemType.SKILL_AREA, targetPos, Quaternion.identity);
            _delaySkillEffectObj.transform.localScale =
                skillPack.explodeRadius * 1f / 11f * Vector3.one;
        }
    }

    // 处理临时效果
    public void HandleDelaySkill()
    {
        if (_delaySkillPack != null && _delaySkillCaster != null)
        {
            Debug.Log($"处理延时技能效果{_delaySkillPack.skillName}");
            float explodeRadius = _delaySkillPack.explodeRadius;
            // 检测球体范围内的所有敌人
            Collider[] hitColliders =
                Physics.OverlapSphere(_delaySkillTargetPos, explodeRadius);
            List<PieceController> newTargets = new();
            foreach (var collider in hitColliders)
            {
                PieceController piece = collider.transform.GetComponent<PieceController>();
                if (piece == null) continue;
                if (!piece.gameObject.activeInHierarchy) continue;
                newTargets.Add(piece);
            }

            if (_delaySkillTargetPos != null && _delaySkillPack.skillVFXType != 0)
            {
                ObjectPool.Ins.GenerateObject(
                    _delaySkillPack.skillVFXType,
                    _delaySkillTargetPos + Vector3.up * 3f,
                    Quaternion.identity);
            }

            using (delayAction?.Enter())
                PieceSkill(_delaySkillCaster, newTargets, _delaySkillPack, _delaySkillTargetPos, ActionType.Skill);
            if (_delaySkillEffectObj != null) _delaySkillEffectObj.SetActive(false);
            _delaySkillPack = null;
            delayAction = null;
            _delaySkillCaster = null;
        }
    }

    [SerializeField] private Material gray;
    [SerializeField] private Material grayEnemy;

    /// <summary>
    /// 聚能状态下的特殊视觉效果（如屏幕变灰）
    /// </summary>
    // public void ShowBurstGray(bool option)
    // {
    //     if (gray != null && grayEnemy != null)
    //     {
    //         // 获取场景中所有Renderer
    //         var renderers = FindObjectsOfType<Renderer>();
    //         foreach (var renderer in renderers)
    //         {
    //             foreach (var mat in renderer.sharedMaterials)
    //             {
    //                 if (mat == null) continue;
    //
    //                 if (option)
    //                     mat.EnableKeyword("GREYSCALE_ON");
    //                 else
    //                     mat.DisableKeyword("GREYSCALE_ON");
    //             }
    //         }
    //
    //         Debug.Log("设置灰色滤镜: " + option);
    //     }
    // }
    /// <summary>用渲染器实例副本覆盖场景灰度，选中角色保留彩色；退出恢复原材质且不改共享资产。</summary>
    public void ShowBurstGray(bool option)
    {
        if (!option) { RestoreBurstVisuals(); return; }
        burstGrayVisible = true;
        RefreshBurstVisuals();
    }

    // 或者在程序退出时
    void OnApplicationQuit()
    {
        ShowBurstGray(false);
    }

    // ====== 移动判定 =========//
    /// <summary>
    /// 移动检测结果数据
    /// </summary>
    public class MoveResult
    {
        public Vector3 FinalPosition; // 最终可达到的位置
        public bool IsCollided; // 路径中是否发生了碰撞
        public List<PieceController> HitPieces = new List<PieceController>(); // 碰撞到的目标列表

        public MoveResult(Vector3 finalPosition)
        {
            FinalPosition = finalPosition;
            IsCollided = false;
        }
    }

    /// <summary>
    /// 计算有效的移动位置
    /// </summary>
    /// <param name="origin">起始点</param>
    /// <param name="direction">移动方向（已归一化）</param>
    /// <param name="maxDistance">最大移动距离</param>
    /// <param name="selfObj">调用者自身，用于排除碰撞</param>
    /// <returns>包含终点和碰撞信息的 MoveResult</returns>
    public MoveResult CalculateValidMovePos(Vector3 origin, Vector3 direction, float maxDistance
        , GameObject selfObj, bool ignorePieces = false, bool logCollisions = true)
    {
        MoveResult result = new MoveResult(origin);
        float step = 0.5f;
        Vector3 lastValidPos = origin;

        // 确保方向忽略Y轴
        direction.y = 0;
        direction.Normalize();

        for (float i = step; i <= maxDistance; i += step)
        {
            Vector3 nextStepPos = origin + direction * i;

            // 1. 前向障碍物/单位检测 (从高空向下探测，适配不平整地面)
            Ray forwardRay = new Ray(nextStepPos + Vector3.up * 50f, Vector3.down);
            if (Physics.Raycast(forwardRay, out RaycastHit wallHit, 100f))
            {
                // 判定是否撞到墙壁或非自身的棋子
                bool isWall = wallHit.collider.CompareTag("Wall");
                bool isPiece = !ignorePieces && wallHit.collider.CompareTag("Piece") &&
                               wallHit.collider.gameObject != selfObj;

                if (isWall || isPiece)
                {
                    if (isPiece)
                    {
                        PieceController pc = wallHit.collider.GetComponent<PieceController>();
                        if (pc != null && !result.HitPieces.Contains(pc))
                        {
                            result.HitPieces.Add(pc);
                        }
                    }

                    if (logCollisions) Debug.Log($"检测到碰撞: {wallHit.collider.name} at {wallHit.point}");

                    // 记录碰撞并计算最终停留点（向后微调 0.2f 避免模型穿插）
                    //result.FinalPosition = wallHit.point - direction * 0.2f;
                    result.FinalPosition = lastValidPos;
                    result.IsCollided = true;
                    break;
                }
            }

            // 2. 地面检测 (垂直向下检测路径是否合法)
            Ray groundRay = new Ray(nextStepPos + Vector3.up * 10f, Vector3.down);
            if (Physics.Raycast(groundRay, out RaycastHit groundHit, 30f
                    , LayerMask.GetMask("Ground", "Wall"))) //
            {
                if (groundHit.collider.CompareTag("Ground"))
                {
                    lastValidPos = new Vector3(groundHit.point.x, origin.y, groundHit.point.z);
                }
                else if (groundHit.collider.gameObject != selfObj)
                {
                    // 检测到非地面物体（如装饰物或阻挡层）
                    result.IsCollided = true;
                    break;
                }
            }
            else
            {
                // 虚空，停止移动
                result.IsCollided = true;
                break;
            }

            // 如果循环到最后一步仍正常，更新位置
            result.FinalPosition = lastValidPos;
        }

        // 补偿：如果循环因为步长未开始或初始就在边缘，确保有默认值
        if (result.FinalPosition == Vector3.zero && !result.IsCollided)
            result.FinalPosition = origin;

        return result;
    }


    /// <summary>读取攻击射线及保护距离内的最高等级掩体，与预览和 AI 共用；不依赖槽位绑定。</summary>
    public CaverSlot CheckCoverObstruction(PieceController attacker, PieceController target) =>
        attacker == null ? null : BattleCoverQuery.Find(attacker.transform.position, target);

    // ===== 夹击判定 ========== //

    /// <summary>命中后排队判定夹击；等待实际落点与碰撞后选择最近队友，同根同队友同目标只反应一次。</summary>
    public void CheckFlankAttack(PieceController attacker, PieceController target)
    {
        if (PlayerController.isBursting && attacker != null &&
            TryDeferBurstEffect(attacker, () => CheckFlankAttack(attacker, target))) return;
        if (flankReactionExecuting || !CanReact(attacker) || !CanReact(target) ||
            !BattleRelations.CanAttack(attacker, target)) return;
        var parent = BattleActionContext.Current ?? new BattleActionContext(attacker);
        EnqueueReaction($"flank-check:{attacker.GetInstanceID()}:{target.GetInstanceID()}", parent,
            () => ResolveFlankAttack(attacker, target));
    }

    private IEnumerator ResolveFlankAttack(PieceController attacker, PieceController target)
    {
        if (!CanReact(attacker) || !CanReact(target) || !BattleRelations.CanAttack(attacker, target)) yield break;

        PieceController closestPartner = FindFlankPartner(attacker, target, target.transform.position);
        float minDistance = closestPartner != null ? Vector3.Distance(closestPartner.transform.position, target.transform.position) : 0;

        // ====== 循环结束后，只有最近的那个队友触发夹击 ======
        if (closestPartner != null)
        {
            Debug.Log(
                $"【夹击触发】最近的队友 {closestPartner.pieceData.pieceName} 对 {target.pieceData.pieceName} 发动协同夹击！（距离：{minDistance:F2}米）");

            var chain = BattleActionContext.Current.ReactionChain;
            if (!chain.Keys.Add($"flank:{closestPartner.GetInstanceID()}:{target.GetInstanceID()}")) yield break;
            if (!BuffManager.CanTarget(closestPartner, target) ||
                closestPartner.unitAttrCenter.GetBuffStacks(BuffType.Stun) != 0) yield break;
            GM.Ins.AM.PlayAudio(AudioCueType.PincerTrigger);
            ObjectPool.Ins.GenerateObject(ItemType.PincerAttackFx,
                closestPartner.transform.position + Vector3.up * 1.2f, Quaternion.identity);
            flankReactionExecuting = true;
            closestPartner.ableStrick = false;
            try
            {
                reactionActor = closestPartner;
                if (closestPartner.isPlayerPiece) closestPartner.CastNormalAttack(target);
                else
                {
                    closestPartner.StartNormalAttack();
                    ((EnemyController)closestPartner).CastAttackOnTarget(target, isMemeReaction: true);
                }
                while (closestPartner != null && closestPartner.IsPerformingAction) yield return null;
                tutorialManager.TriggerFirstTutorial(FirstTutorialType.FirstStrick);
            }
            finally { flankReactionExecuting = false; reactionActor = null; }
        }
    }

    private void OnDisable()
    {
        turnCheckpoints.Clear(); rollbackActor = null;
        CancelRecognitionSettlements();
        CancelBattleStartup();
        startupInitialized = false;
        startupRequested = false;
        CancelBattleReactions();
        _timedMemeStatuses?.ClearAll();
        ClearNetworkConnections();
        ClearSummonRegistry();
    }


    /// <summary>胜利继续入口：校验返回场景、一次性提交奖励，再保存继承状态并进入原离场流程。</summary>
    public void OnClickQuitBattle()
    {
        if (leavingBattle || LastOutcome != BattleOutcome.PlayerVictory || GM.Ins == null || !GM.Ins.CanLoadScene("Playing")) return;
        leavingBattle = true;
        CommitBattleRewards();
        BattleScene.Ins.UM.PrepareBattleTransition();

        CancelBattleStartup();
        CancelBattleReactions();
        _timedMemeStatuses?.ClearAll();
        ClearNetworkConnections();
        // 保存所有棋子状态保存到存档内
        if (GM.Ins.pieceHPInherit)
        {
            for (int i = 0; i < 3; i++)
            {
                var playerPiece = PlayerController.pieces[i];
                if (playerPiece != null)
                {
                    GM.Ins.PLAYERPROFILE.SetPlayer(i,
                        playerPiece.unitAttrCenter.CurHealth > 0
                            ? playerPiece.unitAttrCenter.CurHealth
                            : -1,
                        playerPiece.unitAttrCenter.AmmoCount,
                        playerPiece.unitAttrCenter.ManaPoint);
                }
            }
        }

        // 退出战斗，返回主界面
        GM.Ins.BattleEnd();
    }

    // ==== 召唤物行动 ===== //

    // 所有召唤物依次行动
    private IEnumerator SummonsActionPhaseRoutine()
    {
        // 行动中可能回收或再次召唤；快照同时保存生命版本，避免旧迭代驱动复用后的新棋子。
        var snapshot = summonPieces.Where(p => p != null).Distinct()
            .Select(p => new { Piece = p, Life = p.BattleLifeVersion }).ToArray();
        foreach (var entry in snapshot)
        {
            var summon = entry.Piece;
            if (summon != null && summon.gameObject.activeInHierarchy && summon.BattleLifeVersion == entry.Life && summonPieces.Contains(summon))
            {
                SelfExploreSummonPiece summonPiece = summon.GetComponent<SelfExploreSummonPiece>();
                if (summonPiece != null)
                {
                    Debug.Log($"召唤物 {summon.name} 开始行动！");
                    summonPiece.ExecuteAI();
                }
            }

            yield return new WaitForSeconds(3f);
        }
    }
}
